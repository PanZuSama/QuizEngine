// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public sealed class ObsSettings
    {
        public bool Enabled { get; set; }
        public string WebSocketUrl { get; set; } = "ws://127.0.0.1:4455";
        public string Password { get; set; } = string.Empty;
        public string SetupScene { get; set; } = string.Empty;
        public string BoardScene { get; set; } = string.Empty;
        public string QuestionScene { get; set; } = string.Empty;
        public string RevealScene { get; set; } = string.Empty;
        public string FinishedScene { get; set; } = string.Empty;
        public string IntermissionScene { get; set; } = string.Empty;

        public string GetSceneForPhase(GamePhase phase, bool isIntermission)
        {
            if (isIntermission && !string.IsNullOrWhiteSpace(IntermissionScene))
                return IntermissionScene.Trim();

            return phase switch
            {
                GamePhase.Setup => SetupScene.Trim(),
                GamePhase.Board => BoardScene.Trim(),
                GamePhase.Question => QuestionScene.Trim(),
                GamePhase.Reveal => RevealScene.Trim(),
                GamePhase.Finished => FinishedScene.Trim(),
                _ => string.Empty
            };
        }
    }

    // E5: Nativer OBS Studio WebSocket v5.x Client (0 Drittanbieter-Pakete, SHA-256 Challenge-Auth + automatischer Szenenwechsel)
    public sealed class ObsWebSocketService : IDisposable
    {
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private ClientWebSocket? _ws;
        private CancellationTokenSource? _cts;
        private string _lastSentScene = string.Empty;

        public bool IsConnected => _ws?.State == WebSocketState.Open;
        public string StatusText { get; private set; } = "Nicht verbunden";
        public event Action<string>? StatusChanged;

        // Offizielle OBS WebSocket v5.x Authentifizierung: Base64(SHA256(Base64(SHA256(password + salt)) + challenge))
        public static string ComputeAuthResponse(string password, string salt, string challenge)
        {
            byte[] secretHash = SHA256.HashData(Encoding.UTF8.GetBytes((password ?? string.Empty) + (salt ?? string.Empty)));
            string base64Secret = Convert.ToBase64String(secretHash);
            byte[] authHash = SHA256.HashData(Encoding.UTF8.GetBytes(base64Secret + (challenge ?? string.Empty)));
            return Convert.ToBase64String(authHash);
        }

        internal static string BuildIdentifyPayload(string? authentication)
        {
            var data = new Dictionary<string, object> { ["rpcVersion"] = 1 };
            if (!string.IsNullOrEmpty(authentication))
            {
                data["authentication"] = authentication;
            }
            return JsonSerializer.Serialize(new { op = 1, d = data });
        }

        internal static string BuildSetProgramScenePayload(string sceneName, string requestId)
        {
            return JsonSerializer.Serialize(new
            {
                op = 6,
                d = new
                {
                    requestType = "SetCurrentProgramScene",
                    requestId,
                    requestData = new { sceneName }
                }
            });
        }

        public async Task<(bool Success, string Message)> ConnectAsync(string url, string? password, CancellationToken externalCt = default)
        {
            await DisconnectAsync().ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            {
                SetStatus("Ungültige OBS WebSocket-URL");
                return (false, "Ungültige WebSocket-URL (z. B. ws://127.0.0.1:4455).");
            }

            var ws = new ClientWebSocket();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            try
            {
                SetStatus("Verbinde mit OBS…");
                await ws.ConnectAsync(uri, cts.Token).ConfigureAwait(false);

                // Op 0: Hello empfangen
                string helloJson = await ReceiveTextMessageAsync(ws, cts.Token).ConfigureAwait(false);
                using var helloDoc = JsonDocument.Parse(helloJson);
                int op = helloDoc.RootElement.TryGetProperty("op", out var opProp) ? opProp.GetInt32() : -1;
                if (op != 0)
                {
                    throw new InvalidOperationException($"Unerwarteter OBS-Handshake (Op {op}).");
                }

                string? authString = null;
                if (helloDoc.RootElement.TryGetProperty("d", out var dProp) &&
                    dProp.TryGetProperty("authentication", out var authProp) &&
                    authProp.ValueKind == JsonValueKind.Object)
                {
                    string challenge = authProp.TryGetProperty("challenge", out var cProp) ? cProp.GetString() ?? string.Empty : string.Empty;
                    string salt = authProp.TryGetProperty("salt", out var sProp) ? sProp.GetString() ?? string.Empty : string.Empty;
                    authString = ComputeAuthResponse(password ?? string.Empty, salt, challenge);
                }

                // Op 1: Identify senden
                string identifyJson = BuildIdentifyPayload(authString);
                await SendTextRawAsync(ws, identifyJson, cts.Token).ConfigureAwait(false);

                // Op 2: Identified abwarten
                string identifiedJson = await ReceiveTextMessageAsync(ws, cts.Token).ConfigureAwait(false);
                using var idDoc = JsonDocument.Parse(identifiedJson);
                int idOp = idDoc.RootElement.TryGetProperty("op", out var idOpProp) ? idOpProp.GetInt32() : -1;
                if (idOp != 2)
                {
                    throw new InvalidOperationException("OBS-Authentifizierung fehlgeschlagen (Passwort prüfen).");
                }

                _ws = ws;
                _cts = new CancellationTokenSource();
                _lastSentScene = string.Empty;
                SetStatus($"🟢 OBS verbunden ({uri.Host}:{uri.Port})");
                AppLog.Info("ObsWebSocket", $"Verbunden mit OBS Studio auf {uri}.");
                return (true, $"Verbunden mit OBS Studio ({uri.Host}:{uri.Port}).");
            }
            catch (Exception ex)
            {
                ws.Dispose();
                cts.Dispose();
                SetStatus($"OBS-Fehler: {ex.Message}");
                AppLog.Warn("ObsWebSocket", "Verbindung zu OBS Studio fehlgeschlagen.", ex);
                return (false, ex.Message);
            }
        }

        public async Task<bool> SwitchSceneAsync(string sceneName, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(sceneName) || !IsConnected || _ws == null) return false;
            string trimmed = sceneName.Trim();
            if (string.Equals(_lastSentScene, trimmed, StringComparison.Ordinal)) return true;

            try
            {
                await _sendLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (!IsConnected || _ws == null) return false;
                    string reqId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                    string payload = BuildSetProgramScenePayload(trimmed, reqId);
                    await SendTextRawAsync(_ws, payload, ct).ConfigureAwait(false);
                    _lastSentScene = trimmed;
                    AppLog.Info("ObsWebSocket", $"OBS-Szene gewechselt: '{trimmed}'.");
                    return true;
                }
                finally
                {
                    _sendLock.Release();
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("ObsWebSocket", $"Szenenwechsel auf '{trimmed}' fehlgeschlagen.", ex);
                await DisconnectAsync().ConfigureAwait(false);
                return false;
            }
        }

        public async Task DisconnectAsync()
        {
            var ws = _ws;
            var cts = _cts;
            _ws = null;
            _cts = null;
            _lastSentScene = string.Empty;

            try { cts?.Cancel(); } catch { /* shutdown */ }
            if (ws != null)
            {
                try
                {
                    if (ws.State == WebSocketState.Open)
                    {
                        using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Bye", closeCts.Token).ConfigureAwait(false);
                    }
                }
                catch { /* best-effort close */ }
                ws.Dispose();
            }
            cts?.Dispose();
            SetStatus("Nicht verbunden");
        }

        private static async Task SendTextRawAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
        }

        private static async Task<string> ReceiveTextMessageAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buf = new byte[4096];
            var sb = new StringBuilder();
            while (true)
            {
                var result = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException("OBS hat die WebSocket-Verbindung geschlossen (Passwort oder Port prüfen).");
                sb.Append(Encoding.UTF8.GetString(buf, 0, result.Count));
                if (result.EndOfMessage) return sb.ToString();
            }
        }

        private void SetStatus(string text)
        {
            StatusText = text;
            StatusChanged?.Invoke(text);
        }

        public void Dispose()
        {
            _ws?.Dispose();
            _cts?.Dispose();
            _sendLock.Dispose();
        }
    }
}
