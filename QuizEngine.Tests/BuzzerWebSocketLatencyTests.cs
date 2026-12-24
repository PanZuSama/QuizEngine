// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Services;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für die Discord-/Cloudflare-Tunnel-Latenzoptimierung:
    // Vollduplex RFC 6455 WebSocket (/ws), paralleler Fan-Out-Broadcast, HTTP/1.1 Keep-Alive, S3 Anti-Cheat über WS & Client-JS
    public sealed class BuzzerWebSocketLatencyTests
    {
        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buf = new byte[8192];
            var sb = new StringBuilder();
            WebSocketReceiveResult res;
            do
            {
                res = await ws.ReceiveAsync(buf, ct);
                sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
            } while (!res.EndOfMessage);
            return sb.ToString();
        }

        private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
        }

        [Fact]
        public async Task WebSocket_JoinPingBuzzAndAntiCheat_WorkFullDuplexAtLowLatency()
        {
            using var server = new BuzzerWebServer();
            Assert.True(server.Start(0, out string err), err);

            server.UpdateState(new BuzzerPublicState
            {
                ShowTitle = "Discord Speed Test",
                Phase = "Question",
                IsArmed = true,
                Teams =
                [
                    new BuzzerTeamDto { Id = 1, Name = "Team A", ColorHex = "#38BDF8" },
                    new BuzzerTeamDto { Id = 2, Name = "Team B", ColorHex = "#F43F5E" }
                ]
            });

            int buzzTeam = 0;
            string buzzPlayer = string.Empty;
            var buzzTcs = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            server.BuzzReceived += (teamId, player, ticks) =>
            {
                buzzTeam = teamId;
                buzzPlayer = player;
                buzzTcs.TrySetResult(ticks);
            };

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}/ws"), cts.Token);
            Assert.Equal(WebSocketState.Open, ws.State);

            // 1. Server pusht sofort initialen Zustand beim Verbinden
            string initFrame = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(initFrame))
            {
                Assert.Equal("state", doc.RootElement.GetProperty("t").GetString());
                Assert.True(doc.RootElement.GetProperty("s").GetProperty("isArmed").GetBoolean());
            }

            // 2. Ping/Pong RTT über offene WebSocket-Leitung
            await SendTextAsync(ws, "{\"t\":\"ping\",\"ts\":123.5}", cts.Token);
            string pongFrame = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(pongFrame))
            {
                Assert.Equal("pong", doc.RootElement.GetProperty("t").GetString());
                Assert.Equal(123.5, doc.RootElement.GetProperty("ts").GetDouble(), 2);
            }

            // 3. Join über WS liefert kryptografisches Session-Token
            await SendTextAsync(ws, "{\"t\":\"join\",\"clientId\":\"ws-p1\",\"teamId\":1,\"playerName\":\"Mia\"}", cts.Token);
            string joinFrame = await ReceiveTextAsync(ws, cts.Token);
            string token;
            using (var doc = JsonDocument.Parse(joinFrame))
            {
                Assert.Equal("joined", doc.RootElement.GetProperty("t").GetString());
                token = doc.RootElement.GetProperty("token").GetString() ?? string.Empty;
                Assert.False(string.IsNullOrWhiteSpace(token));
            }

            // 4. S3 Anti-Cheat: Falsches Token & Team-Spoofing über WS werden abgelehnt
            await SendTextAsync(ws, "{\"t\":\"buzz\",\"clientId\":\"ws-p1\",\"teamId\":1,\"playerName\":\"Mia\",\"token\":\"wrong\"}", cts.Token);
            string badTokAck = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(badTokAck))
            {
                Assert.Equal("ack", doc.RootElement.GetProperty("t").GetString());
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_session_token", doc.RootElement.GetProperty("error").GetString());
            }

            await SendTextAsync(ws, $"{{\"t\":\"buzz\",\"clientId\":\"ws-p1\",\"teamId\":2,\"playerName\":\"Mia\",\"token\":\"{token}\"}}", cts.Token);
            string spoofAck = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(spoofAck))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_session_token", doc.RootElement.GetProperty("error").GetString());
            }

            // 5. Gültiger Buzz über WS kommt sofort mit ok:true an & löst BuzzReceived aus
            var sw = Stopwatch.StartNew();
            await SendTextAsync(ws, $"{{\"t\":\"buzz\",\"clientId\":\"ws-p1\",\"teamId\":1,\"playerName\":\"Mia\",\"token\":\"{token}\"}}", cts.Token);
            string okAck = await ReceiveTextAsync(ws, cts.Token);
            await buzzTcs.Task.WaitAsync(cts.Token);
            sw.Stop();

            using (var doc = JsonDocument.Parse(okAck))
            {
                Assert.Equal("ack", doc.RootElement.GetProperty("t").GetString());
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            }
            Assert.Equal(1, buzzTeam);
            Assert.Equal("Mia", buzzPlayer);
            Assert.True(sw.ElapsedMilliseconds < 500, $"Lokaler WebSocket-Buzz war unerwartet langsam: {sw.ElapsedMilliseconds} ms");

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", cts.Token);
        }

        [Fact]
        public async Task WebSocket_ParallelBroadcastFanOut_ReachesAllConnectedClientsSimultaneously()
        {
            using var server = new BuzzerWebServer();
            Assert.True(server.Start(0, out string err), err);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            const int clientCount = 5;
            var clients = new List<ClientWebSocket>(clientCount);

            try
            {
                for (int i = 0; i < clientCount; i++)
                {
                    var ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}/ws"), cts.Token);
                    _ = await ReceiveTextAsync(ws, cts.Token); // initial state konsumieren
                    clients.Add(ws);
                }

                Assert.Equal(clientCount, server.ConnectedPlayersCount);

                // Statusänderung pushen -> alle 5 Clients erhalten das Update parallel
                var receiveTasks = clients.Select(ws => ReceiveTextAsync(ws, cts.Token)).ToArray();
                server.UpdateState(new BuzzerPublicState
                {
                    ShowTitle = "Fan-Out Test",
                    Phase = "Question",
                    IsArmed = true,
                    HasWinner = true,
                    WinnerTeamId = 1,
                    WinnerTeamName = "Blitz-Team"
                });

                string[] frames = await Task.WhenAll(receiveTasks);
                foreach (string frame in frames)
                {
                    using var doc = JsonDocument.Parse(frame);
                    Assert.Equal("state", doc.RootElement.GetProperty("t").GetString());
                    Assert.Equal("Blitz-Team", doc.RootElement.GetProperty("s").GetProperty("winnerTeamName").GetString());
                }
            }
            finally
            {
                foreach (var ws in clients) ws.Dispose();
            }
        }

        [Fact]
        public async Task HttpKeepAlive_AndClientJsWebSocketUpgrade_WorkCleanly()
        {
            using var server = new BuzzerWebServer();
            Assert.True(server.Start(0, out string err), err);

            using var http = new HttpClient { BaseAddress = new Uri(server.LocalhostUrl) };

            // Mehrere Requests über denselben HttpClient-Pool prüfen HTTP/1.1 Keep-Alive
            for (int i = 0; i < 6; i++)
            {
                using var ping = await http.GetAsync("/api/ping");
                Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
                Assert.Contains("keep-alive", string.Join(" ", ping.Headers.Connection), StringComparison.OrdinalIgnoreCase);
            }

            // CSP erlaubt WebSockets (ws: wss:) bei weiterhin striktem script-src 'self'
            using var htmlResp = await http.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            string csp = string.Join(" ", htmlResp.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("connect-src 'self' ws: wss:", csp, StringComparison.Ordinal);
            Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);

            // Client-JS nutzt WebSocket-First, Optimistic-UI, Space-Repeat-Guard & kein innerHTML
            using var jsResp = await http.GetAsync("/app.js");
            string js = await jsResp.Content.ReadAsStringAsync();
            Assert.Contains("new WebSocket", js, StringComparison.Ordinal);
            Assert.Contains("if (e.repeat) return;", js, StringComparison.Ordinal);
            Assert.Contains("sending", js, StringComparison.Ordinal);
            Assert.DoesNotContain("innerHTML", js, StringComparison.Ordinal);
        }
    }
}
