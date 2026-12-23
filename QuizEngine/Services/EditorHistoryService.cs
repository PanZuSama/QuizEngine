// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.Json;
using QuizEngine.Helpers;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public sealed record EditorHistorySnapshot(string Label, string PackageJson, string? SelectedTileId);

    // U3: Vollständiges Editor-Undo & Redo (trennt Bearbeitungs-Verlauf sauber vom Live-Spiel-Undo!)
    public sealed class EditorHistoryService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly List<EditorHistorySnapshot> _undoStack = [];
        private readonly List<EditorHistorySnapshot> _redoStack = [];
        private readonly int _maxEntries;

        public EditorHistoryService(int maxEntries = AppDefaults.MaxEditorUndoSnapshots)
        {
            _maxEntries = Math.Max(5, maxEntries);
        }

        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;
        public int UndoCount => _undoStack.Count;
        public int RedoCount => _redoStack.Count;
        public string? NextUndoLabel => CanUndo ? _undoStack[^1].Label : null;
        public string? NextRedoLabel => CanRedo ? _redoStack[^1].Label : null;

        public void RecordSnapshot(string actionLabel, QuizPackage package, string? selectedTileId)
        {
            ArgumentNullException.ThrowIfNull(package);
            string json = JsonSerializer.Serialize(package, JsonOptions);
            _undoStack.Add(new EditorHistorySnapshot(actionLabel, json, selectedTileId));
            if (_undoStack.Count > _maxEntries)
            {
                _undoStack.RemoveAt(0);
            }
            _redoStack.Clear();
        }

        public (QuizPackage Package, string? SelectedTileId, string Label)? Undo(QuizPackage currentPackage, string? currentSelectedTileId)
        {
            if (!CanUndo) return null;
            var target = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);

            string currentJson = JsonSerializer.Serialize(currentPackage, JsonOptions);
            _redoStack.Add(new EditorHistorySnapshot(target.Label, currentJson, currentSelectedTileId));

            var restored = DeserializeSnapshot(target.PackageJson);
            return (restored, target.SelectedTileId, target.Label);
        }

        public (QuizPackage Package, string? SelectedTileId, string Label)? Redo(QuizPackage currentPackage, string? currentSelectedTileId)
        {
            if (!CanRedo) return null;
            var target = _redoStack[^1];
            _redoStack.RemoveAt(_redoStack.Count - 1);

            string currentJson = JsonSerializer.Serialize(currentPackage, JsonOptions);
            _undoStack.Add(new EditorHistorySnapshot(target.Label, currentJson, currentSelectedTileId));

            var restored = DeserializeSnapshot(target.PackageJson);
            return (restored, target.SelectedTileId, target.Label);
        }

        public void Clear()
        {
            _undoStack.Clear();
            _redoStack.Clear();
        }

        private static QuizPackage DeserializeSnapshot(string json)
        {
            var pkg = JsonSerializer.Deserialize<QuizPackage>(json, JsonOptions) ?? new QuizPackage();
            pkg.EnsureCategoryColors();
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);
            return pkg;
        }
    }
}
