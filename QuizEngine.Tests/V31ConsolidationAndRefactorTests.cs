// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für Meilenstein v3.1 – Aufräumen, VM-Split (W1/W3), GPU-Visualizer (L5) & Buzzer Anti-Cheat (S3)
    public partial class V31ConsolidationAndRefactorTests
    {
        [GeneratedRegex(@"\b(Application\.Current|StudioDialogWindow\.Show|DispatcherTimer|CommandManager\.InvalidateRequerySuggested|Clipboard\.SetText|new\s+OpenFileDialog|new\s+SaveFileDialog|new\s+StreamWindow|new\s+MediaTrimmerWindow)\b")]
        private static partial Regex ForbiddenVmCouplingRegex();
        // ===== W1 / W3: ARCHITEKTUR-LEITPLANKEN (< 800 ZEILEN & ZERO APPLICATION.CURRENT IN VIEWMODELS) =====

        [Fact]
        public void ArchitectureGuardrail_MainHostVmUnder800LinesAndZeroWpfAppCouplingInViewModels()
        {
            string repoRoot = LocateRepoRoot();
            string vmDir = Path.Combine(repoRoot, "QuizEngine", "ViewModels");
            string mainHostPath = Path.Combine(vmDir, "MainHostViewModel.cs");

            int mainHostLines = File.ReadAllLines(mainHostPath).Length;
            Assert.True(mainHostLines < 800, $"MainHostViewModel.cs hat {mainHostLines} Zeilen (Ziel: < 800).");

            var forbidden = ForbiddenVmCouplingRegex();
            var violations = new List<string>();
            foreach (string csFile in Directory.GetFiles(vmDir, "*.cs"))
            {
                string[] lines = File.ReadAllLines(csFile);
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
                    if (forbidden.IsMatch(lines[i]))
                        violations.Add($"{Path.GetFileName(csFile)}:{i + 1}: {trimmed}");
                }
            }

            Assert.Empty(violations);
        }

        // ===== W1 / W3: ISOLIERTE HEADLESS-TESTS FÜR FileIoViewModel =====

        [Fact]
        public void FileIoViewModel_SaveConfirmDiscardAndDemoLoad_WorkHeadlessWithFakes()
        {
            var messenger = new StrongReferenceMessenger();
            using var store = new QuizSessionStore(messenger);
            var storage = new QuizStorageService();
            var settingsSvc = new UserSettingsService();
            var settings = new UserAppSettings();
            var dialog = new StubDialogService { HasInteractiveWindow = true };
            var dispatcher = new ImmediateUiDispatcher();

            using var fileIo = new FileIoViewModel(store, storage, settingsSvc, settings, dialog, dispatcher, messenger);

            store.ReplaceDocument(
                storage.CreateDefaultPackage(3, 3),
                [new Team { Id = 1, Name = "A" }, new Team { Id = 2, Name = "B" }],
                filePath: null, markDirty: true, enterEditorMode: true);

            // Cancel bricht Discard ab
            dialog.NextMessageResult = MessageBoxResult.Cancel;
            Assert.False(fileIo.ConfirmCanDiscardChanges());
            Assert.True(store.IsDirty);

            // SaveQuiz mit gemocktem SaveFileDialog speichert atomar & löscht Dirty-Flag
            string tempDir = Path.Combine(Path.GetTempPath(), "qe_v31_fileio_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string target = Path.Combine(tempDir, "test_show.quiz");
                dialog.NextSavePath = target;
                Assert.True(fileIo.SaveQuiz(forceSaveAs: true));
                Assert.True(File.Exists(target));
                Assert.False(store.IsDirty);
                Assert.Equal(target, store.CurrentQuizFilePath);

                // Demo-Load sendet PackageLoadedMessage & ersetzt Dokument sauber
                PackageLoadedMessage? receivedLoad = null;
                messenger.Register<object, PackageLoadedMessage>(this, (_, m) => receivedLoad = m);

                Assert.True(fileIo.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow));
                Assert.NotNull(receivedLoad);
                Assert.Equal("Demo", receivedLoad!.Source);
                Assert.Equal(4, store.Package.Categories.Count);
                Assert.False(store.IsDirty);
            }
            finally
            {
                messenger.UnregisterAll(this);
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        // ===== W1 / W3: ISOLIERTE HEADLESS-TESTS FÜR BoardEditorViewModel =====

        [Fact]
        public void BoardEditorViewModel_ResizeUndoRedoMoveAndQuizCheck_WorkHeadless()
        {
            var messenger = new StrongReferenceMessenger();
            using var store = new QuizSessionStore(messenger);
            var storage = new QuizStorageService();
            using var audio = new AudioEngine();
            var dialog = new StubDialogService();
            using var windows = new StubWindowService();
            var dispatcher = new ImmediateUiDispatcher();

            store.ReplaceDocument(
                storage.CreateDefaultPackage(4, 3),
                [new Team { Id = 1, Name = "Alpha" }, new Team { Id = 2, Name = "Beta" }],
                filePath: null, markDirty: false, enterEditorMode: true);

            using var editor = new BoardEditorViewModel(
                store, storage, audio, () => -1, () => GamePhase.Setup, dialog, windows, dispatcher, messenger);
            editor.SelectedTile = store.Package.AllTiles.First();

            // Dimensionen ändern + Undo/Redo prüfen
            editor.CategoryCount = 5;
            Assert.Equal(5, editor.CategoryCount);
            Assert.True(editor.CanEditorUndo);

            Assert.True(editor.EditorUndo());
            Assert.Equal(4, editor.CategoryCount);
            Assert.True(editor.CanRedo);

            Assert.True(editor.EditorRedo());
            Assert.Equal(5, editor.CategoryCount);

            // Team hinzufügen / entfernen
            editor.AddTeam();
            Assert.Equal(3, store.Teams.Count);
            editor.RemoveTeam(store.Teams[^1]);
            Assert.Equal(2, store.Teams.Count);

            // Quiz-Check findet fehlende Inhalte & JumpToQuizCheckIssue selektiert die Kachel
            editor.RunQuizCheck();
            Assert.True(editor.HasQuizCheckIssues);
            var firstIssue = editor.QuizCheckIssues[0];
            editor.JumpToQuizCheckIssue(firstIssue);
            Assert.Same(firstIssue.Tile, editor.SelectedTile);
        }

        // ===== W1 / W3: ISOLIERTE HEADLESS-TESTS FÜR LiveShowViewModel =====

        [Fact]
        public void LiveShowViewModel_PreStartCheckStealMcAndWindowService_WorkHeadless()
        {
            var messenger = new StrongReferenceMessenger();
            using var store = new QuizSessionStore(messenger);
            var storage = new QuizStorageService();
            var settingsSvc = new UserSettingsService();
            var settings = new UserAppSettings();
            var dialog = new StubDialogService { HasInteractiveWindow = true };
            using var windows = new StubWindowService();
            var dispatcher = new ImmediateUiDispatcher();

            store.ReplaceDocument(
                storage.CreateDefaultPackage(2, 2),
                [new Team { Id = 1, Name = "Rot", ColorHex = "#F43F5E" }, new Team { Id = 2, Name = "Blau", ColorHex = "#38BDF8" }],
                filePath: null, markDirty: false, enterEditorMode: true);

            using var live = new LiveShowViewModel(
                store, storage, settingsSvc, settings, dialog, windows, dispatcher, messenger,
                () => true, () => null, () => null, _ => { });
            live.InitializePreviewEngine();

            // 1. Stream-Fenster läuft über IWindowService (kein WPF-Window erzeugt!)
            Assert.False(live.IsStreamWindowOpen);
            live.OpenStreamWindow();
            Assert.True(live.IsStreamWindowOpen);
            Assert.Equal(1, windows.OpenCallCount);

            // 2. StartGame mit unvollständigen Kacheln & HasInteractiveWindow=true löst PreStartQuizCheckRequestedMessage aus
            PreStartQuizCheckRequestedMessage? preCheckMsg = null;
            messenger.Register<object, PreStartQuizCheckRequestedMessage>(this, (_, m) => preCheckMsg = m);

            live.StartGame(skipPreStartCheck: false);
            Assert.NotNull(preCheckMsg);
            Assert.True(preCheckMsg!.Issues.Count > 0);
            Assert.Equal(GamePhase.Setup, live.Phase);

            // 3. skipPreStartCheck=true startet die Live-Show, öffnet MC-Frage & testet Steal-Eliminierung
            var tile = store.Package.Categories[0].Questions[0];
            tile.QuestionPromptText = "Hauptstadt von Frankreich?";
            tile.AnswerTitle = "Paris";
            tile.IsMultipleChoice = true;
            tile.OptionA = "Lyon";
            tile.OptionB = "Paris";
            tile.OptionC = "Nizza";
            tile.OptionD = "Bordeaux";
            tile.CorrectOptionIndex = 1;
            store.Package.EnableAnswerSteal = true;

            live.StartGame(skipPreStartCheck: true);
            Assert.Equal(GamePhase.Board, live.Phase);

            live.OpenQuestionTile(tile);
            Assert.Equal(GamePhase.Question, live.Phase);
            Assert.True(live.SelectMultipleChoiceOption(0)); // Lyon einloggen
            live.EvaluateAnswer(false); // Falsch -> Steal-Runde bleibt offen & Option A ausgegraut
            Assert.Equal(GamePhase.Question, live.Phase);
            Assert.True(live.IsStealRoundActive);
            Assert.True(live.StreamVM.IsOptionAEliminated);

            // 4. BackToSetup fragt bei Fortschritt per IDialogService -> No bricht ab!
            dialog.NextMessageResult = MessageBoxResult.No;
            live.AdjustScore(store.Teams[0], 100);
            live.BackToSetup();
            Assert.Equal(GamePhase.Question, live.Phase);

            dialog.NextMessageResult = MessageBoxResult.Yes;
            live.BackToSetup();
            Assert.Equal(GamePhase.Setup, live.Phase);

            messenger.UnregisterAll(this);
        }

        // ===== L5: GPU-SCALE-Y VISUALIZER =====

        [Fact]
        public void VisualizerBarItem_ScaleY_TracksHeightWithinGpuSafeBounds()
        {
            var bar = new VisualizerBarItem { Height = 10.0 };
            Assert.InRange(bar.ScaleY, 0.06, 0.08);

            bool scaleYNotified = false;
            bar.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VisualizerBarItem.ScaleY)) scaleYNotified = true; };

            bar.Height = VisualizerBarItem.MaxBarHeight;
            Assert.True(scaleYNotified);
            Assert.Equal(1.0, bar.ScaleY, 3);
        }

        // ===== S3: WEB-BUZZER ANTI-CHEAT (SESSION-TOKEN, RATE-LIMIT, SSE-LIMIT, KEIN WILDCARD-CORS) =====

        [Fact]
        public async Task BuzzerWebServer_S3AntiCheat_EnforcesSessionTokenRateLimitSseCapAndNoWildcardCors()
        {
            using var server = new BuzzerWebServer { MaxConcurrentSseConnections = 1 };
            Assert.True(server.Start(0, out string err), err);

            server.UpdateState(new BuzzerPublicState
            {
                ShowTitle = "AntiCheat Show",
                Phase = "Question",
                IsArmed = true,
                Teams = [new BuzzerTeamDto { Id = 1, Name = "A" }, new BuzzerTeamDto { Id = 2, Name = "B" }]
            });

            using var http = new HttpClient { BaseAddress = new Uri(server.LocalhostUrl), Timeout = TimeSpan.FromSeconds(5) };

            // 1. Kein Wildcard-CORS-Header mehr (Same-Origin!)
            var stateResp = await http.GetAsync("/api/state");
            Assert.Equal(HttpStatusCode.OK, stateResp.StatusCode);
            Assert.False(stateResp.Headers.Contains("Access-Control-Allow-Origin"));

            // 2. /api/join stellt kryptografisches Session-Token aus, gebunden an Team 1
            var joinResp = await http.PostAsync("/api/join", new StringContent("{\"clientId\":\"player1\",\"teamId\":1,\"playerName\":\"Mia\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, joinResp.StatusCode);
            Assert.True(joinResp.Headers.TryGetValues("X-Buzzer-Token", out var tokens));
            string validToken = tokens.Single();
            Assert.True(validToken.Length >= 32);

            // 3. Team-Spoofing (Token von Team 1 für Team 2 nutzen) -> 403 Forbidden!
            var spoofResp = await http.PostAsync("/api/buzz", new StringContent($"{{\"clientId\":\"player1\",\"teamId\":2,\"playerName\":\"Mia\",\"sessionToken\":\"{validToken}\"}}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Forbidden, spoofResp.StatusCode);

            // 4. Gefälschtes Token -> 403 Forbidden!
            var forgedResp = await http.PostAsync("/api/buzz", new StringContent("{\"clientId\":\"player1\",\"teamId\":1,\"playerName\":\"Mia\",\"sessionToken\":\"deadbeef\"}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Forbidden, forgedResp.StatusCode);

            // 5. Gültiges Token -> 200 OK
            var okResp = await http.PostAsync("/api/buzz", new StringContent($"{{\"clientId\":\"player1\",\"teamId\":1,\"playerName\":\"Mia\",\"sessionToken\":\"{validToken}\"}}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

            // 6. Rate-Limit (> 5 Buzzes in 2s pro Client) -> 429 Too Many Requests!
            HttpStatusCode lastCode = HttpStatusCode.OK;
            for (int i = 0; i < 6; i++)
            {
                var r = await http.PostAsync("/api/buzz", new StringContent($"{{\"clientId\":\"player1\",\"teamId\":1,\"playerName\":\"Mia\",\"sessionToken\":\"{validToken}\"}}", Encoding.UTF8, "application/json"));
                lastCode = r.StatusCode;
                if (lastCode == HttpStatusCode.TooManyRequests) break;
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, lastCode);

            // 7. SSE-Verbindungslimit (MaxConcurrentSseConnections = 1) -> zweite Verbindung bekommt 503!
            using var sseCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var firstSse = await http.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
            Assert.Equal(HttpStatusCode.OK, firstSse.StatusCode);

            // Kurz warten bis Server SSE-Client registriert hat
            await Task.Delay(80);
            var secondSse = await http.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, secondSse.StatusCode);
            secondSse.Dispose();
        }

        private static string LocateRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "QuizEngine.sln"))) return dir;
                dir = Directory.GetParent(dir)?.FullName ?? string.Empty;
            }
            throw new DirectoryNotFoundException("QuizEngine.sln nicht gefunden.");
        }

        private sealed class StubDialogService : IDialogService
        {
            public bool HasInteractiveWindow { get; set; }
            public MessageBoxResult NextMessageResult { get; set; } = MessageBoxResult.OK;
            public string? NextOpenPath { get; set; }
            public string? NextSavePath { get; set; }

            public MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information) => NextMessageResult;
            public string? ShowOpenFileDialog(FileDialogOptions options) => NextOpenPath;
            public string? ShowSaveFileDialog(FileDialogOptions options) => NextSavePath;
            public bool TryOpenFolder(string folderPath, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenUrl(string url, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryCopyToClipboard(string text, out string errorMessage) { errorMessage = string.Empty; return true; }
            public void ShutdownApplication() { }
        }

        private sealed class StubWindowService : IWindowService
        {
            public bool IsStreamWindowOpen { get; private set; }
            public int OpenCallCount { get; private set; }
            public event Action? StreamWindowStateChanged;

            public bool OpenOrActivateStreamWindow(StreamViewModel streamVm, Func<WindowPlacementSettings?> getPlacement, Action<WindowPlacementSettings?> savePlacement)
            {
                OpenCallCount++;
                bool wasClosed = !IsStreamWindowOpen;
                IsStreamWindowOpen = true;
                StreamWindowStateChanged?.Invoke();
                return wasClosed;
            }

            public void CloseStreamWindow()
            {
                IsStreamWindowOpen = false;
                StreamWindowStateChanged?.Invoke();
            }

            public MediaTrimResult? OpenMediaTrimmer(MediaTrimRequest request) => null;
            public void Dispose() => CloseStreamWindow();
        }
    }
}
