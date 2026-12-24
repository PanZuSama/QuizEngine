// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Services.Abstractions;

namespace QuizEngine.Services
{
    public enum UpdateCheckStatus
    {
        UpToDate,
        UpdateAvailable,
        NoPublicRelease,
        Error
    }

    public sealed class UpdateReleaseInfo
    {
        public Version Version { get; init; } = new(0, 0, 0, 0);
        public string TagName { get; init; } = string.Empty;
        public string ReleaseTitle { get; init; } = string.Empty;
        public string ReleaseNotes { get; init; } = string.Empty;
        public string HtmlUrl { get; init; } = string.Empty;
        public string? InstallerFileName { get; init; }
        public string? InstallerDownloadUrl { get; init; }
        public long InstallerSizeBytes { get; init; }
        public string? PortableFileName { get; init; }
        public string? PortableDownloadUrl { get; init; }
        public long PortableSizeBytes { get; init; }
        public string? ChecksumsDownloadUrl { get; init; }
        public DateTimeOffset? PublishedAt { get; init; }
        public bool IsVelopackDelta { get; init; }
        public int VelopackDeltaCount { get; init; }
        public long VelopackDownloadBytes { get; init; }
        internal VelopackUpdateSnapshot? VelopackSnapshot { get; init; }

        public bool HasDirectDownload =>
            VelopackSnapshot != null ||
            !string.IsNullOrWhiteSpace(InstallerDownloadUrl) ||
            !string.IsNullOrWhiteSpace(PortableDownloadUrl);
    }

    public sealed class UpdateCheckResult
    {
        public UpdateCheckStatus Status { get; init; }
        public Version CurrentVersion { get; init; } = new(0, 0, 0, 0);
        public UpdateReleaseInfo? LatestRelease { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class PreparedUpdate
    {
        public bool IsInstaller { get; init; }
        public bool IsVelopackUpdate { get; init; }
        public string DownloadedFilePath { get; init; } = string.Empty;
        public string TargetPortableExePath { get; init; } = string.Empty;
        public string VerifiedSha256 { get; init; } = string.Empty;
        public AuthenticodeStatus AuthenticodeStatus { get; init; } = AuthenticodeStatus.NotSigned;
        public string SignerSubject { get; init; } = string.Empty;
        public UpdateReleaseInfo Release { get; init; } = new();
        internal VelopackUpdateSnapshot? VelopackSnapshot { get; init; }
    }

    // Optionaler, niemals erzwingender Auto-Updater: Velopack-Delta-Updates (K13/L9) + GitHub-Releases mit SHA-256 (S2) & Authenticode-Prüfung (K4/S4)
    public sealed partial class UpdateService : IUpdateService
    {
        public const string GitHubOwner = "PanZuSama";
        public const string GitHubRepo = "QuizEngine";
        public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
        public const string ReleasesPageUrl = $"https://github.com/{GitHubOwner}/{GitHubRepo}/releases";

        Version IUpdateService.CurrentAppVersion => _velopackClient?.CurrentVersion ?? GetCurrentAppVersion();
        bool IUpdateService.IsInstalledViaSetup => (_velopackClient?.IsInstalled == true) || IsInstalledViaSetup();
        bool IUpdateService.IsDeltaUpdateSupported => _velopackClient?.IsInstalled == true;
        bool IUpdateService.LaunchPreparedUpdate(PreparedUpdate prepared, out string errorMessage) => LaunchPreparedUpdateInstance(prepared, out errorMessage);

        [GeneratedRegex(@"^([0-9a-fA-F]{64})\s+\*?(.+)$")]
        private static partial Regex Sha256LineRegex();

        private static readonly SearchValues<char> VersionSuffixSeparators = SearchValues.Create(['-', '+']);

        private readonly HttpMessageHandler? _customHandler;
        private readonly IVelopackUpdateClient? _velopackClient;
        private readonly Func<string, AuthenticodeVerificationResult> _authenticodeVerifier;

        // Für Unit-Tests überschreibbar, Produktion prüft standardmäßig >= 5 MB
        internal long MinimumDownloadBytes { get; set; } = 5_000_000;

        public UpdateService() : this(null, new VelopackUpdateClient(), null)
        {
        }

        internal UpdateService(
            HttpMessageHandler? customHandler,
            IVelopackUpdateClient? velopackClient = null,
            Func<string, AuthenticodeVerificationResult>? authenticodeVerifier = null)
        {
            _customHandler = customHandler;
            _velopackClient = velopackClient;
            _authenticodeVerifier = authenticodeVerifier ?? AuthenticodeVerifier.VerifyFile;
        }

        public static Version GetCurrentAppVersion()
        {
            var asm = Assembly.GetExecutingAssembly();
            string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                int plusIdx = infoVer.IndexOf('+');
                if (plusIdx > 0) infoVer = infoVer[..plusIdx];
                if (TryParseVersionTag(infoVer, out var parsedInfo))
                {
                    return parsedInfo;
                }
            }

            return NormalizeVersion(asm.GetName().Version ?? new Version(2, 0, 0, 0));
        }

        public static string FormatVersion(Version v)
        {
            var n = NormalizeVersion(v);
            return n.Revision > 0
                ? $"v{n.Major}.{n.Minor}.{n.Build}.{n.Revision}"
                : $"v{n.Major}.{n.Minor}.{n.Build}";
        }

        public static Version NormalizeVersion(Version version)
        {
            return new Version(
                Math.Max(0, version.Major),
                Math.Max(0, version.Minor),
                Math.Max(0, version.Build),
                Math.Max(0, version.Revision));
        }

        public static bool TryParseVersionTag(string? tag, out Version version)
        {
            version = new Version(0, 0, 0, 0);
            if (string.IsNullOrWhiteSpace(tag)) return false;

            string cleaned = tag.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[1..];
            }

            // Pre-Release-Suffix (-beta.1, -rc1) oder Build-Metadaten (+abc) abtrennen
            int sepIdx = cleaned.AsSpan().IndexOfAny(VersionSuffixSeparators);
            if (sepIdx > 0) cleaned = cleaned[..sepIdx];

            if (!Version.TryParse(cleaned, out var raw)) return false;
            version = NormalizeVersion(raw);
            return true;
        }

        public static bool IsInstalledViaSetup()
        {
            string exePath = FileAssociationService.GetCurrentExecutablePath();
            string? dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrWhiteSpace(dir)) return false;
            return File.Exists(Path.Combine(dir, "unins000.exe"));
        }

        public static bool IsNewerVersionAvailable(Version current, Version latest)
        {
            return NormalizeVersion(latest) > NormalizeVersion(current);
        }

        internal static string ComputeFileSha256Hex(string filePath)
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = SHA256.HashData(fs);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        internal static bool TryParseExpectedSha256(string checksumsContent, string expectedFileName, out string expectedHex)
        {
            expectedHex = string.Empty;
            if (string.IsNullOrWhiteSpace(checksumsContent) || string.IsNullOrWhiteSpace(expectedFileName))
                return false;

            string targetLeaf = Path.GetFileName(expectedFileName.Trim());
            using var reader = new StringReader(checksumsContent);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim().TrimStart('\uFEFF');
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;

                var match = Sha256LineRegex().Match(trimmed);
                if (!match.Success) continue;

                string candidateHash = match.Groups[1].Value.ToLowerInvariant();
                string candidateFile = Path.GetFileName(match.Groups[2].Value.Trim());
                if (string.Equals(candidateFile, targetLeaf, StringComparison.OrdinalIgnoreCase))
                {
                    expectedHex = candidateHash;
                    return true;
                }
            }

            return false;
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
        {
            var current = _velopackClient?.CurrentVersion ?? GetCurrentAppVersion();

            // K13 / L9: Wenn QuizEngine über Velopack installiert ist, zuerst Delta-Update-Feed prüfen
            if (_velopackClient?.IsInstalled == true)
            {
                try
                {
                    var snapshot = await _velopackClient.CheckForUpdatesAsync(ct).ConfigureAwait(false);
                    if (snapshot != null && IsNewerVersionAvailable(current, snapshot.TargetVersion))
                    {
                        string tagName = FormatVersion(snapshot.TargetVersion);
                        string deltaHint = snapshot.IsDeltaUpdate && snapshot.DownloadSizeBytes > 0
                            ? string.Create(CultureInfo.InvariantCulture, $" · Delta-Patch ~{snapshot.DownloadSizeBytes / (1024.0 * 1024.0):0.0} MB")
                            : string.Empty;

                        var velopackRelease = new UpdateReleaseInfo
                        {
                            Version = snapshot.TargetVersion,
                            TagName = tagName,
                            ReleaseTitle = $"QuizEngine {tagName}",
                            ReleaseNotes = snapshot.ReleaseNotesMarkdown.Trim(),
                            HtmlUrl = $"{ReleasesPageUrl}/tag/{tagName}",
                            IsVelopackDelta = snapshot.IsDeltaUpdate,
                            VelopackDeltaCount = snapshot.DeltaPackageCount,
                            VelopackDownloadBytes = snapshot.DownloadSizeBytes,
                            VelopackSnapshot = snapshot
                        };

                        return new UpdateCheckResult
                        {
                            Status = UpdateCheckStatus.UpdateAvailable,
                            CurrentVersion = current,
                            LatestRelease = velopackRelease,
                            Message = $"Neue Version {tagName} verfügbar (aktuell installiert: {FormatVersion(current)}{deltaHint})."
                        };
                    }

                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.UpToDate,
                        CurrentVersion = current,
                        Message = $"QuizEngine ist auf dem neuesten Stand ({FormatVersion(current)})."
                    };
                }
                catch (OperationCanceledException)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.Error,
                        CurrentVersion = current,
                        Message = "Update-Prüfung abgebrochen."
                    };
                }
                catch (Exception ex)
                {
                    AppLog.Warn("UpdateService", "Velopack-Update-Check fehlgeschlagen – Fallback auf GitHub-Releases-API.", ex);
                }
            }

            try
            {
                using var http = CreateHttpClient(TimeSpan.FromSeconds(12));
                using var response = await http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.NoPublicRelease,
                        CurrentVersion = current,
                        Message = $"Noch kein öffentliches Release unter {GitHubOwner}/{GitHubRepo} gefunden (oder Repository ist noch privat)."
                    };
                }

                if (response.StatusCode == HttpStatusCode.Forbidden)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.Error,
                        CurrentVersion = current,
                        Message = "GitHub-API-Limit kurzzeitig erreicht – bitte später erneut versuchen."
                    };
                }

                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.Error,
                        CurrentVersion = current,
                        Message = $"Update-Prüfung fehlgeschlagen (HTTP {(int)response.StatusCode})."
                    };
                }

                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                var release = ParseLatestReleaseJson(json);
                if (release == null)
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.NoPublicRelease,
                        CurrentVersion = current,
                        Message = "Kein gültiges Release-Format gefunden."
                    };
                }

                if (IsNewerVersionAvailable(current, release.Version))
                {
                    return new UpdateCheckResult
                    {
                        Status = UpdateCheckStatus.UpdateAvailable,
                        CurrentVersion = current,
                        LatestRelease = release,
                        Message = $"Neue Version {release.TagName} verfügbar (aktuell installiert: {FormatVersion(current)})."
                    };
                }

                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.UpToDate,
                    CurrentVersion = current,
                    LatestRelease = release,
                    Message = $"QuizEngine ist auf dem neuesten Stand ({FormatVersion(current)})."
                };
            }
            catch (OperationCanceledException)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Error,
                    CurrentVersion = current,
                    Message = "Update-Prüfung abgebrochen."
                };
            }
            catch (Exception ex)
            {
                AppLog.Warn("UpdateService", "Update-Prüfung fehlgeschlagen.", ex);
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Error,
                    CurrentVersion = current,
                    Message = $"Keine Verbindung zur Update-Prüfung ({ex.Message})."
                };
            }
        }

        internal static UpdateReleaseInfo? ParseLatestReleaseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
            if (!TryParseVersionTag(tag, out var parsedVersion)) return null;

            string name = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? tag : tag;
            string body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out var pubProp) &&
                pubProp.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(pubProp.GetString(), out var parsedDate))
            {
                publishedAt = parsedDate;
            }

            string? installerFileName = null;
            string? installerUrl = null;
            long installerSize = 0;
            string? portableFileName = null;
            string? portableUrl = null;
            long portableSize = 0;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string assetName = asset.TryGetProperty("name", out var aName) ? aName.GetString() ?? string.Empty : string.Empty;
                    string dlUrl = asset.TryGetProperty("browser_download_url", out var aUrl) ? aUrl.GetString() ?? string.Empty : string.Empty;
                    long size = asset.TryGetProperty("size", out var aSize) && aSize.TryGetInt64(out long s) ? s : 0;

                    if (string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(dlUrl)) continue;

                    if (assetName.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = dlUrl;
                        continue;
                    }

                    if (!assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    if (assetName.Equals("QuizEngine-Setup.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerFileName = assetName;
                        installerUrl = dlUrl;
                        installerSize = size;
                    }
                    else if (string.IsNullOrWhiteSpace(installerUrl) &&
                             (assetName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                              assetName.Contains("installer", StringComparison.OrdinalIgnoreCase)))
                    {
                        installerFileName = assetName;
                        installerUrl = dlUrl;
                        installerSize = size;
                    }
                    else if (assetName.Contains("quizengine", StringComparison.OrdinalIgnoreCase) &&
                             !assetName.Contains("setup", StringComparison.OrdinalIgnoreCase))
                    {
                        portableFileName = assetName;
                        portableUrl = dlUrl;
                        portableSize = size;
                    }
                }
            }

            return new UpdateReleaseInfo
            {
                Version = parsedVersion,
                TagName = tag,
                ReleaseTitle = string.IsNullOrWhiteSpace(name) ? $"QuizEngine {tag}" : name,
                ReleaseNotes = body.Trim(),
                HtmlUrl = htmlUrl,
                InstallerFileName = installerFileName,
                InstallerDownloadUrl = installerUrl,
                InstallerSizeBytes = installerSize,
                PortableFileName = portableFileName,
                PortableDownloadUrl = portableUrl,
                PortableSizeBytes = portableSize,
                ChecksumsDownloadUrl = checksumsUrl,
                PublishedAt = publishedAt
            };
        }

        public async Task<(bool Success, PreparedUpdate? Prepared, string ErrorMessage)> DownloadUpdateAsync(
            UpdateReleaseInfo release,
            IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            if (release == null) return (false, null, "Keine Release-Informationen vorhanden.");

            // K13 / L9: Velopack Delta-Download-Pfad (lädt nur den kompakten binären Zstd-Delta-Patch!)
            if (release.VelopackSnapshot != null && _velopackClient?.IsInstalled == true)
            {
                try
                {
                    await _velopackClient.DownloadUpdatesAsync(release.VelopackSnapshot, progress, ct).ConfigureAwait(false);
                    progress?.Report(1.0);
                    AppLog.Info(
                        "UpdateService",
                        $"Velopack-Update {release.TagName} erfolgreich geladen (Delta={release.IsVelopackDelta}, Pakete={release.VelopackDeltaCount}).");

                    return (true, new PreparedUpdate
                    {
                        IsInstaller = true,
                        IsVelopackUpdate = true,
                        VelopackSnapshot = release.VelopackSnapshot,
                        Release = release
                    }, string.Empty);
                }
                catch (OperationCanceledException)
                {
                    return (false, null, "Download abgebrochen.");
                }
                catch (Exception ex)
                {
                    AppLog.Error("UpdateService", "Velopack-Download fehlgeschlagen.", ex);
                    return (false, null, $"Fehler beim Herunterladen des Delta-Updates: {ex.Message}");
                }
            }

            bool installed = IsInstalledViaSetup();
            string currentExe = FileAssociationService.GetCurrentExecutablePath();
            bool canSelfReplacePortable = !installed &&
                                          !string.IsNullOrWhiteSpace(currentExe) &&
                                          currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                          !string.IsNullOrWhiteSpace(release.PortableDownloadUrl);

            bool useInstaller = (installed && !string.IsNullOrWhiteSpace(release.InstallerDownloadUrl)) ||
                                (!canSelfReplacePortable && !string.IsNullOrWhiteSpace(release.InstallerDownloadUrl));

            string? downloadUrl = useInstaller ? release.InstallerDownloadUrl : release.PortableDownloadUrl;
            string expectedAssetName = useInstaller
                ? (release.InstallerFileName ?? "QuizEngine-Setup.exe")
                : (release.PortableFileName ?? "QuizEngine.exe");

            if (string.IsNullOrWhiteSpace(downloadUrl))
            {
                return (false, null, "In diesem Release wurde keine ausführbare Windows-Datei gefunden.");
            }

            if (string.IsNullOrWhiteSpace(release.ChecksumsDownloadUrl))
            {
                AppLog.Error("UpdateService", $"Release {release.TagName} enthält keine SHA256SUMS.txt – Download aus Sicherheitsgründen blockiert.");
                return (false, null, "Dieses Release enthält keine SHA256SUMS.txt zur Integritätsprüfung – das Update wurde aus Sicherheitsgründen abgebrochen. Du kannst es bei Bedarf manuell auf GitHub prüfen.");
            }

            string updateDir = Path.Combine(Path.GetTempPath(), "QuizEngine-Update");
            Directory.CreateDirectory(updateDir);

            string safeTag = release.TagName.Replace('/', '_').Replace('\\', '_').Replace(':', '_');
            string fileName = useInstaller ? $"QuizEngine-Setup-{safeTag}.exe" : $"QuizEngine-{safeTag}.exe";
            string targetPath = Path.Combine(updateDir, fileName);
            string tempPath = targetPath + ".part";

            try
            {
                using var http = CreateHttpClient(TimeSpan.FromMinutes(10));

                // 1. Zuerst SHA256SUMS.txt laden & erwarteten Hash prüfen, bevor große Dateien heruntergeladen werden
                using var sumResponse = await http.GetAsync(release.ChecksumsDownloadUrl, ct).ConfigureAwait(false);
                if (!sumResponse.IsSuccessStatusCode)
                {
                    AppLog.Error("UpdateService", $"SHA256SUMS.txt konnte nicht geladen werden (HTTP {(int)sumResponse.StatusCode}).");
                    return (false, null, $"Die Prüfsummendatei (SHA256SUMS.txt) konnte nicht geladen werden (HTTP {(int)sumResponse.StatusCode}) – Update aus Sicherheitsgründen abgebrochen.");
                }

                string checksumsText = await sumResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (!TryParseExpectedSha256(checksumsText, expectedAssetName, out string expectedSha256))
                {
                    AppLog.Error("UpdateService", $"Kein SHA-256-Eintrag für '{expectedAssetName}' in SHA256SUMS.txt gefunden.");
                    return (false, null, $"In SHA256SUMS.txt fehlt die Prüfsumme für „{expectedAssetName}“ – Update aus Sicherheitsgründen abgebrochen.");
                }

                // 2. Update-Binary laden
                using var response = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return (false, null, $"Update-Download fehlgeschlagen (HTTP {(int)response.StatusCode}).");
                }

                long totalBytes = response.Content.Headers.ContentLength ?? (useInstaller ? release.InstallerSizeBytes : release.PortableSizeBytes);
                await using (var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    byte[] buffer = new byte[81920];
                    long downloaded = 0;
                    int read;
                    while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        downloaded += read;
                        if (totalBytes > 0)
                        {
                            progress?.Report(Math.Clamp((double)downloaded / totalBytes, 0.0, 0.98));
                        }
                    }
                }

                // 3. Basis-Sicherheitscheck: Größe & gültiger Windows-PE-Header (MZ)
                var fi = new FileInfo(tempPath);
                if (!fi.Exists || fi.Length < MinimumDownloadBytes)
                {
                    TryDeleteSilent(tempPath);
                    return (false, null, "Die heruntergeladene Update-Datei ist unvollständig.");
                }

                byte[] magic = new byte[2];
                using (var fs = File.OpenRead(tempPath))
                {
                    if (fs.Read(magic, 0, 2) != 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                    {
                        fs.Dispose();
                        TryDeleteSilent(tempPath);
                        return (false, null, "Die heruntergeladene Datei ist keine gültige Windows-Ausführungsdatei.");
                    }
                }

                // 4. Kryptografische SHA-256-Verifizierung gegen SHA256SUMS.txt
                string actualSha256 = ComputeFileSha256Hex(tempPath);
                bool hashMatches = CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualSha256),
                    Encoding.ASCII.GetBytes(expectedSha256));

                if (!hashMatches)
                {
                    TryDeleteSilent(tempPath);
                    AppLog.Error("UpdateService", $"SHA-256-Abweichung für '{expectedAssetName}'! Erwartet: {expectedSha256}, Erhalten: {actualSha256}");
                    return (false, null, "Sicherheitswarnung: Die SHA-256-Prüfsumme der heruntergeladenen Update-Datei stimmt NICHT überein! Das Update wurde abgebrochen und die Datei gelöscht.");
                }

                // 5. K4 / S4: Authenticode-Signatur- & Anti-Downgrade-Prüfung (blockiert manipulierte/fremde Signaturen)
                var candidateSig = _authenticodeVerifier(tempPath);
                bool isOwnQuizEngineExe = !string.IsNullOrWhiteSpace(currentExe) &&
                                          File.Exists(currentExe) &&
                                          Path.GetFileName(currentExe).Contains("QuizEngine", StringComparison.OrdinalIgnoreCase);
                var currentSig = isOwnQuizEngineExe
                    ? _authenticodeVerifier(currentExe)
                    : new AuthenticodeVerificationResult(AuthenticodeStatus.NotSigned, string.Empty, string.Empty, 0, "Host-Prozess ist keine QuizEngine.exe.");

                var policyDecision = AuthenticodeVerifier.EvaluateUpdatePolicy(currentSig, candidateSig);
                if (!policyDecision.IsAllowed)
                {
                    TryDeleteSilent(tempPath);
                    AppLog.Error("UpdateService", $"Authenticode-Prüfung für '{expectedAssetName}' blockiert: {policyDecision.Reason}");
                    return (false, null, policyDecision.Reason);
                }

                File.Move(tempPath, targetPath, overwrite: true);
                progress?.Report(1.0);
                AppLog.Info(
                    "UpdateService",
                    $"Update {release.TagName} ({expectedAssetName}) verifiziert: SHA-256={actualSha256[..12]}… · Authenticode={candidateSig.Status}.");

                return (true, new PreparedUpdate
                {
                    IsInstaller = useInstaller,
                    DownloadedFilePath = targetPath,
                    TargetPortableExePath = currentExe,
                    VerifiedSha256 = actualSha256,
                    AuthenticodeStatus = candidateSig.Status,
                    SignerSubject = candidateSig.Subject,
                    Release = release
                }, string.Empty);
            }
            catch (OperationCanceledException)
            {
                TryDeleteSilent(tempPath);
                return (false, null, "Download abgebrochen.");
            }
            catch (Exception ex)
            {
                TryDeleteSilent(tempPath);
                AppLog.Error("UpdateService", "Fehler beim Herunterladen des Updates.", ex);
                return (false, null, $"Fehler beim Herunterladen: {ex.Message}");
            }
        }

        private bool LaunchPreparedUpdateInstance(PreparedUpdate prepared, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (prepared == null)
            {
                errorMessage = "Keine Update-Daten vorhanden.";
                return false;
            }

            if (prepared.IsVelopackUpdate && prepared.VelopackSnapshot != null && _velopackClient?.IsInstalled == true)
            {
                try
                {
                    _velopackClient.ApplyUpdatesAndRestart(prepared.VelopackSnapshot);
                    return true;
                }
                catch (Exception ex)
                {
                    errorMessage = ex.Message;
                    AppLog.Error("UpdateService", "Velopack-Update-Neustart fehlgeschlagen.", ex);
                    return false;
                }
            }

            return LaunchPreparedUpdate(prepared, out errorMessage);
        }

        public static bool LaunchPreparedUpdate(PreparedUpdate prepared, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (prepared == null || !File.Exists(prepared.DownloadedFilePath))
            {
                errorMessage = "Update-Datei wurde nicht gefunden.";
                return false;
            }

            try
            {
                if (prepared.IsInstaller)
                {
                    // Inno Setup erkennt den bestehenden Installationspfad automatisch, aktualisiert alle Dateien sauber und startet QuizEngine per /RELAUNCH=1 neu.
                    var psi = new ProcessStartInfo
                    {
                        FileName = prepared.DownloadedFilePath,
                        Arguments = "/SILENT /CLOSEAPPLICATIONS /RELAUNCH=1",
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                    return true;
                }

                // Portabler Modus: kleines temporäres Updater-Skript tauscht QuizEngine.exe sicher nach Beendigung aus und startet neu
                int pid = Environment.ProcessId;
                string scriptPath = Path.Combine(Path.GetTempPath(), "QuizEngine-Update", $"apply-update-{pid}.cmd");
                string script = BuildPortableReplaceScript(pid, prepared.DownloadedFilePath, prepared.TargetPortableExePath);
                File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                var cmdPsi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/C \"\"{scriptPath}\"\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(cmdPsi);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Error("UpdateService", "Update-Start fehlgeschlagen.", ex);
                return false;
            }
        }

        internal static string BuildPortableReplaceScript(int currentPid, string newExePath, string targetExePath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("setlocal");
            sb.AppendLine(CultureInfo.InvariantCulture, $"set \"PID={currentPid}\"");
            sb.AppendLine(CultureInfo.InvariantCulture, $"set \"SRC={newExePath}\"");
            sb.AppendLine(CultureInfo.InvariantCulture, $"set \"DST={targetExePath}\"");
            sb.AppendLine("set /a TRIES=0");
            sb.AppendLine(":waitloop");
            sb.AppendLine("tasklist /FI \"PID eq %PID%\" 2>nul | find \"%PID%\" >nul");
            sb.AppendLine("if %ERRORLEVEL%==0 (");
            sb.AppendLine("  set /a TRIES+=1");
            sb.AppendLine("  if %TRIES% LSS 40 (");
            sb.AppendLine("    timeout /t 1 /nobreak >nul");
            sb.AppendLine("    goto waitloop");
            sb.AppendLine("  )");
            sb.AppendLine(")");
            sb.AppendLine("move /Y \"%SRC%\" \"%DST%\" >nul 2>&1");
            sb.AppendLine("if errorlevel 1 copy /Y \"%SRC%\" \"%DST%\" >nul 2>&1");
            sb.AppendLine("start \"\" \"%DST%\"");
            sb.AppendLine("del \"%~f0\" >nul 2>&1");
            return sb.ToString();
        }

        private HttpClient CreateHttpClient(TimeSpan timeout)
        {
            var http = _customHandler != null
                ? new HttpClient(_customHandler, disposeHandler: false) { Timeout = timeout }
                : new HttpClient { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"QuizEngine/{FormatVersion(GetCurrentAppVersion())}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return http;
        }

        private static void TryDeleteSilent(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best-effort temp cleanup */ }
        }
    }
}
