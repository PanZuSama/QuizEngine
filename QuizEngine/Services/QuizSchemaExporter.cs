// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using QuizEngine.Models;
using QuizEngine.Models.QuestionKinds;

namespace QuizEngine.Services
{
    // E7: Offizielles JSON Schema (Draft 2020-12) für QuizEngine .quiz / .json Dateien (SchemaVersion 3).
    // Ermöglicht IDE-Autovervollständigung, KI-Quiz-Generatoren und externe Community-Tools.
    public static class QuizSchemaExporter
    {
        private static readonly JsonSerializerOptions SchemaJsonOptions = new()
        {
            WriteIndented = true,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };

        public static string BuildQuizPackageSchemaJson()
        {
            var root = new JsonObject
            {
                ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
                ["$id"] = "https://raw.githubusercontent.com/PanZuSama/QuizEngine/main/docs/quiz.schema.json",
                ["title"] = "QuizEngine QuizPackage (SchemaVersion 3)",
                ["description"] = "Dokumentiertes JSON-Format für QuizEngine .quiz / .json Projektdateien (https://github.com/PanZuSama/QuizEngine).",
                ["type"] = "object",
                ["required"] = new JsonArray("SchemaVersion", "Title", "Format", "Categories"),
                ["properties"] = new JsonObject
                {
                    ["SchemaVersion"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["minimum"] = 1,
                        ["maximum"] = QuizPackage.CurrentSchemaVersion,
                        ["default"] = QuizPackage.CurrentSchemaVersion
                    },
                    ["Title"] = new JsonObject { ["type"] = "string" },
                    ["Format"] = BuildEnumSchema<QuizFormat>(),
                    ["PointStep"] = new JsonObject { ["type"] = "integer", ["minimum"] = 10, ["default"] = 100 },
                    ["HasBonusCategory"] = new JsonObject { ["type"] = "boolean", ["default"] = true },
                    ["BonusCategoryPenalty"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["default"] = 200 },
                    ["EnableAnswerSteal"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["StealHalfPoints"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["EnableGlobalBuzzer"] = new JsonObject { ["type"] = "boolean", ["default"] = false },
                    ["PauseAudioOnBuzz"] = new JsonObject { ["type"] = "boolean", ["default"] = true },
                    ["EnableKeyboardBuzzer"] = new JsonObject { ["type"] = "boolean", ["default"] = true },
                    ["Design"] = new JsonObject { ["$ref"] = "#/$defs/QuizDesignSettings" },
                    ["Categories"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["minItems"] = 1,
                        ["maxItems"] = 10,
                        ["items"] = new JsonObject { ["$ref"] = "#/$defs/QuizCategory" }
                    },
                    ["SavedTeams"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = new JsonObject { ["$ref"] = "#/$defs/Team" }
                    }
                },
                ["$defs"] = new JsonObject
                {
                    ["QuizCategory"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["required"] = new JsonArray("Title", "Questions"),
                        ["properties"] = new JsonObject
                        {
                            ["Id"] = new JsonObject { ["type"] = "string" },
                            ["Title"] = new JsonObject { ["type"] = "string" },
                            ["AccentColorHex"] = new JsonObject { ["type"] = "string", ["pattern"] = "^#[0-9A-Fa-f]{6,8}$" },
                            ["Questions"] = new JsonObject
                            {
                                ["type"] = "array",
                                ["minItems"] = 1,
                                ["maxItems"] = 10,
                                ["items"] = new JsonObject { ["$ref"] = "#/$defs/QuestionTile" }
                            }
                        }
                    },
                    ["QuestionTile"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["required"] = new JsonArray("Points"),
                        ["properties"] = new JsonObject
                        {
                            ["Id"] = new JsonObject { ["type"] = "string" },
                            ["Points"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0 },
                            ["HasCustomPoints"] = new JsonObject { ["type"] = "boolean" },
                            ["Kind"] = BuildEnumSchema<QuestionKind>(),
                            ["QuestionPromptText"] = new JsonObject { ["type"] = "string" },
                            ["AnswerTitle"] = new JsonObject { ["type"] = "string" },
                            ["AnswerSubtitle"] = new JsonObject { ["type"] = "string" },
                            ["AudioFilePath"] = new JsonObject { ["type"] = "string" },
                            ["CueStartSeconds"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 },
                            ["CueEndSeconds"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 },
                            ["AudioVolume"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 },
                            ["ShowQuestionVideoVisual"] = new JsonObject { ["type"] = "boolean" },
                            ["MuteQuestionVideo"] = new JsonObject { ["type"] = "boolean" },
                            ["RevealVideoFilePath"] = new JsonObject { ["type"] = "string" },
                            ["RevealStartSeconds"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 },
                            ["RevealEndSeconds"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 },
                            ["RevealVideoVolume"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 },
                            ["QuestionImagePath"] = new JsonObject { ["type"] = "string" },
                            ["RevealImagePath"] = new JsonObject { ["type"] = "string" },
                            ["ImageBlurRadius"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 45 },
                            ["ImageZoom"] = new JsonObject { ["type"] = "number", ["minimum"] = 1, ["maximum"] = 3.5 },
                            ["IsMultipleChoice"] = new JsonObject { ["type"] = "boolean" },
                            ["OptionA"] = new JsonObject { ["type"] = "string" },
                            ["OptionB"] = new JsonObject { ["type"] = "string" },
                            ["OptionC"] = new JsonObject { ["type"] = "string" },
                            ["OptionD"] = new JsonObject { ["type"] = "string" },
                            ["CorrectOptionIndex"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 3 },
                            ["EstimationTargetValue"] = new JsonObject { ["type"] = "number" },
                            ["EstimationUnit"] = new JsonObject { ["type"] = "string" },
                            ["OrderingItemsRaw"] = new JsonObject { ["type"] = "string" },
                            ["HotSeatNotes"] = new JsonObject { ["type"] = "string" },
                            ["AnswerTimerSeconds"] = new JsonObject { ["type"] = "integer", ["minimum"] = 0, ["maximum"] = 300 },
                            ["IsSpecialQuestion"] = new JsonObject { ["type"] = "boolean" },
                            ["IsDoublePoints"] = new JsonObject { ["type"] = "boolean" },
                            ["IsRiskQuestion"] = new JsonObject { ["type"] = "boolean" },
                            ["IsAllTeamsBuzzer"] = new JsonObject { ["type"] = "boolean" },
                            ["IsOneShotAudio"] = new JsonObject { ["type"] = "boolean" },
                            ["SpecialQuestionNote"] = new JsonObject { ["type"] = "string" }
                        }
                    },
                    ["QuizDesignSettings"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["PresetName"] = new JsonObject { ["type"] = "string" },
                            ["BackgroundMode"] = BuildEnumSchema<BackgroundMode>(),
                            ["BgColor1Hex"] = new JsonObject { ["type"] = "string" },
                            ["BgColor2Hex"] = new JsonObject { ["type"] = "string" },
                            ["BgGradientAngle"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 360 },
                            ["PrimaryAccentHex"] = new JsonObject { ["type"] = "string" },
                            ["SecondaryAccentHex"] = new JsonObject { ["type"] = "string" },
                            ["CardSurfaceHex"] = new JsonObject { ["type"] = "string" },
                            ["CardOpacity"] = new JsonObject { ["type"] = "number", ["minimum"] = 0.35, ["maximum"] = 1.0 },
                            ["TileStyle"] = BuildEnumSchema<TileVisualStyle>(),
                            ["CategoryHeaderStyle"] = BuildEnumSchema<CategoryHeaderStyle>(),
                            ["HeaderStyle"] = BuildEnumSchema<HeaderVisualStyle>(),
                            ["FontFamilyName"] = new JsonObject { ["type"] = "string" }
                        }
                    },
                    ["Team"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["required"] = new JsonArray("Name"),
                        ["properties"] = new JsonObject
                        {
                            ["Id"] = new JsonObject { ["type"] = "integer" },
                            ["Name"] = new JsonObject { ["type"] = "string" },
                            ["ColorHex"] = new JsonObject { ["type"] = "string" },
                            ["BuzzerKey"] = new JsonObject { ["type"] = "string" },
                            ["Score"] = new JsonObject { ["type"] = "integer" }
                        }
                    }
                }
            };

            return root.ToJsonString(SchemaJsonOptions);
        }

        public static void ExportSchema(string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Zielpfad darf nicht leer sein.", nameof(targetPath));

            string json = BuildQuizPackageSchemaJson();
            UserSettingsService.WriteAllTextAtomic(targetPath, json);
            AppLog.Info("QuizSchemaExporter", $"JSON-Schema exportiert: {Path.GetFileName(targetPath)}");
        }

        private static JsonObject BuildEnumSchema<TEnum>() where TEnum : struct, Enum
        {
            var names = new JsonArray();
            var ints = new JsonArray();
            foreach (TEnum val in Enum.GetValues<TEnum>())
            {
                names.Add(val.ToString());
                ints.Add(Convert.ToInt32(val, System.Globalization.CultureInfo.InvariantCulture));
            }
            return new JsonObject
            {
                ["oneOf"] = new JsonArray
                {
                    new JsonObject { ["type"] = "integer", ["enum"] = ints },
                    new JsonObject { ["type"] = "string", ["enum"] = names }
                }
            };
        }
    }
}
