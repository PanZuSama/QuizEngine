// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.QuestionKinds;
using QuizEngine.Services;
using QuizEngine.Services.Buzzer;
using QuizEngine.Services.Video;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für v2.5.0 (Komfort) & v3.0.0 (Plattform: Plugins, Hardware-Buzzer, Remote-API, OBS v5, Themes, WCAG, DE/EN, Video-Backend)
    public partial class V25AndV30PlatformTests
    {
        [GeneratedRegex(@"\{loc:Loc\s+([^\}\s]+)\}")]
        private static partial Regex XamlLocKeyRegex();
        // ===== U3: EDITOR-UNDO & REDO =====

        [Fact]
        public void EditorHistoryService_UndoRedo_RestoresSnapshotsAndClearsRedoOnNewAction()
        {
            var history = new EditorHistoryService(maxEntries: 10);
            var pkg = new QuizPackage { Title = "Start" };
            pkg.ResizeBoard(2, 2);
            var tile = pkg.Categories[0].Questions[0];
            tile.AnswerTitle = "Original";

            history.RecordSnapshot("Titel ändern", pkg, tile.Id);
            pkg.Title = "Geändert";
            tile.AnswerTitle = "Neu";

            Assert.True(history.CanUndo);
            Assert.False(history.CanRedo);
            Assert.Equal("Titel ändern", history.NextUndoLabel);

            var undone = history.Undo(pkg, tile.Id);
            Assert.NotNull(undone);
            Assert.Equal("Start", undone.Value.Package.Title);
            Assert.Equal("Original", undone.Value.Package.Categories[0].Questions[0].AnswerTitle);
            Assert.Equal(tile.Id, undone.Value.SelectedTileId);
            Assert.False(history.CanUndo);
            Assert.True(history.CanRedo);

            var redone = history.Redo(undone.Value.Package, undone.Value.SelectedTileId);
            Assert.NotNull(redone);
            Assert.Equal("Geändert", redone.Value.Package.Title);
            Assert.Equal("Neu", redone.Value.Package.Categories[0].Questions[0].AnswerTitle);
            Assert.True(history.CanUndo);
            Assert.False(history.CanRedo);

            // Neue Aktion leert den Redo-Stack
            var undoneAgain = history.Undo(redone.Value.Package, tile.Id);
            Assert.True(history.CanRedo);
            history.RecordSnapshot("Neue Bearbeitung", undoneAgain!.Value.Package, tile.Id);
            Assert.False(history.CanRedo);
        }

        [Fact]
        public void MainHostViewModel_EditorUndoRedoAndDuplicateTile_WorksEndToEnd()
        {
            string settingsPath = UserSettingsService.SettingsFilePath;
            byte[]? originalSettings = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;

            try
            {
                using var vm = new MainHostViewModel();
                Assert.True(vm.IsEditorMode);
                Assert.False(vm.CanUndo);
                Assert.False(vm.CanRedo);

                var src = vm.Package.Categories[0].Questions[0];
                src.QuestionPromptText = "Hauptstadt von Japan?";
                src.AnswerTitle = "Tokio";
                vm.SelectedTile = src;

                // U4: Kachel in nächste freie Kachel derselben Kategorie duplizieren
                Assert.True(vm.DuplicateTileCommand.CanExecute(src));
                vm.DuplicateTileCommand.Execute(src);

                var duplicated = vm.Package.Categories[0].Questions[1];
                Assert.Equal("Tokio", duplicated.AnswerTitle);
                Assert.Equal("Hauptstadt von Japan?", duplicated.QuestionPromptText);
                Assert.Same(duplicated, vm.SelectedTile);
                Assert.True(vm.CanUndo);

                // U3: Editor-Undo macht Duplizieren rückgängig
                vm.UndoCommand.Execute(null);
                Assert.Equal(string.Empty, vm.Package.Categories[0].Questions[1].AnswerTitle);
                Assert.True(vm.CanRedo);

                // U3: Editor-Redo stellt Duplikat wieder her
                vm.RedoCommand.Execute(null);
                Assert.Equal("Tokio", vm.Package.Categories[0].Questions[1].AnswerTitle);
            }
            finally
            {
                RestoreSettingsFile(settingsPath, originalSettings);
            }
        }

        // ===== U5: BEFEHLSPALETTE (STRG+K) =====

        [Fact]
        public void CommandPaletteViewModel_FiltersNavigatesAndExecutes()
        {
            bool closed = false;
            string executed = string.Empty;

            var items = new List<CommandPaletteItem>
            {
                new() { Title = "Schnell speichern", Category = "Datei", Shortcut = "Strg+S", Keywords = "save", Execute = () => executed = "save" },
                new() { Title = "Quiz-Check ausführen", Category = "Prüfung", Keywords = "check media", Execute = () => executed = "check" },
                new() { Title = "Versteckt", Category = "Test", CanExecute = () => false, Execute = () => executed = "hidden" }
            };

            var palette = new CommandPaletteViewModel(() => items, () => closed = true);
            palette.RefreshAndReset();

            Assert.Equal(2, palette.FilteredItems.Count);
            Assert.Equal(0, palette.SelectedIndex);

            palette.MoveSelection(+1);
            Assert.Equal(1, palette.SelectedIndex);
            palette.MoveSelection(+1); // Wraparound
            Assert.Equal(0, palette.SelectedIndex);

            palette.SearchQuery = "check media";
            Assert.Single(palette.FilteredItems);
            Assert.Equal("Quiz-Check ausführen", palette.FilteredItems[0].Title);

            Assert.True(palette.ExecuteSelected());
            Assert.True(closed);
            Assert.Equal("check", executed);
        }

        // ===== U6: DEMO-QUIZZE =====

        [Theory]
        [InlineData(DemoQuizPreset.ClassicTriviaShow)]
        [InlineData(DemoQuizPreset.MixedStudioShow)]
        public void DemoQuizFactory_PlayableDemos_PassStructuredQuizCheckWithZeroIssues(DemoQuizPreset preset)
        {
            var (pkg, teams) = DemoQuizFactory.CreateDemo(preset);
            var storage = new QuizStorageService();
            var issues = storage.RunStructuredQuizCheck(pkg);

            Assert.Empty(issues);
            Assert.True(teams.Count >= 3);
            Assert.Equal(4, pkg.Categories.Count);
            Assert.Equal(16, pkg.AllTiles.Count());
        }

        [Fact]
        public void DemoQuizFactory_AudioVideoStarterTemplate_HasFiveByFourBoard()
        {
            var (pkg, teams) = DemoQuizFactory.CreateDemo(DemoQuizPreset.AudioVideoStarterTemplate);

            Assert.Equal(QuizFormat.AudioVideo, pkg.Format);
            Assert.Equal(5, pkg.Categories.Count);
            Assert.Equal(20, pkg.AllTiles.Count());
            Assert.True(teams.Count >= 3);
        }

        // ===== E2: FRAGETYP-PLUGINS & E7 SCHEMA v2 -> v3 MIGRATION =====

        [Fact]
        public void QuestionKindRegistry_EvaluatesEstimationOrderingAndHotSeatCleanly()
        {
            // Schätzfrage inkl. Gleichstand
            var guesses = new Dictionary<int, double>
            {
                [1] = 95,
                [2] = 105,
                [3] = 120
            };
            var ranked = QuestionKindRegistry.EvaluateEstimationGuesses(100, guesses);
            Assert.Equal(3, ranked.Count);
            Assert.Equal(1, ranked[0].Rank);
            Assert.Equal(1, ranked[1].Rank); // Gleichstand bei Abstand 5!
            Assert.Equal(3, ranked[2].Rank);

            // Sortierfrage: deterministisch gemischt & ungleich Lösung
            var orderTile = new QuestionTile
            {
                Kind = QuestionKind.Ordering,
                OrderingItemsRaw = "Mondlandung\nMauerfall\nEuro-Einführung\nErstes iPhone"
            };
            var items = QuestionKindRegistry.ParseOrderingItems(orderTile.OrderingItemsRaw);
            Assert.Equal(4, items.Count);
            var shuffled = QuestionKindRegistry.GetShuffledOrderingItems(items, orderTile.Id);
            Assert.Equal(4, shuffled.Count);
            Assert.False(items.SequenceEqual(shuffled));
            Assert.Contains("→", orderTile.QuestionKindSolutionSummary, StringComparison.Ordinal);

            // Hot-Seat
            var hotSeat = new QuestionTile { Kind = QuestionKind.HotSeat, AnswerTimerSeconds = 45, AnswerTitle = "Hauptstädte" };
            Assert.Contains("45", hotSeat.QuestionKindStreamInstruction, StringComparison.Ordinal);
            Assert.Equal("🔥 HOT-SEAT", hotSeat.QuestionKindBadge);
        }

        [Fact]
        public void QuizPackageMigrator_V2ToV3_SyncsMultipleChoiceKindAndBumpsSchemaVersion()
        {
            var pkg = new QuizPackage { SchemaVersion = 2 };
            pkg.ResizeBoard(1, 2);
            var mcTile = pkg.Categories[0].Questions[0];
            mcTile.OptionA = "Berlin";
            mcTile.OptionB = "Rom";
            mcTile.IsMultipleChoice = true;
            // Simuliere älteren v2-Zustand wo Kind noch Standard war
            mcTile.Kind = QuestionKind.Standard;
            mcTile.IsMultipleChoice = true;

            var result = QuizPackageMigrator.MigrateToCurrent(pkg, sourceVersion: 2);

            Assert.True(result.WasMigrated);
            Assert.Equal(QuizPackage.CurrentSchemaVersion, pkg.SchemaVersion);
            Assert.Equal(3, pkg.SchemaVersion);
            Assert.Equal(QuestionKind.MultipleChoice, mcTile.Kind);
        }

        // ===== E3: HARDWARE-BUZZER-ABSTRAKTION =====

        private sealed class FakeBuzzerSource : IBuzzerSource
        {
            public string Name => "MockUSB";
            public bool IsActive { get; private set; }
            public event Action<int, string, long>? BuzzTriggered;
            public bool Start(out string errorMessage) { errorMessage = string.Empty; IsActive = true; return true; }
            public void Stop() => IsActive = false;
            public void Trigger(int teamId, string label, long ticks) => BuzzTriggered?.Invoke(teamId, label, ticks);
            public void Dispose() => Stop();
        }

        [Fact]
        public void BuzzerSourceManager_AggregatesEventsAndManagesLifecycle()
        {
            using var manager = new BuzzerSourceManager();
            var fake = new FakeBuzzerSource();
            manager.RegisterSource(fake);

            int receivedTeam = 0;
            string receivedSource = string.Empty;
            string receivedLabel = string.Empty;
            manager.BuzzReceived += (teamId, label, srcName, _) =>
            {
                receivedTeam = teamId;
                receivedLabel = label;
                receivedSource = srcName;
            };

            manager.StartAll();
            Assert.True(fake.IsActive);

            fake.Trigger(2, "Pad-B", 123456L);
            Assert.Equal(2, receivedTeam);
            Assert.Equal("Pad-B", receivedLabel);
            Assert.Equal("MockUSB", receivedSource);

            manager.StopAll();
            Assert.False(fake.IsActive);
        }

        // ===== E4: LOKALE STREAM-DECK / COMPANION REMOTE-API =====

        [Fact]
        public async Task RemoteControlApiServer_EnforcesTokenAuthAndDispatchesActions()
        {
            using var server = new RemoteControlApiServer();
            string lastAction = string.Empty;

            server.Configure(
                statusProvider: () => new { ok = true, phase = "Board" },
                actionHandler: act =>
                {
                    lastAction = act;
                    return act == "intermission-toggle"
                        ? (true, "OK")
                        : (false, "Unknown");
                },
                existingToken: "unit-test-secret-token-1234");

            Assert.True(server.Start(0, out string err), err);

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

            // 1. Health ohne Token -> 200
            var healthResp = await http.GetAsync(new Uri($"{server.BaseUrl}/api/health"));
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

            // 2. Status ohne Token -> 401
            var unauthResp = await http.GetAsync(new Uri($"{server.BaseUrl}/api/status"));
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

            // 3. Status mit X-QuizEngine-Token -> 200
            using var statusReq = new HttpRequestMessage(HttpMethod.Get, new Uri($"{server.BaseUrl}/api/status"));
            statusReq.Headers.Add("X-QuizEngine-Token", server.ApiToken);
            var authResp = await http.SendAsync(statusReq);
            Assert.Equal(HttpStatusCode.OK, authResp.StatusCode);
            string statusBody = await authResp.Content.ReadAsStringAsync();
            Assert.Contains("\"phase\":\"Board\"", statusBody, StringComparison.Ordinal);

            // 4. Action per Bearer-Token -> 200
            using var actReq = new HttpRequestMessage(HttpMethod.Post, new Uri($"{server.BaseUrl}/api/action/intermission-toggle"));
            actReq.Headers.Add("Authorization", $"Bearer {server.ApiToken}");
            var actResp = await http.SendAsync(actReq);
            Assert.Equal(HttpStatusCode.OK, actResp.StatusCode);
            Assert.Equal("intermission-toggle", lastAction);

            // 5. Unbekannte Aktion -> 400
            using var badReq = new HttpRequestMessage(HttpMethod.Post, new Uri($"{server.BaseUrl}/api/action/does-not-exist"));
            badReq.Headers.Add("X-QuizEngine-Token", server.ApiToken);
            var badResp = await http.SendAsync(badReq);
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
        }

        // ===== E5: OBS STUDIO WEBSOCKET v5 AUTH & PAYLOADS =====

        [Fact]
        public void ObsWebSocketService_ComputesV5Sha256AuthAndSceneRouting()
        {
            string pw = "supersecretpassword";
            string salt = "salt123";
            string challenge = "challenge456";

            byte[] expectedSecret = SHA256.HashData(Encoding.UTF8.GetBytes(pw + salt));
            string expectedAuth = Convert.ToBase64String(
                SHA256.HashData(Encoding.UTF8.GetBytes(Convert.ToBase64String(expectedSecret) + challenge)));

            Assert.Equal(expectedAuth, ObsWebSocketService.ComputeAuthResponse(pw, salt, challenge));

            string identify = ObsWebSocketService.BuildIdentifyPayload(expectedAuth);
            Assert.Contains("\"op\":1", identify, StringComparison.Ordinal);
            Assert.Contains("\"rpcVersion\":1", identify, StringComparison.Ordinal);
            Assert.Contains(expectedAuth, identify, StringComparison.Ordinal);

            string switchScene = ObsWebSocketService.BuildSetProgramScenePayload("Quiz-Frage", "req-42");
            Assert.Contains("\"SetCurrentProgramScene\"", switchScene, StringComparison.Ordinal);
            Assert.Contains("\"Quiz-Frage\"", switchScene, StringComparison.Ordinal);

            var obsSettings = new ObsSettings
            {
                BoardScene = "Scene-Board",
                QuestionScene = "Scene-Question",
                IntermissionScene = "Scene-Pause"
            };
            Assert.Equal("Scene-Board", obsSettings.GetSceneForPhase(GamePhase.Board, isIntermission: false));
            Assert.Equal("Scene-Pause", obsSettings.GetSceneForPhase(GamePhase.Question, isIntermission: true));
        }

        // ===== E6: THEME-PAKETE (.qetheme) =====

        [Fact]
        public void ThemePackageService_ExportImportRoundTrip_AndFallbackForMissingImage()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineThemeTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var design = new QuizDesignSettings
                {
                    PresetName = "Aurora Gala",
                    BackgroundMode = BackgroundMode.Image,
                    BgImagePath = Path.Combine(tempDir, "does_not_exist.png"),
                    PrimaryAccentHex = "#FACC15",
                    SecondaryAccentHex = "#EC4899",
                    StreamSponsorText = "Powered by PanZuSama",
                    UseChromaKeyBackground = true,
                    IntermissionHeadline = "KURZE PAUSE"
                };

                string themeFile = Path.Combine(tempDir, "aurora.qetheme");
                ThemePackageService.ExportTheme(design, themeFile, "Aurora Gala", "PanZuSama");

                var loaded = ThemePackageService.ImportTheme(themeFile);
                Assert.Equal("Aurora Gala", loaded.Name);
                Assert.Equal("#FACC15", loaded.Design.PrimaryAccentHex);
                Assert.Equal("Powered by PanZuSama", loaded.Design.StreamSponsorText);
                Assert.True(loaded.Design.UseChromaKeyBackground);
                Assert.Equal("KURZE PAUSE", loaded.Design.IntermissionHeadline);
                // Fehlendes Hintergrundbild fällt sauber auf Verlauf zurück!
                Assert.Equal(BackgroundMode.LinearGradient, loaded.Design.BackgroundMode);
                Assert.Equal(string.Empty, loaded.Design.BgImagePath);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* cleanup */ }
            }
        }

        // ===== E8, U9 & U11: VIDEO-BACKEND, WCAG-KONTRAST & DE/EN-LOKALISIERUNG =====

        [Fact]
        public void VideoBackendRegistry_LocalizationAndWcagContrast_WorkAsExpected()
        {
            // E8: VideoBackendRegistry
            Assert.Equal("wpf-mediaelement", VideoBackendRegistry.ActiveBackend.Id);
            try
            {
                VideoBackendRegistry.RegisterBackend(new VideoBackendCapabilities(
                    "libvlc-test", "LibVLC Test Backend", true, [".mp4", ".mkv", ".webm"], "Test"));
                Assert.True(VideoBackendRegistry.SelectBackend("libvlc-test"));
                Assert.Equal("libvlc-test", VideoBackendRegistry.ActiveBackend.Id);
                Assert.True(VideoBackendRegistry.ActiveBackend.SupportsCustomAudioOutputDevice);
            }
            finally
            {
                VideoBackendRegistry.SelectBackend("wpf-mediaelement");
            }

            // U9: WCAG 2.1 Kontrastverhältnis
            Assert.Equal(21.0, ColorPaletteHelper.ComputeContrastRatio(Colors.White, Colors.Black), precision: 2);
            Assert.Equal(1.0, ColorPaletteHelper.ComputeContrastRatio(Colors.Black, Colors.Black), precision: 2);
            Assert.True(ColorPaletteHelper.IsWcagAaReadable(Color.FromRgb(248, 250, 252), Color.FromRgb(17, 25, 44)));
            Assert.False(ColorPaletteHelper.IsWcagAaReadable(Color.FromRgb(30, 35, 50), Color.FromRgb(17, 25, 44)));

            // U11: Live DE/EN Lokalisierung
            var l10n = LocalizationService.Instance;
            var prevLang = l10n.CurrentLanguage;
            bool raisedIndexerChanged = false;
            void Handler(object? s, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == "Item[]") raisedIndexerChanged = true;
            }

            try
            {
                l10n.SetLanguageCode("de-DE");
                l10n.PropertyChanged += Handler;
                l10n.SetLanguageCode("en-US");
                Assert.True(raisedIndexerChanged);
                Assert.Equal("② Design Studio", l10n["Stage.Design"]);

                l10n.SetLanguageCode("de-DE");
                Assert.Equal("② Design-Studio", l10n["Stage.Design"]);
            }
            finally
            {
                l10n.PropertyChanged -= Handler;
                l10n.CurrentLanguage = prevLang;
            }
        }

        [Fact]
        public void Localization_AllXamlLocKeysExistAndLiveSwitchRefreshesAllViewModels()
        {
            // 1. Alle {loc:Loc ...}-Schlüssel in sämtlichen XAML-Dateien automatisch gegen LocalizationService prüfen!
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "QuizEngine"));
            Assert.True(Directory.Exists(repoRoot), $"QuizEngine-Ordner nicht gefunden: {repoRoot}");

            var regex = XamlLocKeyRegex();
            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string xamlFile in Directory.GetFiles(repoRoot, "*.xaml", SearchOption.AllDirectories))
            {
                if (xamlFile.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    continue;
                string content = File.ReadAllText(xamlFile);
                foreach (System.Text.RegularExpressions.Match m in regex.Matches(content))
                {
                    usedKeys.Add(m.Groups[1].Value.Trim());
                }
            }

            Assert.True(usedKeys.Count >= 180, $"Erwartet >= 180 lokalisierte XAML-Schlüssel, gefunden: {usedKeys.Count}");

            var l10n = LocalizationService.Instance;
            var prevLang = l10n.CurrentLanguage;
            string settingsPath = UserSettingsService.SettingsFilePath;
            byte[]? originalSettings = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;

            try
            {
                foreach (string key in usedKeys)
                {
                    l10n.CurrentLanguage = AppLanguage.German;
                    string de = l10n[key];
                    l10n.CurrentLanguage = AppLanguage.English;
                    string en = l10n[key];

                    Assert.NotEqual(key, de);
                    Assert.NotEqual(key, en);
                    Assert.False(string.IsNullOrWhiteSpace(de), $"Leerer DE-Text für '{key}'");
                    Assert.False(string.IsNullOrWhiteSpace(en), $"Leerer EN-Text für '{key}'");
                }

                // 2. Live-Umschaltung prüft alle ViewModels, Presets, Teams, Readiness & StreamVM durchgängig
                l10n.CurrentLanguage = AppLanguage.German;
                using var vm = new MainHostViewModel();
                Assert.Contains("bereit", vm.ReadinessPillLabel, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Kategorien", vm.TotalQuestionsInfo, StringComparison.Ordinal);
                Assert.Contains("Pkt", vm.Teams[0].ScoreLabel, StringComparison.Ordinal);
                Assert.Contains("Unvollständig", vm.Package.Categories[0].Questions[0].EvaluateReadiness(vm.SelectedFormat).TooltipText, StringComparison.Ordinal);

                vm.ToggleLanguageCommand.Execute(null);
                Assert.Equal(AppLanguage.English, l10n.CurrentLanguage);
                Assert.Contains("ready", vm.ReadinessPillLabel, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Categories", vm.TotalQuestionsInfo, StringComparison.Ordinal);
                Assert.Contains("pts", vm.Teams[0].ScoreLabel, StringComparison.Ordinal);
                Assert.Contains("Incomplete", vm.Package.Categories[0].Questions[0].EvaluateReadiness(vm.SelectedFormat).TooltipText, StringComparison.Ordinal);
                Assert.Equal("Modern late-night studio design", vm.DesignStudio.DesignPresets[0].Subtitle);
                Assert.Contains("Audio Test", vm.AudioTestButtonLabel, StringComparison.Ordinal);
                Assert.Contains("Show Break", vm.IntermissionButtonLabel, StringComparison.Ordinal);
                Assert.Contains("Start Web Buzzer", vm.BuzzerHub.ServerButtonLabel, StringComparison.Ordinal);
                Assert.Contains("Start Remote API", vm.Platform.RemoteApiButtonLabel, StringComparison.Ordinal);
                Assert.Contains("Check for Updates", vm.Updater.CheckUpdatesMenuLabel, StringComparison.Ordinal);
                Assert.Contains("Contrast", vm.DesignStudio.TextContrastRatioLabel, StringComparison.Ordinal);
                Assert.Contains("Played:", vm.StreamVM.ProgressText, StringComparison.Ordinal);
                Assert.Contains("STARTING SOON", vm.StreamVM.LobbyBadgeText, StringComparison.Ordinal);
                Assert.Contains("POINTS", vm.StreamVM.ActiveQuestionPointsBadge, StringComparison.Ordinal);
                Assert.Contains("if wrong", vm.StreamVM.ActiveQuestionPenaltyBadge, StringComparison.Ordinal);
                Assert.Equal("WE'LL BE RIGHT BACK", vm.StreamVM.IntermissionHeadline);

                // Zurück auf Deutsch
                vm.ToggleLanguageCommand.Execute(null);
                Assert.Equal(AppLanguage.German, l10n.CurrentLanguage);
                Assert.Contains("bereit", vm.ReadinessPillLabel, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Kategorien", vm.TotalQuestionsInfo, StringComparison.Ordinal);
                Assert.Contains("Pkt", vm.Teams[0].ScoreLabel, StringComparison.Ordinal);
                Assert.Equal("Modernes Late-Night-Audio-Design", vm.DesignStudio.DesignPresets[0].Subtitle);
                Assert.Equal("GLEICH GEHT'S WEITER", vm.StreamVM.IntermissionHeadline);
            }
            finally
            {
                l10n.CurrentLanguage = prevLang;
                RestoreSettingsFile(settingsPath, originalSettings);
            }
        }

        private static void RestoreSettingsFile(string path, byte[]? originalBytes)
        {
            try
            {
                if (originalBytes != null) File.WriteAllBytes(path, originalBytes);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best-effort Restore
            }
        }
    }
}
