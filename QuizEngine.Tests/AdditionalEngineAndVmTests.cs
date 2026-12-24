// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using QuizEngine.Converters;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.ViewModels;
using QuizEngine.Views;
using Xunit;

namespace QuizEngine.Tests
{
    public class AdditionalEngineAndVmTests
    {
        private static List<Team> CreateFourTeams() => new()
        {
            new Team { Id = 1, Name = "Rot", ColorHex = "#F43F5E" },
            new Team { Id = 2, Name = "Blau", ColorHex = "#38BDF8" },
            new Team { Id = 3, Name = "Grün", ColorHex = "#22C55E" },
            new Team { Id = 4, Name = "Gold", ColorHex = "#F59E0B" }
        };

        // ===== 1. STREAM VIEWMODEL =====

        [Fact]
        public void StreamViewModel_SyncFromEngine_DiffChecksCollectionsWithoutClearingUnchangedItems()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 2);
            var teams = CreateFourTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, 0);

            var svm = new StreamViewModel();
            svm.SyncFromEngine(engine);

            int catResetCount = 0;
            int teamResetCount = 0;
            svm.Categories.CollectionChanged += (_, _) => catResetCount++;
            svm.Teams.CollectionChanged += (_, _) => teamResetCount++;

            // Zweiter Sync ohne Strukturänderung darf die Collections nicht neu aufbauen
            svm.SyncFromEngine(engine);

            Assert.Equal(0, catResetCount);
            Assert.Equal(0, teamResetCount);
        }

        [Fact]
        public void StreamViewModel_MultipleChoice_MasksCorrectIndexInQuestionAndRevealsInReveal()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 1);
            var tile = pkg.Categories[0].Questions[0];
            tile.QuestionPromptText = "Hauptstadt?";
            tile.IsMultipleChoice = true;
            tile.OptionA = "Berlin";
            tile.OptionB = "Wien";
            tile.OptionC = "Bern";
            tile.OptionD = "Prag";
            tile.CorrectOptionIndex = 2;
            tile.AnswerTitle = "Bern";

            var engine = new GameEngine();
            engine.StartNewGame(pkg, CreateFourTeams(), 0);
            engine.OpenQuestion(tile);

            var svm = new StreamViewModel();
            svm.SyncFromEngine(engine);

            Assert.True(svm.ActiveHasMultipleChoice);
            Assert.Equal(-1, svm.ActiveCorrectOptionIndex); // Spoilerfrei in Frage-Phase!

            engine.EvaluateAnswer(true);
            svm.SyncFromEngine(engine);

            Assert.Equal(2, svm.ActiveCorrectOptionIndex); // Sichtbar in Auflösungs-Phase!
        }

        [Fact]
        public void StreamViewModel_AnswerTimer_ProgressCriticalAndFormattingWork()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 1);
            var engine = new GameEngine();
            engine.StartNewGame(pkg, CreateFourTeams(), 0);
            engine.OpenQuestion(pkg.Categories[0].Questions[0]);

            var svm = new StreamViewModel();
            svm.SyncFromEngine(engine);
            svm.AnswerTimerTotalSeconds = 20;
            svm.AnswerTimerRemainingSeconds = 10;

            Assert.True(svm.IsAnswerTimerVisible);
            Assert.False(svm.IsAnswerTimerCritical);
            Assert.Equal(50.0, svm.AnswerTimerProgressPercent, precision: 3);
            Assert.Equal("10s", svm.AnswerTimerFormatted);

            svm.AnswerTimerRemainingSeconds = 4;
            Assert.True(svm.IsAnswerTimerCritical);
            Assert.Equal("04s", svm.AnswerTimerFormatted);
        }

        [Fact]
        public void StreamViewModel_UpdateVisualizer_AppliesFftBandsAndClampsSmoothly()
        {
            var svm = new StreamViewModel();
            Assert.Equal(AudioEngine.SpectrumBandCount, svm.VisualizerBars.Count);

            var loudBands = Enumerable.Repeat(1.0f, AudioEngine.SpectrumBandCount).ToArray();
            svm.UpdateVisualizer(0.95f, loudBands);
            Assert.All(svm.VisualizerBars, bar => Assert.InRange(bar.Height, 10.0, 165.0));
            Assert.True(svm.VisualizerBars[0].Height > 80.0);

            // Stille senkt Balken sanft wieder ab
            for (int i = 0; i < 15; i++) svm.UpdateVisualizer(0f, null);
            Assert.All(svm.VisualizerBars, bar => Assert.True(bar.Height < 15.0));
        }

        [Fact]
        public void StreamViewModel_BuildRanking_PopulatesTop3PodiumAndRemainingList()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(1, 1);
            pkg.HasBonusCategory = false;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);
            var teams = CreateFourTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, 0);

            teams[0].Score = 100;
            teams[1].Score = 500;
            teams[2].Score = 300;
            teams[3].Score = 200;

            engine.OpenQuestion(pkg.Categories[0].Questions[0]);
            engine.EvaluateAnswer(true); // Rot +100 => 200 (Gleichstand mit Gold!)
            engine.ReturnToBoard();      // Finished!

            var svm = new StreamViewModel();
            svm.SyncFromEngine(engine);

            Assert.True(svm.IsFinishedPhase);
            Assert.True(svm.HasPodium);
            Assert.Equal("Blau", svm.PodiumFirst!.TeamName);
            Assert.Equal("Grün", svm.PodiumSecond!.TeamName);
            Assert.Equal(3, svm.PodiumThird!.Rank);
            Assert.True(svm.HasRemainingRanking);
            Assert.Single(svm.RemainingRanking);
            Assert.Equal(3, svm.RemainingRanking[0].Rank); // Dense Ranking bei Gleichstand!
        }

        [Fact]
        public void StreamViewModel_LiveImageHints_ReduceBlurAndZoomAndResetOffsets()
        {
            var svm = new StreamViewModel
            {
                ActiveImageBlurRadius = 15,
                ActiveImageZoom = 1.4,
                ActiveImageOffsetX = 0.6,
                ActiveImageOffsetY = -0.5
            };

            svm.ReduceLiveImageBlur(7);
            Assert.Equal(8, svm.ActiveImageBlurRadius);
            Assert.Contains("Blur: 8", svm.LiveImageStatusText);

            svm.ReduceLiveImageZoom(0.45);
            Assert.Equal(1.0, svm.ActiveImageZoom);
            Assert.Equal(0.0, svm.ActiveImageOffsetX);
            Assert.Equal(0.0, svm.ActiveImageOffsetY);
        }

        // ===== 2. DESIGN STUDIO & SETTINGS =====

        [Fact]
        public void DesignStudioViewModel_RgbSlidersAndHexSyncAcrossColorSlots()
        {
            var design = new QuizDesignSettings();
            int modifiedCount = 0;
            var dsvm = new DesignStudioViewModel(() => design, _ => { }, () => modifiedCount++);

            dsvm.ActiveColorSlot = ColorSlot.Primary;
            dsvm.EditorColorR = 255;
            dsvm.EditorColorG = 128;
            dsvm.EditorColorB = 0;

            Assert.Equal("#FF8000", dsvm.EditorColorHex);
            Assert.Equal("#FF8000", design.PrimaryAccentHex);
            Assert.True(modifiedCount > 0);

            dsvm.ActiveColorSlot = ColorSlot.Secondary;
            dsvm.EditorColorHex = "#102030";
            Assert.Equal(16, dsvm.EditorColorR);
            Assert.Equal(32, dsvm.EditorColorG);
            Assert.Equal(48, dsvm.EditorColorB);
            Assert.Equal("#102030", design.SecondaryAccentHex);
        }

        [Fact]
        public void DesignStudioViewModel_PresetsAndPreviewTabsWork()
        {
            var design = new QuizDesignSettings();
            var dsvm = new DesignStudioViewModel(() => design, _ => { }, () => { });

            Assert.True(dsvm.IsPreviewBoard);
            dsvm.SetPreviewTabCommand.Execute("1");
            Assert.True(dsvm.IsPreviewQuestion);
            dsvm.SetPreviewTabCommand.Execute("2");
            Assert.True(dsvm.IsPreviewReveal);

            var tvGold = dsvm.DesignPresets.First(p => p.Id == "tvgold");
            dsvm.ApplyDesignPresetCommand.Execute(tvGold);
            Assert.Equal("TV-Show Gala", design.PresetName);
            Assert.Equal(TileVisualStyle.ClassicTvGold, design.TileStyle);
        }

        [Fact]
        public void QuizDesignSettings_CopyFrom_CopiesEveryWritableSerializableProperty()
        {
            var src = new QuizDesignSettings
            {
                PresetName = "Custom Test",
                BackgroundMode = BackgroundMode.Image,
                BgColor1Hex = "#112233",
                BgColor2Hex = "#445566",
                BgGradientAngle = 215,
                BgImagePath = @"C:\test\bg.png",
                BgImageDimOpacity = 0.72,
                ShowAmbientSpotlights = false,
                PrimaryAccentHex = "#AA11BB",
                SecondaryAccentHex = "#22CCDD",
                CardSurfaceHex = "#101820",
                CardOpacity = 0.64,
                TextPrimaryHex = "#EEEEEE",
                TilePointsColorHex = "#FFEE00",
                TileStyle = TileVisualStyle.NeonOutline,
                CategoryHeaderStyle = CategoryHeaderStyle.SolidAccent,
                HeaderStyle = HeaderVisualStyle.FloatingPills,
                FontFamilyName = "Georgia",
                TileCornerRadius = 22,
                TileFontSize = 50,
                UseCategoryColors = false
            };

            var dst = new QuizDesignSettings();
            dst.CopyFrom(src);

            var props = typeof(QuizDesignSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>() == null);

            foreach (var p in props)
            {
                Assert.Equal(p.GetValue(src), p.GetValue(dst));
            }
        }

        [Fact]
        public void UserSettingsService_AddRecentQuiz_DeduplicatesAndCapsAtSix()
        {
            var svc = new UserSettingsService();
            var settings = new UserAppSettings();

            for (int i = 1; i <= 8; i++)
            {
                svc.AddRecentQuiz(settings, $@"C:\quizzes\show_{i}.json", persist: false);
            }

            Assert.Equal(6, settings.RecentQuizFiles.Count);
            Assert.Equal(@"C:\quizzes\show_8.json", settings.RecentQuizFiles[0]);

            // Duplikat nach oben ziehen (Case-Insensitive)
            svc.AddRecentQuiz(settings, @"c:\quizzes\SHOW_5.json", persist: false);
            Assert.Equal(6, settings.RecentQuizFiles.Count);
            Assert.Equal(@"c:\quizzes\SHOW_5.json", settings.RecentQuizFiles[0]);
            Assert.Equal(1, settings.RecentQuizFiles.Count(p => p.EndsWith("show_5.json", StringComparison.OrdinalIgnoreCase)));
        }

        // ===== 3. PARSER, CONVERTER, MODELS & HELPERS =====

        [Theory]
        [InlineData("12.5", 12.5)]
        [InlineData("12,5", 12.5)]
        [InlineData("01:30", 90.0)]
        [InlineData("02:15.4", 135.4)]
        [InlineData("0:05,5", 5.5)]
        public void MediaTrimmer_TryParseFlexibleTime_ParsesValidFormats(string input, double expected)
        {
            Assert.True(MediaTrimmerWindow.TryParseFlexibleTime(input, out double result));
            Assert.Equal(expected, result, precision: 3);
        }

        [Theory]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("1:2:3")]
        [InlineData("-1:10")]
        public void MediaTrimmer_TryParseFlexibleTime_RejectsInvalidFormats(string input)
        {
            Assert.False(MediaTrimmerWindow.TryParseFlexibleTime(input, out _));
        }

        [Fact]
        public void TileFormatReadinessConverter_ReturnsCorrectIconAndTooltip()
        {
            var conv = new TileFormatReadinessConverter();
            var tile = new QuestionTile { Points = 200, QuestionPromptText = "Test?", AnswerTitle = "Antwort" };

            object iconReady = conv.Convert(new object[] { tile, QuizFormat.TextClassic }, typeof(string), "icon", CultureInfo.InvariantCulture);
            object iconMissing = conv.Convert(new object[] { tile, QuizFormat.AudioVideo }, typeof(string), "icon", CultureInfo.InvariantCulture);
            object tipMissing = conv.Convert(new object[] { tile, QuizFormat.AudioVideo }, typeof(string), "tooltip", CultureInfo.InvariantCulture);

            Assert.Equal("✔", iconReady);
            Assert.Equal("⚠", iconMissing);
            Assert.Contains("Frage-Audio/Video fehlt", tipMissing.ToString());
        }

        [Fact]
        public void MultipleChoiceOptionBrushConverter_HighlightsOnlyCorrectOptionInReveal()
        {
            var conv = new MultipleChoiceOptionBrushConverter();

            var activeBorder = (SolidColorBrush)conv.Convert(new object[] { 2, true }, typeof(Brush), "2:border", CultureInfo.InvariantCulture);
            var wrongBorder = (SolidColorBrush)conv.Convert(new object[] { 2, true }, typeof(Brush), "1:border", CultureInfo.InvariantCulture);
            var questionBorder = (SolidColorBrush)conv.Convert(new object[] { 2, false }, typeof(Brush), "2:border", CultureInfo.InvariantCulture);

            Assert.Equal(Color.FromRgb(34, 197, 94), activeBorder.Color);
            Assert.NotEqual(activeBorder.Color, wrongBorder.Color);
            Assert.Equal(wrongBorder.Color, questionBorder.Color);
        }

        [Fact]
        public void QuestionTile_SwapContent_SwapsAllContentWhileKeepingEachTilesPoints()
        {
            var a = new QuestionTile { Points = 100, QuestionPromptText = "Frage A", AnswerTitle = "Lösung A", IsMultipleChoice = true, OptionA = "Alpha" };
            var b = new QuestionTile { Points = 500, QuestionPromptText = "Frage B", AnswerTitle = "Lösung B", IsSpecialQuestion = true, IsDoublePoints = true };

            QuestionTile.SwapContent(a, b);

            Assert.Equal(100, a.Points);
            Assert.Equal(500, b.Points);
            Assert.Equal("Frage B", a.QuestionPromptText);
            Assert.Equal("Lösung B", a.AnswerTitle);
            Assert.True(a.IsDoublePoints);
            Assert.Equal("Frage A", b.QuestionPromptText);
            Assert.Equal("Lösung A", b.AnswerTitle);
            Assert.True(b.IsMultipleChoice);
            Assert.Equal("Alpha", b.OptionA);
        }

        [Fact]
        public void QuestionTile_ClearContent_ClearsDataButPreservesPointsAndId()
        {
            var tile = new QuestionTile
            {
                Points = 300,
                QuestionPromptText = "Frage",
                AnswerTitle = "Antwort",
                IsMultipleChoice = true,
                OptionA = "A",
                IsSpecialQuestion = true,
                IsDoublePoints = true,
                AnswerTimerSeconds = 45
            };
            string originalId = tile.Id;

            tile.ClearContent();

            Assert.Equal(originalId, tile.Id);
            Assert.Equal(300, tile.Points);
            Assert.Equal(string.Empty, tile.QuestionPromptText);
            Assert.Equal(string.Empty, tile.AnswerTitle);
            Assert.False(tile.IsMultipleChoice);
            Assert.False(tile.IsSpecialQuestion);
            Assert.Equal(0, tile.AnswerTimerSeconds);
        }

        [Fact]
        public void Team_ColorHexValidation_DetectsValidAndInvalidValues()
        {
            var team = new Team { Name = "Test", ColorHex = "#38BDF8" };
            Assert.True(team.IsValidColorHex);

            team.ColorHex = "not-a-color";
            Assert.False(team.IsValidColorHex);

            team.ColorHex = "#F43F5E";
            Assert.True(team.IsValidColorHex);
        }

        [Fact]
        public void GameStateSnapshot_Create_IsIsolatedFromSourceDictionaryMutations()
        {
            var scores = new Dictionary<int, int> { [1] = 100 };
            var states = new Dictionary<string, TileState> { ["q1"] = TileState.Open };

            var snap = GameStateSnapshot.Create(GamePhase.Board, 0, null, scores, states);
            scores[1] = 999;
            states["q1"] = TileState.Played;

            Assert.Equal(100, snap.TeamScores[1]);
            Assert.Equal(TileState.Open, snap.TileStates["q1"]);
        }

        [Fact]
        public void ColorPaletteHelper_CachesSameFrozenBrushInstanceAndCyclesPalette()
        {
            var b1 = ColorPaletteHelper.FreezeBrush(Color.FromRgb(12, 34, 56));
            var b2 = ColorPaletteHelper.FreezeBrush(Color.FromRgb(12, 34, 56));
            Assert.Same(b1, b2);
            Assert.True(b1.IsFrozen);

            var r1 = ColorPaletteHelper.FreezeRadialGradient(Colors.Cyan, Colors.Transparent);
            var r2 = ColorPaletteHelper.FreezeRadialGradient(Colors.Cyan, Colors.Transparent);
            Assert.Same(r1, r2);

            string next = ColorPaletteHelper.GetNextColorFromPalette("#F43F5E", ColorPaletteHelper.TeamColorPalette);
            Assert.Equal("#38BDF8", next);
        }

        // ===== 4. CSV, ZIP-SLIP & AUDIO/SFX DSP =====

        [Fact]
        public void Storage_CsvExportAndImport_RoundTripsMultipleChoiceAndTimers()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineCsv_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                pkg.HasBonusCategory = false;
                pkg.Categories[0].Title = "Wissenschaft";
                pkg.Categories[1].Title = "Film; & TV";

                var t1 = pkg.Categories[0].Questions[0];
                t1.QuestionPromptText = "Chemische Formel für Wasser?";
                t1.IsMultipleChoice = true;
                t1.OptionA = "CO2";
                t1.OptionB = "H2O";
                t1.OptionC = "O2";
                t1.OptionD = "NaCl";
                t1.CorrectOptionIndex = 1;
                t1.AnswerTitle = "H2O";
                t1.AnswerSubtitle = "Dihydrogenmonoxid";
                t1.AnswerTimerSeconds = 30;

                string csvPath = Path.Combine(tempDir, "quiz.csv");
                storage.ExportPackageToCsv(pkg, csvPath);
                Assert.True(File.Exists(csvPath));

                var imported = storage.ImportPackageFromCsv(csvPath);
                Assert.Equal(2, imported.Categories.Count);
                Assert.Equal("Film; & TV", imported.Categories[1].Title);

                var loadedT1 = imported.Categories[0].Questions[0];
                Assert.Equal("Chemische Formel für Wasser?", loadedT1.QuestionPromptText);
                Assert.True(loadedT1.IsMultipleChoice);
                Assert.Equal("H2O", loadedT1.OptionB);
                Assert.Equal(1, loadedT1.CorrectOptionIndex);
                Assert.Equal("H2O", loadedT1.AnswerTitle);
                Assert.Equal("Dihydrogenmonoxid", loadedT1.AnswerSubtitle);
                Assert.Equal(30, loadedT1.AnswerTimerSeconds);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Storage_ImportPackageFromZip_BlocksZipSlipTraversal()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineZipSlip_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string maliciousZip = Path.Combine(tempDir, "evil.zip");
                using (var archive = ZipFile.Open(maliciousZip, ZipArchiveMode.Create))
                {
                    var entry = archive.CreateEntry("../../escape.txt");
                    using var sw = new StreamWriter(entry.Open());
                    sw.Write("malicious");
                }

                var storage = new QuizStorageService();
                string targetDir = Path.Combine(tempDir, "extract");

                Assert.Throws<InvalidDataException>(() => storage.ImportPackageFromZip(maliciousZip, targetDir));
                Assert.False(Directory.Exists(targetDir)); // Aufgeräumt bei Fehler!
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Storage_ExportZip_DoesNotMutateOriginalPackageSavedTeams()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineNoMut_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 1);
                Assert.Empty(pkg.SavedTeams);

                string zipPath = Path.Combine(tempDir, "test.zip");
                storage.ExportPackageAsZip(pkg, CreateFourTeams(), zipPath);

                Assert.Empty(pkg.SavedTeams);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void AudioEngine_AutoGainAndPeakToDecibels_ReturnValidLevels()
        {
            Assert.Equal(0.0, AudioEngine.PeakToDecibels(1.0f), precision: 2);
            Assert.True(AudioEngine.PeakToDecibels(0.5f) < -5.9 && AudioEngine.PeakToDecibels(0.5f) > -6.1);

            float quietRec = AudioEngine.CalculateRecommendedVolume(0.2f);
            float loudRec = AudioEngine.CalculateRecommendedVolume(1.0f);
            Assert.Equal(1.0f, quietRec, precision: 2);
            Assert.Equal(0.78f, loudRec, precision: 2);
        }

        [Fact]
        public void SoundEffectEngine_AllEffectTypes_SynthesizeFiniteSamplesInSafeRange()
        {
            float[] buf = new float[4096];
            foreach (SoundEffectType type in Enum.GetValues<SoundEffectType>())
            {
                var provider = SoundEffectEngine.CreateEffectProvider(type, 0.8f);
                int totalRead = 0;
                int read;
                while ((read = provider.Read(buf, 0, buf.Length)) > 0)
                {
                    totalRead += read;
                    for (int i = 0; i < read; i++)
                    {
                        Assert.False(float.IsNaN(buf[i]) || float.IsInfinity(buf[i]));
                        Assert.InRange(buf[i], -0.95f, 0.95f);
                    }
                }
                Assert.True(totalRead > 1000, $"Effekt {type} lieferte zu wenige Samples.");
            }
        }

        [Fact]
        public void LiveShowController_StealExcludesFailedTeamAndOneShotBlocksReplayUntilUnlocked()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 1);
            var tile = pkg.Categories[0].Questions[0];
            tile.IsSpecialQuestion = true;
            tile.IsOneShotAudio = true;

            var teams = new ObservableCollection<Team>(CreateFourTeams());
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams.ToList(), 0);
            engine.OpenQuestion(tile);

            using var audio = new AudioEngine();
            using var sfx = new SoundEffectEngine { IsEnabled = false };
            var svm = new StreamViewModel();
            svm.SyncFromEngine(engine);

            using var live = new LiveShowController(engine, audio, sfx, svm, teams, () => pkg, _ => { }, () => { }, () => { });

            // One-Shot Sperre erst nach dem ersten Durchlauf aktiv
            Assert.False(live.IsOneShotReplayBlocked);
            live.NotifyAudioPlaybackFinishedInQuestion();
            Assert.True(live.IsOneShotReplayBlocked);

            // Host kann explizit entsperren
            live.UnlockOneShotReplay();
            Assert.False(live.IsOneShotReplayBlocked);

            // Steal-Ausschluss: Team 1 liegt falsch -> darf in EligibleStealTeams nicht auftauchen!
            engine.EvaluateAnswer(false);
            svm.SetLastAnswerResult(false, "Rot", 0);
            svm.SyncFromEngine(engine);
            live.MarkTeamFailedForSteal(teamId: 1);

            Assert.Equal(3, live.EligibleStealTeams.Count);
            Assert.DoesNotContain(live.EligibleStealTeams, t => t.Id == 1);
        }

        // ===== 5. DRAWER, ICON-RAIL, INSPECTOR & LIVE-REGIE-DOCK =====

        [Fact]
        public void DesignStudioViewModel_ToolSectionsAndDrawerToggle_WorkCorrectly()
        {
            var design = new QuizDesignSettings { BgColor1Hex = "#112233" };
            var dsvm = new DesignStudioViewModel(() => design, _ => { }, () => { });

            Assert.Equal(0, dsvm.ActiveToolSection);
            Assert.True(dsvm.IsSectionPresets);
            Assert.True(dsvm.IsToolDrawerOpen);

            // Wechsel auf Hintergrund-Sektion
            dsvm.SelectToolSectionCommand.Execute("1");
            Assert.True(dsvm.IsSectionBackground);
            Assert.False(dsvm.IsSectionPresets);
            Assert.True(dsvm.IsToolDrawerOpen);

            // Wechsel auf Farben-Sektion lädt RGB-Regler passend zum aktiven Slot
            dsvm.SelectToolSectionCommand.Execute("2");
            Assert.True(dsvm.IsSectionColors);
            Assert.Equal("#112233", dsvm.EditorColorHex);

            // Erneuter Klick auf aktive Icon-Rail-Sektion klappt den Drawer ein
            dsvm.SelectToolSectionCommand.Execute("2");
            Assert.False(dsvm.IsToolDrawerOpen);

            // Klick auf andere Sektion öffnet den Drawer direkt wieder
            dsvm.SelectToolSectionCommand.Execute("3");
            Assert.True(dsvm.IsToolDrawerOpen);
            Assert.True(dsvm.IsSectionElements);

            // Expliziter Drawer-Toggle
            dsvm.ToggleToolDrawerCommand.Execute(null);
            Assert.False(dsvm.IsToolDrawerOpen);
            dsvm.ToggleToolDrawerCommand.Execute(null);
            Assert.True(dsvm.IsToolDrawerOpen);
        }

        [Fact]
        public void MainHostViewModel_OverlayDrawers_OpenSwitchToggleAndClose()
        {
            using var vm = new MainHostViewModel();
            var events = new List<StudioOverlayDrawer>();
            vm.OverlayDrawerChanged += d => events.Add(d);

            Assert.Equal(StudioOverlayDrawer.None, vm.ActiveOverlayDrawer);
            Assert.False(vm.IsAnyOverlayDrawerOpen);

            // Datei-Drawer öffnen
            vm.OpenDrawerCommand.Execute("FileMenu");
            Assert.True(vm.IsFileMenuDrawerOpen);
            Assert.True(vm.IsAnyOverlayDrawerOpen);

            // Direkt auf Board-Setup umschalten
            vm.OpenDrawerCommand.Execute("BoardSetup");
            Assert.False(vm.IsFileMenuDrawerOpen);
            Assert.True(vm.IsBoardSetupDrawerOpen);

            // Erneuter Klick auf denselben Drawer schließt ihn
            vm.OpenDrawerCommand.Execute("BoardSetup");
            Assert.Equal(StudioOverlayDrawer.None, vm.ActiveOverlayDrawer);
            Assert.False(vm.IsAnyOverlayDrawerOpen);

            // Audio-Drawer wird beim Ebenen-Wechsel automatisch geschlossen
            vm.OpenDrawerCommand.Execute("AudioShow");
            Assert.True(vm.IsAudioShowDrawerOpen);
            vm.SelectStageCommand.Execute("2");
            Assert.Equal(2, vm.ActiveStage);
            Assert.False(vm.IsAnyOverlayDrawerOpen);

            // Explizites Schließen (z. B. via Backdrop oder Esc)
            vm.OpenDrawerCommand.Execute("FileMenu");
            vm.CloseDrawersCommand.Execute(null);
            Assert.False(vm.IsAnyOverlayDrawerOpen);
            Assert.Contains(StudioOverlayDrawer.FileMenu, events);
            Assert.Contains(StudioOverlayDrawer.BoardSetup, events);
            Assert.Contains(StudioOverlayDrawer.AudioShow, events);
        }

        [Fact]
        public void MainHostViewModel_InspectorTabsAndLiveActionDock_FollowModeAndPhase()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;

                // Editor-Standardzustand
                Assert.True(vm.IsEditorMode);
                Assert.True(vm.ShowDockedTileInspector);
                Assert.True(vm.IsInspectorTabMedia);
                Assert.False(vm.IsInspectorTabRules);
                Assert.False(vm.IsLiveActionDockVisible);

                // Tab-Wechsel im Kachel-Inspector
                vm.SelectInspectorTabCommand.Execute("1");
                Assert.True(vm.IsInspectorTabRules);
                Assert.False(vm.IsInspectorTabMedia);

                // Inspector einklappen und per Kachel-Klick im Editor automatisch wieder öffnen
                vm.ToggleTileInspectorCommand.Execute(null);
                Assert.False(vm.ShowDockedTileInspector);

                var firstTile = vm.Package.Categories[0].Questions[0];
                firstTile.QuestionPromptText = "Testfrage?";
                firstTile.AnswerTitle = "Testantwort";
                vm.TileClickCommand.Execute(firstTile);
                Assert.True(vm.IsTileInspectorOpen);
                Assert.True(vm.ShowDockedTileInspector);

                // Live-Show starten: Inspector verschwindet, Board-Phase zeigt noch kein Action-Dock
                vm.StartGameCommand.Execute(null);
                Assert.True(vm.IsLiveShowMode);
                Assert.False(vm.ShowDockedTileInspector);
                Assert.True(vm.IsBoardPhase);
                Assert.False(vm.IsLiveActionDockVisible);

                // Kachel live öffnen: Floating Bottom Live-Regie-Dock erscheint (Question)
                vm.TileClickCommand.Execute(firstTile);
                Assert.True(vm.IsQuestionPhase);
                Assert.True(vm.IsLiveActionDockVisible);

                // Antwort auswerten: Dock bleibt in Reveal-Phase sichtbar (für Weiter/Steal)
                vm.AnswerCorrectCommand.Execute(null);
                Assert.True(vm.IsRevealPhase);
                Assert.True(vm.IsLiveActionDockVisible);

                // Zurück zum Spielfeld: Dock blendet sich wieder aus
                vm.ReturnToBoardCommand.Execute(null);
                Assert.True(vm.IsBoardPhase);
                Assert.False(vm.IsLiveActionDockVisible);
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        // ===== 6. ECHTER WEB-/TASTATUR-BUZZER & SPOILERFREIES ANTWORT-KLAUEN =====

        [Fact]
        public void MainHostViewModel_BuzzerAndStealPanel_IsStrictlyHiddenWhenDisabled()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;
                vm.EnableAnswerSteal = false;
                vm.EnableGlobalBuzzer = false;

                var tile = vm.Package.Categories[0].Questions[1]; // 200 Pkt, regulär
                tile.QuestionPromptText = "Normale Frage?";
                tile.AnswerTitle = "Geheime Antwort";

                vm.StartGameCommand.Execute(null);
                vm.TileClickCommand.Execute(tile);

                Assert.True(vm.IsQuestionPhase);
                Assert.False(vm.ShowStealOrBuzzerPanel);
                Assert.False(vm.IsBuzzerArmed);

                // Bei falscher Antwort ohne aktiviertes Steal: sofortige Auflösung, Steal-Panel bleibt ausgeblendet!
                vm.AnswerWrongCommand.Execute(null);
                Assert.True(vm.IsRevealPhase);
                Assert.False(vm.IsStealRoundActive);
                Assert.False(vm.ShowStealOrBuzzerPanel);
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        [Fact]
        public void MainHostViewModel_SpoilerFreeStealFlow_KeepsSolutionHiddenAndSupportsHalfPointsAndChainLockout()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;
                vm.EnableAnswerSteal = true;
                vm.StealHalfPoints = true;
                vm.EnableGlobalBuzzer = false;
                vm.EnableKeyboardBuzzer = true;
                vm.ActiveStage = 2;

                var tile = vm.Package.Categories[0].Questions[1]; // 200 Pkt
                tile.QuestionPromptText = "Hauptstadt von Kanada?";
                tile.AnswerTitle = "Ottawa";

                vm.StartGameCommand.Execute(null);
                vm.TileClickCommand.Execute(tile);

                var originalTeam = vm.CurrentTeam!;
                var otherTeams = vm.Teams.Where(t => t.Id != originalTeam.Id).ToList();
                Assert.Equal(2, otherTeams.Count);
                Assert.False(vm.ShowStealOrBuzzerPanel);

                // 1. Erstes Team liegt falsch -> Lösung bleibt SPOILERFREI verdeckt, Steal-Runde & Buzzer öffnen sich!
                vm.AnswerWrongCommand.Execute(null);
                Assert.True(vm.IsQuestionPhase);
                Assert.Equal(string.Empty, vm.StreamVM.RevealAnswerTitle);
                Assert.True(vm.IsStealRoundActive);
                Assert.True(vm.ShowStealOrBuzzerPanel);
                Assert.True(vm.IsBuzzerArmed);
                Assert.True(vm.StreamVM.IsStealRoundActive);
                Assert.DoesNotContain(vm.EligibleStealTeams, t => t.Id == originalTeam.Id);

                // 2. Zweites Team buzzert per Tastatur-Taste und liegt ebenfalls falsch -> Kette sperrt auch Team 2!
                var stealer1 = otherTeams[0];
                var key1 = Enum.Parse<Key>(stealer1.BuzzerKey, ignoreCase: true);
                Assert.True(vm.HandleKeyboardBuzzer(key1));
                Assert.True(vm.HasBuzzerWinner);
                Assert.Equal(stealer1.Id, vm.ActiveBuzzerWinner!.TeamId);
                Assert.True(vm.StreamVM.HasActiveBuzzerWinner);

                vm.AnswerWrongCommand.Execute(null);
                Assert.True(vm.IsQuestionPhase); // Immer noch spoilerfrei für Team 3!
                Assert.Single(vm.EligibleStealTeams);
                Assert.Equal(otherTeams[1].Id, vm.EligibleStealTeams[0].Id);

                // 3. Drittes Team buzzert per Tastatur-Taste und löst richtig -> 50% (100 Pkt) + Auflösung!
                var stealer2 = otherTeams[1];
                var key2 = Enum.Parse<Key>(stealer2.BuzzerKey, ignoreCase: true);
                Assert.True(vm.HandleKeyboardBuzzer(key2));
                vm.AnswerCorrectCommand.Execute(null);

                Assert.True(vm.IsRevealPhase);
                Assert.Equal("Ottawa", vm.StreamVM.RevealAnswerTitle);
                Assert.Equal(100, stealer2.Score); // 50% von 200 Punkten!
                Assert.Equal(0, originalTeam.Score);
                Assert.False(vm.ShowStealOrBuzzerPanel);
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        [Fact]
        public void MainHostViewModel_GlobalBuzzer_RecordsMillisecondQueueAndSupportsRevealWithoutWinner()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;
                vm.EnableGlobalBuzzer = true;

                var tile = vm.Package.Categories[0].Questions[0];
                tile.QuestionPromptText = "Schnellraterunde!";
                tile.AnswerTitle = "Antwort";

                vm.StartGameCommand.Execute(null);
                vm.TileClickCommand.Execute(tile);

                Assert.True(vm.ShowStealOrBuzzerPanel);
                Assert.True(vm.IsBuzzerArmed);

                long t0 = Stopwatch.GetTimestamp();
                long t1 = t0 + (long)(Stopwatch.Frequency * 0.25);

                Assert.True(vm.LiveShow.TryRegisterBuzz(2, "Max", "Web", t0));
                Assert.False(vm.LiveShow.TryRegisterBuzz(2, "Max2", "Web", t1)); // Doppel-Buzz desselben Teams ignoriert
                Assert.True(vm.LiveShow.TryRegisterBuzz(3, "Lisa", "Web", t1));

                Assert.Equal(2, vm.ActiveBuzzerWinner!.TeamId);
                Assert.Equal(2, vm.BuzzerQueue.Count);
                Assert.InRange(vm.BuzzerQueue[1].DeltaSeconds, 0.20, 0.30);

                // Reset gibt Buzzer wieder sauber frei
                vm.ResetBuzzerCommand.Execute(null);
                Assert.False(vm.HasBuzzerWinner);
                Assert.Empty(vm.BuzzerQueue);
                Assert.True(vm.IsBuzzerArmed);

                // Niemand weiß es -> direkte Auflösung ohne Punkte
                vm.RevealWithoutWinnerCommand.Execute(null);
                Assert.True(vm.IsRevealPhase);
                Assert.All(vm.Teams, t => Assert.Equal(0, t.Score));
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        [Fact]
        public async Task BuzzerWebServer_RealHttpEndpointsAndBuzzFlow_WorkEndToEndWithoutAdmin()
        {
            using var server = new BuzzerWebServer();
            Assert.True(server.Start(0, out string err), err);
            Assert.True(server.Port > 0);

            server.UpdateState(new BuzzerPublicState
            {
                ShowTitle = "UnitTest Show",
                Phase = "Question",
                CategoryTitle = "Musik",
                ActivePoints = 300,
                IsArmed = true,
                Teams = new List<BuzzerTeamDto>
                {
                    new() { Id = 1, Name = "Rot", ColorHex = "#F43F5E" },
                    new() { Id = 2, Name = "Blau", ColorHex = "#38BDF8" }
                }
            });

            var buzzTcs = new TaskCompletionSource<(int TeamId, string Player, long Ticks)>();
            server.BuzzReceived += (tid, player, ticks) => buzzTcs.TrySetResult((tid, player, ticks));

            using var http = new HttpClient { BaseAddress = new Uri(server.LocalhostUrl), Timeout = TimeSpan.FromSeconds(5) };

            // 1. Mobile Buzzer HTML-App abrufen
            string html = await http.GetStringAsync("/");
            Assert.Contains("QuizEngine", html);
            Assert.Contains("BUZZER", html);

            // 2. Spoilerfreier JSON-Status
            string stateJson = await http.GetStringAsync("/api/state");
            Assert.Contains("\"isArmed\":true", stateJson);
            Assert.Contains("UnitTest Show", stateJson);

            // 3. Spieler tritt bei -> Zähler steigt & Session-Token wird ausgestellt (S3)
            var joinResp = await http.PostAsync("/api/join", new StringContent("{\"clientId\":\"c1\",\"teamId\":2,\"playerName\":\"Alex\"}", Encoding.UTF8, "application/json"));
            Assert.True(joinResp.IsSuccessStatusCode);
            Assert.True(server.ConnectedPlayersCount >= 1);
            Assert.True(joinResp.Headers.TryGetValues("X-Buzzer-Token", out var tokVals));
            string sessionToken = tokVals.Single();
            Assert.False(string.IsNullOrWhiteSpace(sessionToken));

            // 4. Spieler drückt Buzzer mit gültigem Session-Token -> Event kommt sofort mit Timestamp an
            var buzzResp = await http.PostAsync("/api/buzz", new StringContent($"{{\"clientId\":\"c1\",\"teamId\":2,\"playerName\":\"Alex\",\"sessionToken\":\"{sessionToken}\"}}", Encoding.UTF8, "application/json"));
            Assert.True(buzzResp.IsSuccessStatusCode);

            var received = await buzzTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(2, received.TeamId);
            Assert.Equal("Alex", received.Player);
            Assert.True(received.Ticks > 0);
        }

        [Fact]
        public void QrCodeHelper_And_BuzzerTunnelParser_ProduceValidBitmapAndExtractHttpsUrls()
        {
            var bmp = QrCodeHelper.GenerateQrBitmap("https://demo-quiz.trycloudflare.com");
            Assert.NotNull(bmp);
            Assert.True(bmp!.IsFrozen);
            Assert.True(bmp.PixelWidth > 100);
            Assert.Null(QrCodeHelper.GenerateQrBitmap(""));

            Assert.Equal(
                "https://cool-show-123.trycloudflare.com",
                BuzzerTunnelService.TryExtractTunnelUrl("INF | https://cool-show-123.trycloudflare.com |"));
            Assert.Equal(
                "https://ab12cd34.lhr.life",
                BuzzerTunnelService.TryExtractTunnelUrl("abc123.lhr.life tunneled with tls termination, https://ab12cd34.lhr.life"));
            Assert.Null(BuzzerTunnelService.TryExtractTunnelUrl("https://admin.localhost.run/docs"));
        }

        // ===== 7. UX-OPTIMIERUNGEN (NAVIGATION, READINESS, COPY/PASTE, LIVE-TOGGLE, SHORTCUTS) =====

        [Fact]
        public void MainHostViewModel_InspectorNavigationReadinessAndClipboard_WorkSeamlessly()
        {
            using var vm = new MainHostViewModel();
            // Default-Quiz startet sauber ohne Quiznamen-Platzhalter, behält aber die Kategorievorschläge!
            Assert.Equal(string.Empty, vm.Package.Title);
            Assert.Equal("QuizEngine", vm.WindowTitle);
            Assert.Equal("Film-Themes", vm.Package.Categories[0].Title);

            vm.SelectedFormat = QuizFormat.TextClassic;
            Assert.Equal("QuizEngine *", vm.WindowTitle);
            Assert.Equal("Allgemeinwissen", vm.Package.Categories[0].Title);

            var allTiles = vm.Package.AllTiles.ToList();
            Assert.Equal(25, vm.TotalTilesCount);
            Assert.Equal(0, vm.ReadyTilesCount);
            Assert.False(vm.AreAllTilesReady);
            Assert.Contains("0/25 bereit", vm.ReadinessPillLabel);

            // Kontext-Header & Kachel-Index
            vm.SelectedTile = allTiles[0];
            Assert.Contains(vm.Package.Categories[0].Title, vm.SelectedTileContextHeader);
            Assert.Equal("Kachel 1 / 25", vm.SelectedTileIndexLabel);

            // Vor- & Rückwärts-Navigation mit Wrap-Around
            Assert.True(vm.NavigateSelectedTile(+1));
            Assert.Same(allTiles[1], vm.SelectedTile);
            Assert.True(vm.NavigateSelectedTile(-2));
            Assert.Same(allTiles[^1], vm.SelectedTile);

            // Copy & Paste kopiert Inhalte, behält Ziel-Punkte & Ziel-ID bei
            allTiles[0].QuestionPromptText = "Wie viele Planeten?";
            allTiles[0].AnswerTitle = "Acht";
            allTiles[0].IsSpecialQuestion = true;
            string originalTargetId = allTiles[2].Id;
            int originalTargetPoints = allTiles[2].Points;

            vm.CopyTileCommand.Execute(allTiles[0]);
            Assert.True(vm.PasteTileCommand.CanExecute(allTiles[2]));
            vm.PasteTileCommand.Execute(allTiles[2]);

            Assert.Equal(originalTargetId, allTiles[2].Id);
            Assert.Equal(originalTargetPoints, allTiles[2].Points);
            Assert.Equal("Wie viele Planeten?", allTiles[2].QuestionPromptText);
            Assert.Equal("Acht", allTiles[2].AnswerTitle);
            Assert.True(allTiles[2].IsSpecialQuestion);
            Assert.Equal(2, vm.ReadyTilesCount);

            // Sprung zur nächsten unvollständigen Kachel überspringt fertige Kachel[0] und landet auf Kachel[1]
            vm.SelectedTile = allTiles[0];
            Assert.True(vm.JumpToNextIncompleteTile());
            Assert.Same(allTiles[1], vm.SelectedTile);
        }

        [Fact]
        public void MainHostViewModel_LiveTileStateToggleAndShortcutsOverlay_WorkWithUndo()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;

                // Shortcuts-Hilfe Drawer öffnen & schließen
                vm.OpenDrawerCommand.Execute("ShortcutsHelp");
                Assert.True(vm.IsShortcutsDrawerOpen);
                Assert.True(vm.IsAnyOverlayDrawerOpen);
                vm.OpenDrawerCommand.Execute("ShortcutsHelp");
                Assert.False(vm.IsShortcutsDrawerOpen);

                // Team-Buzzer-Tasten-Badges nur wenn Buzzer/Steal aktiv
                Assert.False(vm.ShowTeamBuzzerKeyBadges);
                vm.EnableAnswerSteal = true;
                Assert.True(vm.ShowTeamBuzzerKeyBadges);

                // Live-Modus: Kachel manuell als gespielt markieren + per Undo zurücknehmen
                vm.StartGameCommand.Execute(null);
                var tile = vm.Package.Categories[0].Questions[0];
                Assert.Equal(TileState.Open, tile.State);
                Assert.False(vm.HasLiveShowProgress);

                vm.ToggleTilePlayedStateCommand.Execute(tile);
                Assert.Equal(TileState.Played, tile.State);
                Assert.True(vm.HasLiveShowProgress);
                Assert.Equal("Gespielt: 1 / 25", vm.LiveProgressSummary);

                vm.UndoCommand.Execute(null);
                Assert.Equal(TileState.Open, tile.State);
                Assert.Equal("Gespielt: 0 / 25", vm.LiveProgressSummary);
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        // ===== 8. MULTIPLE-CHOICE EINLOGG-HIGHLIGHT & STEAL-AUSGRAUEN =====

        [Fact]
        public void MultipleChoiceOptionBrushConverter_SupportsHighlightGrayOutAndReveal()
        {
            var conv = new MultipleChoiceOptionBrushConverter();

            // Frage-Phase: Eingeloggt (B=1) -> TV-Gold Border & volle Deckkraft
            var lockedBorder = (SolidColorBrush)conv.Convert(new object[] { -1, false, 1, false }, typeof(Brush), "1:border", CultureInfo.InvariantCulture);
            var lockedOpacity = (double)conv.Convert(new object[] { -1, false, 1, false }, typeof(double), "1:opacity", CultureInfo.InvariantCulture);
            Assert.Equal(Color.FromRgb(245, 158, 11), lockedBorder.Color);
            Assert.Equal(1.0, lockedOpacity);

            // Frage-Phase: Ausgegraut nach Fehlversuch (B=1) -> gedimmte Deckkraft
            var elimOpacity = (double)conv.Convert(new object[] { -1, false, -1, true }, typeof(double), "1:opacity", CultureInfo.InvariantCulture);
            Assert.InRange(elimOpacity, 0.25, 0.40);

            // Auflösungs-Phase: Richtige Antwort (C=2) -> Smaragdgrün, eliminierte Option bleibt gedimmt
            var revealCorrect = (SolidColorBrush)conv.Convert(new object[] { 2, true, -1, false }, typeof(Brush), "2:border", CultureInfo.InvariantCulture);
            var revealElimOpacity = (double)conv.Convert(new object[] { 2, true, -1, true }, typeof(double), "1:opacity", CultureInfo.InvariantCulture);
            Assert.Equal(Color.FromRgb(34, 197, 94), revealCorrect.Color);
            Assert.InRange(revealElimOpacity, 0.40, 0.55);
        }

        [Fact]
        public void MainHostViewModel_MultipleChoiceHighlightAndStealElimination_FollowsTvShowFlow()
        {
            using var vm = new MainHostViewModel();
            try
            {
                vm.SelectedFormat = QuizFormat.TextClassic;
                vm.EnableAnswerSteal = true;

                var tile = vm.Package.Categories[0].Questions[1]; // 200 Pkt
                tile.QuestionPromptText = "Welcher Planet ist der Rote Planet?";
                tile.IsMultipleChoice = true;
                tile.OptionA = "Venus";
                tile.OptionB = "Jupiter";
                tile.OptionC = "Mars";
                tile.OptionD = "Merkur";
                tile.CorrectOptionIndex = 2; // C = Mars
                tile.AnswerTitle = "Mars";

                vm.StartGameCommand.Execute(null);
                vm.TileClickCommand.Execute(tile);

                Assert.True(vm.ShowLiveMultipleChoicePanel);
                Assert.Equal(-1, vm.SelectedMultipleChoiceIndex);

                // 1. Erstes Team loggt B (falsch) per 1. Klick ein -> noch KEINE Auflösung!
                vm.SelectMultipleChoiceOptionCommand.Execute("1");
                Assert.True(vm.IsQuestionPhase);
                Assert.Equal(1, vm.SelectedMultipleChoiceIndex);
                Assert.Equal(1, vm.StreamVM.SelectedMultipleChoiceIndex);
                Assert.Equal("Eingeloggt: B (✖ falsch)", vm.SelectedMcHostHint);
                Assert.Equal(-1, vm.StreamVM.ActiveCorrectOptionIndex); // Spoilerfrei!

                // 2. Host klickt Falsch -> B wird ausgegraut, Steal-Runde bleibt SPOILERFREI in Question!
                vm.AnswerWrongCommand.Execute(null);
                Assert.True(vm.IsQuestionPhase);
                Assert.True(vm.IsStealRoundActive);
                Assert.True(vm.StreamVM.IsOptionBEliminated);
                Assert.False(vm.StreamVM.IsOptionBAvailable);
                Assert.False(vm.SelectMultipleChoiceOptionCommand.CanExecute("1"));
                Assert.Equal(-1, vm.SelectedMultipleChoiceIndex);
                Assert.Equal(-1, vm.StreamVM.ActiveCorrectOptionIndex);

                // 3. Zweites Team buzzert und loggt A (ebenfalls falsch) ein -> Falsch graut auch A aus!
                var team2 = vm.EligibleStealTeams[0];
                Assert.True(vm.LiveShow.TryRegisterBuzz(team2.Id, "Lisa", "Web"));
                vm.SelectMultipleChoiceOptionCommand.Execute("0");
                Assert.Equal(0, vm.SelectedMultipleChoiceIndex);
                vm.AnswerWrongCommand.Execute(null);

                Assert.True(vm.IsQuestionPhase); // Immer noch spoilerfrei für Team 3!
                Assert.True(vm.StreamVM.IsOptionAEliminated);
                Assert.True(vm.StreamVM.IsOptionBEliminated);
                Assert.False(vm.StreamVM.IsOptionCEliminated);

                // 4. Drittes Team buzzert, loggt C ein und löst richtig auf!
                var team3 = vm.EligibleStealTeams[0];
                Assert.True(vm.LiveShow.TryRegisterBuzz(team3.Id, "Max", "Web"));
                vm.SelectMultipleChoiceOptionCommand.Execute("2");
                Assert.Equal(2, vm.SelectedMultipleChoiceIndex);
                Assert.Equal("Eingeloggt: C (✔ richtig)", vm.SelectedMcHostHint);

                vm.AnswerCorrectCommand.Execute(null);
                Assert.True(vm.IsRevealPhase);
                Assert.Equal(2, vm.StreamVM.ActiveCorrectOptionIndex);
                Assert.Equal(200, team3.Score);
                Assert.True(vm.StreamVM.IsOptionAEliminated);
                Assert.True(vm.StreamVM.IsOptionBEliminated);

                // 5. Zurück aufs Board -> MC-Status sauber zurückgesetzt
                vm.ReturnToBoardCommand.Execute(null);
                Assert.False(vm.StreamVM.IsOptionAEliminated);
                Assert.False(vm.StreamVM.IsOptionBEliminated);
                Assert.Equal(-1, vm.SelectedMultipleChoiceIndex);
            }
            finally
            {
                vm.BackToSetupCommand.Execute(null);
            }
        }

        // ===== 9. RELEASE-FEINSCHLIFF (.quiz / .qez DOPPELKLICK-START & VERSION) =====

        [Fact]
        public void FileAssociationService_ExtensionClassification_RecognizesQuizQezJsonZipAndCsv()
        {
            Assert.True(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\abend.quiz"));
            Assert.True(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\paket.qez"));
            Assert.True(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\legacy.json"));
            Assert.True(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\legacy.zip"));
            Assert.True(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\fragen.csv"));
            Assert.False(FileAssociationService.IsSupportedOpenExtension(@"C:\Shows\bild.png"));

            Assert.True(FileAssociationService.IsArchiveExtension(@"C:\Shows\paket.qez"));
            Assert.True(FileAssociationService.IsArchiveExtension(@"C:\Shows\paket.zip"));
            Assert.False(FileAssociationService.IsArchiveExtension(@"C:\Shows\abend.quiz"));
            Assert.True(FileAssociationService.IsCsvExtension(@"C:\Shows\fragen.tsv"));
        }

        [Fact]
        public void MainHostViewModel_OpenFileFromCommandLine_LoadsQuizAndQezArchiveDirectly()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineCli_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                pkg.Title = "Doppelklick Show";
                pkg.Format = QuizFormat.TextClassic;
                pkg.Categories[0].Questions[0].QuestionPromptText = "Hallo?";
                pkg.Categories[0].Questions[0].AnswerTitle = "Welt";

                string quizPath = Path.Combine(tempDir, "abend.quiz");
                storage.SavePackage(pkg, quizPath, CreateFourTeams());

                string qezPath = Path.Combine(tempDir, "paket.qez");
                pkg.Title = "Portables QEZ Paket";
                storage.ExportPackageAsZip(pkg, CreateFourTeams(), qezPath);

                using var vm = new MainHostViewModel();
                Assert.Equal(UpdateService.FormatVersion(UpdateService.GetCurrentAppVersion()), vm.AppVersionText);

                // 1. Direkter Doppelklick auf .quiz
                Assert.True(vm.OpenFileFromCommandLine(quizPath));
                Assert.Equal("Doppelklick Show", vm.Package.Title);
                Assert.Equal(2, vm.ActiveStage);
                Assert.Equal("QuizEngine – Doppelklick Show", vm.WindowTitle);

                // 2. Direkter Doppelklick auf .qez (entpackt & lädt automatisch)
                Assert.True(vm.OpenFileFromCommandLine(qezPath));
                Assert.Equal("Portables QEZ Paket", vm.Package.Title);
                Assert.Equal(2, vm.ActiveStage);
                Assert.Equal("QuizEngine – Portables QEZ Paket", vm.WindowTitle);

                // 3. Nicht existierende Datei wird sicher abgelehnt
                Assert.False(vm.OpenFileFromCommandLine(Path.Combine(tempDir, "gibtsnicht.quiz")));
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        // ===== 10. DYNAMISCHES HOST/EDITOR-DESIGN (LIVE-THEMING & LESBARKEITS-SCHUTZ) =====

        [Fact]
        public void DesignConverters_HostPanelsAndTileSelection_RespectThemeColorsAndMinOpacity()
        {
            var culture = CultureInfo.InvariantCulture;

            // 1. DesignCardSurfaceConverter: Drawer & Panel garantieren hohe Lesbarkeit trotz niedriger CardOpacity
            var surfaceConv = new DesignCardSurfaceConverter();
            var rawBrush = Assert.IsType<SolidColorBrush>(
                surfaceConv.Convert(new object[] { "#221133", 0.35 }, typeof(Brush), null!, culture));
            var panelBrush = Assert.IsType<SolidColorBrush>(
                surfaceConv.Convert(new object[] { "#221133", 0.35 }, typeof(Brush), "panel", culture));
            var drawerBrush = Assert.IsType<SolidColorBrush>(
                surfaceConv.Convert(new object[] { "#221133", 0.35 }, typeof(Brush), "drawer", culture));
            var subtleBrush = Assert.IsType<SolidColorBrush>(
                surfaceConv.Convert(new object[] { "#221133", 0.35 }, typeof(Brush), "subtle", culture));

            Assert.True(rawBrush.Color.A < 120);
            Assert.InRange(panelBrush.Color.A, (byte)195, (byte)250);
            Assert.InRange(drawerBrush.Color.A, (byte)240, (byte)255);
            Assert.Equal((byte)232, subtleBrush.Color.A);
            Assert.Equal(Color.FromRgb(0x22, 0x11, 0x33), Color.FromRgb(drawerBrush.Color.R, drawerBrush.Color.G, drawerBrush.Color.B));

            // 2. DesignPanelBorderConverter: "bright" mischt stärker Richtung Akzentfarbe als Default
            var borderConv = new DesignPanelBorderConverter();
            var normalBorder = Assert.IsType<SolidColorBrush>(
                borderConv.Convert(new object[] { "#FACC15", "#11192C" }, typeof(Brush), null!, culture));
            var brightBorder = Assert.IsType<SolidColorBrush>(
                borderConv.Convert(new object[] { "#FACC15", "#11192C" }, typeof(Brush), "bright", culture));
            Assert.True(brightBorder.Color.R > normalBorder.Color.R);
            Assert.True(brightBorder.Color.G > normalBorder.Color.G);

            // 3. DesignTileBorderConverter: Selektierte Editor-Kachel erhält weißen Auswahlring, sonst Theme-Farbe
            var tileBorderConv = new DesignTileBorderConverter();
            var tileA = new QuestionTile { Points = 100 };
            var tileB = new QuestionTile { Points = 200 };

            var selectedBrush = Assert.IsType<SolidColorBrush>(
                tileBorderConv.Convert(
                    new object[] { TileState.Open, "#EC4899", TileVisualStyle.NeonOutline, "#38BDF8", true, tileA, tileA },
                    typeof(Brush), null!, culture));
            Assert.Equal(Color.FromRgb(248, 250, 252), selectedBrush.Color);

            var unselectedBrush = Assert.IsType<SolidColorBrush>(
                tileBorderConv.Convert(
                    new object[] { TileState.Open, "#EC4899", TileVisualStyle.NeonOutline, "#38BDF8", true, tileA, tileB },
                    typeof(Brush), null!, culture));
            Assert.Equal(Color.FromRgb(0xEC, 0x48, 0x99), unselectedBrush.Color);

            var classicGoldBrush = Assert.IsType<SolidColorBrush>(
                tileBorderConv.Convert(
                    new object[] { TileState.Open, "#EC4899", TileVisualStyle.ClassicTvGold, "#38BDF8", true, tileA, tileB },
                    typeof(Brush), null!, culture));
            Assert.Equal(Color.FromRgb(234, 179, 8), classicGoldBrush.Color);
        }

        // ===== 11. OPTIONALER AUTO-UPDATER & GEBÜNDELTES CLOUDFLARED =====

        [Fact]
        public void UpdateService_VersionComparisonAndReleaseJsonParsing_WorkReliably()
        {
            Assert.True(UpdateService.TryParseVersionTag("v2.0.0", out var v200));
            Assert.True(UpdateService.TryParseVersionTag("2.0.0.0", out var v2000));
            Assert.True(UpdateService.TryParseVersionTag("v2.1.0-beta.1", out var v210));
            Assert.False(UpdateService.TryParseVersionTag("invalid", out _));

            // 2.0.0 und 2.0.0.0 dürfen NICHT als Update erkannt werden
            Assert.False(UpdateService.IsNewerVersionAvailable(v200, v2000));
            Assert.False(UpdateService.IsNewerVersionAvailable(v2000, v200));
            Assert.True(UpdateService.IsNewerVersionAvailable(v200, v210));
            Assert.False(UpdateService.IsNewerVersionAvailable(v210, v200));

            string sampleJson = """
            {
              "tag_name": "v2.2.0",
              "name": "QuizEngine v2.2.0",
              "body": "Neue Themes & stabiler Discord-Buzzer.",
              "html_url": "https://github.com/PanZuSama/QuizEngine/releases/tag/v2.2.0",
              "published_at": "2026-12-20T18:00:00Z",
              "assets": [
                {
                  "name": "QuizEngine-Setup.exe",
                  "size": 84000000,
                  "browser_download_url": "https://github.com/PanZuSama/QuizEngine/releases/download/v2.2.0/QuizEngine-Setup.exe"
                },
                {
                  "name": "QuizEngine.exe",
                  "size": 72000000,
                  "browser_download_url": "https://github.com/PanZuSama/QuizEngine/releases/download/v2.2.0/QuizEngine.exe"
                },
                {
                  "name": "SHA256SUMS.txt",
                  "size": 256,
                  "browser_download_url": "https://github.com/PanZuSama/QuizEngine/releases/download/v2.2.0/SHA256SUMS.txt"
                }
              ]
            }
            """;

            var parsed = UpdateService.ParseLatestReleaseJson(sampleJson);
            Assert.NotNull(parsed);
            Assert.Equal("v2.2.0", parsed!.TagName);
            Assert.Equal(new Version(2, 2, 0, 0), parsed.Version);
            Assert.True(parsed.HasDirectDownload);
            Assert.EndsWith("QuizEngine-Setup.exe", parsed.InstallerDownloadUrl);
            Assert.EndsWith("QuizEngine.exe", parsed.PortableDownloadUrl);
            Assert.Equal(84000000, parsed.InstallerSizeBytes);
            Assert.Equal(72000000, parsed.PortableSizeBytes);

            string script = UpdateService.BuildPortableReplaceScript(4321, @"C:\Temp\new.exe", @"C:\Apps\QuizEngine.exe");
            Assert.Contains("PID=4321", script);
            Assert.Contains(@"C:\Temp\new.exe", script);
            Assert.Contains(@"C:\Apps\QuizEngine.exe", script);
        }

        [Fact]
        public void BuzzerTunnelService_FindExecutableInDirectories_PrefersBundledAppDirectory()
        {
            string root = Path.Combine(Path.GetTempPath(), "QuizEngineCfSearch_" + Guid.NewGuid().ToString("N"));
            string appDir = Path.Combine(root, "app");
            string appDataDir = Path.Combine(root, "appdata");
            Directory.CreateDirectory(appDir);
            Directory.CreateDirectory(appDataDir);

            try
            {
                string bundledCf = Path.Combine(appDir, "cloudflared.exe");
                string appDataCf = Path.Combine(appDataDir, "cloudflared.exe");
                File.WriteAllText(bundledCf, "bundled");
                File.WriteAllText(appDataCf, "appdata");

                string? found = BuzzerTunnelService.FindExecutableInDirectories(new[] { appDir, appDataDir }, "cloudflared.exe");
                Assert.Equal(bundledCf, found);

                File.Delete(bundledCf);
                string? fallback = BuzzerTunnelService.FindExecutableInDirectories(new[] { appDir, appDataDir }, "cloudflared.exe");
                Assert.Equal(appDataCf, fallback);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }

        [Fact]
        public void MainHostViewModel_OptionalUpdateBanner_CanBeDismissedOrSkippedWithoutBlockingApp()
        {
            using var vm = new MainHostViewModel();
            Assert.False(vm.ShowUpdateBanner);

            var fakeRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 9, 0, 0),
                TagName = "v9.9.0",
                ReleaseTitle = "QuizEngine v9.9.0",
                ReleaseNotes = "Optionales Test-Update",
                HtmlUrl = UpdateService.ReleasesPageUrl,
                InstallerDownloadUrl = "https://example.invalid/QuizEngine-Setup.exe"
            };

            vm.ApplySimulatedAvailableUpdateForTesting(fakeRelease);
            Assert.True(vm.HasAvailableUpdate);
            Assert.True(vm.ShowUpdateBanner);
            Assert.Contains("v9.9.0", vm.AvailableUpdateVersionLabel);

            // Nutzer klickt "Später" (✕) -> Banner weg, App läuft normal weiter
            vm.DismissUpdateBannerCommand.Execute(null);
            Assert.False(vm.ShowUpdateBanner);
            Assert.True(vm.HasAvailableUpdate);

            // Nutzer startet trotzdem normal ein Spiel auf der alten Version
            vm.StartGameCommand.Execute(null);
            Assert.Equal(GamePhase.Board, vm.Phase);
            vm.BackToSetupCommand.Execute(null);
        }

        // ===== 12. FLEXIBLES AUDIO & VIDEO (FRAGE + ANTWORT) & VOLLSTÄNDIGER SHOW-MIX =====

        [Fact]
        public void FlexibleAudioVideo_ShortSongQuestionToLongerAudioRevealAndVideoQuestion_RouteCorrectlyInStreamVm()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineFlexMedia_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string songMp3 = Path.Combine(tempDir, "song.mp3");
                string clipMp4 = Path.Combine(tempDir, "scene.mp4");
                string coverPng = Path.Combine(tempDir, "cover.png");
                File.WriteAllText(songMp3, "dummy-mp3");
                File.WriteAllText(clipMp4, "dummy-mp4");
                File.WriteAllText(coverPng, "dummy-png");

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                pkg.Format = QuizFormat.AudioVideo;

                // Fall A: Kurzes Song-Audio (0..5s) als Frage -> längeres Song-Audio (0..25s) + Text als Auflösung
                var songTile = pkg.Categories[0].Questions[0];
                songTile.AudioFilePath = songMp3;
                songTile.CueStartSeconds = 0;
                songTile.CueEndSeconds = 5;
                songTile.RevealVideoFilePath = songMp3;
                songTile.RevealStartSeconds = 0;
                songTile.RevealEndSeconds = 25;
                songTile.AnswerTitle = "Queen – Bohemian Rhapsody";
                songTile.AnswerSubtitle = "1975 · A Night at the Opera";

                Assert.True(songTile.IsQuestionAudioOnly);
                Assert.False(songTile.IsQuestionVideoActive);
                Assert.True(songTile.IsRevealMediaAudio);
                Assert.False(songTile.IsRevealMediaVideo);
                Assert.True(songTile.EvaluateReadiness(QuizFormat.AudioVideo).IsReady);

                // Fall B: Kurzes sichtbares Video (stumm!) als Frage -> längeres Video mit Ton als Auflösung
                var videoTile = pkg.Categories[0].Questions[1];
                videoTile.AudioFilePath = clipMp4;
                videoTile.ShowQuestionVideoVisual = true;
                videoTile.MuteQuestionVideo = true;
                videoTile.CueStartSeconds = 2;
                videoTile.CueEndSeconds = 8;
                videoTile.RevealVideoFilePath = clipMp4;
                videoTile.RevealStartSeconds = 2;
                videoTile.RevealEndSeconds = 22;
                videoTile.AnswerTitle = "The Matrix";

                Assert.True(videoTile.IsQuestionVideoActive);
                Assert.False(videoTile.IsQuestionAudioOnly);
                Assert.True(videoTile.IsRevealMediaVideo);
                Assert.False(videoTile.IsRevealMediaAudio);
                Assert.True(videoTile.EvaluateReadiness(QuizFormat.AudioVideo).IsReady);

                // Copy & Swap behalten ShowQuestionVideoVisual & MuteQuestionVideo korrekt bei
                var copyTarget = new QuestionTile();
                copyTarget.CopyContentFrom(videoTile);
                Assert.True(copyTarget.ShowQuestionVideoVisual);
                Assert.True(copyTarget.MuteQuestionVideo);
                copyTarget.ClearContent();
                Assert.False(copyTarget.ShowQuestionVideoVisual);
                Assert.False(copyTarget.MuteQuestionVideo);

                // StreamViewModel Routing prüfen
                var engine = new GameEngine();
                engine.StartNewGame(pkg, CreateFourTeams(), 0);
                var svm = new StreamViewModel();

                bool questionVideoRequested = false;
                bool questionVideoMutedFlag = false;
                bool revealVideoRequested = false;
                svm.QuestionVideoLoadPausedRequested += (_, _, _, _, muted) => { questionVideoRequested = true; questionVideoMutedFlag = muted; };
                svm.RevealVideoRequested += (_, _, _) => revealVideoRequested = true;

                // 1. Song-Tile öffnen -> Audio-Visualizer, KEIN Question-Video
                engine.OpenQuestion(songTile);
                svm.SyncFromEngine(engine);
                Assert.False(svm.HasActiveQuestionVideo);
                Assert.True(svm.ShowLargeAudioVisualizer);
                Assert.False(questionVideoRequested);

                // Song-Tile auflösen -> Auflösungs-Audio (Visualizer + Lösungstext), KEIN Cinema-Video-Rahmen
                engine.EvaluateAnswer(true);
                svm.SyncFromEngine(engine);
                Assert.True(svm.HasRevealAudio);
                Assert.False(svm.HasRevealVideoVisual);
                Assert.True(svm.HasTextOnlyReveal);
                Assert.False(revealVideoRequested);
                Assert.Equal("Queen – Bohemian Rhapsody", svm.RevealAnswerTitle);
                engine.ReturnToBoard();

                // 2. Video-Tile öffnen -> Sichtbares Frage-Video (stumm!) wird pausiert vorbereitet
                engine.OpenQuestion(videoTile);
                svm.SyncFromEngine(engine);
                Assert.True(svm.HasActiveQuestionVideo);
                Assert.True(svm.ActiveQuestionVideoMuted);
                Assert.False(svm.ShowLargeAudioVisualizer);
                Assert.True(questionVideoRequested);
                Assert.True(questionVideoMutedFlag);

                // Video-Tile auflösen -> Frage-Video wird gestoppt, Auflösungs-Video startet
                engine.EvaluateAnswer(true);
                svm.SyncFromEngine(engine);
                Assert.False(svm.HasActiveQuestionVideo);
                Assert.True(svm.HasRevealVideoVisual);
                Assert.False(svm.HasRevealAudio);
                Assert.True(revealVideoRequested);
                engine.ReturnToBoard();

                // 3. Show-Mix (Mix-Up): Lösungsbild + Auflösungs-Audio gleichzeitig kombinierbar!
                pkg.Format = QuizFormat.MixedShow;
                songTile.RevealImagePath = coverPng;
                songTile.State = TileState.Open;
                engine.OpenQuestion(songTile);
                engine.EvaluateAnswer(true);
                svm.SyncFromEngine(engine);
                Assert.True(svm.HasRevealImage);
                Assert.True(svm.HasRevealAudio);
                Assert.False(svm.HasRevealVideoVisual);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void MainHostViewModel_MixedShowExposesAllTools_AndCopyQuestionMediaToRevealWorks()
        {
            using var vm = new MainHostViewModel();
            vm.SelectedFormat = QuizFormat.MixedShow;

            // Alle Editor-Werkzeuge müssen im Show-Mix (Mix-Up) gleichzeitig verfügbar sein
            Assert.True(vm.ShowAudioVideoEditor);
            Assert.True(vm.ShowImageEditor);
            Assert.True(vm.ShowTextPromptEditor);
            Assert.True(vm.ShowRevealImageEditor);
            Assert.True(vm.ShowLiveMediaPlayer);

            // 1-Klick "Gleiche Datei wie Frage übernehmen" für kurzen Frage- & längeren Antwort-Ausschnitt
            var tile = vm.Package.Categories[0].Questions[0];
            vm.SelectedTile = tile;
            tile.AudioFilePath = @"C:\Music\hit.mp3";
            tile.CueStartSeconds = 10;
            tile.CueEndSeconds = 16;
            tile.AudioVolume = 0.72f;

            Assert.True(vm.CopyQuestionMediaToRevealCommand.CanExecute(null));
            vm.CopyQuestionMediaToRevealCommand.Execute(null);

            Assert.Equal(@"C:\Music\hit.mp3", tile.RevealVideoFilePath);
            Assert.Equal(0, tile.RevealStartSeconds);
            Assert.Equal(0, tile.RevealEndSeconds);
            Assert.Equal(0.72f, tile.RevealVideoVolume, precision: 2);
            Assert.True(tile.IsRevealMediaAudio);
            // Frage-Schnitt bleibt unangetastet!
            Assert.Equal(10, tile.CueStartSeconds);
            Assert.Equal(16, tile.CueEndSeconds);
        }

        // ===== 13. SAVEGAMES-ORDNER & DIREKTES SPEICHERN ALS TEILBARE .qez-DATEI =====

        [Fact]
        public void SavegamesDirectoryAndDirectQezSave_EmbedMediaAndReloadCleanly()
        {
            Assert.EndsWith(Path.Combine("QuizEngine", "Savegames"), UserSettingsService.SavegamesDirectory, StringComparison.OrdinalIgnoreCase);

            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineSaveQez_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string mediaPath = Path.Combine(tempDir, "sample.mp3");
                File.WriteAllText(mediaPath, "dummy-audio-bytes");

                using var vm = new MainHostViewModel();
                vm.Package.Title = "Teilbare Show";
                var tile = vm.Package.Categories[0].Questions[0];
                tile.AudioFilePath = mediaPath;
                tile.RevealVideoFilePath = mediaPath;
                tile.AnswerTitle = "Test-Song";
                Assert.True(vm.IsDirty);

                string qezOut = Path.Combine(tempDir, "Teilbare_Show.qez");
                Assert.True(vm.SaveQuizToPath(qezOut));
                Assert.False(vm.IsDirty);
                Assert.True(File.Exists(qezOut));

                // Prüfen, dass sowohl quiz.json als auch die eingebettete Mediendatei in der teilbaren .qez liegen
                using (var zip = ZipFile.OpenRead(qezOut))
                {
                    Assert.Contains(zip.Entries, e => e.FullName.Equals("quiz.json", StringComparison.OrdinalIgnoreCase));
                    Assert.Contains(zip.Entries, e => e.FullName.StartsWith("media/", StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase));
                }

                // Original-Mediendatei löschen -> gespeicherte .qez muss trotzdem komplett autark ladbar sein!
                File.Delete(mediaPath);
                using var vm2 = new MainHostViewModel();
                Assert.True(vm2.OpenFileFromCommandLine(qezOut));
                Assert.Equal("Teilbare Show", vm2.Package.Title);
                var reloadedTile = vm2.Package.Categories[0].Questions[0];
                Assert.Equal("Test-Song", reloadedTile.AnswerTitle);
                Assert.True(File.Exists(reloadedTile.AudioFilePath));
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
