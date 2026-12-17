// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using QuizEngine.Converters;
using QuizEngine.Models;
using QuizEngine.Services;
using Xunit;

namespace QuizEngine.Tests
{
    public class QuizEngineTests
    {
        private static List<Team> CreateTeams() => new()
        {
            new Team { Id = 1, Name = "Rot", ColorHex = "#F43F5E" },
            new Team { Id = 2, Name = "Blau", ColorHex = "#38BDF8" },
            new Team { Id = 3, Name = "Grün", ColorHex = "#22C55E" }
        };

        // ===== 1. QUIZ PACKAGE & BONUS FIXPUNKT =====

        [Fact]
        public void ResizeBoard_InsertsNewCategoriesBeforeRightmostBonusFixpoint()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(4, 3);
            var originalBonus = pkg.Categories[^1];

            pkg.ResizeBoard(6, 3);

            Assert.Equal(6, pkg.Categories.Count);
            Assert.Same(originalBonus, pkg.Categories[^1]);
            Assert.True(pkg.Categories[^1].IsRightmostBonus);
            Assert.All(pkg.Categories.Take(5), c => Assert.False(c.IsRightmostBonus));
            Assert.All(originalBonus.Questions, q =>
            {
                Assert.Equal(pkg.MinusValue, q.Points);
                Assert.Equal(pkg.MinusValue, q.PenaltyOnWrong);
            });
        }

        [Fact]
        public void ResizeBoard_ShrinkingRemovesCategoryBeforeBonusFixpoint()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(5, 3);
            var originalBonus = pkg.Categories[^1];

            pkg.ResizeBoard(3, 3);

            Assert.Equal(3, pkg.Categories.Count);
            Assert.Same(originalBonus, pkg.Categories[^1]);
            Assert.True(pkg.Categories[^1].IsRightmostBonus);
        }

        [Fact]
        public void MoveCategory_UpdatesBonusStatusUniformMinusAndRevertsDisplacedCategory()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(4, 3);
            pkg.PointStep = 100;
            pkg.MinusValue = 450;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);

            var first = pkg.Categories[0];
            var oldBonus = pkg.Categories[3];

            bool moved = pkg.MoveCategory(0, 3);

            Assert.True(moved);
            Assert.Same(first, pkg.Categories[3]);
            Assert.True(first.IsRightmostBonus);
            Assert.All(first.Questions, q =>
            {
                Assert.Equal(450, q.Points);
                Assert.Equal(450, q.PenaltyOnWrong);
            });

            Assert.False(oldBonus.IsRightmostBonus);
            Assert.Equal(new[] { 100, 200, 300 }, oldBonus.Questions.Select(q => q.Points).ToArray());
            Assert.All(oldBonus.Questions, q => Assert.Equal(0, q.PenaltyOnWrong));
        }

        [Fact]
        public void OptionalBonusCategory_DisablingRemovesRightmostPenaltyAndRestoresLadder()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(4, 3);
            var rightmost = pkg.Categories[^1];

            Assert.True(rightmost.IsRightmostBonus);

            pkg.HasBonusCategory = false;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);

            Assert.False(rightmost.IsRightmostBonus);
            Assert.Equal(new[] { 100, 200, 300 }, rightmost.Questions.Select(q => q.Points).ToArray());
            Assert.All(rightmost.Questions, q => Assert.Equal(0, q.PenaltyOnWrong));
        }

        [Fact]
        public void RecalculatePoints_PreservesCustomPointTilesUnlessOverwriteRequested()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 3);
            var customTile = pkg.Categories[0].Questions[1];
            customTile.Points = 777;
            customTile.HasCustomPoints = true;

            Assert.True(pkg.HasAnyCustomPointTiles());

            pkg.PointStep = 200;
            pkg.RecalculatePointsAndPenalties(overwriteCustomPoints: false);

            Assert.Equal(200, pkg.Categories[0].Questions[0].Points);
            Assert.Equal(777, customTile.Points);
            Assert.True(customTile.HasCustomPoints);
            Assert.Equal(600, pkg.Categories[0].Questions[2].Points);

            pkg.RecalculatePointsAndPenalties(overwriteCustomPoints: true);
            Assert.Equal(400, customTile.Points);
            Assert.False(customTile.HasCustomPoints);
        }

        [Fact]
        public void SpecialQuestion_DoublePointsAndRisk_DoublesRewardAndPenalty()
        {
            var tile = new QuestionTile
            {
                Points = 300,
                IsSpecialQuestion = true,
                IsDoublePoints = true,
                IsRiskQuestion = true
            };
            // Risiko-Abzug wird bei ApplyRightmostBonusRule auf Points gesetzt
            tile.PenaltyOnWrong = tile.Points;

            Assert.Equal(600, tile.EffectivePoints);
            Assert.Equal(600, tile.EffectivePenalty);
            Assert.True(tile.HasPenalty);
        }

        [Fact]
        public void TileEvaluateReadiness_ValidatesPerQuizFormat()
        {
            var tile = new QuestionTile
            {
                Points = 200,
                QuestionPromptText = "Wer erfand das Telefon?",
                AnswerTitle = "Philipp Reis / Alexander Graham Bell"
            };

            Assert.True(tile.EvaluateReadiness(QuizFormat.TextClassic).IsReady);
            Assert.True(tile.EvaluateReadiness(QuizFormat.MixedShow).IsReady);
            Assert.False(tile.EvaluateReadiness(QuizFormat.AudioVideo).IsReady);
            Assert.False(tile.EvaluateReadiness(QuizFormat.ImageQuiz).IsReady);

            tile.AnswerTitle = "";
            Assert.False(tile.EvaluateReadiness(QuizFormat.TextClassic).IsReady);
        }

        // ===== 2. GAME ENGINE REGELN, BUZZER, STEAL, UNDO & RANKING =====

        [Fact]
        public void GameEngine_NormalTileScoring_AddsOnCorrectAndNoPenaltyOnWrong()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 3);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            var q1 = pkg.Categories[0].Questions[1]; // 200 Pkt, regulär
            engine.OpenQuestion(q1);
            Assert.Equal(GamePhase.Question, engine.Phase);
            Assert.Equal(TileState.Active, q1.State);

            engine.EvaluateAnswer(true);
            Assert.Equal(200, teams[0].Score);
            Assert.Equal(TileState.Played, q1.State);
            Assert.Equal(GamePhase.Reveal, engine.Phase);

            engine.ReturnToBoard();
            Assert.Equal(1, engine.CurrentTeamIndex);

            var q2 = pkg.Categories[0].Questions[2]; // 300 Pkt, regulär
            engine.OpenQuestion(q2);
            engine.EvaluateAnswer(false);
            Assert.Equal(0, teams[1].Score);
        }

        [Fact]
        public void GameEngine_BonusCategory_DeductsMinusValueOnWrongAnswer()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 2);
            pkg.MinusValue = 400;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);

            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 1);

            var bonusTile = pkg.Categories[^1].Questions[0];
            engine.OpenQuestion(bonusTile);
            engine.EvaluateAnswer(false);

            Assert.Equal(-400, teams[1].Score);
            Assert.Equal(GamePhase.Reveal, engine.Phase);
        }

        [Fact]
        public void GameEngine_SpecialDoubleRiskTile_AppliesDoublePointsAndPenalty()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 2);
            var tile = pkg.Categories[0].Questions[1]; // 200 Pkt
            tile.IsSpecialQuestion = true;
            tile.IsDoublePoints = true;
            tile.IsRiskQuestion = true;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);

            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            engine.OpenQuestion(tile);
            Assert.Equal(400, engine.GetEffectivePoints(tile));
            Assert.Equal(400, engine.GetEffectivePenalty(tile));

            engine.EvaluateAnswer(false);
            Assert.Equal(-400, teams[0].Score);
        }

        [Fact]
        public void GameEngine_EvaluateAnswerForTeam_AwardsBuzzerPointsToOtherTeam()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 2);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            var q = pkg.Categories[0].Questions[1]; // 200 Pkt
            engine.OpenQuestion(q);

            bool ok = engine.EvaluateAnswerForTeam(teamId: 3, isCorrect: true);

            Assert.True(ok);
            Assert.Equal(0, teams[0].Score);
            Assert.Equal(200, teams[2].Score);
            Assert.Equal(GamePhase.Reveal, engine.Phase);
        }

        [Fact]
        public void GameEngine_AwardStealToTeam_WorksInRevealPhaseAfterWrongAnswer()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(3, 2);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            var q = pkg.Categories[0].Questions[1]; // 200 Pkt
            engine.OpenQuestion(q);
            engine.EvaluateAnswer(false); // Team 1 liegt falsch

            bool stolen = engine.AwardStealToTeam(teamId: 2);

            Assert.True(stolen);
            Assert.Equal(0, teams[0].Score);
            Assert.Equal(200, teams[1].Score);
            Assert.Equal(GamePhase.Reveal, engine.Phase);
        }

        [Fact]
        public void GameEngine_CancelActiveQuestion_RestoresTileAndPopsUndo()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 2);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            var q = pkg.Categories[0].Questions[0];
            engine.OpenQuestion(q);
            Assert.Equal(1, engine.UndoCount);

            engine.CancelActiveQuestion();

            Assert.Equal(TileState.Open, q.State);
            Assert.Null(engine.ActiveQuestion);
            Assert.Equal(GamePhase.Board, engine.Phase);
            Assert.Equal(0, engine.UndoCount);
        }

        [Fact]
        public void GameEngine_ReturnToBoard_RotatesRoundRobinAndFinishesAtLastTile()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(1, 2);
            pkg.HasBonusCategory = false;
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 2);

            // Frage 1
            engine.OpenQuestion(pkg.Categories[0].Questions[0]);
            engine.EvaluateAnswer(true);
            engine.ReturnToBoard();
            Assert.Equal(0, engine.CurrentTeamIndex); // Wrap 2 -> 0
            Assert.Equal(GamePhase.Board, engine.Phase);

            // Frage 2 (letzte Frage)
            engine.OpenQuestion(pkg.Categories[0].Questions[1]);
            engine.EvaluateAnswer(true);
            engine.ReturnToBoard();
            Assert.Equal(1, engine.CurrentTeamIndex);
            Assert.Equal(GamePhase.Finished, engine.Phase);
        }

        [Fact]
        public void GameEngine_Undo_RevertsStateAndEnforcesMaxSnapshotCap()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 2);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            var q = pkg.Categories[0].Questions[0];
            engine.OpenQuestion(q);
            engine.EvaluateAnswer(true);
            Assert.Equal(100, teams[0].Score);

            engine.Undo();
            Assert.Equal(0, teams[0].Score);
            Assert.Equal(GamePhase.Question, engine.Phase);
            Assert.Equal(TileState.Active, q.State);

            engine.Undo();
            Assert.Equal(GamePhase.Board, engine.Phase);
            Assert.Equal(TileState.Open, q.State);

            // Bounded stack check (>100 operations)
            for (int i = 0; i < 130; i++)
            {
                engine.AdjustTeamScore(1, 10);
            }
            Assert.Equal(GameEngine.MaxUndoSnapshots, engine.UndoCount);
        }

        [Fact]
        public void GameEngine_GetDenseRanking_SharesRankOnTies()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 2);
            var teams = CreateTeams();
            var engine = new GameEngine();
            engine.StartNewGame(pkg, teams, startingTeamIndex: 0);

            teams[0].Score = 500;
            teams[1].Score = 500;
            teams[2].Score = 300;

            var dense = engine.GetDenseRanking();

            Assert.Equal(3, dense.Count);
            Assert.Equal(1, dense[0].Rank);
            Assert.Equal(1, dense[1].Rank);
            Assert.Equal(2, dense[2].Rank);
            Assert.Equal("Grün", dense[2].Team.Name);
        }

        [Fact]
        public void GameEngine_RestoreSession_RestoresPhaseOrFallsBackToBoardIfMissingActiveId()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 2);
            var teams = CreateTeams();
            var q = pkg.Categories[0].Questions[1];
            var engine = new GameEngine();

            engine.RestoreSession(pkg, teams, GamePhase.Question, currentTeamIndex: 2, activeQuestionId: q.Id);
            Assert.Equal(GamePhase.Question, engine.Phase);
            Assert.Equal(2, engine.CurrentTeamIndex);
            Assert.Same(q, engine.ActiveQuestion);

            engine.RestoreSession(pkg, teams, GamePhase.Question, currentTeamIndex: 1, activeQuestionId: "non-existent");
            Assert.Equal(GamePhase.Board, engine.Phase);
            Assert.Null(engine.ActiveQuestion);
        }

        // ===== 3. PORTABLE STORAGE, BACKUPS, ZIP & QUIZ-CHECK =====

        [Fact]
        public void Storage_SaveAndLoad_PreservesTeamsMultipleChoiceAndRelativePaths()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string mediaDir = Path.Combine(tempDir, "audio");
                Directory.CreateDirectory(mediaDir);
                string dummyAudio = Path.Combine(mediaDir, "clip1.mp3");
                File.WriteAllBytes(dummyAudio, new byte[] { 1, 2, 3, 4 });

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(3, 2);
                pkg.Format = QuizFormat.MixedShow;
                pkg.Title = "Portable Test Show";

                var tile = pkg.Categories[0].Questions[0];
                tile.AudioFilePath = dummyAudio;
                tile.QuestionPromptText = "Welcher Film?";
                tile.AnswerTitle = "Inception";
                tile.IsMultipleChoice = true;
                tile.OptionA = "Interstellar";
                tile.OptionB = "Inception";
                tile.OptionC = "Tenet";
                tile.OptionD = "Memento";
                tile.CorrectOptionIndex = 1;
                tile.AnswerTimerSeconds = 30;
                tile.HasCustomPoints = true;
                tile.Points = 250;

                var teams = CreateTeams();
                string jsonPath = Path.Combine(tempDir, "show.json");
                storage.SavePackage(pkg, jsonPath, teams);

                // Verifizieren, dass relative Pfade in der JSON stehen (nicht der absolute Temp-Pfad!)
                string savedRaw = File.ReadAllText(jsonPath);
                Assert.Contains("audio\\\\clip1.mp3", savedRaw);

                var loaded = storage.LoadPackage(jsonPath);
                var loadedTile = loaded.Categories[0].Questions[0];

                Assert.Equal(QuizFormat.MixedShow, loaded.Format);
                Assert.Equal(3, loaded.SavedTeams.Count);
                Assert.Equal("Blau", loaded.SavedTeams[1].Name);
                Assert.Equal(Path.GetFullPath(dummyAudio), loadedTile.AudioFilePath);
                Assert.True(loadedTile.IsMultipleChoice);
                Assert.Equal("Inception", loadedTile.OptionB);
                Assert.Equal(1, loadedTile.CorrectOptionIndex);
                Assert.Equal(30, loadedTile.AnswerTimerSeconds);
                Assert.Equal(250, loadedTile.Points);
                Assert.True(loadedTile.HasCustomPoints);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Storage_RotatingBackups_KeepsAtMostFiveBackups()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineBackup_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string backupDir = Path.Combine(tempDir, "backups");
                Directory.CreateDirectory(backupDir);
                for (int i = 1; i <= 7; i++)
                {
                    File.WriteAllText(Path.Combine(backupDir, $"backup_20260101_10000{i}.json"), "{}");
                }

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 2);
                storage.SavePackage(pkg, Path.Combine(tempDir, "quiz.json"), CreateTeams());

                var backups = Directory.GetFiles(backupDir, "backup_*.json");
                Assert.True(backups.Length <= 5);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Storage_ZipExportAndImport_BundlesMediaAndRestoresWorkingPaths()
        {
            string srcDir = Path.Combine(Path.GetTempPath(), "QuizEngineZipSrc_" + Guid.NewGuid().ToString("N"));
            string dstDir = Path.Combine(Path.GetTempPath(), "QuizEngineZipDst_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(srcDir);
            try
            {
                string imgFile = Path.Combine(srcDir, "poster.png");
                File.WriteAllBytes(imgFile, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

                var storage = new QuizStorageService();
                var pkg = storage.CreateDefaultPackage(2, 1);
                pkg.Format = QuizFormat.ImageQuiz;
                pkg.Categories[0].Questions[0].QuestionImagePath = imgFile;
                pkg.Categories[0].Questions[0].AnswerTitle = "Matrix";
                pkg.Categories[1].Questions[0].QuestionImagePath = imgFile;
                pkg.Categories[1].Questions[0].AnswerTitle = "Bonus Matrix";

                string zipPath = Path.Combine(srcDir, "portable.zip");
                int bundledCount = storage.ExportPackageAsZip(pkg, CreateTeams(), zipPath);

                Assert.Equal(1, bundledCount); // Dedupliziert identische Mediendatei!
                Assert.True(File.Exists(zipPath));

                var (imported, extractedJson) = storage.ImportPackageFromZip(zipPath, dstDir);

                Assert.True(File.Exists(extractedJson));
                string importedImg = imported.Categories[0].Questions[0].QuestionImagePath;
                Assert.StartsWith(dstDir, importedImg, StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(importedImg));
                Assert.Empty(storage.RunFullQuizCheck(imported));
            }
            finally
            {
                try { Directory.Delete(srcDir, recursive: true); } catch { }
                try { Directory.Delete(dstDir, recursive: true); } catch { }
            }
        }

        [Fact]
        public void Storage_RunFullQuizCheck_ReportsMissingItemsAndPassesWhenComplete()
        {
            var storage = new QuizStorageService();
            var pkg = storage.CreateDefaultPackage(2, 1);
            pkg.Format = QuizFormat.TextClassic;

            var initialReport = storage.RunFullQuizCheck(pkg);
            Assert.Equal(2, initialReport.Count);

            foreach (var tile in pkg.AllTiles)
            {
                tile.QuestionPromptText = "Hauptstadt von Frankreich?";
                tile.AnswerTitle = "Paris";
            }

            Assert.Empty(storage.RunFullQuizCheck(pkg));
        }

        [Fact]
        public void WysiwygImageConverters_ScaleProportionallyAcrossContainerSizes()
        {
            var offsetConv = new RelativeOffsetToPixelsConverter();
            var blurConv = new RelativeBlurRadiusConverter();

            // Offset bei Zoom 2.0: 50% container-relative Pan => Editor (200px) = 100px, Stream (1000px) = 500px (exakt 5x!)
            double editorOffset = (double)offsetConv.Convert(new object[] { 1.0, 200.0, 2.0 }, typeof(double), null!, CultureInfo.InvariantCulture);
            double streamOffset = (double)offsetConv.Convert(new object[] { 1.0, 1000.0, 2.0 }, typeof(double), null!, CultureInfo.InvariantCulture);
            Assert.Equal(5.0, streamOffset / editorOffset, precision: 5);

            // Blur-Radius bei Base 20: Editor (250px) = 5px, Stream (1000px) = 20px (exakt 4x!)
            double editorBlur = (double)blurConv.Convert(new object[] { 20.0, 250.0 }, typeof(double), null!, CultureInfo.InvariantCulture);
            double streamBlur = (double)blurConv.Convert(new object[] { 20.0, 1000.0 }, typeof(double), null!, CultureInfo.InvariantCulture);
            Assert.Equal(4.0, streamBlur / editorBlur, precision: 5);
        }
    }
}
