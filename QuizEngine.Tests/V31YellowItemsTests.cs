// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.Services.Buzzer;
using QuizEngine.Services.Video;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    public sealed class V31YellowItemsTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "QuizEngine.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return dir!.FullName;
        }

        private sealed class FakeInteractiveDialogService : IDialogService
        {
            public bool HasInteractiveWindow { get; set; } = true;
            public MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information) => MessageBoxResult.OK;
            public string? ShowOpenFileDialog(FileDialogOptions options) => null;
            public string? ShowSaveFileDialog(FileDialogOptions options) => null;
            public bool TryCopyToClipboard(string text, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenUrl(string url, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenFolder(string folderPath, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryStartProcess(string filePath, string arguments, out string errorMessage) { errorMessage = string.Empty; return true; }
            public void ShutdownApplication() { }
        }

        // ===== B4 / E8: ROUTED VIDEO-AUDIO BACKEND =====
        [Fact]
        public void RoutedVideoAudioBackend_IsRegisteredAndSwitchesStreamRouting()
        {
            string prev = VideoBackendRegistry.ActiveBackendId;
            try
            {
                var backends = VideoBackendRegistry.AvailableBackends;
                Assert.Contains(backends, b => b.Id == "wpf-mediaelement" && !b.SupportsCustomAudioOutputDevice);
                Assert.Contains(backends, b => b.Id == RoutedVideoAudioBackend.BackendId && b.SupportsCustomAudioOutputDevice);

                var streamVm = new StreamViewModel();
                Assert.True(VideoBackendRegistry.SelectBackend("wpf-mediaelement"));
                Assert.False(streamVm.UseRoutedVideoAudio);

                Assert.True(VideoBackendRegistry.SelectBackend(RoutedVideoAudioBackend.BackendId));
                streamVm.RefreshVideoBackendRouting();
                Assert.True(streamVm.UseRoutedVideoAudio);

                using var backend = new RoutedVideoAudioBackend();
                Assert.True(backend.Capabilities.SupportsCustomAudioOutputDevice);
                // Fehlende Datei wird fehlertolerant ohne Absturz behandelt
                backend.Load("Z:\\does_not_exist_quizengine.mp4", 1.0, 5.0, 0.7, false, outputDeviceNumber: -1);
                Assert.False(backend.HasLoadedAudioTrack);
                Assert.False(backend.IsPlaying);
                backend.SetVolume(0.5);
                backend.SetMuted(true);
                backend.Play();
                backend.Pause();
                backend.Seek(2.0);
                backend.Stop();
            }
            finally
            {
                VideoBackendRegistry.SelectBackend(prev);
            }
        }

        // ===== E3: SERIAL / ARDUINO BUZZER SOURCE =====
        [Theory]
        [InlineData("BUZZ:1", 0, "")]
        [InlineData("BUZZ:2:Max", 1, "Max")]
        [InlineData("team:3:Lisa", 2, "Lisa")]
        [InlineData("BTN:4", 3, "")]
        [InlineData("B2", 1, "")]
        [InlineData("T5", 4, "")]
        [InlineData("3", 2, "")]
        public void SerialBuzzerSource_ParsesValidArduinoLines(string rawLine, int expectedIndex, string expectedPlayer)
        {
            bool ok = SerialBuzzerSource.TryParseBuzzLine(rawLine, out int idx, out string label);
            Assert.True(ok);
            Assert.Equal(expectedIndex, idx);
            Assert.Equal(expectedPlayer, label);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("BUZZ:0")]
        [InlineData("BUZZ:99")]
        [InlineData("HELLO WORLD")]
        [InlineData("X9")]
        public void SerialBuzzerSource_RejectsInvalidLines(string rawLine)
        {
            Assert.False(SerialBuzzerSource.TryParseBuzzLine(rawLine, out _, out _));
        }

        [Fact]
        public void SerialBuzzerSource_DispatchesIntoBuzzerSourceManager()
        {
            using var mgr = new BuzzerSourceManager();
            using var serial = new SerialBuzzerSource(idx => idx == 1 ? 42 : null, "COM9", 115200);
            mgr.RegisterSource(serial);

            int receivedTeam = -1;
            string receivedLabel = string.Empty;
            string receivedSource = string.Empty;
            mgr.BuzzReceived += (teamId, label, src, _) =>
            {
                receivedTeam = teamId;
                receivedLabel = label;
                receivedSource = src;
            };

            Assert.True(serial.ProcessIncomingLine("BUZZ:2:Arduino-Spieler"));
            Assert.Equal(42, receivedTeam);
            Assert.Equal("Arduino-Spieler", receivedLabel);
            Assert.Equal("Serial (COM9)", receivedSource);
            Assert.False(serial.ProcessIncomingLine("BUZZ:1")); // nicht gemappt
        }

        // ===== E6: COMMUNITY THEME GALLERY =====
        [Fact]
        public void CommunityThemes_AllShippedThemePackagesImportCleanly()
        {
            string themesDir = Path.Combine(FindRepoRoot(), "themes");
            Assert.True(Directory.Exists(themesDir), "themes/-Ordner muss existieren.");

            var themeFiles = Directory.GetFiles(themesDir, "*.qetheme");
            Assert.True(themeFiles.Length >= 4, $"Mindestens 4 Community-Themes erwartet, gefunden: {themeFiles.Length}");

            foreach (string file in themeFiles)
            {
                var imported = ThemePackageService.ImportTheme(file);
                Assert.False(string.IsNullOrWhiteSpace(imported.Name));
                Assert.NotNull(imported.Design);
                Assert.False(string.IsNullOrWhiteSpace(imported.Design.PrimaryAccentHex));
                Assert.False(string.IsNullOrWhiteSpace(imported.Design.BgColor1Hex));
            }
        }

        // ===== E7: NATIVE XLSX ROUND-TRIP & JSON SCHEMA v3 =====
        [Fact]
        public void XlsxQuizService_ExportsAndReimportsQuizWithMultipleChoiceAndTimers()
        {
            var pkg = new QuizPackage
            {
                Title = "Excel Roundtrip & <Test>",
                Format = QuizFormat.TextClassic,
                HasBonusCategory = false
            };
            var cat1 = new QuizCategory { Title = "Wissenschaft & Technik" };
            cat1.Questions.Add(new QuestionTile
            {
                Points = 100,
                QuestionPromptText = "Welches Element hat das Symbol H?",
                IsMultipleChoice = true,
                OptionA = "Helium",
                OptionB = "Wasserstoff",
                OptionC = "Quecksilber",
                OptionD = "Holmium",
                CorrectOptionIndex = 1,
                AnswerTitle = "Wasserstoff",
                AnswerSubtitle = "Ordnungszahl 1",
                AnswerTimerSeconds = 25
            });
            cat1.Questions.Add(new QuestionTile
            {
                Points = 200,
                QuestionPromptText = "Wie viele Planeten hat unser Sonnensystem?",
                AnswerTitle = "8",
                AnswerSubtitle = "Seit 2006 ohne Pluto",
                AnswerTimerSeconds = 15
            });
            pkg.Categories.Add(cat1);

            string tempXlsx = Path.Combine(Path.GetTempPath(), $"qe_test_{Guid.NewGuid():N}.xlsx");
            try
            {
                XlsxQuizService.ExportPackageToXlsx(pkg, tempXlsx);
                Assert.True(File.Exists(tempXlsx));
                Assert.True(new FileInfo(tempXlsx).Length > 500);

                var imported = XlsxQuizService.ImportPackageFromXlsx(tempXlsx);
                Assert.Single(imported.Categories);
                Assert.Equal("Wissenschaft & Technik", imported.Categories[0].Title);
                Assert.Equal(2, imported.Categories[0].Questions.Count);

                var q1 = imported.Categories[0].Questions[0];
                Assert.Equal(100, q1.Points);
                Assert.Equal("Welches Element hat das Symbol H?", q1.QuestionPromptText);
                Assert.True(q1.IsMultipleChoice);
                Assert.Equal("Wasserstoff", q1.OptionB);
                Assert.Equal(1, q1.CorrectOptionIndex);
                Assert.Equal("Wasserstoff", q1.AnswerTitle);
                Assert.Equal("Ordnungszahl 1", q1.AnswerSubtitle);
                Assert.Equal(25, q1.AnswerTimerSeconds);

                var q2 = imported.Categories[0].Questions[1];
                Assert.Equal(200, q2.Points);
                Assert.False(q2.IsMultipleChoice);
                Assert.Equal("8", q2.AnswerTitle);
                Assert.Equal(15, q2.AnswerTimerSeconds);
            }
            finally
            {
                if (File.Exists(tempXlsx)) File.Delete(tempXlsx);
            }
        }

        [Fact]
        public void QuizSchemaExporter_GeneratesValidDraft202012SchemaAndDocsFileExists()
        {
            string generated = QuizSchemaExporter.BuildQuizPackageSchemaJson();
            using var doc = JsonDocument.Parse(generated);
            Assert.Equal("https://json-schema.org/draft/2020-12/schema", doc.RootElement.GetProperty("$schema").GetString());
            Assert.Equal(QuizPackage.CurrentSchemaVersion, doc.RootElement.GetProperty("properties").GetProperty("SchemaVersion").GetProperty("default").GetInt32());

            string docsSchemaPath = Path.Combine(FindRepoRoot(), "docs", "quiz.schema.json");
            Assert.True(File.Exists(docsSchemaPath), "docs/quiz.schema.json muss im Repository vorliegen.");
            using var fileDoc = JsonDocument.Parse(File.ReadAllText(docsSchemaPath));
            Assert.Equal("object", fileDoc.RootElement.GetProperty("type").GetString());
        }

        // ===== U4: EDITOR FILTER, BULK ACTIONS & MEDIA LIBRARY =====
        [Fact]
        public void BoardEditor_FilterBulkActionsAndMediaLibrary_WorkWithUndo()
        {
            using var vm = new MainHostViewModel(
                updateService: null,
                dialogService: new FakeInteractiveDialogService { HasInteractiveWindow = false },
                buzzerServer: null,
                buzzerTunnel: null,
                uiDispatcher: ImmediateUiDispatcher.Instance);

            vm.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow);
            var editor = vm.BoardEditor;

            int total = editor.TotalTilesCount;
            Assert.True(total > 0);
            editor.RefreshEditorWorkspace();
            Assert.Equal(total, editor.FilteredTableRows.Count);

            // Filter: Sonderfragen
            var firstTile = vm.Package.AllTiles.First();
            firstTile.IsSpecialQuestion = true;
            editor.EditorFilterMode = EditorTileFilterMode.Special;
            Assert.Contains(editor.FilteredTableRows, r => ReferenceEquals(r.Tile, firstTile));
            Assert.Contains(vm.Package.AllTiles, t => t.IsEditorFilteredOut);

            // Im Live-Modus werden alle Kacheln wieder unverblendet angezeigt
            vm.IsEditorMode = false;
            Assert.All(vm.Package.AllTiles, t => Assert.False(t.IsEditorFilteredOut));
            vm.IsEditorMode = true;

            // Filter zurücksetzen & Bulk-Timer testen + Undo
            editor.ClearEditorFilterCommand.Execute(null);
            Assert.Equal(total, editor.FilteredTableRows.Count);

            editor.FilteredTableRows[0].IsSelectedForBulk = true;
            editor.FilteredTableRows[1].IsSelectedForBulk = true;
            editor.BulkTimerSeconds = 45;
            Assert.Equal(2, editor.ApplyBulkTimer());
            Assert.Equal(45, editor.FilteredTableRows[0].Tile.AnswerTimerSeconds);
            Assert.Equal(45, editor.FilteredTableRows[1].Tile.AnswerTimerSeconds);
            Assert.True(editor.EditorUndo());

            // Medien-Bibliothek: dedupliziert & 1-Klick-Zuweisung
            string fakeMp3 = Path.Combine(Path.GetTempPath(), "demo_track.mp3");
            vm.Package.Categories[0].Questions[0].AudioFilePath = fakeMp3;
            vm.Package.Categories[0].Questions[1].AudioFilePath = fakeMp3;
            editor.RebuildMediaLibrary();
            var entry = Assert.Single(editor.MediaLibraryItems, m => m.FilePath == fakeMp3);
            Assert.Equal(2, entry.UsageCount);

            editor.SelectedTile = vm.Package.Categories[0].Questions[2];
            Assert.True(editor.AssignMediaFromLibrary(entry, asReveal: false));
            Assert.Equal(fakeMp3, editor.SelectedTile.AudioFilePath);
        }

        // ===== U6 (ONBOARDING) & U9 (UI SCALE) =====
        [Fact]
        public void ShellExperience_OnboardingAndUiScale_BehaveAndClampCleanly()
        {
            var settingsSvc = new UserSettingsService();
            var settings = new UserAppSettings { HasCompletedOnboarding = false, UiScalePercent = 100 };

            // Headless: Onboarding öffnet sich nicht automatisch
            var headlessShell = new ShellExperienceViewModel(
                settingsSvc, settings,
                new FakeInteractiveDialogService { HasInteractiveWindow = false },
                ImmediateUiDispatcher.Instance,
                _ => { }, () => { }, () => { }, () => { });
            Assert.False(headlessShell.IsOnboardingVisible);

            // Interaktiver Erststart: Onboarding öffnet sich automatisch und durchläuft 3 Schritte
            var interactiveShell = new ShellExperienceViewModel(
                settingsSvc, settings,
                new FakeInteractiveDialogService { HasInteractiveWindow = true },
                ImmediateUiDispatcher.Instance,
                _ => { }, () => { }, () => { }, () => { });
            Assert.True(interactiveShell.IsOnboardingVisible);
            Assert.True(interactiveShell.IsOnboardingStep0);

            interactiveShell.NextOnboardingStepCommand.Execute(null);
            Assert.True(interactiveShell.IsOnboardingStep1);
            interactiveShell.NextOnboardingStepCommand.Execute(null);
            Assert.True(interactiveShell.IsOnboardingStep2);
            interactiveShell.NextOnboardingStepCommand.Execute(null);
            Assert.False(interactiveShell.IsOnboardingVisible);
            Assert.True(settings.HasCompletedOnboarding);

            interactiveShell.ReopenOnboardingCommand.Execute(null);
            Assert.True(interactiveShell.IsOnboardingVisible);
            Assert.True(interactiveShell.IsOnboardingStep0);

            // U9: UI Scale Clamping & Stepping
            Assert.Equal(90, ShellExperienceViewModel.ClampUiScale(50));
            Assert.Equal(100, ShellExperienceViewModel.ClampUiScale(100));
            Assert.Equal(110, ShellExperienceViewModel.ClampUiScale(112));
            Assert.Equal(125, ShellExperienceViewModel.ClampUiScale(200));

            interactiveShell.StepUiScale(+1);
            Assert.Equal(110, interactiveShell.UiScalePercent);
            Assert.Equal(1.10, interactiveShell.UiScaleFactor, 3);
            interactiveShell.StepUiScale(+1);
            Assert.Equal(125, interactiveShell.UiScalePercent);
            interactiveShell.ResetUiScale();
            Assert.Equal(100, interactiveShell.UiScalePercent);
        }

        // ===== W4: BOARDSTAGEVIEW MODULARISIERUNG =====
        [Fact]
        public void W4_BoardStageView_IsSplitIntoDedicatedControls()
        {
            string controlsDir = Path.Combine(FindRepoRoot(), "QuizEngine", "Views", "Controls");
            string boardXaml = Path.Combine(controlsDir, "BoardStageView.xaml");
            Assert.True(File.Exists(Path.Combine(controlsDir, "TileInspectorPanel.xaml")));
            Assert.True(File.Exists(Path.Combine(controlsDir, "LiveActionDockPanel.xaml")));
            Assert.True(File.Exists(Path.Combine(controlsDir, "EditorTableAndMediaView.xaml")));

            int boardLines = File.ReadAllLines(boardXaml).Length;
            Assert.True(boardLines < 700, $"BoardStageView.xaml sollte nach dem Split < 700 Zeilen haben (aktuell: {boardLines}).");
        }
    }
}
