// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public sealed class ThemePackageFile
    {
        public int SchemaVersion { get; set; } = 1;
        public string Name { get; set; } = "Benutzerdefiniertes Theme";
        public string Author { get; set; } = "PanZuSama";
        public string Description { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public QuizDesignSettings Design { get; set; } = new();
    }

    // E6: Portabler Export & Import von Design-Themes als .qetheme-Datei (Community-Themes & Vorlagen)
    public static class ThemePackageService
    {
        public const string ThemeExtension = ".qetheme";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static void ExportTheme(QuizDesignSettings sourceDesign, string targetPath, string name, string author = "", string description = "")
        {
            ArgumentNullException.ThrowIfNull(sourceDesign);
            var copy = new QuizDesignSettings();
            copy.CopyFrom(sourceDesign);
            // Lokale Bildpfade nicht blind mitexportieren, damit das Theme auf anderen PCs sauber lädt
            if (!string.IsNullOrWhiteSpace(copy.BgImagePath) && !File.Exists(copy.BgImagePath))
                copy.BgImagePath = string.Empty;

            var pkg = new ThemePackageFile
            {
                SchemaVersion = 1,
                Name = string.IsNullOrWhiteSpace(name) ? copy.PresetName : name.Trim(),
                Author = string.IsNullOrWhiteSpace(author) ? "QuizEngine Creator" : author.Trim(),
                Description = description?.Trim() ?? string.Empty,
                CreatedAtUtc = DateTime.UtcNow,
                Design = copy
            };

            string json = JsonSerializer.Serialize(pkg, JsonOptions);
            UserSettingsService.WriteAllTextAtomic(targetPath, json);
            AppLog.Info("ThemePackage", $"Theme exportiert: '{pkg.Name}' -> {Path.GetFileName(targetPath)}");
        }

        public static ThemePackageFile ImportTheme(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("Theme-Datei wurde nicht gefunden.", filePath);

            string json = File.ReadAllText(filePath);
            var parsed = JsonSerializer.Deserialize<ThemePackageFile>(json, JsonOptions);
            if (parsed?.Design == null)
                throw new InvalidDataException("Die gewählte Datei ist kein gültiges QuizEngine-Theme (.qetheme).");

            // Fehlende Hintergrundbildpfade aus fremden PCs sicher auf Verlauf zurückfallen lassen
            if (parsed.Design.BackgroundMode == BackgroundMode.Image &&
                (string.IsNullOrWhiteSpace(parsed.Design.BgImagePath) || !File.Exists(parsed.Design.BgImagePath)))
            {
                parsed.Design.BackgroundMode = BackgroundMode.LinearGradient;
                parsed.Design.BgImagePath = string.Empty;
            }

            if (string.IsNullOrWhiteSpace(parsed.Name))
                parsed.Name = Path.GetFileNameWithoutExtension(filePath);

            AppLog.Info("ThemePackage", $"Theme importiert: '{parsed.Name}'");
            return parsed;
        }
    }
}
