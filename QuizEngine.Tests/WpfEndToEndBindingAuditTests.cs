// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.ViewModels;
using QuizEngine.Views;
using Xunit;

namespace QuizEngine.Tests
{
    // Umfassender STA-End-to-End-Audit: Instantiiert echtes HostWindow + StreamWindow inkl. aller XAML-ResourceDictionaries,
    // durchläuft alle 3 Ebenen, alle 6 Drawers, Onboarding, UI-Skalierung, DE/EN-Sprachwechsel, Editor-Ansichten
    // (Board/Tabelle/Medien) sowie eine komplette Live-Show-Runde (Setup -> Board -> Frage -> MC-Lock -> Steal -> Reveal -> Intermission -> Podium)
    // und prüft über PresentationTraceSources.DataBindingSource auf 0 WPF-Binding-Fehler!
    public sealed class WpfEndToEndBindingAuditTests
    {
        private sealed class SilentDialogService : IDialogService
        {
            public bool HasInteractiveWindow => false;
            public MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information) => MessageBoxResult.Yes;
            public string? ShowOpenFileDialog(FileDialogOptions options) => null;
            public string? ShowSaveFileDialog(FileDialogOptions options) => null;
            public bool TryCopyToClipboard(string text, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenUrl(string url, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenFolder(string folderPath, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryStartProcess(string filePath, string arguments, out string errorMessage) { errorMessage = string.Empty; return true; }
            public void ShutdownApplication() { }
        }

        private sealed class BindingErrorCaptureListener : TraceListener
        {
            private readonly List<string> _errors = [];
            private readonly StringBuilder _current = new();

            public List<string> Errors => _errors;
            public void Clear() => _errors.Clear();

            public override void Write(string? message)
            {
                if (!string.IsNullOrEmpty(message)) _current.Append(message);
            }

            public override void WriteLine(string? message)
            {
                if (!string.IsNullOrEmpty(message)) _current.Append(message);
                string line = _current.ToString().Trim();
                _current.Clear();
                if (!string.IsNullOrEmpty(line)) _errors.Add(line);
            }
        }

        private static readonly int[] ScaleSequence = [90, 110, 125, 100];

        private static void EnsureWpfApplicationAndResources()
        {
            if (Application.Current == null)
            {
                _ = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                };
            }

            var merged = Application.Current!.Resources.MergedDictionaries;
            string[] dictNames =
            [
                "Resources/DesignTokens.xaml",
                "Resources/Converters.xaml",
                "Resources/InputStyles.xaml",
                "Resources/ButtonStyles.xaml"
            ];

            foreach (string rel in dictNames)
            {
                var uri = new Uri($"pack://application:,,,/QuizEngine;component/{rel}", UriKind.Absolute);
                if (!merged.Any(d => d.Source != null && d.Source.OriginalString.Equals(uri.OriginalString, StringComparison.OrdinalIgnoreCase)))
                {
                    merged.Add(new ResourceDictionary { Source = uri });
                }
            }
        }

        private static void PumpDispatcher(Dispatcher dispatcher)
        {
            var frame = new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }), null);
            Dispatcher.PushFrame(frame);
        }

        [Fact]
        public void WpfEndToEnd_HostAndStreamWindows_ZeroDataBindingErrorsAcrossAllViewsDrawersAndPhases()
        {
            Exception? staException = null;
            List<string> capturedBindingErrors = [];

            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

                PresentationTraceSources.Refresh();
                var listener = new BindingErrorCaptureListener();
                var source = PresentationTraceSources.DataBindingSource;
                var prevLevel = source.Switch.Level;
                source.Switch.Level = SourceLevels.Warning;
                source.Listeners.Add(listener);

                // Selbst-Kalibrierung: Beweist, dass der WPF DataBindingSource-Listener echte Binding-Fehler abfängt!
                var probeTb = new System.Windows.Controls.TextBlock { DataContext = new object() };
                probeTb.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding("NonExistentCalibrationProperty_XYZ"));
                Assert.True(listener.Errors.Count > 0, "BindingErrorCaptureListener muss echte WPF-Binding-Fehler erfassen.");
                listener.Clear();

                HostWindow? hostWindow = null;
                StreamWindow? streamWindow = null;
                MainHostViewModel? vm = null;
                var prevLang = LocalizationService.Instance.CurrentLanguage;

                try
                {
                    EnsureWpfApplicationAndResources();

                    vm = new MainHostViewModel(
                        updateService: null,
                        dialogService: new SilentDialogService(),
                        buzzerServer: null,
                        buzzerTunnel: null,
                        uiDispatcher: new WpfUiDispatcher(dispatcher));

                    hostWindow = new HostWindow
                    {
                        DataContext = vm,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -20000,
                        Top = -20000,
                        Width = 1440,
                        Height = 860,
                        ShowInTaskbar = false,
                        ShowActivated = false
                    };
                    streamWindow = new StreamWindow
                    {
                        DataContext = vm.StreamVM,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -20000,
                        Top = -20000,
                        Width = 1280,
                        Height = 720,
                        ShowInTaskbar = false,
                        ShowActivated = false
                    };

                    hostWindow.Show();
                    streamWindow.Show();
                    PumpDispatcher(dispatcher);

                    // 1. Alle 3 Ebenen (Format -> Design-Studio -> Board)
                    vm.ActiveStage = 0;
                    PumpDispatcher(dispatcher);

                    vm.ActiveStage = 1;
                    PumpDispatcher(dispatcher);
                    for (int sec = 0; sec <= 3; sec++)
                    {
                        vm.DesignStudio.ActiveToolSection = sec;
                        PumpDispatcher(dispatcher);
                    }
                    for (int prev = 0; prev <= 2; prev++)
                    {
                        vm.DesignStudio.PreviewTab = prev;
                        PumpDispatcher(dispatcher);
                    }

                    vm.ActiveStage = 2;
                    PumpDispatcher(dispatcher);

                    // 2. Demo-Quiz laden + alle U4 Editor-Ansichten (Board, Tabelle, Medien) + Filter + Inspector-Tabs
                    Assert.True(vm.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow));
                    PumpDispatcher(dispatcher);

                    vm.BoardEditor.TileInspectorTab = 0;
                    PumpDispatcher(dispatcher);
                    vm.BoardEditor.TileInspectorTab = 1;
                    PumpDispatcher(dispatcher);

                    vm.BoardEditor.WorkspaceViewMode = EditorWorkspaceViewMode.Table;
                    PumpDispatcher(dispatcher);
                    vm.BoardEditor.EditorFilterQuery = "a";
                    PumpDispatcher(dispatcher);
                    vm.BoardEditor.EditorFilterMode = EditorTileFilterMode.MultipleChoice;
                    PumpDispatcher(dispatcher);
                    vm.BoardEditor.ClearEditorFilterCommand.Execute(null);
                    PumpDispatcher(dispatcher);

                    vm.BoardEditor.WorkspaceViewMode = EditorWorkspaceViewMode.MediaLibrary;
                    PumpDispatcher(dispatcher);
                    vm.BoardEditor.WorkspaceViewMode = EditorWorkspaceViewMode.Board;
                    PumpDispatcher(dispatcher);

                    // 3. Alle 6 Overlay-Drawers öffnen & durchschalten
                    StudioOverlayDrawer[] drawers =
                    [
                        StudioOverlayDrawer.FileMenu,
                        StudioOverlayDrawer.BoardSetup,
                        StudioOverlayDrawer.AudioShow,
                        StudioOverlayDrawer.ShortcutsHelp,
                        StudioOverlayDrawer.QuizCheck,
                        StudioOverlayDrawer.CommandPalette
                    ];
                    vm.RunQuizCheck();
                    foreach (var d in drawers)
                    {
                        if (d == StudioOverlayDrawer.CommandPalette) vm.OpenCommandPalette();
                        else vm.ActiveOverlayDrawer = d;
                        PumpDispatcher(dispatcher);
                    }
                    vm.ActiveOverlayDrawer = StudioOverlayDrawer.None;
                    PumpDispatcher(dispatcher);

                    // 4. U6 Onboarding (Schritte 0 -> 1 -> 2 -> Fertig) & U9 UI-Skalierung (90 -> 110 -> 125 -> 100 %)
                    vm.Shell.ReopenOnboarding();
                    PumpDispatcher(dispatcher);
                    vm.Shell.NextOnboardingStepCommand.Execute(null);
                    PumpDispatcher(dispatcher);
                    vm.Shell.NextOnboardingStepCommand.Execute(null);
                    PumpDispatcher(dispatcher);
                    vm.Shell.FinishOnboardingCommand.Execute(null);
                    PumpDispatcher(dispatcher);

                    foreach (int scale in ScaleSequence)
                    {
                        vm.Shell.UiScalePercent = scale;
                        PumpDispatcher(dispatcher);
                    }

                    // 5. U11 Live-Sprachwechsel DE -> EN -> DE
                    vm.ToggleLanguage();
                    PumpDispatcher(dispatcher);
                    vm.ToggleLanguage();
                    PumpDispatcher(dispatcher);

                    // 6. Komplette Live-Show auf HostWindow + StreamWindow (Setup -> Board -> MC-Frage -> Lock-In -> Steal -> Richtig -> Reveal -> Intermission -> Board)
                    vm.EnableAnswerSteal = true;
                    vm.EnableGlobalBuzzer = true;
                    vm.Live.StartGame(skipPreStartCheck: true);
                    PumpDispatcher(dispatcher);
                    Assert.Equal(GamePhase.Board, vm.Phase);

                    var mcTile = vm.Package.AllTiles.First(t => t.HasMultipleChoiceOptions);
                    vm.Live.OpenQuestionTile(mcTile);
                    PumpDispatcher(dispatcher);
                    Assert.Equal(GamePhase.Question, vm.Phase);

                    // Falsche Option wählen & ausgrauen -> Steal-Runde aktiv!
                    int initialTeamId = vm.CurrentTeam!.Id;
                    int wrongIdx = (mcTile.CorrectOptionIndex + 1) % 4;
                    Assert.True(vm.SelectMultipleChoiceOption(wrongIdx));
                    PumpDispatcher(dispatcher);
                    vm.Live.EvaluateAnswer(false);
                    PumpDispatcher(dispatcher);
                    Assert.True(vm.IsStealRoundActive);

                    // Ein anderes (nicht gesperrtes) Team buzzert (via Serial-Protokoll / LiveShow) und löst richtig auf!
                    var stealTeam = vm.Teams.First(t => t.Id != initialTeamId);
                    Assert.True(vm.Live.LiveShow.TryRegisterBuzz(stealTeam.Id, "LiveTest", "Serial", Stopwatch.GetTimestamp()));
                    PumpDispatcher(dispatcher);
                    Assert.True(vm.SelectMultipleChoiceOption(mcTile.CorrectOptionIndex));
                    PumpDispatcher(dispatcher);
                    vm.Live.EvaluateAnswer(true);
                    PumpDispatcher(dispatcher);
                    Assert.Equal(GamePhase.Reveal, vm.Phase);

                    // Show-Pause (Intermission) auf StreamWindow ein- und ausschalten
                    vm.IsIntermissionActive = true;
                    PumpDispatcher(dispatcher);
                    vm.IsIntermissionActive = false;
                    PumpDispatcher(dispatcher);

                    vm.Live.ReturnToBoardCommand.Execute(null);
                    PumpDispatcher(dispatcher);
                    Assert.Equal(GamePhase.Board, vm.Phase);

                    // Alle übrigen Kacheln als gespielt markieren -> Finale-Podium (GamePhase.Finished + Konfetti!) prüfen
                    foreach (var t in vm.Package.AllTiles.Where(t => t.State != TileState.Played).ToList())
                    {
                        vm.Live.ToggleTilePlayedStateCommand.Execute(t);
                    }
                    // Letzte Kachel regulär ausspielen, um GamePhase.Finished sauber auszulösen
                    var lastTile = vm.Package.AllTiles.Last();
                    vm.Live.ToggleTilePlayedStateCommand.Execute(lastTile);
                    vm.Live.OpenQuestionTile(lastTile);
                    PumpDispatcher(dispatcher);
                    vm.Live.EvaluateAnswer(true);
                    PumpDispatcher(dispatcher);
                    vm.Live.ReturnToBoardCommand.Execute(null);
                    PumpDispatcher(dispatcher);
                    Assert.Equal(GamePhase.Finished, vm.Phase);

                    // Auch Show-Mix-Demo (inkl. Schätz-/Sortier-/Hot-Seat-Fragen) auf Binding-Fehler prüfen
                    vm.Live.BackToSetup();
                    Assert.True(vm.LoadDemoQuiz(DemoQuizPreset.MixedStudioShow));
                    PumpDispatcher(dispatcher);

                    // StudioDialogWindow XAML-Lade-Check (offscreen, ohne blockierendes ShowDialog)
                    var dlgWin = new StudioDialogWindow("Audit-Test", "Prüfung", MessageBoxButton.YesNoCancel, MessageBoxImage.Information)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = -20000,
                        Top = -20000,
                        ShowInTaskbar = false,
                        ShowActivated = false
                    };
                    dlgWin.Show();
                    PumpDispatcher(dispatcher);
                    dlgWin.Close();
                    PumpDispatcher(dispatcher);

                    capturedBindingErrors.AddRange(listener.Errors);
                }
                catch (Exception ex)
                {
                    staException = ex;
                }
                finally
                {
                    LocalizationService.Instance.CurrentLanguage = prevLang;
                    try { streamWindow?.Close(); } catch { /* ignore */ }
                    try { hostWindow?.Close(); } catch { /* ignore */ }
                    try
                    {
                        if (Application.Current != null && Application.Current.Dispatcher.CheckAccess())
                            Application.Current.MainWindow = null;
                    }
                    catch { /* ignore */ }
                    try { vm?.Dispose(); } catch { /* ignore */ }
                    try { PumpDispatcher(dispatcher); } catch { /* ignore */ }

                    source.Listeners.Remove(listener);
                    source.Switch.Level = prevLevel;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "WPF STA End-to-End Audit hat das Timeout überschritten.");

            if (staException != null)
                throw new InvalidOperationException($"Unerwartete Ausnahme im WPF STA End-to-End Audit: {staException}", staException);

            Assert.True(
                capturedBindingErrors.Count == 0,
                $"WPF DataBinding-Fehler erkannt ({capturedBindingErrors.Count}):\n" +
                string.Join("\n", capturedBindingErrors.Distinct().Take(25)));
        }

        [Fact]
        public async Task LiveNetworkStack_WebBuzzerAndRemoteApi_EnforceSecurityAndControlShowEndToEnd()
        {
            using var vm = new MainHostViewModel(
                updateService: null,
                dialogService: new SilentDialogService(),
                buzzerServer: null,
                buzzerTunnel: null,
                uiDispatcher: ImmediateUiDispatcher.Instance);

            vm.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow);
            vm.EnableGlobalBuzzer = true;
            vm.Live.StartGame(skipPreStartCheck: true);
            vm.Live.OpenQuestionTile(vm.Package.AllTiles.First());

            // 1. Live Web-Buzzer-Server starten und über echte HTTP-Requests prüfen
            vm.BuzzerHub.ToggleServer();
            Assert.True(vm.IsBuzzerServerRunning);

            // 2. Live Remote-API starten (falls noch nicht aktiv)
            if (!vm.Platform.IsRemoteApiRunning)
                vm.Platform.ToggleRemoteApi();
            Assert.True(vm.Platform.IsRemoteApiRunning);

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

            try
            {
                string buzzerBase = vm.BuzzerLanUrl.TrimEnd('/');

                // HTML + externes JS + CSP-Header prüfen
                using var homeResp = await http.GetAsync(new Uri($"{buzzerBase}/"));
                Assert.Equal(HttpStatusCode.OK, homeResp.StatusCode);
                Assert.True(homeResp.Headers.Contains("Content-Security-Policy"));

                using var jsResp = await http.GetAsync(new Uri($"{buzzerBase}/app.js"));
                Assert.Equal(HttpStatusCode.OK, jsResp.StatusCode);

                // Join liefert X-Buzzer-Token; ohne/mit falschem Token -> 403 Forbidden (S3 Anti-Cheat)
                const string clientId = "e2e-client-1";
                using var joinContent = new StringContent(
                    JsonSerializer.Serialize(new { clientId, teamId = vm.Teams[0].Id, playerName = "E2E-Spieler" }),
                    Encoding.UTF8,
                    "application/json");
                using var joinResp = await http.PostAsync(new Uri($"{buzzerBase}/api/join"), joinContent);
                Assert.Equal(HttpStatusCode.OK, joinResp.StatusCode);
                string token = joinResp.Headers.GetValues("X-Buzzer-Token").First();
                Assert.False(string.IsNullOrWhiteSpace(token));

                using var spoofContent = new StringContent(
                    JsonSerializer.Serialize(new { clientId, teamId = vm.Teams[0].Id, playerName = "Spoofer", sessionToken = "invalid-token" }),
                    Encoding.UTF8,
                    "application/json");
                using var spoofResp = await http.PostAsync(new Uri($"{buzzerBase}/api/buzz"), spoofContent);
                Assert.Equal(HttpStatusCode.Forbidden, spoofResp.StatusCode);

                // Team-Spoofing mit gültigem Token aber fremder Team-ID -> ebenfalls 403 Forbidden!
                using var teamSpoofContent = new StringContent(
                    JsonSerializer.Serialize(new { clientId, teamId = vm.Teams[1].Id, playerName = "E2E-Spieler", sessionToken = token }),
                    Encoding.UTF8,
                    "application/json");
                using var teamSpoofResp = await http.PostAsync(new Uri($"{buzzerBase}/api/buzz"), teamSpoofContent);
                Assert.Equal(HttpStatusCode.Forbidden, teamSpoofResp.StatusCode);

                // Gültiger Buzz wird angenommen und verriegelt den Live-Buzzer!
                using var validBuzz = new StringContent(
                    JsonSerializer.Serialize(new { clientId, teamId = vm.Teams[0].Id, playerName = "E2E-Spieler", sessionToken = token }),
                    Encoding.UTF8,
                    "application/json");
                using var buzzResp = await http.PostAsync(new Uri($"{buzzerBase}/api/buzz"), validBuzz);
                Assert.Equal(HttpStatusCode.OK, buzzResp.StatusCode);
                Assert.True(vm.HasBuzzerWinner);

                // Remote-API: Ohne Token -> 401 Unauthorized; mit gültigem Token -> Status + Aktion "correct" löst Frage auf!
                string remoteBase = vm.Platform.RemoteApiUrl.TrimEnd('/');
                using var unauthResp = await http.GetAsync(new Uri($"{remoteBase}/api/status"));
                Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

                using var authStatusReq = new HttpRequestMessage(HttpMethod.Get, $"{remoteBase}/api/status");
                authStatusReq.Headers.Add("X-QuizEngine-Token", vm.Platform.RemoteApiToken);
                using var authStatusResp = await http.SendAsync(authStatusReq);
                Assert.Equal(HttpStatusCode.OK, authStatusResp.StatusCode);

                using var correctReq = new HttpRequestMessage(HttpMethod.Post, $"{remoteBase}/api/action/correct");
                correctReq.Headers.Add("X-QuizEngine-Token", vm.Platform.RemoteApiToken);
                using var correctResp = await http.SendAsync(correctReq);
                Assert.Equal(HttpStatusCode.OK, correctResp.StatusCode);
                Assert.Equal(GamePhase.Reveal, vm.Phase);
            }
            finally
            {
                if (vm.BuzzerHub.IsServerRunning) vm.BuzzerHub.ToggleServer();
                if (vm.Platform.IsRemoteApiRunning) vm.Platform.ToggleRemoteApi();
            }
        }
    }
}
