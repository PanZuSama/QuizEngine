// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using QuizEngine.Helpers;
using QuizEngine.Services;

namespace QuizEngine.Models
{
    public class Team : INotifyPropertyChanged
    {
        public static readonly string[] DefaultBuzzerKeys = { "Q", "P", "C", "M", "U", "B" };

        private int _id;
        private string _name = string.Empty;
        private string _colorHex = "#38BDF8";
        private string _buzzerKey = string.Empty;
        private int _score;

        public static string GetDefaultBuzzerKey(int zeroBasedIndex) =>
            zeroBasedIndex >= 0 && zeroBasedIndex < DefaultBuzzerKeys.Length
                ? DefaultBuzzerKeys[zeroBasedIndex]
                : string.Empty;

        public int Id
        {
            get => _id;
            set { _id = value; OnPropertyChanged(); }
        }

        public string Name
        {
            get => _name;
            set
            {
                string safe = value ?? string.Empty;
                if (_name == safe) return;
                _name = safe;
                OnPropertyChanged();
            }
        }

        public string ColorHex
        {
            get => _colorHex;
            set
            {
                string safe = value ?? "#38BDF8";
                if (_colorHex == safe) return;
                _colorHex = safe;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsValidColorHex));
            }
        }

        [JsonIgnore]
        public bool IsValidColorHex => ColorPaletteHelper.IsValidHex(ColorHex);

        public string BuzzerKey
        {
            get => _buzzerKey;
            set
            {
                string safe = (value ?? string.Empty).Trim().ToUpperInvariant();
                if (safe.Length > 4) safe = safe[..4];
                if (_buzzerKey == safe) return;
                _buzzerKey = safe;
                OnPropertyChanged();
            }
        }

        public int Score
        {
            get => _score;
            set
            {
                if (_score == value) return;
                _score = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ScoreLabel));
            }
        }

        [JsonIgnore]
        public string ScoreLabel => LocalizationService.T($"{Score} Pkt", $"{Score} pts");

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(ScoreLabel));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
