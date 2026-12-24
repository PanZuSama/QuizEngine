// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Services.Abstractions;

namespace QuizEngine.Services
{
    // Optionaler 1-Klick HTTPS-Internet-Tunnel für Discord-Runden (nutzt mitgeliefertes/installiertes cloudflared, sonst Windows-eigenes OpenSSH + localhost.run)
    public sealed partial class BuzzerTunnelService : IBuzzerTunnelService
    {
        public const string CloudflaredDownloadUrl =
            "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";

        [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase)]
        private static partial Regex CloudflareUrlRegex();

        [GeneratedRegex(@"https://[a-z0-9-]+\.lhr\.life", RegexOptions.IgnoreCase)]
        private static partial Regex LocalhostRunUrlRegex();

        private Process? _process;
        private CancellationTokenSource? _cts;
        private readonly object _lock = new();

        public static bool IsCloudflaredAvailable => FindExecutable("cloudflared.exe", "cloudflared") != null;
        public bool IsCloudflaredInstalled => IsCloudflaredAvailable;

        public Task<(bool Success, string Message)> DownloadCloudflaredToolAsync(IProgress<double>? progress = null, CancellationToken ct = default) =>
            DownloadCloudflaredAsync(progress, ct);

        public bool IsRunning => _process != null && !_process.HasExited;
        public string PublicUrl { get; private set; } = string.Empty;
        public string ProviderName { get; private set; } = string.Empty;
        public string StatusText { get; private set; } = "Inaktiv (nur lokales WLAN/LAN)";

        public event Action<string>? PublicUrlReady;
        public event Action<string>? StatusChanged;
        public event Action? TunnelStopped;

        public async Task<(bool Success, string UrlOrError)> StartAsync(int localPort, CancellationToken externalCt = default)
        {
            Stop();

            string? cloudflaredPath = FindExecutable("cloudflared.exe", "cloudflared");
            string? sshPath = FindExecutable("ssh.exe", "ssh");

            string fileName;
            string arguments;
            Regex urlRegex;

            if (cloudflaredPath != null)
            {
                fileName = cloudflaredPath;
                arguments = $"tunnel --url http://127.0.0.1:{localPort} --no-autoupdate";
                urlRegex = CloudflareUrlRegex();
                ProviderName = "Cloudflare Quick Tunnel";
            }
            else if (sshPath != null)
            {
                fileName = sshPath;
                arguments = $"-o StrictHostKeyChecking=no -o BatchMode=yes -o ServerAliveInterval=25 -o ConnectTimeout=12 -R 80:127.0.0.1:{localPort} nokey@localhost.run";
                urlRegex = LocalhostRunUrlRegex();
                ProviderName = "SSH-Tunnel (localhost.run)";
            }
            else
            {
                SetStatus("Weder cloudflared noch ssh.exe gefunden – nur LAN verfügbar.");
                return (false, "Weder cloudflared noch ssh.exe gefunden.");
            }

            SetStatus($"Verbinde über {ProviderName}…");

            var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            cts.CancelAfter(TimeSpan.FromSeconds(20));

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };

                void HandleLine(string? line)
                {
                    if (string.IsNullOrWhiteSpace(line)) return;
                    var m = urlRegex.Match(line);
                    if (m.Success)
                    {
                        string url = m.Value.Trim();
                        PublicUrl = url;
                        SetStatus($"🟢 Online ({ProviderName})");
                        tcs.TrySetResult(url);
                        PublicUrlReady?.Invoke(url);
                    }
                }

                proc.OutputDataReceived += (_, e) => HandleLine(e.Data);
                proc.ErrorDataReceived += (_, e) => HandleLine(e.Data);
                proc.Exited += (_, _) =>
                {
                    tcs.TrySetResult(null);
                    if (!string.IsNullOrEmpty(PublicUrl))
                    {
                        PublicUrl = string.Empty;
                        SetStatus("Internet-Tunnel beendet.");
                        TunnelStopped?.Invoke();
                    }
                };

                lock (_lock)
                {
                    _process = proc;
                    _cts = cts;
                }

                if (!proc.Start())
                {
                    Stop();
                    return (false, "Tunnel-Prozess konnte nicht gestartet werden.");
                }

                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                using var reg = cts.Token.Register(() => tcs.TrySetResult(null));
                string? foundUrl = await tcs.Task.ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(foundUrl))
                {
                    return (true, foundUrl);
                }

                Stop();
                SetStatus("Tunnel-Zeitüberschreitung (Firewall/Offline?) – LAN funktioniert weiterhin.");
                return (false, "Keine öffentliche Tunnel-URL erhalten (Firewall oder keine Internetverbindung?).");
            }
            catch (Exception ex)
            {
                AppLog.Error("BuzzerTunnel", $"Start des Internet-Tunnels ({ProviderName}) fehlgeschlagen.", ex);
                Stop();
                SetStatus($"Tunnel-Fehler: {ex.Message}");
                return (false, ex.Message);
            }
        }

        public void Stop()
        {
            Process? proc;
            CancellationTokenSource? cts;
            lock (_lock)
            {
                proc = _process;
                cts = _cts;
                _process = null;
                _cts = null;
            }

            try { cts?.Cancel(); } catch { /* best-effort tunnel cancel */ }
            try { cts?.Dispose(); } catch { /* best-effort tunnel dispose */ }

            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { /* process already exited */ }
                try { proc.Dispose(); } catch { /* best-effort process dispose */ }
            }

            bool wasActive = !string.IsNullOrEmpty(PublicUrl);
            PublicUrl = string.Empty;
            ProviderName = string.Empty;
            SetStatus("Inaktiv (nur lokales WLAN/LAN)");
            if (wasActive) TunnelStopped?.Invoke();
        }

        internal static string? TryExtractTunnelUrl(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var cf = CloudflareUrlRegex().Match(text);
            if (cf.Success) return cf.Value;
            var lhr = LocalhostRunUrlRegex().Match(text);
            if (lhr.Success) return lhr.Value;
            return null;
        }

        public static async Task<(bool Success, string Message)> DownloadCloudflaredAsync(
            IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            string targetPath = Path.Combine(UserSettingsService.AppDataDirectory, "cloudflared.exe");
            string tempPath = targetPath + ".tmp";

            try
            {
                Directory.CreateDirectory(UserSettingsService.AppDataDirectory);

                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("QuizEngine-Updater/2.0");

                using var response = await http.GetAsync(CloudflaredDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return (false, $"Cloudflare-Download fehlgeschlagen (HTTP {(int)response.StatusCode}).");
                }

                long totalBytes = response.Content.Headers.ContentLength ?? -1L;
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
                            progress?.Report(Math.Clamp((double)downloaded / totalBytes, 0.0, 1.0));
                        }
                    }
                }

                // Sicherheitscheck: echte Windows-PE-Datei (MZ-Header & plausible Dateigröße > 5 MB)
                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length < 5_000_000)
                {
                    try { File.Delete(tempPath); } catch (IOException ex) { AppLog.Warn("BuzzerTunnel", $"Temp-Löschen fehlgeschlagen: {ex.Message}"); }
                    return (false, "Heruntergeladene cloudflared-Datei ist unvollständig.");
                }

                byte[] magic = new byte[2];
                using (var fs = File.OpenRead(tempPath))
                {
                    if (fs.Read(magic, 0, 2) != 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                    {
                        fs.Dispose();
                        try { File.Delete(tempPath); } catch (IOException ex) { AppLog.Warn("BuzzerTunnel", $"Temp-Löschen fehlgeschlagen: {ex.Message}"); }
                        return (false, "Heruntergeladene Datei ist keine gültige Windows-Anwendung.");
                    }
                }

                File.Move(tempPath, targetPath, overwrite: true);
                progress?.Report(1.0);
                return (true, targetPath);
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best-effort temp cleanup */ }
                return (false, "Download abgebrochen.");
            }
            catch (Exception ex)
            {
                AppLog.Error("BuzzerTunnel", "cloudflared-Download fehlgeschlagen.", ex);
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best-effort temp cleanup */ }
                return (false, $"Download-Fehler: {ex.Message}");
            }
        }

        private static string? FindExecutable(params string[] names)
        {
            var searchDirs = new List<string>();

            // 1. Zuerst direkt neben QuizEngine.exe (vom Installer gebündelt!)
            string? procDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (!string.IsNullOrWhiteSpace(procDir))
            {
                searchDirs.Add(procDir);
                searchDirs.Add(Path.Combine(procDir, "tools"));
            }

            if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            {
                searchDirs.Add(AppContext.BaseDirectory);
                searchDirs.Add(Path.Combine(AppContext.BaseDirectory, "tools"));
            }

            // 2. Benutzer-AppData (nachgeladen über 1-Klick-Download)
            searchDirs.Add(UserSettingsService.AppDataDirectory);

            // 3. System-PATH (inkl. Windows OpenSSH ssh.exe oder global installiertes cloudflared)
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                searchDirs.Add(dir.Trim());
            }

            return FindExecutableInDirectories(searchDirs, names);
        }

        internal static string? FindExecutableInDirectories(IEnumerable<string> directories, params string[] names)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in directories)
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string normalized = dir.Trim().TrimEnd('\\', '/');
                if (!visited.Add(normalized)) continue;

                foreach (var name in names)
                {
                    try
                    {
                        string full = Path.Combine(normalized, name);
                        if (File.Exists(full)) return full;
                    }
                    catch (ArgumentException ex)
                    {
                        AppLog.Info("BuzzerTunnel", $"Ungültiger PATH-Eintrag '{normalized}': {ex.Message}");
                    }
                }
            }
            return null;
        }

        private void SetStatus(string status)
        {
            StatusText = status;
            StatusChanged?.Invoke(status);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
