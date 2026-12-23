// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.Json;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public sealed class QuizMigrationResult
    {
        public int SourceVersion { get; init; }
        public int TargetVersion { get; init; }
        public bool IsNewerThanSupported { get; init; }
        public List<string> AppliedSteps { get; init; } = [];
        public bool WasMigrated => AppliedSteps.Count > 0;
    }

    // E7: Versionierte Schema-Migrations-Pipeline für .quiz / .qez Dateien (rückwärts- & vorwärtskompatibel)
    public static class QuizPackageMigrator
    {
        public const int CurrentSchemaVersion = QuizPackage.CurrentSchemaVersion;

        public static int DetectRawSchemaVersion(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return 1;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return 1;

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals("SchemaVersion", StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.Number &&
                        prop.Value.TryGetInt32(out int ver) &&
                        ver >= 1)
                    {
                        return ver;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizMigrator", "SchemaVersion konnte nicht aus JSON gelesen werden – behandle als v1.", ex);
            }
            return 1;
        }

        public static QuizMigrationResult MigrateToCurrent(QuizPackage package, int sourceVersion)
        {
            ArgumentNullException.ThrowIfNull(package);
            int normalizedSource = Math.Max(1, sourceVersion);
            var steps = new List<string>();

            if (normalizedSource > CurrentSchemaVersion)
            {
                AppLog.Warn("QuizMigrator",
                    $"Quiz-Datei nutzt SchemaVersion {normalizedSource} (unterstützt bis v{CurrentSchemaVersion}) – lade best-effort.");
                return new QuizMigrationResult
                {
                    SourceVersion = normalizedSource,
                    TargetVersion = normalizedSource,
                    IsNewerThanSupported = true,
                    AppliedSteps = steps
                };
            }

            // Migration v1 -> v2: Legacy-Videodateien, Team-Buzzer-Tasten & Normalisierung
            if (normalizedSource < 2)
            {
                int migratedVideoTiles = 0;
                foreach (var tile in package.AllTiles)
                {
                    if (tile.IsAudioSourceVideo &&
                        !tile.ShowQuestionVideoVisual &&
                        string.IsNullOrWhiteSpace(tile.RevealVideoFilePath))
                    {
                        tile.RevealVideoFilePath = tile.AudioFilePath;
                        tile.RevealStartSeconds = tile.CueStartSeconds;
                        tile.RevealEndSeconds = tile.CueEndSeconds;
                        migratedVideoTiles++;
                    }
                }

                int assignedBuzzerKeys = 0;
                for (int i = 0; i < package.SavedTeams.Count; i++)
                {
                    var team = package.SavedTeams[i];
                    if (string.IsNullOrWhiteSpace(team.BuzzerKey))
                    {
                        team.BuzzerKey = Team.GetDefaultBuzzerKey(i);
                        assignedBuzzerKeys++;
                    }
                }

                steps.Add($"v1→v2 (Legacy-Video-Kacheln: {migratedVideoTiles}, Buzzer-Tasten: {assignedBuzzerKeys})");
            }

            // Migration v2 -> v3: Fragetyp-Plugin-Synchronisierung (MC-Kacheln auf QuestionKind.MultipleChoice)
            if (normalizedSource < 3)
            {
                int migratedMcKinds = 0;
                foreach (var tile in package.AllTiles)
                {
                    if (tile.Kind == Models.QuestionKinds.QuestionKind.Standard && tile.HasMultipleChoiceOptions)
                    {
                        tile.Kind = Models.QuestionKinds.QuestionKind.MultipleChoice;
                        migratedMcKinds++;
                    }
                }
                steps.Add($"v2→v3 (MC-Fragetyp synchronisiert: {migratedMcKinds})");
            }

            package.SchemaVersion = CurrentSchemaVersion;
            package.EnsureCategoryColors();
            package.ApplyRightmostBonusRule(forceUpdateRightmost: true);

            if (steps.Count > 0)
            {
                AppLog.Info("QuizMigrator", $"Paket migriert ({string.Join("; ", steps)}).");
            }

            return new QuizMigrationResult
            {
                SourceVersion = normalizedSource,
                TargetVersion = CurrentSchemaVersion,
                IsNewerThanSupported = false,
                AppliedSteps = steps
            };
        }
    }
}
