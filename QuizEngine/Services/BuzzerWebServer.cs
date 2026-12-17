// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace QuizEngine.Services
{
    public sealed class BuzzerTeamDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#38BDF8";
        public int Score { get; set; }
        public bool IsLockedOut { get; set; }
    }

    public sealed class BuzzerQueueDto
    {
        public int Order { get; set; }
        public int TeamId { get; set; }
        public string TeamName { get; set; } = string.Empty;
        public string PlayerName { get; set; } = string.Empty;
        public double DeltaSeconds { get; set; }
    }

    public sealed class BuzzerPublicState
    {
        public string ShowTitle { get; set; } = string.Empty;
        public string Phase { get; set; } = "Setup";
        public string CategoryTitle { get; set; } = string.Empty;
        public int ActivePoints { get; set; }
        public bool IsArmed { get; set; }
        public bool IsStealRound { get; set; }
        public bool HasWinner { get; set; }
        public int? WinnerTeamId { get; set; }
        public string WinnerTeamName { get; set; } = string.Empty;
        public string WinnerPlayerName { get; set; } = string.Empty;
        public string WinnerColorHex { get; set; } = "#38BDF8";
        public int ConnectedPlayers { get; set; }
        public List<BuzzerTeamDto> Teams { get; set; } = new();
        public List<BuzzerQueueDto> Queue { get; set; } = new();
    }

    // Eingebauter leichtgewichtiger HTTP + Server-Sent-Events Buzzer-Server (benötigt KEINE Admin-Rechte!)
    public sealed class BuzzerWebServer : IDisposable
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private sealed class SseClient
        {
            public Guid Id { get; } = Guid.NewGuid();
            public TcpClient Client { get; init; } = null!;
            public NetworkStream Stream { get; init; } = null!;
            public SemaphoreSlim WriteLock { get; } = new(1, 1);
        }

        private sealed class BuzzPayload
        {
            public int TeamId { get; set; }
            public string? PlayerName { get; set; }
            public string? ClientId { get; set; }
        }

        private readonly object _stateLock = new();
        private readonly ConcurrentDictionary<Guid, SseClient> _sseClients = new();
        private readonly ConcurrentDictionary<string, DateTime> _recentClients = new();

        private TcpListener? _listener;
        private CancellationTokenSource? _cts;
        private BuzzerPublicState _currentState = new();
        private string _currentStateJson = "{}";
        private int _lastReportedConnectedCount;

        public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;
        public int Port { get; private set; }
        public string LocalhostUrl => IsRunning ? $"http://127.0.0.1:{Port}" : string.Empty;
        public string LocalLanUrl => IsRunning ? $"http://{DetectBestLanIp()}:{Port}" : string.Empty;
        public int ConnectedPlayersCount => ComputeConnectedPlayersCount();

        public event Action<int, string, long>? BuzzReceived;
        public event Action<int>? ConnectedPlayersChanged;

        public BuzzerWebServer()
        {
            _currentStateJson = JsonSerializer.Serialize(_currentState, JsonOpts);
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
                    bound = new TcpListener(IPAddress.Any, 0);
                    bound.Start();
                }
                else
                {
                    for (int candidate = preferredPort; candidate < preferredPort + 12; candidate++)
                    {
                        try
                        {
                            var test = new TcpListener(IPAddress.Any, candidate);
                            test.Start();
                            bound = test;
                            break;
                        }
                        catch (SocketException)
                        {
                        }
                    }
                }

                if (bound == null)
                {
                    errorMessage = $"Kein freier Port ab {preferredPort} gefunden.";
                    return false;
                }

                _listener = bound;
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _cts = new CancellationTokenSource();

                _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
                _ = Task.Run(() => KeepAliveLoopAsync(_cts.Token));
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            _listener = null;
            Port = 0;

            foreach (var kv in _sseClients)
            {
                RemoveSseClient(kv.Key);
            }
            _recentClients.Clear();
            NotifyConnectedCountIfChanged();
            try { cts?.Dispose(); } catch { }
        }

        public void UpdateState(BuzzerPublicState state)
        {
            string json;
            lock (_stateLock)
            {
                state.ConnectedPlayers = ComputeConnectedPlayersCount();
                _currentState = state;
                _currentStateJson = JsonSerializer.Serialize(state, JsonOpts);
                json = _currentStateJson;
            }

            _ = BroadcastSseAsync($"data: {json}\n\n");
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
                catch
                {
                    await Task.Delay(50, ct).ConfigureAwait(false);
                }
            }
        }

        private async Task KeepAliveLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(12), ct).ConfigureAwait(false);
                    PruneStaleClients();
                    await BroadcastSseAsync(": keepalive\n\n").ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                }
            }
        }

        private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            bool keepOpenForSse = false;
            try
            {
                var stream = tcp.GetStream();
                stream.ReadTimeout = 5000;

                var request = await ReadHttpRequestAsync(stream, ct).ConfigureAwait(false);
                if (request == null) return;

                string method = request.Value.Method;
                string path = request.Value.Path;
                string body = request.Value.Body;

                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, "204 No Content", "text/plain", Array.Empty<byte>(), ct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && (path == "/" || path == "/index.html"))
                {
                    byte[] htmlBytes = Encoding.UTF8.GetBytes(BuzzerClientHtml);
                    await WriteResponseAsync(stream, "200 OK", "text/html; charset=utf-8", htmlBytes, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path == "/api/state")
                {
                    string json;
                    lock (_stateLock) json = _currentStateJson;
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), ct).ConfigureAwait(false);
                    return;
                }

                if (method == "GET" && path == "/events")
                {
                    keepOpenForSse = true;
                    await HandleSseConnectionAsync(tcp, stream, ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/api/join")
                {
                    var payload = TryDeserialize<BuzzPayload>(body);
                    string clientKey = !string.IsNullOrWhiteSpace(payload?.ClientId)
                        ? payload!.ClientId!.Trim()
                        : tcp.Client.RemoteEndPoint?.ToString() ?? Guid.NewGuid().ToString("N");
                    _recentClients[clientKey] = DateTime.UtcNow;
                    NotifyConnectedCountIfChanged();

                    string json;
                    lock (_stateLock) json = _currentStateJson;
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), ct).ConfigureAwait(false);
                    return;
                }

                if (method == "POST" && path == "/api/buzz")
                {
                    long arrivalTicks = Stopwatch.GetTimestamp();
                    var payload = TryDeserialize<BuzzPayload>(body);
                    if (payload == null || payload.TeamId <= 0)
                    {
                        await WriteResponseAsync(stream, "400 Bad Request", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":false}"), ct).ConfigureAwait(false);
                        return;
                    }

                    if (!string.IsNullOrWhiteSpace(payload.ClientId))
                    {
                        _recentClients[payload.ClientId.Trim()] = DateTime.UtcNow;
                        NotifyConnectedCountIfChanged();
                    }

                    string safePlayer = (payload.PlayerName ?? string.Empty).Trim();
                    if (safePlayer.Length > 28) safePlayer = safePlayer[..28];

                    BuzzReceived?.Invoke(payload.TeamId, safePlayer, arrivalTicks);
                    await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{\"ok\":true}"), ct).ConfigureAwait(false);
                    return;
                }

                await WriteResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"), ct).ConfigureAwait(false);
            }
            catch
            {
            }
            finally
            {
                if (!keepOpenForSse)
                {
                    try { tcp.Close(); } catch { }
                }
            }
        }

        private async Task HandleSseConnectionAsync(TcpClient tcp, NetworkStream stream, CancellationToken ct)
        {
            var sse = new SseClient { Client = tcp, Stream = stream };
            try
            {
                string headers =
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/event-stream; charset=utf-8\r\n" +
                    "Cache-Control: no-cache, no-store\r\n" +
                    "Connection: keep-alive\r\n" +
                    "X-Accel-Buffering: no\r\n" +
                    "Access-Control-Allow-Origin: *\r\n\r\n";

                string initialJson;
                lock (_stateLock) initialJson = _currentStateJson;
                byte[] initBytes = Encoding.UTF8.GetBytes(headers + $"data: {initialJson}\n\n");
                await stream.WriteAsync(initBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);

                _sseClients[sse.Id] = sse;
                NotifyConnectedCountIfChanged();

                // Warten bis Client trennt oder Server stoppt
                byte[] probe = new byte[1];
                while (!ct.IsCancellationRequested && tcp.Connected)
                {
                    int read = await stream.ReadAsync(probe, ct).ConfigureAwait(false);
                    if (read == 0) break;
                }
            }
            catch
            {
            }
            finally
            {
                RemoveSseClient(sse.Id);
                NotifyConnectedCountIfChanged();
            }
        }

        private async Task BroadcastSseAsync(string payload)
        {
            if (_sseClients.IsEmpty) return;
            byte[] data = Encoding.UTF8.GetBytes(payload);
            var dead = new List<Guid>();

            foreach (var kv in _sseClients)
            {
                var client = kv.Value;
                try
                {
                    await client.WriteLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await client.Stream.WriteAsync(data).ConfigureAwait(false);
                        await client.Stream.FlushAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        client.WriteLock.Release();
                    }
                }
                catch
                {
                    dead.Add(kv.Key);
                }
            }

            if (dead.Count > 0)
            {
                foreach (var id in dead) RemoveSseClient(id);
                NotifyConnectedCountIfChanged();
            }
        }

        private void RemoveSseClient(Guid id)
        {
            if (_sseClients.TryRemove(id, out var client))
            {
                try { client.Stream.Close(); } catch { }
                try { client.Client.Close(); } catch { }
                try { client.WriteLock.Dispose(); } catch { }
            }
        }

        private void PruneStaleClients()
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-35);
            bool removed = false;
            foreach (var kv in _recentClients)
            {
                if (kv.Value < cutoff && _recentClients.TryRemove(kv.Key, out _))
                    removed = true;
            }
            if (removed) NotifyConnectedCountIfChanged();
        }

        private int ComputeConnectedPlayersCount() => Math.Max(_sseClients.Count, _recentClients.Count);

        private void NotifyConnectedCountIfChanged()
        {
            int count = ComputeConnectedPlayersCount();
            if (count == _lastReportedConnectedCount) return;
            _lastReportedConnectedCount = count;
            ConnectedPlayersChanged?.Invoke(count);
        }

        private static async Task<(string Method, string Path, string Body)?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            const int maxHeaderBytes = 8192;
            const int maxBodyBytes = 4096;

            using var ms = new MemoryStream();
            byte[] buf = new byte[1024];
            int headerEndIndex = -1;

            while (ms.Length < maxHeaderBytes)
            {
                int read = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                if (read <= 0) return null;
                ms.Write(buf, 0, read);

                byte[] arr = ms.ToArray();
                headerEndIndex = FindHeaderTerminator(arr);
                if (headerEndIndex >= 0) break;
            }

            if (headerEndIndex < 0) return null;

            byte[] allSoFar = ms.ToArray();
            string headerText = Encoding.ASCII.GetString(allSoFar, 0, headerEndIndex);
            string[] lines = headerText.Split("\r\n", StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2) return null;

            string method = reqLine[0].Trim().ToUpperInvariant();
            string rawPath = reqLine[1].Trim();
            int qIdx = rawPath.IndexOf('?');
            string path = qIdx >= 0 ? rawPath[..qIdx] : rawPath;

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = lines[i][..colon].Trim();
                if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(lines[i][(colon + 1)..].Trim(), out contentLength);
                }
            }

            contentLength = Math.Clamp(contentLength, 0, maxBodyBytes);
            int bodyStart = headerEndIndex + 4;
            int alreadyHave = Math.Max(0, allSoFar.Length - bodyStart);

            using var bodyMs = new MemoryStream();
            if (alreadyHave > 0)
            {
                bodyMs.Write(allSoFar, bodyStart, Math.Min(alreadyHave, contentLength));
            }

            while (bodyMs.Length < contentLength)
            {
                int need = (int)Math.Min(buf.Length, contentLength - bodyMs.Length);
                int read = await stream.ReadAsync(buf.AsMemory(0, need), ct).ConfigureAwait(false);
                if (read <= 0) break;
                bodyMs.Write(buf, 0, read);
            }

            string body = bodyMs.Length > 0 ? Encoding.UTF8.GetString(bodyMs.ToArray()) : string.Empty;
            return (method, path, body);
        }

        private static int FindHeaderTerminator(byte[] data)
        {
            for (int i = 0; i <= data.Length - 4; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    return i;
            }
            return -1;
        }

        private static async Task WriteResponseAsync(NetworkStream stream, string status, string contentType, byte[] body, CancellationToken ct)
        {
            string headers =
                $"HTTP/1.1 {status}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Cache-Control: no-store, no-cache\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Access-Control-Allow-Headers: Content-Type\r\n" +
                "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                "Connection: close\r\n\r\n";

            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
            if (body.Length > 0)
            {
                await stream.WriteAsync(body, ct).ConfigureAwait(false);
            }
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        private static T? TryDeserialize<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return default;
            try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
            catch { return default; }
        }

        public static string DetectBestLanIp()
        {
            try
            {
                string? fallback = null;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    string desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("hyper-v") || desc.Contains("wsl"))
                        continue;

                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.")) continue;
                        if (ip.StartsWith("192.168.") || ip.StartsWith("10.")) return ip;
                        fallback ??= ip;
                    }
                }
                if (!string.IsNullOrEmpty(fallback)) return fallback;
            }
            catch
            {
            }
            return "127.0.0.1";
        }

        public void Dispose()
        {
            Stop();
        }

        // Modernes, blitzschnelles Mobile- & Desktop-Buzzer-UI (100% eigenständig, kein CDN nötig)
        private const string BuzzerClientHtml = """
<!DOCTYPE html>
<html lang="de">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no" />
<title>QuizEngine – Live Buzzer</title>
<style>
  :root { --bg: #080c16; --card: #101728; --border: #23304d; --text: #f1f5f9; --muted: #8b9bb8; --accent: #38bdf8; }
  * { box-sizing: border-box; -webkit-tap-highlight-color: transparent; }
  body {
    margin: 0; min-height: 100vh; background: radial-gradient(circle at top, #131e38 0%, #080c16 68%);
    color: var(--text); font-family: system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif;
    display: flex; flex-direction: column; align-items: center; padding: 14px;
  }
  .wrap { width: 100%; max-width: 460px; display: flex; flex-direction: column; gap: 14px; }
  .header {
    background: var(--card); border: 1px solid var(--border); border-radius: 16px;
    padding: 12px 16px; display: flex; justify-content: space-between; align-items: center;
  }
  .title { font-weight: 900; font-size: 16px; letter-spacing: .3px; }
  .sub { font-size: 12px; color: var(--muted); margin-top: 2px; }
  .pill { font-size: 11px; font-weight: 800; padding: 4px 10px; border-radius: 999px; background: #14223b; color: #7dd3fc; border: 1px solid #28456e; }
  .card { background: var(--card); border: 1px solid var(--border); border-radius: 18px; padding: 16px; }
  label { display: block; font-size: 11px; font-weight: 800; color: var(--muted); letter-spacing: .5px; margin-bottom: 6px; text-transform: uppercase; }
  input[type=text] {
    width: 100%; padding: 11px 13px; border-radius: 11px; border: 1px solid #2b3b5e;
    background: #090e1a; color: #fff; font-size: 15px; outline: none; margin-bottom: 14px;
  }
  input[type=text]:focus { border-color: var(--accent); }
  .teams { display: grid; grid-template-columns: 1fr 1fr; gap: 9px; }
  .team-btn {
    border: 2px solid #283654; background: #0b1120; color: #f8fafc; border-radius: 13px;
    padding: 12px 10px; font-weight: 800; font-size: 14px; cursor: pointer; text-align: left;
    display: flex; align-items: center; gap: 9px; transition: transform .08s, border-color .15s;
  }
  .team-btn:active { transform: scale(.97); }
  .dot { width: 12px; height: 12px; border-radius: 50%; flex-shrink: 0; }
  .buzzer-zone { display: flex; flex-direction: column; align-items: center; gap: 14px; padding: 12px 6px; }
  .status-banner {
    width: 100%; text-align: center; padding: 11px 14px; border-radius: 13px; font-weight: 800; font-size: 14px;
    background: #0d1527; border: 1px solid #243556; color: #cbd5e1;
  }
  .status-banner.armed { background: #0b2922; border-color: #10b981; color: #6ee7b7; }
  .status-banner.steal { background: #29183b; border-color: #a855f7; color: #e9d5ff; }
  .status-banner.winner { background: #132544; border-color: #38bdf8; color: #fff; }
  .status-banner.lockedout { background: #31111d; border-color: #f43f5e; color: #fda4af; }
  .buzz-btn {
    width: 244px; height: 244px; border-radius: 50%; border: 6px solid #2b3a5c;
    background: radial-gradient(circle at 35% 30%, #243150, #0d1424 72%);
    color: #94a3b8; font-size: 27px; font-weight: 900; letter-spacing: 1px; cursor: pointer;
    box-shadow: 0 14px 36px rgba(0,0,0,.55), inset 0 4px 12px rgba(255,255,255,.08);
    touch-action: manipulation; user-select: none; transition: transform .06s, box-shadow .15s;
    display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 6px;
  }
  .buzz-btn small { font-size: 12px; font-weight: 700; opacity: .85; letter-spacing: .3px; }
  .buzz-btn.armed {
    border-color: var(--team-color, #38bdf8); color: #fff;
    background: radial-gradient(circle at 35% 28%, var(--team-color, #38bdf8), #0e1c36 82%);
    box-shadow: 0 0 42px color-mix(in srgb, var(--team-color, #38bdf8) 55%, transparent), 0 16px 32px rgba(0,0,0,.55);
  }
  .buzz-btn.armed:active { transform: scale(.93); }
  .buzz-btn:disabled { opacity: .6; cursor: not-allowed; }
  .queue { width: 100%; display: flex; flex-direction: column; gap: 6px; }
  .q-item {
    display: flex; justify-content: space-between; align-items: center; padding: 8px 12px;
    border-radius: 10px; background: #0a101d; border: 1px solid #1d2a44; font-size: 13px; font-weight: 700;
  }
  .change-btn {
    background: transparent; border: 1px solid #2a3958; color: #94a3b8; border-radius: 10px;
    padding: 7px 12px; font-size: 12px; font-weight: 700; cursor: pointer;
  }
  .hint { font-size: 11.5px; color: #64748b; text-align: center; }
</style>
</head>
<body>
<div class="wrap">
  <div class="header">
    <div>
      <div class="title" id="showTitle">QuizEngine</div>
      <div class="sub" id="questionInfo">Verbinde mit Regie…</div>
    </div>
    <div class="pill" id="connPill">● Online</div>
  </div>

  <div class="card" id="setupCard">
    <label for="nameInput">Dein Name (optional)</label>
    <input id="nameInput" type="text" maxlength="24" placeholder="z. B. Max" />
    <label>Wähle dein Team</label>
    <div class="teams" id="teamList"></div>
  </div>

  <div class="card buzzer-zone" id="buzzerCard" style="display:none;">
    <div style="width:100%;display:flex;justify-content:space-between;align-items:center;">
      <div style="display:flex;align-items:center;gap:8px;font-weight:800;font-size:15px;">
        <span class="dot" id="myDot"></span>
        <span id="myTeamName">Team</span>
      </div>
      <button class="change-btn" id="changeTeamBtn">Team wechseln</button>
    </div>

    <div class="status-banner" id="statusBanner">Warte auf Freigabe…</div>

    <button class="buzz-btn" id="buzzBtn" disabled>
      <span id="buzzLabel">GESPERRT</span>
      <small id="buzzSub">Leertaste oder Tippen</small>
    </button>

    <div class="queue" id="queueBox"></div>
    <div class="hint">Tipp: Auf dem PC kannst du auch direkt die <b>Leertaste</b> drücken!</div>
  </div>
</div>

<script>
const clientId = localStorage.getItem('qz_cid') || (Math.random().toString(36).slice(2) + Date.now().toString(36));
localStorage.setItem('qz_cid', clientId);
let selectedTeamId = parseInt(localStorage.getItem('qz_tid') || '0', 10) || 0;
let playerName = localStorage.getItem('qz_name') || '';
let state = null;
let audioCtx = null;

const nameInput = document.getElementById('nameInput');
nameInput.value = playerName;
nameInput.addEventListener('input', () => {
  playerName = nameInput.value.trim();
  localStorage.setItem('qz_name', playerName);
});

function playClickTone(freq) {
  try {
    audioCtx = audioCtx || new (window.AudioContext || window.webkitAudioContext)();
    const o = audioCtx.createOscillator();
    const g = audioCtx.createGain();
    o.type = 'triangle';
    o.frequency.setValueAtTime(freq, audioCtx.currentTime);
    g.gain.setValueAtTime(0.18, audioCtx.currentTime);
    g.gain.exponentialRampToValueAtTime(0.001, audioCtx.currentTime + 0.16);
    o.connect(g); g.connect(audioCtx.destination);
    o.start(); o.stop(audioCtx.currentTime + 0.16);
  } catch {}
}

async function sendJoin() {
  try {
    const r = await fetch('/api/join', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ clientId, teamId: selectedTeamId, playerName })
    });
    if (r.ok) render(await r.json());
  } catch {}
}

async function triggerBuzz() {
  if (!state || !selectedTeamId) return;
  const me = state.teams.find(t => t.id === selectedTeamId);
  if (!state.isArmed || !me || me.isLockedOut) return;
  if (state.queue && state.queue.some(q => q.teamId === selectedTeamId)) return;

  playClickTone(880);
  if (navigator.vibrate) navigator.vibrate(40);
  try {
    await fetch('/api/buzz', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ clientId, teamId: selectedTeamId, playerName })
    });
  } catch {}
}

document.getElementById('buzzBtn').addEventListener('pointerdown', e => {
  e.preventDefault();
  triggerBuzz();
});
document.addEventListener('keydown', e => {
  if (e.code === 'Space' && document.activeElement !== nameInput && selectedTeamId > 0) {
    e.preventDefault();
    triggerBuzz();
  }
});
document.getElementById('changeTeamBtn').addEventListener('click', () => {
  selectedTeamId = 0;
  localStorage.removeItem('qz_tid');
  if (state) render(state);
});

function render(s) {
  state = s;
  document.getElementById('showTitle').textContent = s.showTitle || 'QuizEngine';
  document.getElementById('questionInfo').textContent =
    s.phase === 'Question' && s.categoryTitle
      ? `${s.categoryTitle} · ${s.activePoints} Punkte`
      : `Phase: ${s.phase} · ${s.connectedPlayers || 1} verbunden`;

  const teamList = document.getElementById('teamList');
  teamList.innerHTML = '';
  (s.teams || []).forEach(t => {
    const b = document.createElement('button');
    b.className = 'team-btn';
    b.style.borderColor = t.colorHex;
    b.innerHTML = `<span class="dot" style="background:${t.colorHex}"></span><div><div>${escapeHtml(t.name)}</div><div style="font-size:11px;color:#94a3b8">${t.score} Pkt</div></div>`;
    b.onclick = () => {
      selectedTeamId = t.id;
      localStorage.setItem('qz_tid', String(t.id));
      sendJoin();
      render(state);
    };
    teamList.appendChild(b);
  });

  const me = (s.teams || []).find(t => t.id === selectedTeamId);
  if (!me) {
    document.getElementById('setupCard').style.display = 'block';
    document.getElementById('buzzerCard').style.display = 'none';
    return;
  }

  document.getElementById('setupCard').style.display = 'none';
  document.getElementById('buzzerCard').style.display = 'flex';
  document.getElementById('myDot').style.background = me.colorHex;
  document.getElementById('myTeamName').textContent = `${me.name} (${me.score} Pkt)`;

  const banner = document.getElementById('statusBanner');
  const btn = document.getElementById('buzzBtn');
  const label = document.getElementById('buzzLabel');
  const sub = document.getElementById('buzzSub');
  btn.style.setProperty('--team-color', me.colorHex);

  const alreadyBuzzed = (s.queue || []).some(q => q.teamId === me.id);
  const canBuzz = s.isArmed && !me.isLockedOut && !alreadyBuzzed;

  banner.className = 'status-banner';
  btn.classList.toggle('armed', canBuzz);
  btn.disabled = !canBuzz;

  if (me.isLockedOut) {
    banner.classList.add('lockedout');
    banner.textContent = '🚫 Für diese Frage gesperrt (Fehlversuch)';
    label.textContent = 'GESPERRT';
    sub.textContent = 'Nächste Frage abwarten';
  } else if (s.hasWinner && s.winnerTeamId === me.id) {
    banner.classList.add('winner');
    banner.style.borderColor = me.colorHex;
    banner.textContent = '🔔 IHR HABT GEBUZZERT (#1)!';
    label.textContent = 'GEBUZZERT!';
    sub.textContent = 'Jetzt antworten!';
  } else if (s.hasWinner) {
    banner.classList.add('winner');
    banner.style.borderColor = s.winnerColorHex || '#38bdf8';
    const who = s.winnerPlayerName ? `${s.winnerTeamName} (${s.winnerPlayerName})` : s.winnerTeamName;
    banner.textContent = `🔔 ${who} war zuerst!`;
    label.textContent = alreadyBuzzed ? 'IN WARTELISTE' : (canBuzz ? 'BUZZER!' : 'GESPERRT');
    sub.textContent = alreadyBuzzed ? 'Zeit gemessen' : (canBuzz ? 'Noch schnell einreihen' : 'Warte auf Host');
  } else if (s.isArmed && s.isStealRound) {
    banner.classList.add('steal');
    banner.textContent = '⚡ ABSTAUBER-RUNDE OFFEN – JETZT KLAUEN!';
    label.textContent = 'KLAUEN!';
    sub.textContent = 'Leertaste oder Tippen';
  } else if (s.isArmed) {
    banner.classList.add('armed');
    banner.textContent = '⚡ BUZZER FREI – SCHNELL DRÜCKEN!';
    label.textContent = 'BUZZER!';
    sub.textContent = 'Leertaste oder Tippen';
  } else {
    banner.textContent = s.phase === 'Question' ? '🔒 Buzzer aktuell gesperrt' : '⏳ Warte auf nächste Buzzer-Runde…';
    label.textContent = 'BEREIT';
    sub.textContent = 'Wird automatisch freigegeben';
  }

  const qBox = document.getElementById('queueBox');
  qBox.innerHTML = '';
  (s.queue || []).forEach(q => {
    const row = document.createElement('div');
    row.className = 'q-item';
    const delta = q.order === 1 ? '⚡ #1' : `+${q.deltaSeconds.toFixed(2)}s`;
    const who = q.playerName ? `${q.teamName} (${q.playerName})` : q.teamName;
    row.innerHTML = `<span>#${q.order} ${escapeHtml(who)}</span><span style="color:#7dd3fc">${delta}</span>`;
    qBox.appendChild(row);
  });
}

function escapeHtml(s) {
  return String(s || '').replace(/[&<>"']/g, m => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[m]));
}

function connectSse() {
  try {
    const es = new EventSource('/events');
    es.onopen = () => {
      document.getElementById('connPill').textContent = '● Live';
      sendJoin();
    };
    es.onmessage = ev => {
      try { render(JSON.parse(ev.data)); } catch {}
    };
    es.onerror = () => {
      document.getElementById('connPill').textContent = '● Reconnect…';
    };
  } catch {}
}

setInterval(async () => {
  try {
    const r = await fetch('/api/state', { cache: 'no-store' });
    if (r.ok) render(await r.json());
  } catch {}
}, 4000);

connectSse();
sendJoin();
</script>
</body>
</html>
""";
    }
}
