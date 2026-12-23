// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using QuizEngine.Converters;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für Meilenstein v2.3.0 – Performance & UX (L2, L3, L4, L6, U1/K6, U2, U10)
    public class V23PerformanceAndUxTests
    {
        // ===== L3: MEDIA-INDEX TTL-CACHE =====

        [Fact]
        public void MediaIndex_CachesFileExistenceAndInvalidatesOnDemandOrQuizCheck()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineMediaIndex_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string mediaFile = Path.Combine(tempDir, "audio.mp3");
                File.WriteAllText(mediaFile, "dummy");
                MediaIndex.InvalidateAll();

                Assert.True(MediaIndex.Exists(mediaFile));

                // Datei löschen -> Cache liefert innerhalb der TTL weiterhin true (kein erneuter Festplatten-/OneDrive-Zugriff!)
                File.Delete(mediaFile);
                Assert.True(MediaIndex.Exists(mediaFile));

                // Gezieltes Invalidieren liest sofort frisch von der Platte
                MediaIndex.Invalidate(mediaFile);
                Assert.False(MediaIndex.Exists(mediaFile));

                // MarkKnownExists setzt den Cache sofort auf true
                File.WriteAllText(mediaFile, "recreated");
                MediaIndex.MarkKnownExists(mediaFile);
                Assert.True(MediaIndex.Exists(mediaFile));

                // Expliziter Quiz-Check invalidiert den Cache und erkennt gelöschte Dateien sofort
                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(1, 1);
                pkg.Format = QuizFormat.AudioVideo;
                pkg.Categories[0].Questions[0].AudioFilePath = mediaFile;
                pkg.Categories[0].Questions[0].AnswerTitle = "Song";
                File.Delete(mediaFile);

                var issues = storage.RunStructuredQuizCheck(pkg);
                Assert.Single(issues);
                Assert.Contains("nicht gefunden", issues[0].Summary);
            }
            finally
            {
                MediaIndex.InvalidateAll();
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        // ===== L4: BUZZER PUSH-DIFFING =====

        [Fact]
        public void BuzzerWebServer_TryUpdateState_SkipsBroadcastWhenSerializedStateIsUnchanged()
        {
            using var server = new BuzzerWebServer();

            static BuzzerPublicState BuildState(bool armed, int score) => new()
            {
                ShowTitle = "Diff Test",
                Phase = "Question",
                CategoryTitle = "Musik",
                ActivePoints = 200,
                IsArmed = armed,
                Teams =
                [
                    new BuzzerTeamDto { Id = 1, Name = "Alpha", ColorHex = "#38BDF8", Score = score }
                ]
            };

            Assert.True(server.TryUpdateState(BuildState(armed: true, score: 100)));
            Assert.Equal(1, server.BroadcastCount);

            // Identischer Zustand -> kein redundanter Broadcast!
            Assert.False(server.TryUpdateState(BuildState(armed: true, score: 100)));
            Assert.Equal(1, server.BroadcastCount);

            // Echte Zustandsänderung -> Broadcast wird ausgelöst
            Assert.True(server.TryUpdateState(BuildState(armed: false, score: 300)));
            Assert.Equal(2, server.BroadcastCount);
        }

        // ===== L6: ZERO-ALLOCATION BRUSH-, GRADIENT- & FONT-CACHING =====

        [Fact]
        public void ColorPaletteHelper_AndFontConverter_ReturnCachedFrozenInstances()
        {
            var c1 = ColorPaletteHelper.ParseHex("#38BDF8", Colors.Black);
            var c2 = ColorPaletteHelper.ParseHex("#38bdf8", Colors.Black);
            Assert.Equal(c1, c2);

            var b1 = ColorPaletteHelper.FreezeBrush(c1);
            var b2 = ColorPaletteHelper.FreezeBrush(c2);
            Assert.True(b1.IsFrozen);
            Assert.Same(b1, b2);

            var g1 = ColorPaletteHelper.FreezeGradient(Colors.Red, Colors.Blue, 1, 0);
            var g2 = ColorPaletteHelper.FreezeGradient(Colors.Red, Colors.Blue, 1, 0);
            Assert.True(g1.IsFrozen);
            Assert.Same(g1, g2);

            var a1 = ColorPaletteHelper.FreezeAngleGradient(Colors.Cyan, Colors.Magenta, 135);
            var a2 = ColorPaletteHelper.FreezeAngleGradient(Colors.Cyan, Colors.Magenta, 135);
            Assert.True(a1.IsFrozen);
            Assert.Same(a1, a2);

            var r1 = ColorPaletteHelper.FreezeRadialGradient(Colors.White, Colors.Transparent, 0.5, 0.5, 0.5, 0.5);
            var r2 = ColorPaletteHelper.FreezeRadialGradient(Colors.White, Colors.Transparent, 0.5, 0.5, 0.5, 0.5);
            Assert.True(r1.IsFrozen);
            Assert.Same(r1, r2);

            var fontConv = new StringToFontFamilyConverter();
            var f1 = fontConv.Convert("Segoe UI", typeof(FontFamily), null!, CultureInfo.InvariantCulture);
            var f2 = fontConv.Convert("segoe ui", typeof(FontFamily), null!, CultureInfo.InvariantCulture);
            Assert.Same(f1, f2);
        }

        // ===== L2: SYNCALL PERFORMANCE (< 5 MS AUF 10×10 BOARD) =====

        [Fact]
        public void MainHostViewModel_SyncAll_StaysUnderFiveMillisecondsOnFull10x10Board()
        {
            using var vm = new MainHostViewModel();
            vm.CategoryCount = 10;
            vm.QuestionsPerCategory = 10;
            Assert.Equal(100, vm.TotalTilesCount);

            // Warmup (JIT + MediaIndex)
            vm.SyncAll();

            double bestMs = double.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                vm.SyncAll();
                if (vm.LastSyncAllDurationMs < bestMs)
                    bestMs = vm.LastSyncAllDurationMs;
            }

            Assert.True(bestMs < 5.0, $"SyncAll dauerte mindestens {bestMs:0.00} ms (Ziel: < 5 ms).");
        }

        // ===== U1 (K6): NICHT-BLOCKIERENDE TOASTS MIT RÜCKGÄNGIG =====

        [Fact]
        public void MainHostViewModel_ToastNotification_AndTileClearUndo_WorkWithoutModalDialogs()
        {
            using var vm = new MainHostViewModel();
            Assert.False(vm.HasActiveToast);

            bool actionExecuted = false;
            vm.ShowToast("Test-Hinweis", ToastKind.Info, "Aktion", () => actionExecuted = true);
            Assert.True(vm.HasActiveToast);
            Assert.NotNull(vm.ActiveToast);
            Assert.True(vm.ActiveToast!.HasAction);

            vm.InvokeToastActionCommand.Execute(null);
            Assert.True(actionExecuted);
            Assert.False(vm.HasActiveToast);

            // Kachel leeren darf NICHT modal blockieren und muss per Toast „↩ Rückgängig“ vollständig wiederherstellbar sein!
            var tile = vm.Package.Categories[0].Questions[0];
            vm.SelectedTile = tile;
            tile.QuestionPromptText = "Wie heißt die Hauptstadt von Japan?";
            tile.AnswerTitle = "Tokio";
            tile.AnswerSubtitle = "Insel Honshu";
            tile.IsDoublePoints = true;

            vm.ClearSelectedTileCommand.Execute(null);
            Assert.Equal(string.Empty, tile.QuestionPromptText);
            Assert.Equal(string.Empty, tile.AnswerTitle);
            Assert.False(tile.IsDoublePoints);
            Assert.True(vm.HasActiveToast);
            Assert.Equal("↩ Rückgängig", vm.ActiveToast!.ActionLabel);

            vm.InvokeToastActionCommand.Execute(null);
            Assert.Equal("Wie heißt die Hauptstadt von Japan?", tile.QuestionPromptText);
            Assert.Equal("Tokio", tile.AnswerTitle);
            Assert.Equal("Insel Honshu", tile.AnswerSubtitle);
            Assert.True(tile.IsDoublePoints);
            Assert.False(vm.HasActiveToast);
        }

        // ===== U2: KLICKBARER QUIZ-CHECK MIT SPRUNG ZUR KACHEL & DESIGN-STUDIO =====

        [Fact]
        public void MainHostViewModel_QuizCheckDrawer_ListsStructuredIssuesAndJumpsToTileAndCorrectTab()
        {
            using var vm = new MainHostViewModel();
            vm.SelectedFormat = QuizFormat.TextClassic;
            vm.CategoryCount = 1;
            vm.QuestionsPerCategory = 2;

            var tileMissingPrompt = vm.Package.Categories[0].Questions[0];
            tileMissingPrompt.QuestionPromptText = string.Empty;
            tileMissingPrompt.AnswerTitle = "Antwort 1";

            var tileMissingAnswer = vm.Package.Categories[0].Questions[1];
            tileMissingAnswer.QuestionPromptText = "Frage 2?";
            tileMissingAnswer.AnswerTitle = string.Empty;

            vm.Package.Design.BgImagePath = @"C:\NichtVorhanden\missing_bg_xyz.png";

            vm.RunQuizCheckCommand.Execute(null);

            Assert.True(vm.IsQuizCheckDrawerOpen);
            Assert.True(vm.HasQuizCheckIssues);
            Assert.Equal(3, vm.QuizCheckIssues.Count);

            var bgIssue = vm.QuizCheckIssues.First(i => i.IsBackgroundIssue);
            var promptIssue = vm.QuizCheckIssues.First(i => ReferenceEquals(i.Tile, tileMissingPrompt));
            var answerIssue = vm.QuizCheckIssues.First(i => ReferenceEquals(i.Tile, tileMissingAnswer));

            Assert.False(promptIssue.FocusSolutionTab);
            Assert.True(answerIssue.FocusSolutionTab);

            // Sprung zur Kachel mit fehlender Lösung -> Stage 2, Inspector offen, Tab 1 (Lösung & Regeln)
            vm.JumpToQuizCheckIssueCommand.Execute(answerIssue);
            Assert.False(vm.IsQuizCheckDrawerOpen);
            Assert.Equal(2, vm.ActiveStage);
            Assert.Same(tileMissingAnswer, vm.SelectedTile);
            Assert.True(vm.IsTileInspectorOpen);
            Assert.Equal(1, vm.TileInspectorTab);

            // Sprung zur Kachel mit fehlender Frage -> Tab 0 (Frage & Medien)
            vm.JumpToQuizCheckIssueCommand.Execute(promptIssue);
            Assert.Same(tileMissingPrompt, vm.SelectedTile);
            Assert.Equal(0, vm.TileInspectorTab);

            // Sprung zum fehlenden Hintergrundbild -> Stage 1 (Design-Studio)
            vm.JumpToQuizCheckIssueCommand.Execute(bgIssue);
            Assert.Equal(1, vm.ActiveStage);
        }

        // ===== U10: MULTI-MONITOR-SICHERE FENSTER-GEOMETRIE =====

        [Fact]
        public void WindowPlacementHelper_ValidatesVirtualScreenBounds_AndMainHostVmPersistsPlacements()
        {
            var primaryScreen = new Rect(0, 0, 1920, 1080);

            var visible = new WindowPlacementSettings { Left = 120, Top = 80, Width = 1440, Height = 900, IsMaximized = false };
            Assert.True(WindowPlacementHelper.IsPlacementVisibleOnScreen(visible, primaryScreen));

            // Abgeklemmter 2. Monitor weit außerhalb -> wird sicher abgelehnt!
            var offScreen = new WindowPlacementSettings { Left = 2400, Top = 100, Width = 1280, Height = 720 };
            Assert.False(WindowPlacementHelper.IsPlacementVisibleOnScreen(offScreen, primaryScreen));

            // Titelleiste unerreichbar über dem oberen Rand -> abgelehnt!
            var hiddenTopBar = new WindowPlacementSettings { Left = 100, Top = -300, Width = 1200, Height = 800 };
            Assert.False(WindowPlacementHelper.IsPlacementVisibleOnScreen(hiddenTopBar, primaryScreen));

            // Ungültige Maße -> abgelehnt!
            var tiny = new WindowPlacementSettings { Left = 50, Top = 50, Width = 100, Height = 100 };
            Assert.False(WindowPlacementHelper.IsPlacementVisibleOnScreen(tiny, primaryScreen));

            string settingsPath = UserSettingsService.SettingsFilePath;
            bool hadSettingsFile = File.Exists(settingsPath);
            byte[]? originalSettingsBytes = hadSettingsFile ? File.ReadAllBytes(settingsPath) : null;
            using var vm = new MainHostViewModel();
            try
            {
                var hostPl = new WindowPlacementSettings { Left = 80, Top = 60, Width = 1400, Height = 860, IsMaximized = true };
                var streamPl = new WindowPlacementSettings { Left = 200, Top = 120, Width = 1280, Height = 720, IsMaximized = false };
                vm.SaveHostWindowPlacement(hostPl);
                vm.SaveStreamWindowPlacement(streamPl);

                Assert.Equal(1400, vm.GetHostWindowPlacement()?.Width);
                Assert.True(vm.GetHostWindowPlacement()?.IsMaximized);
                Assert.Equal(1280, vm.GetStreamWindowPlacement()?.Width);
            }
            finally
            {
                if (hadSettingsFile && originalSettingsBytes != null)
                    File.WriteAllBytes(settingsPath, originalSettingsBytes);
                else if (!hadSettingsFile && File.Exists(settingsPath))
                    try { File.Delete(settingsPath); } catch { }
            }
        }
    }
}
