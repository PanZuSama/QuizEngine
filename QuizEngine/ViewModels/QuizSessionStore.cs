// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using QuizEngine.Models;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W3: Gemeinsamer Single-Source-of-Truth-Store für das geladene Quiz-Dokument, Teams, Dirty-State & Modus.
    // Zentralisiert alle Model-Subscriptions an genau einer Stelle (zero Event-Leaks).
    public sealed class QuizSessionStore : ToolkitObservableObject, IDisposable
    {
        private readonly IMessenger _messenger;
        private QuizPackage _package = new();
        private string? _currentQuizFilePath;
        private bool _isDirty;
        private bool _isEditorMode = true;
        private bool _suppressDirtyTracking;

        public ObservableCollection<Team> Teams { get; } = [];

        public QuizSessionStore(IMessenger messenger)
        {
            _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
            Teams.CollectionChanged += OnTeamsCollectionChanged;
        }

        public QuizPackage Package
        {
            get => _package;
            set
            {
                if (ReferenceEquals(_package, value)) return;
                DetachPackageSubscriptions(_package);
                _package = value ?? throw new ArgumentNullException(nameof(value));
                AttachPackageSubscriptions(_package);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Design));
                OnPropertyChanged(nameof(WindowTitle));
            }
        }

        public QuizDesignSettings Design => Package.Design;

        public string? CurrentQuizFilePath
        {
            get => _currentQuizFilePath;
            set
            {
                if (string.Equals(_currentQuizFilePath, value, StringComparison.Ordinal)) return;
                _currentQuizFilePath = value;
                OnPropertyChanged();
            }
        }

        public bool IsDirty
        {
            get => _isDirty;
            set
            {
                if (_isDirty == value) return;
                _isDirty = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WindowTitle));
            }
        }

        public bool IsEditorMode
        {
            get => _isEditorMode;
            set
            {
                if (_isEditorMode == value) return;
                _isEditorMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsLiveShowMode));
            }
        }

        public bool IsLiveShowMode => !IsEditorMode;

        public bool SuppressDirtyTracking
        {
            get => _suppressDirtyTracking;
            set => _suppressDirtyTracking = value;
        }

        public string WindowTitle => string.IsNullOrWhiteSpace(Package.Title)
            ? $"QuizEngine{(IsDirty ? " *" : "")}"
            : $"QuizEngine – {Package.Title}{(IsDirty ? " *" : "")}";

        public void MarkDirty()
        {
            if (!_suppressDirtyTracking)
                IsDirty = true;
        }

        public void ReplaceDocument(
            QuizPackage package,
            IEnumerable<Team>? teams,
            string? filePath,
            bool markDirty,
            bool enterEditorMode)
        {
            _suppressDirtyTracking = true;
            try
            {
                CurrentQuizFilePath = filePath;
                Package = package;

                if (teams != null)
                {
                    Teams.Clear();
                    foreach (var team in teams)
                        Teams.Add(team);
                }

                IsEditorMode = enterEditorMode;
            }
            finally
            {
                _suppressDirtyTracking = false;
            }

            IsDirty = markDirty;
            OnPropertyChanged(nameof(WindowTitle));
        }

        public void NotifyWindowTitleChanged() => OnPropertyChanged(nameof(WindowTitle));

        private void AttachPackageSubscriptions(QuizPackage pkg)
        {
            pkg.PropertyChanged += OnPackagePropertyChanged;
            pkg.Design.PropertyChanged += OnDesignPropertyChanged;
            pkg.Categories.CollectionChanged += OnCategoriesCollectionChanged;
            foreach (var cat in pkg.Categories)
            {
                cat.PropertyChanged += OnCategoryPropertyChanged;
            }
        }

        private void DetachPackageSubscriptions(QuizPackage pkg)
        {
            pkg.PropertyChanged -= OnPackagePropertyChanged;
            pkg.Design.PropertyChanged -= OnDesignPropertyChanged;
            pkg.Categories.CollectionChanged -= OnCategoriesCollectionChanged;
            foreach (var cat in pkg.Categories)
            {
                cat.PropertyChanged -= OnCategoryPropertyChanged;
            }
        }

        private void OnPackagePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(QuizPackage.Title))
            {
                MarkDirty();
                OnPropertyChanged(nameof(WindowTitle));
                _messenger.Send(new PackageTitleChangedMessage());
            }
        }

        private void OnDesignPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            MarkDirty();
            bool refreshExtras = e.PropertyName is nameof(QuizDesignSettings.StreamLogoPath)
                or nameof(QuizDesignSettings.StreamSponsorText)
                or nameof(QuizDesignSettings.UseChromaKeyBackground)
                or nameof(QuizDesignSettings.ShowSafeAreaGuides)
                or nameof(QuizDesignSettings.IntermissionHeadline)
                or nameof(QuizDesignSettings.IntermissionSubtitle);

            if (!_suppressDirtyTracking &&
                e.PropertyName is not nameof(QuizDesignSettings.PresetName) &&
                e.PropertyName is nameof(QuizDesignSettings.BgGradientAngle)
                    or nameof(QuizDesignSettings.TileCornerRadius)
                    or nameof(QuizDesignSettings.TileFontSize)
                    or nameof(QuizDesignSettings.CardOpacity)
                    or nameof(QuizDesignSettings.BgImageDimOpacity)
                    or nameof(QuizDesignSettings.ShowAmbientSpotlights)
                    or nameof(QuizDesignSettings.UseCategoryColors))
            {
                if (!string.Equals(Package.Design.PresetName, "Benutzerdefiniert", StringComparison.Ordinal))
                    Package.Design.PresetName = "Benutzerdefiniert";
            }

            if (refreshExtras)
            {
                _messenger.Send(new DesignChangedMessage(RefreshStreamExtras: true));
            }
        }

        private void OnCategoriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
                foreach (QuizCategory cat in e.OldItems) cat.PropertyChanged -= OnCategoryPropertyChanged;
            if (e.NewItems != null)
                foreach (QuizCategory cat in e.NewItems) cat.PropertyChanged += OnCategoryPropertyChanged;
        }

        private void OnCategoryPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(QuizCategory.Title) or nameof(QuizCategory.AccentColorHex))
            {
                MarkDirty();
                if (e.PropertyName == nameof(QuizCategory.Title))
                {
                    _messenger.Send(new CategoryTitleChangedMessage());
                }
            }
        }

        private void OnTeamsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
                foreach (Team t in e.OldItems) t.PropertyChanged -= OnTeamPropertyChanged;
            if (e.NewItems != null)
                foreach (Team t in e.NewItems) t.PropertyChanged += OnTeamPropertyChanged;
        }

        private void OnTeamPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(Team.Name) or nameof(Team.ColorHex) or nameof(Team.BuzzerKey))
            {
                MarkDirty();
                _messenger.Send(new BuzzerStateDirtyMessage());
            }
        }

        public void Dispose()
        {
            DetachPackageSubscriptions(_package);
            Teams.CollectionChanged -= OnTeamsCollectionChanged;
            foreach (var team in Teams)
                team.PropertyChanged -= OnTeamPropertyChanged;
        }
    }
}
