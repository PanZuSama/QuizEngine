// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    public sealed class CommandPaletteItem
    {
        public string Icon { get; init; } = "⚡";
        public string Title { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Shortcut { get; init; } = string.Empty;
        public string Keywords { get; init; } = string.Empty;
        public Func<bool>? CanExecute { get; init; }
        public Action Execute { get; init; } = () => { };
    }

    // U5: Schnellsuche & Befehlspalette (Strg+K) für Studio-Aktionen & Kachel-Sprünge (CommunityToolkit.Mvvm)
    public sealed partial class CommandPaletteViewModel : ToolkitObservableObject
    {
        private readonly Func<IEnumerable<CommandPaletteItem>> _itemProvider;
        private readonly Action _closePalette;
        private List<CommandPaletteItem> _allItems = [];

        [ObservableProperty]
        private string _searchQuery = string.Empty;

        [ObservableProperty]
        private int _selectedIndex;

        public ObservableCollection<CommandPaletteItem> FilteredItems { get; } = [];
        public bool HasResults => FilteredItems.Count > 0;

        public CommandPaletteViewModel(Func<IEnumerable<CommandPaletteItem>> itemProvider, Action closePalette)
        {
            _itemProvider = itemProvider;
            _closePalette = closePalette;
        }

        public void RefreshAndReset()
        {
            _allItems = _itemProvider()
                .Where(i => i.CanExecute == null || i.CanExecute())
                .ToList();
            SearchQuery = string.Empty;
            ApplyFilter();
        }

        partial void OnSearchQueryChanged(string value) => ApplyFilter();

        public void MoveSelection(int delta)
        {
            if (FilteredItems.Count == 0) return;
            SelectedIndex = (SelectedIndex + delta + FilteredItems.Count) % FilteredItems.Count;
        }

        public bool ExecuteSelected()
        {
            if (FilteredItems.Count == 0) return false;
            int idx = Math.Clamp(SelectedIndex, 0, FilteredItems.Count - 1);
            return ExecuteItem(FilteredItems[idx]);
        }

        public bool ExecuteItem(CommandPaletteItem? item)
        {
            if (item == null) return false;
            _closePalette();
            item.Execute();
            return true;
        }

        private void ApplyFilter()
        {
            FilteredItems.Clear();
            string q = SearchQuery.Trim();

            IEnumerable<CommandPaletteItem> matches;
            if (string.IsNullOrEmpty(q))
            {
                matches = _allItems.Take(20);
            }
            else
            {
                string[] terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                matches = _allItems
                    .Where(item =>
                    {
                        string haystack = $"{item.Title} {item.Category} {item.Keywords} {item.Shortcut}";
                        return terms.All(t => haystack.Contains(t, StringComparison.OrdinalIgnoreCase));
                    })
                    .OrderByDescending(item => item.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(item => item.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .Take(25);
            }

            foreach (var m in matches)
                FilteredItems.Add(m);

            SelectedIndex = FilteredItems.Count > 0 ? 0 : -1;
            OnPropertyChanged(nameof(HasResults));
        }
    }
}
