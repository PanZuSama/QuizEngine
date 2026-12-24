// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Services.Abstractions;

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
        public string Language { get; set; } = "de";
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
        public List<BuzzerTeamDto> Teams { get; set; } = [];
        public List<BuzzerQueueDto> Queue { get; set; } = [];
    }

    // Eingebauter leichtgewichtiger HTTP + Server-Sent-Events Buzzer-Server (benötigt KEINE Admin-Rechte!)
    public sealed partial class BuzzerWebServer : IBuzzerServer
    {
        public const int MaxPlayerNameLength = 28;
        public const int MaxSseConnections = 64;
        public const int MaxBuzzesPerRateWindow = 5;
        private static readonly TimeSpan BuzzRateWindow = TimeSpan.FromSeconds(2);
        private const int MaxClientIdLength = 64;
        private const int MaxTokenLength = 64;

        [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
        private static partial Regex Hex6Regex();

        [GeneratedRegex("^#[0-9A-Fa-f]{8}$")]
        private static partial Regex Hex8Regex();

        private const string WebSocketMagicGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        private const string HtmlContentSecurityPolicy =
            "default-src 'self'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self' ws: wss:; img-src 'self' data:; manifest-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";

        private static readonly byte[] HtmlResponseBytes = Encoding.UTF8.GetBytes(BuzzerClientHtml);
        private static readonly byte[] JsResponseBytes = Encoding.UTF8.GetBytes(BuzzerClientJs);
        private static readonly byte[] ManifestResponseBytes = Encoding.UTF8.GetBytes(BuzzerManifestJson);
        private static readonly byte[] IconResponseBytes = Encoding.UTF8.GetBytes(BuzzerIconSvg);
        private static readonly byte[] PingOkBytes = Encoding.UTF8.GetBytes("{\"ok\":true}");
        private static readonly byte[] BuzzBadRequestBytes = Encoding.UTF8.GetBytes("{\"ok\":false}");
        private static readonly byte[] BuzzRateLimitedBytes = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"rate_limited\"}");
        private static readonly byte[] BuzzInvalidTokenBytes = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"invalid_session_token\"}");
        private static readonly byte[] NotFoundBytes = Encoding.UTF8.GetBytes("Not found");
        private static readonly byte[] TooManyConnectionsBytes = Encoding.UTF8.GetBytes("Too many buzzer connections");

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

        private sealed class WsClient
        {
            public Guid Id { get; } = Guid.NewGuid();
            public TcpClient Client { get; init; } = null!;
            public WebSocket Socket { get; init; } = null!;
            public SemaphoreSlim WriteLock { get; } = new(1, 1);
        }

        private readonly record struct ParsedHttpRequest(
            string Method,
            string Path,
            string Body,
            bool KeepAlive,
            bool IsWebSocketUpgrade,
            string WebSocketKey);

        private sealed class BuzzPayload
        {
            public int TeamId { get; set; }
            public string? PlayerName { get; set; }
            public string? ClientId { get; set; }
            public string? SessionToken { get; set; }
        }

        private sealed class WsIncomingMessage
        {
            public string? T { get; set; }
            public int TeamId { get; set; }
            public string? PlayerName { get; set; }
            public string? ClientId { get; set; }
            public string? Token { get; set; }
            public double? Ts { get; set; }
        }

        private sealed class PlayerSession
        {
            public string Token { get; init; } = string.Empty;
            public int TeamId { get; set; }
            public DateTime LastSeenUtc { get; set; }
        }

        private readonly object _stateLock = new();
        private readonly ConcurrentDictionary<Guid, SseClient> _sseClients = new();
        private readonly ConcurrentDictionary<Guid, WsClient> _wsClients = new();
        private readonly ConcurrentDictionary<string, DateTime> _recentClients = new();
        private readonly ConcurrentDictionary<string, PlayerSession> _playerSessions = new();
        private readonly ConcurrentDictionary<string, Queue<long>> _buzzRateWindows = new();

        public bool EnforceSessionToken { get; set; }
        public int MaxConcurrentSseConnections { get; set; } = MaxSseConnections;

        private TcpListener? _listener;
        private CancellationTokenSource? _cts;
        private BuzzerPublicState _currentState = new();
        private string _currentStateJson = "{}";
        private int _lastReportedConnectedCount;
        private long _broadcastCount;

        public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;
        public int Port { get; private set; }
        public string LocalhostUrl => IsRunning ? $"http://127.0.0.1:{Port}" : string.Empty;
        public string LocalLanUrl => IsRunning ? $"http://{DetectBestLanIp()}:{Port}" : string.Empty;
        public int ConnectedPlayersCount => ComputeConnectedPlayersCount();
        public long BroadcastCount => Interlocked.Read(ref _broadcastCount);

        public event Action<int, string, long>? BuzzReceived;
        public event Action<int>? ConnectedPlayersChanged;

        public BuzzerWebServer()
        {
            _currentStateJson = JsonSerializer.Serialize(_currentState, JsonOpts);
        }

        // Validiert und normalisiert Farbwerte streng auf #RRGGBB (schützt Browser-Clients vor CSS-/XSS-Injektion aus fremden .qez-Dateien)
        internal static string SanitizeColorHex(string? hex, string fallback = "#38BDF8")
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            string trimmed = hex.Trim();
            if (Hex6Regex().IsMatch(trimmed)) return trimmed;
            // WPF #AARRGGBB -> CSS-sicheres #RRGGBB konvertieren
            if (Hex8Regex().IsMatch(trimmed)) return "#" + trimmed[3..];
            return fallback;
        }

        // Entfernt Steuerzeichen und begrenzt Spielernamen sauber
        internal static string SanitizePlayerName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var sb = new StringBuilder(Math.Min(name.Length, MaxPlayerNameLength));
            foreach (char c in name)
            {
                if (c is '\r' or '\n' or '\t')
                {
                    if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                    continue;
                }
                if (char.IsControl(c)) continue;
                sb.Append(c);
                if (sb.Length >= MaxPlayerNameLength * 2) break;
            }
            string cleaned = sb.ToString().Trim();
            return cleaned.Length > MaxPlayerNameLength ? cleaned[..MaxPlayerNameLength] : cleaned;
        }

        internal static string SanitizeClientId(string? clientId)
        {
            if (string.IsNullOrWhiteSpace(clientId)) return string.Empty;
            var sb = new StringBuilder(Math.Min(clientId.Length, MaxClientIdLength));
            foreach (char c in clientId.Trim())
            {
                if (char.IsControl(c)) continue;
                sb.Append(c);
                if (sb.Length >= MaxClientIdLength) break;
            }
            return sb.ToString();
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
                            // Port belegt – nächsten Kandidaten prüfen
                        }
                    }
                }

                if (bound == null)
                {
                    errorMessage = $"Kein freier Port ab {preferredPort} gefunden.";
                    AppLog.Warn("BuzzerWebServer", errorMessage);
                    return false;
                }

                _listener = bound;
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _cts = new CancellationTokenSource();

                _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
                _ = Task.Run(() => KeepAliveLoopAsync(_cts.Token));
                AppLog.Info("BuzzerWebServer", $"Gestartet auf Port {Port}.");
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Error("BuzzerWebServer", "Start fehlgeschlagen.", ex);
                Stop();
                return false;
            }
        }

        public void Stop()
        {
            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { /* best-effort shutdown */ }
            try { _listener?.Stop(); } catch { /* best-effort shutdown */ }
            _listener = null;
            Port = 0;

            foreach (var kv in _wsClients)
            {
                RemoveWsClient(kv.Key);
            }
            foreach (var kv in _sseClients)
            {
                RemoveSseClient(kv.Key);
            }
            _recentClients.Clear();
            _playerSessions.Clear();
            _buzzRateWindows.Clear();
            NotifyConnectedCountIfChanged();
            try { cts?.Dispose(); } catch { /* best-effort shutdown */ }
        }

        public void UpdateState(BuzzerPublicState state) => TryUpdateState(state);

        // L4: Sendet SSE-Broadcast nur, wenn sich das serialisierte JSON gegenüber dem letzten Zustand tatsächlich geändert hat
        internal bool TryUpdateState(BuzzerPublicState state)
        {
            if (state == null) return false;

            // Farben & Spielernamen vor Serialisierung streng bereinigen (XSS-/CSS-Schutz)
            state.WinnerColorHex = SanitizeColorHex(state.WinnerColorHex);
            state.WinnerPlayerName = SanitizePlayerName(state.WinnerPlayerName);
            if (state.Teams != null)
            {
                foreach (var team in state.Teams)
                {
                    team.ColorHex = SanitizeColorHex(team.ColorHex);
                }
            }
            if (state.Queue != null)
            {
                foreach (var entry in state.Queue)
                {
                    entry.PlayerName = SanitizePlayerName(entry.PlayerName);
                }
            }

            string json;
            lock (_stateLock)
            {
                state.ConnectedPlayers = ComputeConnectedPlayersCount();
                json = JsonSerializer.Serialize(state, JsonOpts);
                if (string.Equals(json, _currentStateJson, StringComparison.Ordinal))
                {
                    return false;
                }

                _currentState = state;
                _currentStateJson = json;
            }

            Interlocked.Increment(ref _broadcastCount);
            _ = BroadcastStateAsync(json);
            return true;
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    tcp.NoDelay = true;
                    try
                    {
                        tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                    }
                    catch (SocketException ex)
                    {
                        AppLog.Info("BuzzerWebServer", $"TCP KeepAlive Option übersprungen: {ex.Message}");
                    }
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
                    AppLog.Warn("BuzzerWebServer", "Fehler beim Annehmen einer Client-Verbindung.", ex);
                    try { await Task.Delay(50, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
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
                    await BroadcastSseOnlyAsync(": keepalive\n\n").ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("BuzzerWebServer", "KeepAlive-Durchlauf fehlgeschlagen.", ex);
                }
            }
        }

        private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            bool handedOffPersistent = false;
            try
            {
                var stream = tcp.GetStream();
                const int maxKeepAliveRequests = 32;

                for (int reqIdx = 0; reqIdx < maxKeepAliveRequests && !ct.IsCancellationRequested; reqIdx++)
                {
                    using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idleCts.CancelAfter(reqIdx == 0 ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15));

                    ParsedHttpRequest? request;
                    try
                    {
                        request = await ReadHttpRequestAsync(stream, idleCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        // Normales Keep-Alive-Idle-Timeout
                        break;
                    }

                    if (request == null) break;

                    string method = request.Value.Method;
                    string path = request.Value.Path;
                    string body = request.Value.Body;
                    bool keepAlive = request.Value.KeepAlive && reqIdx < maxKeepAliveRequests - 1;

                    if (method == "GET" && path == "/ws" && request.Value.IsWebSocketUpgrade)
                    {
                        handedOffPersistent = true;
                        await HandleWebSocketConnectionAsync(tcp, stream, request.Value.WebSocketKey, ct).ConfigureAwait(false);
                        return;
                    }

                    if (method == "GET" && path == "/events")
                    {
                        handedOffPersistent = true;
                        await HandleSseConnectionAsync(tcp, stream, ct).ConfigureAwait(false);
                        return;
                    }

                    if (method == "OPTIONS")
                    {
                        await WriteResponseAsync(stream, "204 No Content", "text/plain", [], ct, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && (path == "/" || path == "/index.html"))
                    {
                        await WriteResponseAsync(stream, "200 OK", "text/html; charset=utf-8", HtmlResponseBytes, ct, HtmlContentSecurityPolicy, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && path == "/app.js")
                    {
                        await WriteResponseAsync(stream, "200 OK", "application/javascript; charset=utf-8", JsResponseBytes, ct, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && path == "/manifest.json")
                    {
                        await WriteResponseAsync(stream, "200 OK", "application/manifest+json; charset=utf-8", ManifestResponseBytes, ct, keepAlive: keepAlive, cacheControl: "public, max-age=300").ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && path == "/icon.svg")
                    {
                        await WriteResponseAsync(stream, "200 OK", "image/svg+xml; charset=utf-8", IconResponseBytes, ct, keepAlive: keepAlive, cacheControl: "public, max-age=300").ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && path == "/api/ping")
                    {
                        await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", PingOkBytes, ct, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "GET" && path == "/api/state")
                    {
                        string json;
                        lock (_stateLock) json = _currentStateJson;
                        await WriteResponseAsync(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), ct, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "POST" && path == "/api/join")
                    {
                        var payload = TryDeserialize<BuzzPayload>(body);
                        string? issuedToken = RegisterClientJoin(
                            payload?.ClientId,
                            payload?.TeamId ?? 0,
                            tcp.Client.RemoteEndPoint?.ToString());

                        string json;
                        lock (_stateLock) json = _currentStateJson;
                        await WriteResponseAsync(
                            stream,
                            "200 OK",
                            "application/json; charset=utf-8",
                            Encoding.UTF8.GetBytes(json),
                            ct,
                            extraHeader: issuedToken != null ? $"X-Buzzer-Token: {issuedToken}" : null,
                            keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    if (method == "POST" && path == "/api/buzz")
                    {
                        long arrivalTicks = Stopwatch.GetTimestamp();
                        var payload = TryDeserialize<BuzzPayload>(body);
                        var (statusCode, responseBytes) = ProcessIncomingBuzz(
                            payload?.TeamId ?? 0,
                            payload?.PlayerName,
                            payload?.ClientId,
                            payload?.SessionToken,
                            (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString(),
                            arrivalTicks);

                        await WriteResponseAsync(stream, statusCode, "application/json; charset=utf-8", responseBytes, ct, keepAlive: keepAlive).ConfigureAwait(false);
                        if (!keepAlive) break;
                        continue;
                    }

                    await WriteResponseAsync(stream, "404 Not Found", "text/plain; charset=utf-8", NotFoundBytes, ct, keepAlive: keepAlive).ConfigureAwait(false);
                    if (!keepAlive) break;
                }
            }
            catch (IOException)
            {
                // Normales Trennen durch Client (Browser-Tab geschlossen / Timeout)
            }
            catch (SocketException)
            {
                // Normales Netzwerk-Reset durch Client
            }
            catch (OperationCanceledException)
            {
                // Server wird heruntergefahren
            }
            catch (Exception ex)
            {
                AppLog.Warn("BuzzerWebServer", "Unerwarteter Fehler bei Client-Anfrage.", ex);
            }
            finally
            {
                if (!handedOffPersistent)
                {
                    try { tcp.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"TCP close: {ex.Message}"); }
                }
            }
        }

        private string? RegisterClientJoin(string? rawClientId, int teamId, string? fallbackEndpoint)
        {
            string safeClientId = SanitizeClientId(rawClientId);
            string clientKey = !string.IsNullOrWhiteSpace(safeClientId)
                ? safeClientId
                : fallbackEndpoint ?? Guid.NewGuid().ToString("N");
            _recentClients[clientKey] = DateTime.UtcNow;
            NotifyConnectedCountIfChanged();

            if (teamId <= 0) return null;

            // S3: Kryptografisches Session-Token pro Client/Team ausstellen (Anti-Cheat gegen Team-Spoofing)
            var session = _playerSessions.AddOrUpdate(
                clientKey,
                _ => new PlayerSession
                {
                    Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
                    TeamId = teamId,
                    LastSeenUtc = DateTime.UtcNow
                },
                (_, existing) =>
                {
                    existing.TeamId = teamId;
                    existing.LastSeenUtc = DateTime.UtcNow;
                    return existing;
                });
            return session.Token;
        }

        private (string HttpStatus, byte[] ResponseJson) ProcessIncomingBuzz(
            int teamId,
            string? playerName,
            string? clientId,
            string? sessionToken,
            string? fallbackRemoteIp,
            long arrivalTicks)
        {
            if (teamId <= 0)
            {
                return ("400 Bad Request", BuzzBadRequestBytes);
            }

            string safeClientId = SanitizeClientId(clientId);
            string rateKey = !string.IsNullOrWhiteSpace(safeClientId)
                ? safeClientId
                : fallbackRemoteIp ?? "anon";

            // S3: Sliding-Window Rate-Limit gegen Buzzer-Spam/Flooding
            if (!TryConsumeBuzzRateLimit(rateKey))
            {
                return ("429 Too Many Requests", BuzzRateLimitedBytes);
            }

            // S3: Session-Token & Team-Bindung prüfen (sobald Client per Join beigetreten ist oder EnforceSessionToken aktiv)
            if (!ValidateBuzzSession(safeClientId, teamId, sessionToken))
            {
                return ("403 Forbidden", BuzzInvalidTokenBytes);
            }

            if (!string.IsNullOrWhiteSpace(safeClientId))
            {
                _recentClients[safeClientId] = DateTime.UtcNow;
                NotifyConnectedCountIfChanged();
            }

            string safePlayer = SanitizePlayerName(playerName);
            BuzzReceived?.Invoke(teamId, safePlayer, arrivalTicks);
            return ("200 OK", PingOkBytes);
        }

        // Vollduplex RFC 6455 WebSocket-Verbindung (/ws) – umgeht Cloudflare-SSE-Buffering und reduziert Discord-Tunnel-Latenz drastisch
        private async Task HandleWebSocketConnectionAsync(TcpClient tcp, NetworkStream stream, string wsKey, CancellationToken ct)
        {
            if (_wsClients.Count + _sseClients.Count >= Math.Max(1, MaxConcurrentSseConnections))
            {
                await WriteResponseAsync(stream, "503 Service Unavailable", "text/plain; charset=utf-8", TooManyConnectionsBytes, ct).ConfigureAwait(false);
                try { tcp.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS reject close: {ex.Message}"); }
                return;
            }

#pragma warning disable CA5350 // RFC 6455 schreibt SHA-1 für Sec-WebSocket-Accept zwingend vor
            byte[] acceptHash = SHA1.HashData(Encoding.ASCII.GetBytes(wsKey + WebSocketMagicGuid));
#pragma warning restore CA5350
            string acceptKey = Convert.ToBase64String(acceptHash);

            string handshake =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Connection: Upgrade\r\n" +
                "Upgrade: websocket\r\n" +
                $"Sec-WebSocket-Accept: {acceptKey}\r\n\r\n";

            WebSocket? ws = null;
            WsClient? wsClient = null;
            try
            {
                byte[] handshakeBytes = Encoding.ASCII.GetBytes(handshake);
                await stream.WriteAsync(handshakeBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);

                ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
                {
                    IsServer = true,
                    KeepAliveInterval = TimeSpan.FromSeconds(15)
                });
                wsClient = new WsClient { Client = tcp, Socket = ws };
                _wsClients[wsClient.Id] = wsClient;
                NotifyConnectedCountIfChanged();

                // Sofort initialen Spielstand pushen
                string initialJson;
                lock (_stateLock) initialJson = _currentStateJson;
                await SendWsTextAsync(wsClient, Encoding.UTF8.GetBytes($"{{\"t\":\"state\",\"s\":{initialJson}}}"), ct).ConfigureAwait(false);

                byte[] recvBuf = new byte[4096];
                using var msgBuffer = new MemoryStream();
                string? remoteIp = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();

                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    msgBuffer.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(recvBuf, ct).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            try
                            {
                                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                AppLog.Info("BuzzerWebServer", $"WS CloseOutput: {ex.Message}");
                            }
                            return;
                        }

                        if (result.Count > 0 && msgBuffer.Length + result.Count <= 8192)
                        {
                            msgBuffer.Write(recvBuf, 0, result.Count);
                        }
                    } while (!result.EndOfMessage);

                    if (result.MessageType != WebSocketMessageType.Text || msgBuffer.Length == 0) continue;

                    long arrivalTicks = Stopwatch.GetTimestamp();
                    string text = Encoding.UTF8.GetString(msgBuffer.GetBuffer(), 0, (int)msgBuffer.Length);
                    var msg = TryDeserialize<WsIncomingMessage>(text);
                    if (msg == null || string.IsNullOrEmpty(msg.T)) continue;

                    switch (msg.T)
                    {
                        case "ping":
                            {
                                string tsStr = msg.Ts.HasValue
                                    ? msg.Ts.Value.ToString("R", CultureInfo.InvariantCulture)
                                    : "0";
                                await SendWsTextAsync(wsClient, Encoding.UTF8.GetBytes($"{{\"t\":\"pong\",\"ts\":{tsStr}}}"), ct).ConfigureAwait(false);
                                break;
                            }
                        case "join":
                            {
                                string? token = RegisterClientJoin(msg.ClientId, msg.TeamId, tcp.Client.RemoteEndPoint?.ToString());
                                string stateJson;
                                lock (_stateLock) stateJson = _currentStateJson;
                                string tokJson = token != null ? $"\"{token}\"" : "null";
                                await SendWsTextAsync(wsClient, Encoding.UTF8.GetBytes($"{{\"t\":\"joined\",\"token\":{tokJson},\"s\":{stateJson}}}"), ct).ConfigureAwait(false);
                                break;
                            }
                        case "buzz":
                            {
                                var (statusCode, _) = ProcessIncomingBuzz(
                                    msg.TeamId,
                                    msg.PlayerName,
                                    msg.ClientId,
                                    msg.Token,
                                    remoteIp,
                                    arrivalTicks);

                                string ackJson = statusCode.StartsWith("200", StringComparison.Ordinal)
                                    ? "{\"t\":\"ack\",\"ok\":true}"
                                    : (statusCode.StartsWith("429", StringComparison.Ordinal)
                                        ? "{\"t\":\"ack\",\"ok\":false,\"error\":\"rate_limited\"}"
                                        : (statusCode.StartsWith("403", StringComparison.Ordinal)
                                            ? "{\"t\":\"ack\",\"ok\":false,\"error\":\"invalid_session_token\"}"
                                            : "{\"t\":\"ack\",\"ok\":false,\"error\":\"bad_request\"}"));
                                await SendWsTextAsync(wsClient, Encoding.UTF8.GetBytes(ackJson), ct).ConfigureAwait(false);
                                break;
                            }
                    }
                }
            }
            catch (WebSocketException)
            {
                // Client hat WebSocket-Verbindung getrennt
            }
            catch (IOException)
            {
                // Normales Trennen durch Client
            }
            catch (OperationCanceledException)
            {
                // Server wird gestoppt
            }
            catch (Exception ex)
            {
                AppLog.Warn("BuzzerWebServer", "WebSocket-Verbindungsfehler.", ex);
            }
            finally
            {
                if (wsClient != null)
                {
                    RemoveWsClient(wsClient.Id);
                }
                else
                {
                    try { ws?.Dispose(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS dispose: {ex.Message}"); }
                    try { tcp.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS tcp close: {ex.Message}"); }
                }
                NotifyConnectedCountIfChanged();
            }
        }

        private static async Task<bool> SendWsTextAsync(WsClient client, byte[] utf8Payload, CancellationToken ct)
        {
            if (client.Socket.State != WebSocketState.Open) return false;
            using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            sendCts.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await client.WriteLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
                try
                {
                    if (client.Socket.State != WebSocketState.Open) return false;
                    await client.Socket.SendAsync(utf8Payload, WebSocketMessageType.Text, endOfMessage: true, sendCts.Token).ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    client.WriteLock.Release();
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private async Task HandleSseConnectionAsync(TcpClient tcp, NetworkStream stream, CancellationToken ct)
        {
            // S3: Verbindungslimit für SSE- & WebSocket-Streams gegen DoS/Socket-Erschöpfung
            if (_wsClients.Count + _sseClients.Count >= Math.Max(1, MaxConcurrentSseConnections))
            {
                await WriteResponseAsync(stream, "503 Service Unavailable", "text/plain; charset=utf-8", TooManyConnectionsBytes, ct).ConfigureAwait(false);
                try { tcp.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"SSE reject close: {ex.Message}"); }
                return;
            }

            var sse = new SseClient { Client = tcp, Stream = stream };
            try
            {
                string headers =
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/event-stream; charset=utf-8\r\n" +
                    "Cache-Control: no-cache, no-store\r\n" +
                    "Connection: keep-alive\r\n" +
                    "X-Accel-Buffering: no\r\n" +
                    "X-Content-Type-Options: nosniff\r\n\r\n";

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
            catch (Exception)
            {
                // SSE-Verbindung vom Client beendet
            }
            finally
            {
                RemoveSseClient(sse.Id);
                NotifyConnectedCountIfChanged();
            }
        }

        // Paralleler Fan-Out-Broadcast an alle WebSocket- und SSE-Clients (verhindert Head-of-Line-Blocking bei langsamen Mobilclients!)
        private async Task BroadcastStateAsync(string stateJson)
        {
            if (_wsClients.IsEmpty && _sseClients.IsEmpty) return;

            var tasks = new List<Task>();
            var deadWs = new ConcurrentBag<Guid>();
            var deadSse = new ConcurrentBag<Guid>();

            if (!_wsClients.IsEmpty)
            {
                byte[] wsData = Encoding.UTF8.GetBytes($"{{\"t\":\"state\",\"s\":{stateJson}}}");
                foreach (var kv in _wsClients)
                {
                    Guid id = kv.Key;
                    var client = kv.Value;
                    tasks.Add(Task.Run(async () =>
                    {
                        bool ok = await SendWsTextAsync(client, wsData, CancellationToken.None).ConfigureAwait(false);
                        if (!ok) deadWs.Add(id);
                    }));
                }
            }

            if (!_sseClients.IsEmpty)
            {
                byte[] sseData = Encoding.UTF8.GetBytes($"data: {stateJson}\n\n");
                foreach (var kv in _sseClients)
                {
                    Guid id = kv.Key;
                    var client = kv.Value;
                    tasks.Add(Task.Run(async () =>
                    {
                        if (!await SendSseBytesAsync(client, sseData).ConfigureAwait(false))
                            deadSse.Add(id);
                    }));
                }
            }

            if (tasks.Count > 0)
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            bool anyRemoved = false;
            foreach (var id in deadWs) { RemoveWsClient(id); anyRemoved = true; }
            foreach (var id in deadSse) { RemoveSseClient(id); anyRemoved = true; }
            if (anyRemoved) NotifyConnectedCountIfChanged();
        }

        private async Task BroadcastSseOnlyAsync(string payload)
        {
            if (_sseClients.IsEmpty) return;
            byte[] data = Encoding.UTF8.GetBytes(payload);
            var dead = new ConcurrentBag<Guid>();
            var tasks = new List<Task>(_sseClients.Count);

            foreach (var kv in _sseClients)
            {
                Guid id = kv.Key;
                var client = kv.Value;
                tasks.Add(Task.Run(async () =>
                {
                    if (!await SendSseBytesAsync(client, data).ConfigureAwait(false))
                        dead.Add(id);
                }));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);

            if (!dead.IsEmpty)
            {
                foreach (var id in dead) RemoveSseClient(id);
                NotifyConnectedCountIfChanged();
            }
        }

        private static async Task<bool> SendSseBytesAsync(SseClient client, byte[] data)
        {
            using var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await client.WriteLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
                try
                {
                    await client.Stream.WriteAsync(data, sendCts.Token).ConfigureAwait(false);
                    await client.Stream.FlushAsync(sendCts.Token).ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    client.WriteLock.Release();
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void RemoveWsClient(Guid id)
        {
            if (_wsClients.TryRemove(id, out var client))
            {
                try { client.Socket.Dispose(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS socket dispose: {ex.Message}"); }
                try { client.Client.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS client close: {ex.Message}"); }
                try { client.WriteLock.Dispose(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"WS lock dispose: {ex.Message}"); }
            }
        }

        private void RemoveSseClient(Guid id)
        {
            if (_sseClients.TryRemove(id, out var client))
            {
                try { client.Stream.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"SSE stream close: {ex.Message}"); }
                try { client.Client.Close(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"SSE client close: {ex.Message}"); }
                try { client.WriteLock.Dispose(); } catch (Exception ex) { AppLog.Info("BuzzerWebServer", $"SSE lock dispose: {ex.Message}"); }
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

        private int ComputeConnectedPlayersCount() => Math.Max(_wsClients.Count + _sseClients.Count, _recentClients.Count);

        private void NotifyConnectedCountIfChanged()
        {
            int count = ComputeConnectedPlayersCount();
            if (count == _lastReportedConnectedCount) return;
            _lastReportedConnectedCount = count;
            ConnectedPlayersChanged?.Invoke(count);
        }

        private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            const int maxHeaderBytes = 8192;
            const int maxBodyBytes = 4096;

            using var ms = new MemoryStream(1024);
            byte[] buf = new byte[1024];
            int headerEndIndex = -1;

            while (ms.Length < maxHeaderBytes)
            {
                int read = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
                if (read <= 0) return null;
                ms.Write(buf, 0, read);

                headerEndIndex = FindHeaderTerminator(ms.GetBuffer(), (int)ms.Length);
                if (headerEndIndex >= 0) break;
            }

            if (headerEndIndex < 0) return null;

            byte[] allSoFar = ms.GetBuffer();
            int totalLen = (int)ms.Length;
            string headerText = Encoding.ASCII.GetString(allSoFar, 0, headerEndIndex);
            string[] lines = headerText.Split("\r\n", StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2) return null;

            string method = reqLine[0].Trim().ToUpperInvariant();
            string rawPath = reqLine[1].Trim();
            bool isHttp11 = reqLine.Length >= 3 && reqLine[2].Contains("1.1", StringComparison.Ordinal);
            int qIdx = rawPath.IndexOf('?');
            string path = qIdx >= 0 ? rawPath[..qIdx] : rawPath;

            int contentLength = 0;
            bool connectionClose = !isHttp11;
            bool hasUpgradeWebSocket = false;
            string wsKey = string.Empty;

            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string key = lines[i][..colon].Trim();
                string val = lines[i][(colon + 1)..].Trim();

                if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLength))
                {
                    contentLength = parsedLength;
                }
                else if (key.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                {
                    if (val.Contains("close", StringComparison.OrdinalIgnoreCase)) connectionClose = true;
                    else if (val.Contains("keep-alive", StringComparison.OrdinalIgnoreCase)) connectionClose = false;
                }
                else if (key.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) &&
                         val.Contains("websocket", StringComparison.OrdinalIgnoreCase))
                {
                    hasUpgradeWebSocket = true;
                }
                else if (key.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                {
                    wsKey = val;
                }
            }

            contentLength = Math.Clamp(contentLength, 0, maxBodyBytes);
            int bodyStart = headerEndIndex + 4;
            int alreadyHave = Math.Max(0, totalLen - bodyStart);
            bool hasExtraPipelinedBytes = alreadyHave > contentLength;

            using var bodyMs = new MemoryStream(contentLength);
            if (alreadyHave > 0 && contentLength > 0)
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

            string body = bodyMs.Length > 0 ? Encoding.UTF8.GetString(bodyMs.GetBuffer(), 0, (int)bodyMs.Length) : string.Empty;
            bool isWsUpgrade = hasUpgradeWebSocket && !string.IsNullOrWhiteSpace(wsKey);
            bool keepAlive = !connectionClose && !hasExtraPipelinedBytes && !isWsUpgrade;
            return new ParsedHttpRequest(method, path, body, keepAlive, isWsUpgrade, wsKey);
        }

        private static int FindHeaderTerminator(byte[] data, int length)
        {
            for (int i = 0; i <= length - 4; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    return i;
            }
            return -1;
        }

        private bool TryConsumeBuzzRateLimit(string rateKey)
        {
            long nowTicks = DateTime.UtcNow.Ticks;
            long cutoff = nowTicks - BuzzRateWindow.Ticks;
            var q = _buzzRateWindows.GetOrAdd(rateKey, _ => new Queue<long>());
            lock (q)
            {
                while (q.Count > 0 && q.Peek() < cutoff)
                    q.Dequeue();

                if (q.Count >= MaxBuzzesPerRateWindow)
                    return false;

                q.Enqueue(nowTicks);
                return true;
            }
        }

        private bool ValidateBuzzSession(string clientId, int requestedTeamId, string? suppliedToken)
        {
            if (string.IsNullOrWhiteSpace(clientId))
                return !EnforceSessionToken;

            if (!_playerSessions.TryGetValue(clientId, out var session))
                return !EnforceSessionToken;

            if (session.TeamId != requestedTeamId)
                return false;

            if (string.IsNullOrWhiteSpace(suppliedToken) || suppliedToken.Length > MaxTokenLength)
                return false;

            byte[] expectedBytes = Encoding.UTF8.GetBytes(session.Token);
            byte[] actualBytes = Encoding.UTF8.GetBytes(suppliedToken.Trim());
            return expectedBytes.Length == actualBytes.Length && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
        }

        private static async Task WriteResponseAsync(
            NetworkStream stream,
            string status,
            string contentType,
            byte[] body,
            CancellationToken ct,
            string? cspHeader = null,
            string? extraHeader = null,
            bool keepAlive = false,
            string cacheControl = "no-store, no-cache")
        {
            var sb = new StringBuilder(256);
            sb.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {status}\r\n");
            sb.Append(CultureInfo.InvariantCulture, $"Content-Type: {contentType}\r\n");
            sb.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n");
            sb.Append(CultureInfo.InvariantCulture, $"Cache-Control: {cacheControl}\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("X-Frame-Options: DENY\r\n");
            sb.Append("Referrer-Policy: no-referrer\r\n");
            if (!string.IsNullOrWhiteSpace(cspHeader))
            {
                sb.Append(CultureInfo.InvariantCulture, $"Content-Security-Policy: {cspHeader}\r\n");
            }
            if (!string.IsNullOrWhiteSpace(extraHeader))
            {
                sb.Append(CultureInfo.InvariantCulture, $"{extraHeader}\r\n");
            }
            sb.Append(keepAlive ? "Connection: keep-alive\r\nKeep-Alive: timeout=15, max=32\r\n\r\n" : "Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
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
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                        if (ip.StartsWith("192.168.", StringComparison.Ordinal) || ip.StartsWith("10.", StringComparison.Ordinal)) return ip;
                        fallback ??= ip;
                    }
                }
                if (!string.IsNullOrEmpty(fallback)) return fallback;
            }
            catch (Exception ex)
            {
                AppLog.Warn("BuzzerWebServer", "LAN-IP konnte nicht ermittelt werden.", ex);
            }
            return "127.0.0.1";
        }

        public void Dispose()
        {
            Stop();
        }

        private const string BuzzerManifestJson = """
{
  "name": "QuizEngine Live Buzzer",
  "short_name": "QuizBuzzer",
  "description": "Echtzeit-Buzzer für QuizEngine Live-Shows",
  "start_url": "/",
  "display": "standalone",
  "background_color": "#080c16",
  "theme_color": "#080c16",
  "icons": [
    {
      "src": "/icon.svg",
      "sizes": "any",
      "type": "image/svg+xml",
      "purpose": "any maskable"
    }
  ]
}
""";

        private const string BuzzerIconSvg = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128">
  <defs>
    <radialGradient id="g" cx="35%" cy="30%" r="70%">
      <stop offset="0%" stop-color="#38bdf8"/>
      <stop offset="100%" stop-color="#0f172a"/>
    </radialGradient>
  </defs>
  <rect width="128" height="128" rx="28" fill="#080c16"/>
  <circle cx="64" cy="64" r="46" fill="url(#g)" stroke="#7dd3fc" stroke-width="5"/>
  <text x="64" y="75" text-anchor="middle" fill="#f8fafc" font-family="system-ui,sans-serif" font-size="34" font-weight="900">QE</text>
</svg>
""";

        // Modernes, XSS-sicheres Mobile- & Desktop-Buzzer-UI (100% eigenständig, CSP-gehärtet, PWA-fähig)
        private const string BuzzerClientHtml = """
<!DOCTYPE html>
<html lang="de">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no" />
<meta name="theme-color" content="#080c16" />
<meta name="apple-mobile-web-app-capable" content="yes" />
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent" />
<link rel="manifest" href="/manifest.json" />
<link rel="icon" type="image/svg+xml" href="/icon.svg" />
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
    padding: 12px 16px; display: flex; justify-content: space-between; align-items: center; gap: 10px;
  }
  .title { font-weight: 900; font-size: 16px; letter-spacing: .3px; }
  .sub { font-size: 12px; color: var(--muted); margin-top: 2px; }
  .pills { display: flex; flex-direction: column; align-items: flex-end; gap: 4px; flex-shrink: 0; }
  .pill { font-size: 11px; font-weight: 800; padding: 4px 10px; border-radius: 999px; background: #14223b; color: #7dd3fc; border: 1px solid #28456e; white-space: nowrap; }
  .pill.ok { background: #0c2922; color: #6ee7b7; border-color: #166534; }
  .pill.warn { background: #2e200c; color: #fcd34d; border-color: #92400e; }
  .pill.err { background: #33111c; color: #fda4af; border-color: #9f1239; }
  .wake-pill { font-size: 10px; font-weight: 700; color: #94a3b8; display: none; }
  .wake-pill.active { display: inline-block; color: #fde68a; }
  .reconnect-banner {
    display: none; background: #31111d; border: 1px solid #f43f5e; color: #fecdd3;
    border-radius: 13px; padding: 10px 13px; font-size: 12.5px; font-weight: 700;
    justify-content: space-between; align-items: center; gap: 10px;
  }
  .reconnect-banner.show { display: flex; }
  .reconnect-btn {
    background: #be123c; color: #fff; border: 0; border-radius: 8px;
    padding: 6px 10px; font-size: 11.5px; font-weight: 800; cursor: pointer; flex-shrink: 0;
  }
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
  .team-score { font-size: 11px; color: #94a3b8; font-weight: 600; }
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
  .buzz-btn.sending {
    transform: scale(.95);
    border-color: #fde047; color: #fff;
    background: radial-gradient(circle at 35% 28%, var(--team-color, #38bdf8), #0e1c36 78%);
    box-shadow: 0 0 54px color-mix(in srgb, #fde047 65%, transparent), 0 12px 26px rgba(0,0,0,.55);
  }
  .buzz-btn:disabled { opacity: .6; cursor: not-allowed; }
  .queue { width: 100%; display: flex; flex-direction: column; gap: 6px; }
  .q-item {
    display: flex; justify-content: space-between; align-items: center; padding: 8px 12px;
    border-radius: 10px; background: #0a101d; border: 1px solid #1d2a44; font-size: 13px; font-weight: 700;
  }
  .q-delta { color: #7dd3fc; }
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
    <div class="pills">
      <div class="pill" id="connPill">● Verbinde…</div>
      <div class="wake-pill" id="wakePill">☀ Bildschirm wach</div>
    </div>
  </div>

  <div class="reconnect-banner" id="reconnectBanner">
    <span>⚠ Verbindung unterbrochen – versuche erneut…</span>
    <button class="reconnect-btn" id="reconnectBtn" type="button">Neu verbinden</button>
  </div>

  <div class="card" id="setupCard">
    <label for="nameInput" id="nameLabel">Dein Name (optional)</label>
    <input id="nameInput" type="text" maxlength="28" placeholder="z. B. Max" />
    <label id="teamLabel">Wähle dein Team</label>
    <div class="teams" id="teamList"></div>
  </div>

  <div class="card buzzer-zone" id="buzzerCard" style="display:none;">
    <div style="width:100%;display:flex;justify-content:space-between;align-items:center;">
      <div style="display:flex;align-items:center;gap:8px;font-weight:800;font-size:15px;">
        <span class="dot" id="myDot"></span>
        <span id="myTeamName">Team</span>
      </div>
      <button class="change-btn" id="changeTeamBtn" type="button">Team wechseln</button>
    </div>

    <div class="status-banner" id="statusBanner">Warte auf Freigabe…</div>

    <button class="buzz-btn" id="buzzBtn" type="button" aria-label="BUZZER" disabled>
      <span id="buzzLabel">GESPERRT</span>
      <small id="buzzSub">Leertaste oder Tippen</small>
    </button>

    <div class="queue" id="queueBox"></div>
    <div class="hint" id="spaceHint">Tipp: Auf dem PC kannst du auch direkt die <b>Leertaste</b> drücken!</div>
  </div>
</div>
<script src="/app.js" defer></script>
</body>
</html>
""";

        // Ausgelagertes Client-Script (erlaubt striktes CSP "script-src 'self'", keinerlei innerHTML-Aufrufe, WebSocket-First für minimale Discord-Tunnel-Latenz)
        private const string BuzzerClientJs = """
(() => {
  'use strict';

  const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;
  function safeColor(hex) {
    return typeof hex === 'string' && HEX_COLOR_RE.test(hex.trim()) ? hex.trim() : '#38bdf8';
  }

  const clientId = localStorage.getItem('qz_cid') || (Math.random().toString(36).slice(2) + Date.now().toString(36));
  localStorage.setItem('qz_cid', clientId);

  let selectedTeamId = parseInt(localStorage.getItem('qz_tid') || '0', 10) || 0;
  const queryName = new URLSearchParams(window.location.search).get('name');
  let playerName = (queryName && queryName.trim()) ? queryName.trim().slice(0, 28) : (localStorage.getItem('qz_name') || '').slice(0, 28);
  if (playerName) localStorage.setItem('qz_name', playerName);

  let state = null;
  let audioCtx = null;
  let socket = null;
  let eventSource = null;
  let transportMode = 'init'; // 'ws' | 'sse' | 'init'
  let reconnectTimer = null;
  let reconnectDelayMs = 400;
  let wsFailures = 0;
  let wakeLock = null;
  let lastLatencyMs = null;
  let isConnected = false;
  let sessionToken = '';
  let pendingBuzz = false;
  let pendingBuzzTimer = null;
  let lastRenderedTeamsSig = '';

  const nameInput = document.getElementById('nameInput');
  const connPill = document.getElementById('connPill');
  const wakePill = document.getElementById('wakePill');
  const reconnectBanner = document.getElementById('reconnectBanner');

  nameInput.value = playerName;
  nameInput.addEventListener('input', () => {
    playerName = nameInput.value.trim().slice(0, 28);
    localStorage.setItem('qz_name', playerName);
  });

  function warmAudio() {
    try {
      audioCtx = audioCtx || new (window.AudioContext || window.webkitAudioContext)();
      if (audioCtx.state === 'suspended') audioCtx.resume();
    } catch {}
  }

  function updateConnectionUi(online) {
    isConnected = online;
    connPill.classList.remove('ok', 'warn', 'err');
    if (!online) {
      connPill.classList.add('err');
      connPill.textContent = '● Offline';
      reconnectBanner.classList.add('show');
      return;
    }

    reconnectBanner.classList.remove('show');
    const modeTag = transportMode === 'ws' ? 'WS' : (transportMode === 'sse' ? 'SSE' : 'Live');
    if (typeof lastLatencyMs === 'number') {
      connPill.classList.add(lastLatencyMs < 150 ? 'ok' : 'warn');
      connPill.textContent = `● ${modeTag} · ${lastLatencyMs} ms`;
    } else {
      connPill.classList.add('ok');
      connPill.textContent = `● ${modeTag}`;
    }
  }

  async function requestWakeLock() {
    if (!('wakeLock' in navigator) || document.visibilityState !== 'visible') return;
    try {
      if (wakeLock && !wakeLock.released) return;
      wakeLock = await navigator.wakeLock.request('screen');
      wakePill.classList.add('active');
      wakeLock.addEventListener('release', () => {
        wakePill.classList.remove('active');
      });
    } catch {
      wakePill.classList.remove('active');
    }
  }

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') {
      requestWakeLock();
      if (!isWsOpen()) {
        connectRealtime(true);
      } else {
        sendWsPing();
      }
    }
  });

  function playClickTone(freq) {
    try {
      warmAudio();
      if (!audioCtx) return;
      const o = audioCtx.createOscillator();
      const g = audioCtx.createGain();
      o.type = 'triangle';
      o.frequency.setValueAtTime(freq, audioCtx.currentTime);
      g.gain.setValueAtTime(0.18, audioCtx.currentTime);
      g.gain.exponentialRampToValueAtTime(0.001, audioCtx.currentTime + 0.14);
      o.connect(g);
      g.connect(audioCtx.destination);
      o.start();
      o.stop(audioCtx.currentTime + 0.14);
    } catch {}
  }

  function isWsOpen() {
    return !!(socket && socket.readyState === WebSocket.OPEN);
  }

  function sendWsPing() {
    if (!isWsOpen()) return;
    try {
      socket.send(JSON.stringify({ t: 'ping', ts: performance.now() }));
    } catch {}
  }

  async function sendJoin() {
    if (isWsOpen()) {
      try {
        socket.send(JSON.stringify({ t: 'join', clientId, teamId: selectedTeamId, playerName }));
        return;
      } catch {}
    }

    try {
      const r = await fetch('/api/join', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ clientId, teamId: selectedTeamId, playerName })
      });
      if (r.ok) {
        const tok = r.headers.get('X-Buzzer-Token');
        if (tok) sessionToken = tok;
        updateConnectionUi(true);
        render(await r.json());
      }
    } catch {
      updateConnectionUi(false);
    }
  }

  function clearPendingBuzz() {
    pendingBuzz = false;
    if (pendingBuzzTimer) {
      clearTimeout(pendingBuzzTimer);
      pendingBuzzTimer = null;
    }
    const btn = document.getElementById('buzzBtn');
    if (btn) btn.classList.remove('sending');
  }

  async function triggerBuzz() {
    if (pendingBuzz || !state || !selectedTeamId) return;
    const me = (state.teams || []).find(t => t.id === selectedTeamId);
    if (!state.isArmed || !me || me.isLockedOut) return;
    if (state.queue && state.queue.some(q => q.teamId === selectedTeamId)) return;

    // 1. Netzwerk-Paket ZUERST abschicken (< 0.5 ms über offenes WebSocket, vor Audio/Vibration/DOM!)
    let sentViaWs = false;
    if (isWsOpen()) {
      try {
        socket.send(JSON.stringify({ t: 'buzz', clientId, teamId: selectedTeamId, playerName, token: sessionToken }));
        sentViaWs = true;
      } catch {}
    }

    // 2. Sofortiges optimistisches UI-Feedback (0 ms gefühlte Latenz!)
    pendingBuzz = true;
    const btn = document.getElementById('buzzBtn');
    const label = document.getElementById('buzzLabel');
    if (btn) btn.classList.add('sending');
    if (label) label.textContent = state.language === 'en' ? '⚡ SENT!' : '⚡ GESENDET!';
    if (pendingBuzzTimer) clearTimeout(pendingBuzzTimer);
    pendingBuzzTimer = setTimeout(() => {
      clearPendingBuzz();
      if (state) render(state);
    }, 1500);

    playClickTone(880);
    if (navigator.vibrate) navigator.vibrate(35);
    requestWakeLock();

    if (!sentViaWs) {
      try {
        const r = await fetch('/api/buzz', {
          method: 'POST',
          keepalive: true,
          priority: 'high',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ clientId, teamId: selectedTeamId, playerName, sessionToken })
        });
        if (!r.ok && r.status === 403) {
          await sendJoin();
        }
      } catch {
        clearPendingBuzz();
        updateConnectionUi(false);
      }
    }
  }

  document.getElementById('buzzBtn').addEventListener('pointerdown', e => {
    e.preventDefault();
    triggerBuzz();
  });

  document.addEventListener('keydown', e => {
    if (e.repeat) return;
    if (e.code === 'Space' && document.activeElement !== nameInput && selectedTeamId > 0) {
      e.preventDefault();
      triggerBuzz();
    }
  });

  document.getElementById('changeTeamBtn').addEventListener('click', () => {
    selectedTeamId = 0;
    lastRenderedTeamsSig = '';
    localStorage.removeItem('qz_tid');
    clearPendingBuzz();
    if (state) render(state);
  });

  document.getElementById('reconnectBtn').addEventListener('click', () => {
    wsFailures = 0;
    reconnectDelayMs = 400;
    connectRealtime(true);
  });

  function render(s) {
    state = s;
    const en = s.language === 'en';
    const t = (de, eng) => en ? eng : de;

    document.getElementById('nameLabel').textContent = t('Dein Name (optional)', 'Your name (optional)');
    document.getElementById('nameInput').placeholder = t('z. B. Max', 'e.g. Alex');
    document.getElementById('teamLabel').textContent = t('Wähle dein Team', 'Choose your team');
    document.getElementById('changeTeamBtn').textContent = t('Team wechseln', 'Switch team');
    document.getElementById('wakePill').textContent = t('☀ Bildschirm wach', '☀ Screen awake');
    document.getElementById('reconnectBtn').textContent = t('Neu verbinden', 'Reconnect');
    document.getElementById('spaceHint').textContent = t('Tipp: Auf dem PC kannst du auch direkt die Leertaste drücken!', 'Tip: On PC you can also press the Spacebar directly!');

    document.getElementById('showTitle').textContent = s.showTitle || 'QuizEngine';
    document.getElementById('questionInfo').textContent =
      s.phase === 'Question' && s.categoryTitle
        ? `${s.categoryTitle} · ${s.activePoints} ${t('Punkte', 'pts')}`
        : `${t('Phase', 'Phase')}: ${s.phase} · ${s.connectedPlayers || 1} ${t('verbunden', 'connected')}`;

    const me = (s.teams || []).find(team => team.id === selectedTeamId);
    if (!me) {
      document.getElementById('setupCard').style.display = 'block';
      document.getElementById('buzzerCard').style.display = 'none';

      const teamsSig = JSON.stringify((s.teams || []).map(tm => [tm.id, tm.name, tm.score, tm.colorHex, en]));
      if (teamsSig !== lastRenderedTeamsSig) {
        lastRenderedTeamsSig = teamsSig;
        const teamList = document.getElementById('teamList');
        teamList.replaceChildren();
        (s.teams || []).forEach(team => {
          const color = safeColor(team.colorHex);
          const btn = document.createElement('button');
          btn.type = 'button';
          btn.className = 'team-btn';
          btn.style.borderColor = color;

          const dot = document.createElement('span');
          dot.className = 'dot';
          dot.style.background = color;

          const textWrap = document.createElement('div');
          const nameEl = document.createElement('div');
          nameEl.textContent = team.name || 'Team';
          const scoreEl = document.createElement('div');
          scoreEl.className = 'team-score';
          scoreEl.textContent = `${team.score} ${t('Pkt', 'pts')}`;

          textWrap.appendChild(nameEl);
          textWrap.appendChild(scoreEl);
          btn.appendChild(dot);
          btn.appendChild(textWrap);

          btn.addEventListener('click', () => {
            warmAudio();
            selectedTeamId = team.id;
            localStorage.setItem('qz_tid', String(team.id));
            requestWakeLock();
            sendJoin();
            render(state);
          });
          teamList.appendChild(btn);
        });
      }
      return;
    }

    const myColor = safeColor(me.colorHex);
    document.getElementById('setupCard').style.display = 'none';
    document.getElementById('buzzerCard').style.display = 'flex';
    document.getElementById('myDot').style.background = myColor;
    document.getElementById('myTeamName').textContent = `${me.name} (${me.score} ${t('Pkt', 'pts')})`;
    requestWakeLock();

    const banner = document.getElementById('statusBanner');
    const btn = document.getElementById('buzzBtn');
    const label = document.getElementById('buzzLabel');
    const sub = document.getElementById('buzzSub');
    btn.style.setProperty('--team-color', myColor);

    const alreadyBuzzed = (s.queue || []).some(q => q.teamId === me.id);
    if (alreadyBuzzed || !s.isArmed || me.isLockedOut) {
      clearPendingBuzz();
    }
    const canBuzz = s.isArmed && !me.isLockedOut && !alreadyBuzzed && !pendingBuzz;

    banner.className = 'status-banner';
    banner.style.borderColor = '';
    btn.classList.toggle('armed', canBuzz);
    btn.disabled = !canBuzz && !pendingBuzz;

    if (me.isLockedOut) {
      banner.classList.add('lockedout');
      banner.textContent = t('🚫 Für diese Frage gesperrt (Fehlversuch)', '🚫 Locked out for this question');
      label.textContent = t('GESPERRT', 'LOCKED');
      sub.textContent = t('Nächste Frage abwarten', 'Wait for next question');
    } else if (s.hasWinner && s.winnerTeamId === me.id) {
      banner.classList.add('winner');
      banner.style.borderColor = myColor;
      banner.textContent = t('🔔 IHR HABT GEBUZZERT (#1)!', '🔔 YOU BUZZED IN FIRST (#1)!');
      label.textContent = t('GEBUZZERT!', 'BUZZED!');
      sub.textContent = t('Jetzt antworten!', 'Answer now!');
    } else if (s.hasWinner) {
      banner.classList.add('winner');
      banner.style.borderColor = safeColor(s.winnerColorHex);
      const who = s.winnerPlayerName ? `${s.winnerTeamName} (${s.winnerPlayerName})` : s.winnerTeamName;
      banner.textContent = t(`🔔 ${who} war zuerst!`, `🔔 ${who} buzzed first!`);
      label.textContent = alreadyBuzzed ? t('IN WARTELISTE', 'IN QUEUE') : (canBuzz ? 'BUZZER!' : t('GESPERRT', 'LOCKED'));
      sub.textContent = alreadyBuzzed ? t('Zeit gemessen', 'Time recorded') : (canBuzz ? t('Noch schnell einreihen', 'Join the queue') : t('Warte auf Host', 'Wait for host'));
    } else if (s.isArmed && s.isStealRound) {
      banner.classList.add('steal');
      banner.textContent = t('⚡ ABSTAUBER-RUNDE OFFEN – JETZT KLAUEN!', '⚡ STEAL ROUND OPEN – BUZZ TO STEAL!');
      label.textContent = pendingBuzz ? t('⚡ GESENDET!', '⚡ SENT!') : t('KLAUEN!', 'STEAL!');
      sub.textContent = t('Leertaste oder Tippen', 'Spacebar or Tap');
    } else if (s.isArmed) {
      banner.classList.add('armed');
      banner.textContent = t('⚡ BUZZER FREI – SCHNELL DRÜCKEN!', '⚡ BUZZER ARMED – PRESS NOW!');
      label.textContent = pendingBuzz ? t('⚡ GESENDET!', '⚡ SENT!') : 'BUZZER!';
      sub.textContent = t('Leertaste oder Tippen', 'Spacebar or Tap');
    } else {
      banner.textContent = s.phase === 'Question'
        ? t('🔒 Buzzer aktuell gesperrt', '🔒 Buzzer currently locked')
        : t('⏳ Warte auf nächste Buzzer-Runde…', '⏳ Waiting for next buzzer round…');
      label.textContent = t('BEREIT', 'READY');
      sub.textContent = t('Wird automatisch freigegeben', 'Arms automatically');
    }

    const qBox = document.getElementById('queueBox');
    qBox.replaceChildren();
    (s.queue || []).forEach(q => {
      const row = document.createElement('div');
      row.className = 'q-item';
      const delta = q.order === 1 ? '⚡ #1' : `+${Number(q.deltaSeconds || 0).toFixed(2)}s`;
      const who = q.playerName ? `${q.teamName} (${q.playerName})` : q.teamName;

      const left = document.createElement('span');
      left.textContent = `#${q.order} ${who}`;
      const right = document.createElement('span');
      right.className = 'q-delta';
      right.textContent = delta;

      row.appendChild(left);
      row.appendChild(right);
      qBox.appendChild(row);
    });
  }

  function closeSse() {
    if (eventSource) {
      try { eventSource.close(); } catch {}
      eventSource = null;
    }
  }

  function closeWs() {
    if (socket) {
      try {
        socket.onopen = null;
        socket.onmessage = null;
        socket.onerror = null;
        socket.onclose = null;
        socket.close();
      } catch {}
      socket = null;
    }
  }

  function scheduleReconnect() {
    if (reconnectTimer) return;
    reconnectTimer = setTimeout(() => {
      reconnectTimer = null;
      connectRealtime(false);
    }, reconnectDelayMs);
    reconnectDelayMs = Math.min(4000, Math.round(reconnectDelayMs * 1.7));
  }

  function connectSseFallback() {
    closeSse();
    transportMode = 'sse';
    try {
      eventSource = new EventSource('/events');
      eventSource.onopen = () => {
        reconnectDelayMs = 400;
        updateConnectionUi(true);
        sendJoin();
      };
      eventSource.onmessage = ev => {
        try {
          updateConnectionUi(true);
          render(JSON.parse(ev.data));
        } catch {}
      };
      eventSource.onerror = () => {
        updateConnectionUi(false);
      };
    } catch {
      updateConnectionUi(false);
    }
  }

  function connectRealtime(forceWs) {
    if (reconnectTimer) {
      clearTimeout(reconnectTimer);
      reconnectTimer = null;
    }

    const canUseWs = typeof WebSocket === 'function' && (forceWs || wsFailures < 3);
    if (!canUseWs) {
      connectSseFallback();
      measureHttpLatencyAndSync();
      return;
    }

    closeSse();
    closeWs();
    let openedOnce = false;

    try {
      const proto = window.location.protocol === 'https:' ? 'wss://' : 'ws://';
      const ws = new WebSocket(`${proto}${window.location.host}/ws`);
      socket = ws;

      ws.onopen = () => {
        openedOnce = true;
        wsFailures = 0;
        reconnectDelayMs = 400;
        transportMode = 'ws';
        updateConnectionUi(true);
        sendJoin();
        sendWsPing();
      };

      ws.onmessage = ev => {
        try {
          const msg = JSON.parse(ev.data);
          if (!msg || !msg.t) return;
          if (msg.t === 'pong') {
            if (typeof msg.ts === 'number') {
              lastLatencyMs = Math.max(1, Math.round(performance.now() - msg.ts));
            }
            updateConnectionUi(true);
            return;
          }
          if (msg.t === 'joined') {
            if (msg.token) sessionToken = msg.token;
            updateConnectionUi(true);
            if (msg.s) render(msg.s);
            return;
          }
          if (msg.t === 'state') {
            updateConnectionUi(true);
            if (msg.s) render(msg.s);
            return;
          }
          if (msg.t === 'ack') {
            if (!msg.ok) {
              clearPendingBuzz();
              if (msg.error === 'invalid_session_token') sendJoin();
              if (state) render(state);
            }
            return;
          }
        } catch {}
      };

      ws.onerror = () => {
        if (!openedOnce) wsFailures++;
      };

      ws.onclose = () => {
        if (socket !== ws) return;
        socket = null;
        if (!openedOnce) wsFailures++;
        updateConnectionUi(false);
        if (wsFailures >= 3) {
          connectSseFallback();
          measureHttpLatencyAndSync();
        } else {
          scheduleReconnect();
        }
      };
    } catch {
      wsFailures++;
      connectSseFallback();
      measureHttpLatencyAndSync();
    }
  }

  async function measureHttpLatencyAndSync() {
    const start = performance.now();
    try {
      const r = await fetch('/api/state', { cache: 'no-store' });
      if (r.ok) {
        lastLatencyMs = Math.max(1, Math.round(performance.now() - start));
        updateConnectionUi(true);
        render(await r.json());
      } else {
        updateConnectionUi(false);
      }
    } catch {
      updateConnectionUi(false);
    }
  }

  // Bei offenem WebSocket nur winziger 24-Byte WS-Ping alle 10s (hält Cloudflare-Tunnel warm & zeigt echte RTT, KEIN 5s HTTP-Polling-Sturm!)
  setInterval(() => {
    if (isWsOpen()) {
      sendWsPing();
    } else if (transportMode === 'sse') {
      measureHttpLatencyAndSync();
    } else if (!isConnected) {
      connectRealtime(false);
    }
  }, 10000);

  connectRealtime(true);
})();
""";
    }
}
