// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Helpers;

namespace QuizEngine.Services
{
    // E4: Lokale, Token-geschützte HTTP-Steuer-API (127.0.0.1) für Stream Deck, Bitfocus Companion & Handy-Regie
    public sealed class RemoteControlApiServer : IDisposable
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private TcpListener? _listener;
        private CancellationTokenSource? _cts;
        private Func<object>? _statusProvider;
        private Func<string, (bool Ok, string Message)>? _actionHandler;

        public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;
        public int Port { get; private set; }
        public string ApiToken { get; private set; } = GenerateSecureToken();
        public string BaseUrl => IsRunning ? $"http://127.0.0.1:{Port}" : string.Empty;

        public static string GenerateSecureToken()
        {
            byte[] bytes = RandomNumberGenerator.GetBytes(16);
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        public void Configure(
            Func<object> statusProvider,
            Func<string, (bool Ok, string Message)> actionHandler,
            string? existingToken = null)
        {
            _statusProvider = statusProvider;
            _actionHandler = actionHandler;
            if (!string.IsNullOrWhiteSpace(existingToken) && existingToken.Trim().Length >= 12)
            {
                ApiToken = existingToken.Trim();
            }
        }

        public bool Start(int preferredPort, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (IsRunning) return true;

            try
            {
                TcpListener? bound = null;
                if (preferredPort == 0)
                {
                    bound = new TcpListener(IPAddress.Loopback, 0);
                    bound.Start();
                }
                else
                {
                    for (int p = preferredPort; p < preferredPort + 10; p++)
                    {
                        try
                        {
                            var candidate = new TcpListener(IPAddress.Loopback, p);
                            candidate.Start();
                            bound = candidate;
                            break;
                        }
                        catch (SocketException)
                        {
                            // Port belegt -> nächsten testen
                        }
                    }
                }

                if (bound == null)
                {
                    errorMessage = $"Kein freier lokaler Port ab {preferredPort} gefunden.";
                    return false;
                }

                _listener = bound;
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _cts = new CancellationTokenSource();
                _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
                AppLog.Info("RemoteControlApi", $"Lokale Steuer-API gestartet auf http://127.0.0.1:{Port}");
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Error("RemoteControlApi", "Start fehlgeschlagen.", ex);
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { /* shutdown */ }
            try { _listener?.Stop(); } catch { /* shutdown */ }
            _listener = null;
            Port = 0;
            try { cts?.Dispose(); } catch { /* shutdown */ }
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    tcp.NoDelay = true;
                    _ = Task.Run(() => HandleClientAsync(tcp, ct), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RemoteControlApi", "Accept-Fehler.", ex);
                    try { await Task.Delay(50, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                }
            }
        }

        private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            try
            {
                using (tcp)
                {
                    var stream = tcp.GetStream();
                    stream.ReadTimeout = 4000;

                    var req = await ReadRequestAsync(stream, ct).ConfigureAwait(false);
                    if (req == null) return;

                    string method = req.Value.Method;
                    string path = req.Value.Path;
                    string query = req.Value.Query;
                    var headers = req.Value.Headers;

                    if (method == "GET" && path == "/api/health")
                    {
                        string healthJson = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            app = "QuizEngine",
                            version = UpdateService.FormatVersion(UpdateService.GetCurrentAppVersion()),
                            port = Port
                        }, JsonOpts);
                        await WriteJsonAsync(stream, "200 OK", healthJson, ct).ConfigureAwait(false);
                        return;
                    }

                    if (!IsAuthorized(headers, query))
                    {
                        await WriteJsonAsync(stream, "401 Unauthorized", "{\"ok\":false,\"error\":\"Invalid or missing API token\"}", ct).ConfigureAwait(false);
                        return;
                    }

                    if (method == "GET" && path == "/api/status")
                    {
                        object statusObj = _statusProvider?.Invoke() ?? new { ok = true };
                        string json = JsonSerializer.Serialize(statusObj, JsonOpts);
                        await WriteJsonAsync(stream, "200 OK", json, ct).ConfigureAwait(false);
                        return;
                    }

                    if (method == "POST" && path.StartsWith("/api/action/", StringComparison.OrdinalIgnoreCase))
                    {
                        string actionName = path["/api/action/".Length..].Trim().Trim('/');
                        if (string.IsNullOrWhiteSpace(actionName))
                        {
                            await WriteJsonAsync(stream, "400 Bad Request", "{\"ok\":false,\"error\":\"Action name missing\"}", ct).ConfigureAwait(false);
                            return;
                        }

                        var (ok, message) = _actionHandler?.Invoke(actionName) ?? (false, "Kein Action-Handler registriert.");
                        string json = JsonSerializer.Serialize(new { ok, action = actionName, message }, JsonOpts);
                        await WriteJsonAsync(stream, ok ? "200 OK" : "400 Bad Request", json, ct).ConfigureAwait(false);
                        return;
                    }

                    await WriteJsonAsync(stream, "404 Not Found", "{\"ok\":false,\"error\":\"Not found\"}", ct).ConfigureAwait(false);
                }
            }
            catch (IOException) { /* Client getrennt */ }
            catch (SocketException) { /* Client getrennt */ }
            catch (OperationCanceledException) { /* Server stoppt */ }
            catch (Exception ex)
            {
                AppLog.Warn("RemoteControlApi", "Client-Fehler.", ex);
            }
        }

        private bool IsAuthorized(Dictionary<string, string> headers, string query)
        {
            string? supplied = null;
            if (headers.TryGetValue("x-quizengine-token", out string? hdrToken))
                supplied = hdrToken.Trim();
            else if (headers.TryGetValue("authorization", out string? auth) &&
                     auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                supplied = auth["Bearer ".Length..].Trim();
            else if (!string.IsNullOrEmpty(query))
            {
                foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq > 0 && pair[..eq].Equals("token", StringComparison.OrdinalIgnoreCase))
                    {
                        supplied = Uri.UnescapeDataString(pair[(eq + 1)..]).Trim();
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(supplied)) return false;
            byte[] a = Encoding.UTF8.GetBytes(supplied);
            byte[] b = Encoding.UTF8.GetBytes(ApiToken);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        private static async Task<(string Method, string Path, string Query, Dictionary<string, string> Headers)?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] buf = new byte[4096];
            using var ms = new MemoryStream();
            int headerEnd = -1;

            while (ms.Length < 8192)
            {
                int read = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                if (read <= 0) return null;
                ms.Write(buf, 0, read);
                byte[] arr = ms.ToArray();
                for (int i = 0; i <= arr.Length - 4; i++)
                {
                    if (arr[i] == '\r' && arr[i + 1] == '\n' && arr[i + 2] == '\r' && arr[i + 3] == '\n')
                    {
                        headerEnd = i;
                        break;
                    }
                }
                if (headerEnd >= 0) break;
            }

            if (headerEnd < 0) return null;
            string headerText = Encoding.ASCII.GetString(ms.ToArray(), 0, headerEnd);
            string[] lines = headerText.Split("\r\n", StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return null;

            string method = first[0].Trim().ToUpperInvariant();
            string rawTarget = first[1].Trim();
            int qIdx = rawTarget.IndexOf('?');
            string path = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;
            string query = qIdx >= 0 ? rawTarget[(qIdx + 1)..] : string.Empty;

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
                }
            }
            return (method, path, query, headers);
        }

        private static async Task WriteJsonAsync(NetworkStream stream, string status, string json, CancellationToken ct)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status}\r\n");
            sb.Append("Content-Type: application/json; charset=utf-8\r\n");
            sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n");
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("Connection: close\r\n\r\n");

            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
