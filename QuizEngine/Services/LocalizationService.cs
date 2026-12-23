// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace QuizEngine.Services
{
    public enum AppLanguage
    {
        German,
        English
    }

    // U11: Leichtgewichtige Live-Lokalisierung (DE / EN) mit INotifyPropertyChanged für sofortigen Sprachwechsel
    public sealed class LocalizationService : INotifyPropertyChanged
    {
        public static LocalizationService Instance { get; } = new();

        private static readonly Dictionary<string, (string De, string En)> Strings = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Stage.Format"] = ("① Format", "① Format"),
            ["Stage.Design"] = ("② Design-Studio", "② Design Studio"),
            ["Stage.Board"] = ("③ Board & Regie", "③ Board & Control"),
            ["Header.FileTools"] = ("☰ Datei & Tools", "☰ File & Tools"),
            ["Header.CommandPalette"] = ("⌘ Befehle (Strg+K)", "⌘ Commands (Ctrl+K)"),
            ["Header.Stream"] = ("📺 Stream", "📺 Stream"),
            ["Header.StreamActive"] = ("🟢 Stream aktiv", "🟢 Stream Live"),
            ["Stream.IntermissionTitle"] = ("GLEICH GEHT'S WEITER", "WE'LL BE RIGHT BACK"),
            ["Stream.IntermissionSub"] = ("Kurze Show-Pause – schnappt euch ein Getränk!", "Short show break – grab a drink!"),
            ["Stream.Correct"] = ("✔ RICHTIG", "✔ CORRECT"),
            ["Stream.Wrong"] = ("✖ FALSCH", "✖ WRONG"),
            ["Menu.SaveFast"] = ("💾  Schnell speichern (.quiz)", "💾  Quick Save (.quiz)"),
            ["Menu.ExportQez"] = ("📦  Als teilbare Datei exportieren (.qez)", "📦  Export Shareable Package (.qez)"),
            ["Menu.QuizCheck"] = ("✔  Quiz-Check ausführen (Medien & Lösungen)", "✔  Run Quiz Check (Media & Answers)"),
            ["Menu.DemoClassic"] = ("🎯  Demo-Quiz laden: Klassisch & MC", "🎯  Load Demo Quiz: Classic & MC"),
            ["Menu.DemoMixed"] = ("✨  Demo-Quiz laden: Show-Mix (Buzzer)", "✨  Load Demo Quiz: Mixed Show (Buzzer)"),
            ["Menu.ExportTheme"] = ("🎨  Aktuelles Design als Theme exportieren (.qetheme)", "🎨  Export Current Design as Theme (.qetheme)"),
            ["Menu.ImportTheme"] = ("🖌  Design-Theme importieren (.qetheme)", "🖌  Import Design Theme (.qetheme)"),
            ["Menu.LanguageToggle"] = ("🌍  Sprache: Deutsch → English", "🌍  Language: English → Deutsch")
        };

        private AppLanguage _currentLanguage = AppLanguage.German;

        public event PropertyChangedEventHandler? PropertyChanged;

        public AppLanguage CurrentLanguage
        {
            get => _currentLanguage;
            set
            {
                if (_currentLanguage == value) return;
                _currentLanguage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageCode)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            }
        }

        public string LanguageCode => CurrentLanguage == AppLanguage.English ? "en-US" : "de-DE";

        public string this[string key] => Get(key);

        public string Get(string key)
        {
            if (Strings.TryGetValue(key, out var pair))
                return CurrentLanguage == AppLanguage.English ? pair.En : pair.De;
            return key;
        }

        public void SetLanguageCode(string? code)
        {
            CurrentLanguage = !string.IsNullOrWhiteSpace(code) && code.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                ? AppLanguage.English
                : AppLanguage.German;
        }
    }
}
