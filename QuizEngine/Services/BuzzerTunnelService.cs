using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuizEngine.Services
{
    // Optionaler 1-Klick HTTPS-Internet-Tunnel für Discord-Runden (nutzt cloudflared falls installiert, sonst Windows-eigenes OpenSSH + localhost.run)
    public sealed class BuzzerTunnelService : IDisposable
    {
        private static readonly Regex CloudflareUrlRegex = new(@"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex LocalhostRunUrlRegex = new(@"https://[a-z0-9-]+\.lhr\.life", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private Process? _process;
        private CancellationTokenSource? _cts;
        private readonly object _lock = new();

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
                urlRegex = CloudflareUrlRegex;
                ProviderName = "Cloudflare Quick Tunnel";
            }
            else if (sshPath != null)
            {
                fileName = sshPath;
                arguments = $"-o StrictHostKeyChecking=no -o BatchMode=yes -o ServerAliveInterval=25 -o ConnectTimeout=12 -R 80:127.0.0.1:{localPort} nokey@localhost.run";
                urlRegex = LocalhostRunUrlRegex;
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

            try { cts?.Cancel(); } catch { }
            try { cts?.Dispose(); } catch { }

            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { }
                try { proc.Dispose(); } catch { }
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
            var cf = CloudflareUrlRegex.Match(text);
            if (cf.Success) return cf.Value;
            var lhr = LocalhostRunUrlRegex.Match(text);
            if (lhr.Success) return lhr.Value;
            return null;
        }

        private static string? FindExecutable(params string[] names)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] dirs = pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (var name in names)
            {
                string localTool = Path.Combine(UserSettingsService.AppDataDirectory, name);
                if (File.Exists(localTool)) return localTool;

                foreach (var dir in dirs)
                {
                    try
                    {
                        string full = Path.Combine(dir.Trim(), name);
                        if (File.Exists(full)) return full;
                    }
                    catch { }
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
