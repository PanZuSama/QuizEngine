// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für Meilenstein v2.2.0 – Stabil & Sicher (S1, S2, K1/L1, K2, U8, W6)
    public class V22StabilizationAndSecurityTests
    {
        private static List<Team> CreateTeams() => new()
        {
            new Team { Id = 1, Name = "Alpha", ColorHex = "#38BDF8", BuzzerKey = "Q" },
            new Team { Id = 2, Name = "Beta", ColorHex = "#EC4899", BuzzerKey = "P" }
        };

        // ===== S1 & U8: WEB-BUZZER XSS-SCHUTZ, CSP-HEADER, INPUT-VALIDIERUNG & PWA/WAKE-LOCK =====

        [Fact]
        public void BuzzerWebServer_SanitizeColorHexAndPlayerName_BlockInjectionAndNormalizeWpfAlpha()
        {
            Assert.Equal("#38BDF8", BuzzerWebServer.SanitizeColorHex("#38BDF8"));
            Assert.Equal("#112233", BuzzerWebServer.SanitizeColorHex("#FF112233")); // WPF #AARRGGBB -> CSS #RRGGBB
            Assert.Equal("#38BDF8", BuzzerWebServer.SanitizeColorHex("red\" onmouseover=\"alert(1)"));
            Assert.Equal("#38BDF8", BuzzerWebServer.SanitizeColorHex("#fff;background:url(javascript:alert(1))"));
            Assert.Equal("#38BDF8", BuzzerWebServer.SanitizeColorHex(null));
            Assert.Equal("#AABBCC", BuzzerWebServer.SanitizeColorHex("ungültig", "#AABBCC"));

            string dirtyName = "  Max\r\n\t\0Mustermann_MitSehrLangemNamen1234567890  ";
            string safeName = BuzzerWebServer.SanitizePlayerName(dirtyName);
            Assert.Equal(BuzzerWebServer.MaxPlayerNameLength, safeName.Length);
            Assert.DoesNotContain("\r", safeName, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", safeName, StringComparison.Ordinal);
            Assert.DoesNotContain("\0", safeName, StringComparison.Ordinal);
            Assert.StartsWith("Max Mustermann", safeName);
        }

        [Fact]
        public async Task BuzzerWebServer_HttpSecurityHeadersCspExternalScriptAndManifest_WorkEndToEnd()
        {
            using var server = new BuzzerWebServer();
            Assert.True(server.Start(0, out string err), err);

            string? receivedPlayer = null;
            int receivedTeamId = 0;
            var buzzTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            server.BuzzReceived += (teamId, player, _) =>
            {
                receivedTeamId = teamId;
                receivedPlayer = player;
                buzzTcs.TrySetResult(true);
            };

            // Simuliert bösartige .qez-Teamfarbe (XSS-Vektor B2)
            server.UpdateState(new BuzzerPublicState
            {
                ShowTitle = "Security Test <script>alert(1)</script>",
                Phase = "Question",
                IsArmed = true,
                WinnerColorHex = "evil\" onclick=\"alert(1)",
                Teams = new List<BuzzerTeamDto>
                {
                    new() { Id = 1, Name = "<b>Team</b>", ColorHex = "red\" onmouseover=\"alert(1)" },
                    new() { Id = 2, Name = "Clean", ColorHex = "#FF22CC88" }
                }
            });

            using var http = new HttpClient { BaseAddress = new Uri(server.LocalhostUrl) };

            // 1. HTML-Seite liefert strenge Security-Header + CSP script-src 'self' + Manifest + externes /app.js (kein innerHTML!)
            var htmlResp = await http.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            Assert.True(htmlResp.Headers.TryGetValues("Content-Security-Policy", out var cspValues));
            string csp = string.Join(" ", cspValues);
            Assert.Contains("script-src 'self'", csp);
            Assert.Contains("frame-ancestors 'none'", csp);
            Assert.True(htmlResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
            Assert.Contains("nosniff", string.Join(" ", nosniff));

            string html = await htmlResp.Content.ReadAsStringAsync();
            Assert.Contains("<script src=\"/app.js\"", html);
            Assert.Contains("rel=\"manifest\" href=\"/manifest.json\"", html);
            Assert.DoesNotContain("innerHTML", html);

            // 2. Externes /app.js nutzt sichere DOM-APIs, WakeLock & Reconnect-Banner, aber kein innerHTML
            var jsResp = await http.GetAsync("/app.js");
            Assert.Equal(HttpStatusCode.OK, jsResp.StatusCode);
            string js = await jsResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain("innerHTML", js);
            Assert.Contains("wakeLock", js);
            Assert.Contains("reconnectBanner", js);

            // 3. PWA-Manifest, Icon & Ping-Endpunkt (U8)
            var manifestResp = await http.GetAsync("/manifest.json");
            Assert.Equal(HttpStatusCode.OK, manifestResp.StatusCode);
            string manifest = await manifestResp.Content.ReadAsStringAsync();
            Assert.Contains("\"display\": \"standalone\"", manifest);

            var iconResp = await http.GetAsync("/icon.svg");
            Assert.Equal(HttpStatusCode.OK, iconResp.StatusCode);

            var pingResp = await http.GetAsync("/api/ping");
            Assert.Equal(HttpStatusCode.OK, pingResp.StatusCode);

            // 4. /api/state enthält nur bereinigte Hex-Farben
            string stateJson = await http.GetStringAsync("/api/state");
            Assert.DoesNotContain("onmouseover", stateJson);
            Assert.DoesNotContain("onclick", stateJson);
            Assert.Contains("\"#38BDF8\"", stateJson);
            Assert.Contains("\"#22CC88\"", stateJson);

            // 5. /api/buzz bereinigt überlange Spielernamen mit Steuerzeichen
            string payload = JsonSerializer.Serialize(new
            {
                clientId = "c1",
                teamId = 1,
                playerName = "Anna\r\n" + new string('X', 60)
            });
            var buzzResp = await http.PostAsync("/api/buzz", new StringContent(payload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, buzzResp.StatusCode);
            Assert.True(await Task.WhenAny(buzzTcs.Task, Task.Delay(2000)) == buzzTcs.Task);
            Assert.Equal(1, receivedTeamId);
            Assert.NotNull(receivedPlayer);
            Assert.Equal(BuzzerWebServer.MaxPlayerNameLength, receivedPlayer!.Length);
            Assert.DoesNotContain("\n", receivedPlayer);
        }

        // ===== S2: UPDATER SHA-256 PRÜFSUMMEN-VERIFIZIERUNG =====

        [Fact]
        public void UpdateService_TryParseExpectedSha256_ParsesStandardAndStarredChecksumLines()
        {
            string hashA = new string('a', 64);
            string hashB = new string('B', 64);
            string sums = $"""
                # QuizEngine checksums
                {hashA}  QuizEngine-Setup.exe
                {hashB} *dist/QuizEngine.exe
                """;

            Assert.True(UpdateService.TryParseExpectedSha256(sums, "QuizEngine-Setup.exe", out string parsedA));
            Assert.Equal(hashA, parsedA);

            Assert.True(UpdateService.TryParseExpectedSha256(sums, "QuizEngine.exe", out string parsedB));
            Assert.Equal(hashB.ToLowerInvariant(), parsedB);

            Assert.False(UpdateService.TryParseExpectedSha256(sums, "Missing.exe", out _));
        }

        [Fact]
        public async Task UpdateService_DownloadUpdateAsync_VerifiesSha256AndRejectsTamperedOrMissingChecksums()
        {
            // Synthetische, gültige MZ-Testdatei (256 Bytes)
            byte[] validExeBytes = new byte[256];
            validExeBytes[0] = (byte)'M';
            validExeBytes[1] = (byte)'Z';
            for (int i = 2; i < validExeBytes.Length; i++) validExeBytes[i] = (byte)(i % 251);

            string validHash = Convert.ToHexString(SHA256.HashData(validExeBytes)).ToLowerInvariant();
            byte[] tamperedExeBytes = (byte[])validExeBytes.Clone();
            tamperedExeBytes[100] ^= 0xFF;

            string sumsText = $"{validHash}  QuizEngine-Setup.exe\n{validHash}  QuizEngine.exe\n";

            var responses = new Dictionary<string, Func<HttpResponseMessage>>(StringComparer.OrdinalIgnoreCase)
            {
                ["https://test.invalid/SHA256SUMS.txt"] = () => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(sumsText, Encoding.UTF8, "text/plain")
                },
                ["https://test.invalid/SHA256SUMS-empty.txt"] = () => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("0000000000000000000000000000000000000000000000000000000000000000  OtherFile.exe\n", Encoding.UTF8, "text/plain")
                },
                ["https://test.invalid/valid.exe"] = () => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(validExeBytes)
                },
                ["https://test.invalid/tampered.exe"] = () => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(tamperedExeBytes)
                }
            };

            using var handler = new FakeHttpMessageHandler(req =>
            {
                string key = req.RequestUri!.ToString();
                if (responses.TryGetValue(key, out var factory)) return factory();
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var updater = new UpdateService(handler) { MinimumDownloadBytes = 64 };

            // Fall 1: Korrekte Prüfsumme -> Download erfolgreich & Hash bestätigt
            var validRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 0, 1, 0),
                TagName = "v9.0.1-test-" + Guid.NewGuid().ToString("N")[..6],
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://test.invalid/valid.exe",
                PortableFileName = "QuizEngine.exe",
                PortableDownloadUrl = "https://test.invalid/valid.exe",
                ChecksumsDownloadUrl = "https://test.invalid/SHA256SUMS.txt"
            };

            var (okValid, prepared, errValid) = await updater.DownloadUpdateAsync(validRelease);
            try
            {
                Assert.True(okValid, errValid);
                Assert.NotNull(prepared);
                Assert.Equal(validHash, prepared!.VerifiedSha256);
                Assert.True(File.Exists(prepared.DownloadedFilePath));
            }
            finally
            {
                if (prepared != null && File.Exists(prepared.DownloadedFilePath))
                    try { File.Delete(prepared.DownloadedFilePath); } catch { }
            }

            // Fall 2: Manipulierte Datei -> Abbruch mit Sicherheitswarnung!
            var tamperedRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 0, 2, 0),
                TagName = "v9.0.2-tampered",
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://test.invalid/tampered.exe",
                PortableFileName = "QuizEngine.exe",
                PortableDownloadUrl = "https://test.invalid/tampered.exe",
                ChecksumsDownloadUrl = "https://test.invalid/SHA256SUMS.txt"
            };

            var (okTampered, preparedTampered, errTampered) = await updater.DownloadUpdateAsync(tamperedRelease);
            Assert.False(okTampered);
            Assert.Null(preparedTampered);
            Assert.Contains("SHA-256", errTampered);

            // Fall 3: Release ohne SHA256SUMS.txt -> blockiert!
            var noSumsRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 0, 3, 0),
                TagName = "v9.0.3-nosums",
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://test.invalid/valid.exe",
                ChecksumsDownloadUrl = null
            };
            var (okNoSums, _, errNoSums) = await updater.DownloadUpdateAsync(noSumsRelease);
            Assert.False(okNoSums);
            Assert.Contains("SHA256SUMS.txt", errNoSums);

            // Fall 4: SHA256SUMS.txt enthält keinen Eintrag für die Datei -> blockiert!
            var missingEntryRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 0, 4, 0),
                TagName = "v9.0.4-missing",
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://test.invalid/valid.exe",
                ChecksumsDownloadUrl = "https://test.invalid/SHA256SUMS-empty.txt"
            };
            var (okMissing, _, errMissing) = await updater.DownloadUpdateAsync(missingEntryRelease);
            Assert.False(okMissing);
            Assert.Contains("SHA256SUMS.txt", errMissing);
        }

        // ===== K1 & K2: ASYNC .qez EXPORT (FORTSCHRITT & ABBRUCH) + HASH-CACHE & 30-TAGE-AUFRÄUMEN =====

        [Fact]
        public async Task QuizStorage_ExportPackageAsZipAsync_ReportsProgressAndSupportsCancellation()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineAsyncExport_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string media1 = Path.Combine(tempDir, "clip1.mp3");
                string media2 = Path.Combine(tempDir, "clip2.mp4");
                File.WriteAllBytes(media1, new byte[200_000]);
                File.WriteAllBytes(media2, new byte[250_000]);

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                pkg.Title = "Async Export Test";
                pkg.Categories[0].Questions[0].AudioFilePath = media1;
                pkg.Categories[0].Questions[0].RevealVideoFilePath = media2;

                string outQez = Path.Combine(tempDir, "export.qez");
                var reported = new List<double>();
                var progress = new SyncProgress<double>(p => reported.Add(p));

                int count = await storage.ExportPackageAsZipAsync(pkg, CreateTeams(), outQez, progress);
                Assert.Equal(2, count);
                Assert.True(File.Exists(outQez));
                Assert.NotEmpty(reported);
                Assert.Equal(1.0, reported[^1], precision: 3);

                // Abgebrochener Export darf weder Ziel- noch .tmp-Datei hinterlassen
                string cancelledQez = Path.Combine(tempDir, "cancelled.qez");
                using var cts = new CancellationTokenSource();
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => storage.ExportPackageAsZipAsync(pkg, CreateTeams(), cancelledQez, ct: cts.Token));
                Assert.False(File.Exists(cancelledQez));
                Assert.False(File.Exists(cancelledQez + ".tmp"));
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void QuizStorage_ImportPackageFromZipCached_ReusesDeterministicHashFolder_AndCleansUpStale30DayFolders()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineHashImport_" + Guid.NewGuid().ToString("N"));
            string importedRoot = Path.Combine(tempDir, "Imported");
            Directory.CreateDirectory(tempDir);
            try
            {
                string audioPath = Path.Combine(tempDir, "song.mp3");
                File.WriteAllText(audioPath, "audio-content");

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                pkg.Title = "Cache Test Show";
                pkg.Categories[0].Questions[0].AudioFilePath = audioPath;
                pkg.Categories[0].Questions[0].AnswerTitle = "Testantwort";

                string qezPath = Path.Combine(tempDir, "CacheShow.qez");
                storage.ExportPackageAsZip(pkg, CreateTeams(), qezPath);

                // 1. Import: frisch entpackt
                var (pkg1, json1, reused1) = storage.ImportPackageFromZipCached(qezPath, importedRoot);
                Assert.False(reused1);
                Assert.Equal("Cache Test Show", pkg1.Title);
                Assert.True(File.Exists(json1));

                // 2. Import derselben Datei: deterministischer Hash-Ordner wird wiederverwendet (0 Duplikate!)
                var (pkg2, json2, reused2) = storage.ImportPackageFromZipCached(qezPath, importedRoot);
                Assert.True(reused2);
                Assert.Equal(json1, json2);
                Assert.Equal("Cache Test Show", pkg2.Title);
                Assert.Single(Directory.GetDirectories(importedRoot));

                // 3. 30-Tage-Aufräumen testen:
                string staleDir = Path.Combine(importedRoot, "Alt_111111111111");
                string freshDir = Path.Combine(importedRoot, "Neu_222222222222");
                string activeOldDir = Path.Combine(importedRoot, "AktivAlt_333333333333");
                Directory.CreateDirectory(staleDir);
                Directory.CreateDirectory(freshDir);
                Directory.CreateDirectory(activeOldDir);

                string staleMarker = Path.Combine(staleDir, ".qe_import_ok");
                string freshMarker = Path.Combine(freshDir, ".qe_import_ok");
                string activeMarker = Path.Combine(activeOldDir, ".qe_import_ok");
                File.WriteAllText(staleMarker, "old");
                File.WriteAllText(freshMarker, "fresh");
                File.WriteAllText(activeMarker, "active-old");

                File.SetLastWriteTimeUtc(staleMarker, DateTime.UtcNow.AddDays(-35));
                File.SetLastWriteTimeUtc(freshMarker, DateTime.UtcNow.AddDays(-10));
                File.SetLastWriteTimeUtc(activeMarker, DateTime.UtcNow.AddDays(-45));

                int removed = QuizStorageService.CleanupStaleImportedArchives(
                    importedRoot,
                    TimeSpan.FromDays(30),
                    activeDirectoryToKeep: activeOldDir);

                Assert.Equal(1, removed);
                Assert.False(Directory.Exists(staleDir));
                Assert.True(Directory.Exists(freshDir));
                Assert.True(Directory.Exists(activeOldDir)); // aktiv geöffnete Show darf nie gelöscht werden
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public async Task MainHostViewModel_ExportQuizZipToPathAsync_ExportsAsynchronouslyWithoutLockingState()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineVmAsync_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string media = Path.Combine(tempDir, "track.mp3");
                File.WriteAllBytes(media, new byte[64_000]);

                using var vm = new MainHostViewModel();
                vm.Package.Title = "Async VM Show";
                vm.Package.Categories[0].Questions[0].AudioFilePath = media;

                string outQez = Path.Combine(tempDir, "async_vm.qez");
                var (ok, mediaCount, err) = await vm.ExportQuizZipToPathAsync(outQez, showCompletionDialog: false);
                Assert.True(ok, err);
                Assert.Equal(1, mediaCount);
                Assert.False(vm.IsExportingArchive);
                Assert.Equal(100, vm.ExportArchiveProgress);
                Assert.True(File.Exists(outQez));
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        // ===== W6: ZENTRALES LOGGING, ROTATION & DIAGNOSE-PAKET-EXPORT =====

        [Fact]
        public void AppLog_WritePruneAndExportDiagnosticBundle_RotatesOldLogsAndSanitizesSettings()
        {
            string tempAppData = Path.Combine(Path.GetTempPath(), "QuizEngineDiag_" + Guid.NewGuid().ToString("N"));
            string logsDir = Path.Combine(tempAppData, "logs");
            Directory.CreateDirectory(logsDir);
            try
            {
                AppLog.Write(LogLevel.Info, "UnitTest", "Startmeldung", null, logsDir);
                AppLog.Write(LogLevel.Error, "UnitTest", "Testfehler", new InvalidOperationException("Boom"), logsDir);

                // Veraltete Log-Datei (> 7 Tage) simulieren
                string oldLog = Path.Combine(logsDir, "quizengine-20200101.log");
                File.WriteAllText(oldLog, "alter eintrag");
                File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddDays(-12));

                int pruned = AppLog.PruneOldLogs(logsDir, keepDays: 7);
                Assert.Equal(1, pruned);
                Assert.False(File.Exists(oldLog));
                Assert.Single(Directory.GetFiles(logsDir, "quizengine-*.log"));

                // Crash-Log & Settings mit privatem Ordnerpfad anlegen
                File.WriteAllText(Path.Combine(tempAppData, "crash.log"), "crash-details");
                var settings = new UserAppSettings
                {
                    RecentQuizFiles = new List<string> { @"C:\Users\SecretUser\Documents\GeheimShow.quiz" }
                };
                File.WriteAllText(Path.Combine(tempAppData, "settings.json"), JsonSerializer.Serialize(settings));

                string bundleZip = Path.Combine(tempAppData, "diagnose.zip");
                AppLog.ExportDiagnosticBundle(bundleZip, tempAppData);
                Assert.True(File.Exists(bundleZip));

                using var zip = ZipFile.OpenRead(bundleZip);
                Assert.Contains(zip.Entries, e => e.FullName == "system-info.txt");
                Assert.Contains(zip.Entries, e => e.FullName == "crash.log");
                Assert.Contains(zip.Entries, e => e.FullName.StartsWith("logs/quizengine-", StringComparison.OrdinalIgnoreCase));

                var settingsEntry = zip.GetEntry("settings-sanitized.json");
                Assert.NotNull(settingsEntry);
                using var reader = new StreamReader(settingsEntry!.Open(), Encoding.UTF8);
                string sanitizedJson = reader.ReadToEnd();
                Assert.Contains("GeheimShow.quiz", sanitizedJson);
                Assert.DoesNotContain("SecretUser", sanitizedJson);
            }
            finally
            {
                try { Directory.Delete(tempAppData, recursive: true); } catch { }
            }
        }

        private sealed class FakeHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
            public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(_responder(request));
        }

        private sealed class SyncProgress<T> : IProgress<T>
        {
            private readonly Action<T> _callback;
            public SyncProgress(Action<T> callback) => _callback = callback;
            public void Report(T value) => _callback(value);
        }
    }
}
