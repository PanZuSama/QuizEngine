// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using QuizEngine.Models;
using QuizEngine.Services;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    public enum EditorWorkspaceViewMode
    {
        Board = 0,
        Table = 1,
        MediaLibrary = 2
    }

    public enum EditorTileFilterMode
    {
        All = 0,
        Incomplete = 1,
        Special = 2,
        MultipleChoice = 3
    }

    // U4: Tabellen-Quick-Editor-Zeile mit Mehrfachauswahl für Bulk-Aktionen
    public sealed class EditableTileRow : ToolkitObservableObject
    {
        private readonly Action _onSelectionChanged;
        private bool _isSelectedForBulk;

        public QuizCategory Category { get; }
        public QuestionTile Tile { get; }
        public bool IsReady { get; }

        public string CategoryTitle => Category.Title;
        public string ReadinessBadge => IsReady ? "✔" : "⚠";

        public bool IsSelectedForBulk
        {
            get => _isSelectedForBulk;
            set
            {
                if (_isSelectedForBulk == value) return;
                _isSelectedForBulk = value;
                OnPropertyChanged();
                _onSelectionChanged();
            }
        }

        public EditableTileRow(QuizCategory category, QuestionTile tile, bool isReady, Action onSelectionChanged)
        {
            Category = category;
            Tile = tile;
            IsReady = isReady;
            _onSelectionChanged = onSelectionChanged;
        }
    }

    // U4: Deduplizierter Medien-Bibliothek-Eintrag über alle Kacheln im aktuellen Quiz
    public sealed class MediaLibraryEntry
    {
        public string FilePath { get; init; } = string.Empty;
        public string FileName => string.IsNullOrWhiteSpace(FilePath) ? string.Empty : Path.GetFileName(FilePath);
        public string MediaKind { get; init; } = "Audio"; // "Audio" | "Video" | "Image"
        public int UsageCount { get; init; }
        public bool Exists { get; init; }

        public string KindBadge => MediaKind switch
        {
            "Video" => LocalizationService.T("🎬 Video", "🎬 Video"),
            "Image" => LocalizationService.T("🖼 Bild", "🖼 Image"),
            _ => LocalizationService.T("🎵 Audio", "🎵 Audio")
        };

        public string UsageBadge => UsageCount == 1
            ? LocalizationService.T("1× verwendet", "Used 1×")
            : LocalizationService.T($"{UsageCount}× verwendet", $"Used {UsageCount}×");

        public string AvailabilityLabel => Exists
            ? LocalizationService.T("🟢 Verfügbar", "🟢 Available")
            : LocalizationService.T("🔴 Datei fehlt", "🔴 File missing");
    }
}
