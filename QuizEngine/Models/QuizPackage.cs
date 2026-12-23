// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace QuizEngine.Models
{
    public enum GamePhase
    {
        Setup,
        Board,
        Question,
        Reveal,
        Finished
    }

    public class QuizCategory : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString();
        private string _title = string.Empty;
        private string _accentColorHex = "#06B6D4";
        private bool _isRightmostBonus;

        public string Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        public string Title
        {
            get => _title;
            set { _title = value ?? string.Empty; OnPropertyChanged(); }
        }

        public string AccentColorHex
        {
            get => _accentColorHex;
            set { _accentColorHex = value; OnPropertyChanged(); }
        }

        [JsonIgnore]
        public bool IsRightmostBonus
        {
            get => _isRightmostBonus;
            set { _isRightmostBonus = value; OnPropertyChanged(); }
        }

        public ObservableCollection<QuestionTile> Questions { get; set; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class QuizPackage : INotifyPropertyChanged
    {
        // E7: Versioniertes Dateischema für dauerhafte Rückwärts- & Migrations-Kompatibilität
        public const int CurrentSchemaVersion = 3;

        public static readonly string[] CategoryColorPalette =
        {
            "#06B6D4", // Electric Cyan
            "#8B5CF6", // Studio Violet
            "#EC4899", // Neon Rose
            "#10B981", // Vibrant Emerald
            "#F59E0B", // Warm Gold-Amber (Bonus-Favorit)
            "#3B82F6", // Royal Azure
            "#F97316", // Sunset Orange
            "#D946EF", // Vivid Fuchsia
            "#14B8A6", // Deep Teal
            "#84CC16"  // Electric Lime
        };

        private int _schemaVersion = CurrentSchemaVersion;
        private string _title = string.Empty;
        private QuizFormat _format = QuizFormat.AudioVideo;
        private QuizDesignSettings _design = new();
        private int _pointStep = 100;
        private int _minusValue = 500;
        private bool _hasBonusCategory = true;
        private int _penaltyThreshold; // Legacy-JSON-Kompatibilität
        private bool _enableAnswerSteal;
        private bool _stealHalfPoints;
        private bool _enableGlobalBuzzer;
        private bool _pauseAudioOnBuzz = true;
        private bool _enableKeyboardBuzzer = true;

        public int SchemaVersion
        {
            get => _schemaVersion;
            set { if (_schemaVersion != value) { _schemaVersion = value; OnPropertyChanged(); } }
        }

        public string Title
        {
            get => _title;
            set { _title = value ?? string.Empty; OnPropertyChanged(); }
        }

        public QuizFormat Format
        {
            get => _format;
            set { _format = value; OnPropertyChanged(); }
        }

        public QuizDesignSettings Design
        {
            get => _design;
            set { _design = value ?? new QuizDesignSettings(); OnPropertyChanged(); }
        }

        public int PointStep
        {
            get => _pointStep;
            set { _pointStep = Math.Max(10, value); OnPropertyChanged(); }
        }

        // Optional: Aktiviert/deaktiviert die ganz rechte Bonus-/Minus-Kategorie als Fixpunkt
        public bool HasBonusCategory
        {
            get => _hasBonusCategory;
            set { _hasBonusCategory = value; OnPropertyChanged(); }
        }

        // Einheitlicher Punkte- & Minuspunkte-Wert für ALLE Fragen in der ganz rechten Bonus-Kategorie
        public int MinusValue
        {
            get => _minusValue;
            set { _minusValue = Math.Max(0, value); OnPropertyChanged(); }
        }

        public int PenaltyThreshold
        {
            get => _penaltyThreshold;
            set { _penaltyThreshold = Math.Max(0, value); OnPropertyChanged(); }
        }

        // Optionales Antwort-Klauen (spoilerfreie Abstauber-Runde nach falscher Antwort)
        public bool EnableAnswerSteal
        {
            get => _enableAnswerSteal;
            set { if (_enableAnswerSteal == value) return; _enableAnswerSteal = value; OnPropertyChanged(); }
        }

        // Optional: Beim Antwort-Klauen halbe Punkte (50%) statt volle Punkte vergeben
        public bool StealHalfPoints
        {
            get => _stealHalfPoints;
            set { if (_stealHalfPoints == value) return; _stealHalfPoints = value; OnPropertyChanged(); }
        }

        // Optional: Globaler Buzzer-Modus für ALLE Fragen (sonst nur bei Sonderfrage „Alle Teams / Buzzer“ oder Steal)
        public bool EnableGlobalBuzzer
        {
            get => _enableGlobalBuzzer;
            set { if (_enableGlobalBuzzer == value) return; _enableGlobalBuzzer = value; OnPropertyChanged(); }
        }

        // Pausiert laufende Frage-Audio automatisch, sobald ein Team buzzert
        public bool PauseAudioOnBuzz
        {
            get => _pauseAudioOnBuzz;
            set { if (_pauseAudioOnBuzz == value) return; _pauseAudioOnBuzz = value; OnPropertyChanged(); }
        }

        // Aktiviert lokale PC-Tastatur-Buzzer-Tasten pro Team (z. B. Q / P / C / M)
        public bool EnableKeyboardBuzzer
        {
            get => _enableKeyboardBuzzer;
            set { if (_enableKeyboardBuzzer == value) return; _enableKeyboardBuzzer = value; OnPropertyChanged(); }
        }

        public ObservableCollection<QuizCategory> Categories { get; set; } = new();
        public ObservableCollection<Team> SavedTeams { get; set; } = new();

        [JsonIgnore]
        public IEnumerable<QuestionTile> AllTiles =>
            Categories.SelectMany(c => c.Questions);

        [JsonIgnore]
        public QuizCategory? BonusCategory =>
            HasBonusCategory && Categories.Count > 0 ? Categories[^1] : null;

        public bool IsTileInRightmostCategory(QuestionTile? tile) =>
            tile != null && BonusCategory != null && BonusCategory.Questions.Contains(tile);

        // Passt Kategorien- und Fragenanzahl dynamisch an.
        // Ist HasBonusCategory aktiv, ist die ganz rechte Kategorie ein Fixpunkt: neue Kategorien werden DAVOR eingefügt
        // und beim Verkleinern wird die Kategorie vor dem Fixpunkt entfernt.
        public void ResizeBoard(int categoryCount, int questionsPerCategory)
        {
            categoryCount = Math.Clamp(categoryCount, 1, 10);
            questionsPerCategory = Math.Clamp(questionsPerCategory, 1, 10);

            if (Categories.Count == 0)
            {
                for (int i = 0; i < categoryCount; i++)
                {
                    bool isBonus = HasBonusCategory && (i == categoryCount - 1);
                    Categories.Add(new QuizCategory
                    {
                        Title = isBonus ? "Bonus-Runde" : $"Kategorie {i + 1}",
                        AccentColorHex = PickNextCategoryColor(isBonus)
                    });
                }
            }
            else
            {
                while (Categories.Count < categoryCount)
                {
                    if (HasBonusCategory && Categories.Count > 0)
                    {
                        int insertIndex = Categories.Count - 1;
                        Categories.Insert(insertIndex, new QuizCategory
                        {
                            Title = $"Kategorie {insertIndex + 1}",
                            AccentColorHex = PickNextCategoryColor(preferBonusGold: false)
                        });
                    }
                    else
                    {
                        Categories.Add(new QuizCategory
                        {
                            Title = $"Kategorie {Categories.Count + 1}",
                            AccentColorHex = PickNextCategoryColor(preferBonusGold: false)
                        });
                    }
                }

                while (Categories.Count > categoryCount)
                {
                    int removeIndex = (HasBonusCategory && Categories.Count >= 2)
                        ? Categories.Count - 2
                        : Categories.Count - 1;
                    Categories.RemoveAt(removeIndex);
                }
            }

            for (int c = 0; c < Categories.Count; c++)
            {
                var category = Categories[c];
                bool isBonus = HasBonusCategory && (c == Categories.Count - 1);

                while (category.Questions.Count < questionsPerCategory)
                {
                    int index = category.Questions.Count;
                    int points = isBonus ? MinusValue : (index + 1) * PointStep;
                    category.Questions.Add(new QuestionTile
                    {
                        Points = points,
                        PenaltyOnWrong = isBonus ? MinusValue : 0
                    });
                }

                while (category.Questions.Count > questionsPerCategory)
                {
                    category.Questions.RemoveAt(category.Questions.Count - 1);
                }
            }

            EnsureCategoryColors();
            ApplyRightmostBonusRule(forceUpdateRightmost: true);
        }

        // Verschiebt eine beliebige Kategorie dynamisch an eine neue Position und aktualisiert die Minus-Regel
        public bool MoveCategory(int oldIndex, int newIndex)
        {
            if (oldIndex < 0 || oldIndex >= Categories.Count) return false;
            if (newIndex < 0 || newIndex >= Categories.Count) return false;
            if (oldIndex == newIndex) return false;

            Categories.Move(oldIndex, newIndex);
            ApplyRightmostBonusRule(forceUpdateRightmost: true);
            return true;
        }

        // Wendet die Positionsregel für die optionale Bonus-Kategorie sowie individuelle Risiko-Sonderfragen an:
        // - Ist HasBonusCategory aktiv: ALLE Fragen ganz rechts erhalten denselben MinusValue.
        // - Alle anderen Kategorien: reguläre Punktestaffel (bei Austritt aus Bonus) & Penalty nur bei einzelner Risiko-Sonderfrage.
        public void ApplyRightmostBonusRule(bool forceUpdateRightmost = false)
        {
            int lastIndex = Categories.Count - 1;
            for (int i = 0; i < Categories.Count; i++)
            {
                var category = Categories[i];
                bool wasBonus = category.IsRightmostBonus;
                bool isBonus = HasBonusCategory && (i == lastIndex);
                category.IsRightmostBonus = isBonus;

                if (isBonus)
                {
                    if (forceUpdateRightmost || !wasBonus)
                    {
                        foreach (var tile in category.Questions)
                        {
                            tile.Points = MinusValue;
                            tile.PenaltyOnWrong = MinusValue;
                        }
                    }
                }
                else
                {
                    for (int row = 0; row < category.Questions.Count; row++)
                    {
                        var tile = category.Questions[row];
                        if (wasBonus)
                        {
                            tile.Points = (row + 1) * PointStep;
                        }

                        tile.PenaltyOnWrong = (tile.IsSpecialQuestion && tile.IsRiskQuestion)
                            ? tile.Points
                            : 0;
                    }
                }
            }
        }

        public void EnsureCategoryColors()
        {
            for (int i = 0; i < Categories.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(Categories[i].AccentColorHex))
                {
                    Categories[i].AccentColorHex = CategoryColorPalette[i % CategoryColorPalette.Length];
                }
            }
        }

        public bool HasAnyCustomPointTiles()
        {
            int lastIndex = Categories.Count - 1;
            for (int c = 0; c < Categories.Count; c++)
            {
                bool isBonus = HasBonusCategory && (c == lastIndex);
                if (isBonus) continue;
                var cat = Categories[c];
                for (int i = 0; i < cat.Questions.Count; i++)
                {
                    if (cat.Questions[i].HasCustomPoints) return true;
                }
            }
            return false;
        }

        public void RecalculatePointsAndPenalties(bool overwriteCustomPoints = false)
        {
            int lastIndex = Categories.Count - 1;
            for (int c = 0; c < Categories.Count; c++)
            {
                var category = Categories[c];
                bool isBonus = HasBonusCategory && (c == lastIndex);
                category.IsRightmostBonus = isBonus;

                for (int i = 0; i < category.Questions.Count; i++)
                {
                    var tile = category.Questions[i];
                    if (isBonus)
                    {
                        tile.Points = MinusValue;
                        tile.PenaltyOnWrong = MinusValue;
                    }
                    else
                    {
                        if (overwriteCustomPoints || !tile.HasCustomPoints)
                        {
                            tile.Points = (i + 1) * PointStep;
                            tile.HasCustomPoints = false;
                        }
                        tile.PenaltyOnWrong = (tile.IsSpecialQuestion && tile.IsRiskQuestion)
                            ? tile.Points
                            : 0;
                    }
                }
            }
        }

        private string PickNextCategoryColor(bool preferBonusGold)
        {
            if (preferBonusGold) return "#F59E0B";

            var used = new HashSet<string>(
                Categories.Select(c => c.AccentColorHex),
                StringComparer.OrdinalIgnoreCase);

            foreach (var color in CategoryColorPalette)
            {
                if (!used.Contains(color))
                    return color;
            }

            return CategoryColorPalette[Categories.Count % CategoryColorPalette.Length];
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
