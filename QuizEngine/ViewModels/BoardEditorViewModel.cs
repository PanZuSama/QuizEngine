// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Models.QuestionKinds;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2 / W3: Vollständig entkoppeltes Board-, Format-, Inspector-, Quiz-Check-, Team-Setup- & Editor-Undo-ViewModel
    public sealed partial class BoardEditorViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly QuizSessionStore _store;
        private readonly IQuizStorageService _storage;
        private readonly AudioEngine _audio;
        private readonly Func<int> _getHostMonitorDevice;
        private readonly Func<GamePhase> _getGamePhase;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly IUiDispatcher _dispatcher;
        private readonly IMessenger _messenger;

        private QuestionTile? _selectedTile;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDockedTileInspector))]
        private bool _isTileInspectorOpen = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsInspectorTabMedia))]
        [NotifyPropertyChangedFor(nameof(IsInspectorTabRules))]
        private int _tileInspectorTab;

        [ObservableProperty]
        private bool _isQuizCheckPreStartMode;

        // U4: Editor Board-Filter, Tabellen-Quick-Editor & Medien-Bibliothek
        private EditorWorkspaceViewMode _workspaceViewMode = EditorWorkspaceViewMode.Board;
        private EditorTileFilterMode _editorFilterMode = EditorTileFilterMode.All;
        private string _editorFilterQuery = string.Empty;
        private int _bulkTimerSeconds = 30;
        private EditableTileRow? _selectedTableRow;

        public EditorHistoryService EditorHistory { get; } = new();
        public TileEditorViewModel TileEditor { get; }
        public ObservableCollection<QuizCheckIssue> QuizCheckIssues { get; } = [];
        public ObservableCollection<EditableTileRow> FilteredTableRows { get; } = [];
        public ObservableCollection<MediaLibraryEntry> MediaLibraryItems { get; } = [];
        public IReadOnlyList<IQuestionKindPlugin> AvailableQuestionKinds => QuestionKindRegistry.All;

        private QuizPackage Package => _store.Package;
        private ObservableCollection<Team> Teams => _store.Teams;
        private bool IsSetupPhase => _getGamePhase() == GamePhase.Setup;
        private bool IsQuestionOrRevealPhase => _getGamePhase() is GamePhase.Question or GamePhase.Reveal;

        public bool ShowDockedTileInspector => _store.IsEditorMode && IsTileInspectorOpen;
        public bool IsInspectorTabMedia => TileInspectorTab == 0;
        public bool IsInspectorTabRules => TileInspectorTab == 1;
        public bool CanMoveCategories => !IsQuestionOrRevealPhase;

        // ===== U4: EDITOR-ANSICHTEN (BOARD / TABELLE / MEDIEN), FILTER & BULK-AKTIONEN =====
        public EditorWorkspaceViewMode WorkspaceViewMode
        {
            get => _workspaceViewMode;
            set
            {
                if (_workspaceViewMode == value) return;
                _workspaceViewMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsBoardViewActive));
                OnPropertyChanged(nameof(IsTableViewActive));
                OnPropertyChanged(nameof(IsMediaLibraryViewActive));
                RefreshEditorWorkspace();
            }
        }

        public bool IsBoardViewActive => !_store.IsEditorMode || WorkspaceViewMode == EditorWorkspaceViewMode.Board;
        public bool IsTableViewActive => _store.IsEditorMode && WorkspaceViewMode == EditorWorkspaceViewMode.Table;
        public bool IsMediaLibraryViewActive => _store.IsEditorMode && WorkspaceViewMode == EditorWorkspaceViewMode.MediaLibrary;

        public EditorTileFilterMode EditorFilterMode
        {
            get => _editorFilterMode;
            set
            {
                if (_editorFilterMode == value) return;
                _editorFilterMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveEditorFilter));
                RefreshEditorWorkspace();
            }
        }

        public string EditorFilterQuery
        {
            get => _editorFilterQuery;
            set
            {
                string next = value ?? string.Empty;
                if (_editorFilterQuery == next) return;
                _editorFilterQuery = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveEditorFilter));
                RefreshEditorWorkspace();
            }
        }

        public bool HasActiveEditorFilter => !string.IsNullOrWhiteSpace(EditorFilterQuery) || EditorFilterMode != EditorTileFilterMode.All;

        public int BulkTimerSeconds
        {
            get => _bulkTimerSeconds;
            set { _bulkTimerSeconds = Math.Clamp(value, 0, 300); OnPropertyChanged(); }
        }

        public EditableTileRow? SelectedTableRow
        {
            get => _selectedTableRow;
            set
            {
                if (ReferenceEquals(_selectedTableRow, value)) return;
                _selectedTableRow = value;
                OnPropertyChanged();
                if (value?.Tile != null)
                {
                    SelectedTile = value.Tile;
                    IsTileInspectorOpen = true;
                }
            }
        }

        public int BulkSelectedCount => FilteredTableRows.Count(r => r.IsSelectedForBulk);
        public bool HasBulkSelection => BulkSelectedCount > 0;
        public string BulkSelectionSummary => BulkSelectedCount == 0
            ? LocalizationService.T("Keine Zeilen markiert", "No rows selected")
            : LocalizationService.T($"{BulkSelectedCount} Kacheln markiert", $"{BulkSelectedCount} tiles selected");

        public string EditorFilterSummary => LocalizationService.T(
            $"{FilteredTableRows.Count} / {TotalTilesCount} Kacheln",
            $"{FilteredTableRows.Count} / {TotalTilesCount} tiles");

        public bool HasMediaLibraryItems => MediaLibraryItems.Count > 0;
        public string MediaLibrarySummary => LocalizationService.T(
            $"{MediaLibraryItems.Count} eindeutige Medien im Quiz · Klick weist der gewählten Kachel zu",
            $"{MediaLibraryItems.Count} unique media files in quiz · Click to assign to selected tile");

        public QuizFormat SelectedFormat
        {
            get => Package.Format;
            set
            {
                if (Package.Format == value) return;
                Package.Format = value;
                FileIoViewModel.ApplyDefaultCategoryTitlesIfUntouched(Package, value);
                _store.MarkDirty();
                OnPropertyChanged();
                NotifyFormatProperties();
                NotifyStatus($"Quiz-Format gewählt: {SelectedFormatDisplayName}");
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
        }

        public string SelectedFormatDisplayName => QuizFormatRegistry.Get(SelectedFormat).DisplayName;
        public bool ShowAudioVideoEditor => QuizFormatRegistry.Get(SelectedFormat).ShowAudioVideoEditor;
        public bool ShowImageEditor => QuizFormatRegistry.Get(SelectedFormat).ShowImageEditor;
        public bool ShowTextPromptEditor => QuizFormatRegistry.Get(SelectedFormat).ShowTextPromptEditor;
        public bool ShowRevealImageEditor => QuizFormatRegistry.Get(SelectedFormat).ShowRevealImageEditor;
        public string ShortcutFooterText => QuizFormatRegistry.Get(SelectedFormat).ShortcutFooterText;

        public string PreviewAudioButtonLabel => _audio.IsPlaying && _store.IsEditorMode
            ? LocalizationService.T("⏹ Stopp", "⏹ Stop")
            : LocalizationService.T("🎧 Hören", "🎧 Listen");

        public string PreviewRevealAudioButtonLabel => _audio.IsPlaying
            ? LocalizationService.T("⏹ Stopp", "⏹ Stop")
            : LocalizationService.T("🎧 Hören", "🎧 Listen");

        public QuestionTile? SelectedTile
        {
            get => _selectedTile;
            set
            {
                if (ReferenceEquals(_selectedTile, value)) return;
                if (_selectedTile != null) _selectedTile.PropertyChanged -= OnSelectedTilePropertyChanged;
                _selectedTile = value;
                if (_selectedTile != null) _selectedTile.PropertyChanged += OnSelectedTilePropertyChanged;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                OnPropertyChanged(nameof(SelectedTileCategoryTitle));
                OnPropertyChanged(nameof(SelectedTileContextHeader));
                OnPropertyChanged(nameof(SelectedTileIndexLabel));
                _dispatcher.InvalidateCommands();
            }
        }

        public string SelectedTileCategoryTitle
        {
            get
            {
                if (SelectedTile == null) return "–";
                var cat = Package.Categories.FirstOrDefault(c => c.Questions.Contains(SelectedTile));
                return string.IsNullOrWhiteSpace(cat?.Title) ? "Kategorie" : cat.Title;
            }
        }

        public string SelectedTileContextHeader => SelectedTile == null
            ? LocalizationService.T("Keine Kachel", "No tile selected")
            : LocalizationService.T($"{SelectedTileCategoryTitle} · {SelectedTile.Points} Pkt", $"{SelectedTileCategoryTitle} · {SelectedTile.Points} pts");

        public string SelectedTileIndexLabel
        {
            get
            {
                var all = Package.AllTiles.ToList();
                if (SelectedTile == null || all.Count == 0) return string.Empty;
                int idx = all.IndexOf(SelectedTile);
                return idx >= 0
                    ? LocalizationService.T($"Kachel {idx + 1} / {all.Count}", $"Tile {idx + 1} / {all.Count}")
                    : string.Empty;
            }
        }

        public bool IsSelectedTileInBonusCategory => Package.IsTileInRightmostCategory(SelectedTile);
        public bool IsSelectedTileRegular => SelectedTile != null && !IsSelectedTileInBonusCategory;

        public int TotalTilesCount => Package.AllTiles.Count();
        public int ReadyTilesCount => Package.AllTiles.Count(t => t.EvaluateReadiness(SelectedFormat).IsReady);
        public bool AreAllTilesReady => TotalTilesCount > 0 && ReadyTilesCount == TotalTilesCount;
        public string ReadinessPillLabel => AreAllTilesReady
            ? LocalizationService.T($"✔ {ReadyTilesCount}/{TotalTilesCount} bereit", $"✔ {ReadyTilesCount}/{TotalTilesCount} ready")
            : LocalizationService.T($"⚠ {ReadyTilesCount}/{TotalTilesCount} bereit", $"⚠ {ReadyTilesCount}/{TotalTilesCount} ready");

        public bool HasQuizCheckIssues => QuizCheckIssues.Count > 0;
        public bool IsQuizCheckAllReady => QuizCheckIssues.Count == 0;

        public string QuizCheckHeadline => HasQuizCheckIssues
            ? LocalizationService.T($"⚠ Quiz-Check ({QuizCheckIssues.Count} offen)", $"⚠ Quiz Check ({QuizCheckIssues.Count} issues)")
            : LocalizationService.T("✔ Quiz-Check bestanden", "✔ Quiz Check Passed");

        public string QuizCheckSubline => HasQuizCheckIssues
            ? LocalizationService.T(
                $"Format „{SelectedFormatDisplayName}“ – klicke auf einen Eintrag, um direkt zur Kachel zu springen",
                $"Format \"{SelectedFormatDisplayName}\" – click any item to jump straight to that tile")
            : LocalizationService.T(
                $"Format „{SelectedFormatDisplayName}“ – alle {Package.AllTiles.Count()} Kacheln sind vollständig",
                $"Format \"{SelectedFormatDisplayName}\" – all {Package.AllTiles.Count()} tiles are complete");

        public int CategoryCount
        {
            get => Package.Categories.Count;
            set
            {
                if (!IsSetupPhase && !_store.IsEditorMode) return;
                int clamped = Math.Clamp(value, 1, 10);
                if (Package.Categories.Count == clamped) return;
                RecordEditorUndo($"Kategorien → {clamped}");
                Package.ResizeBoard(clamped, QuestionsPerCategory);
                if (SelectedTile == null || !Package.AllTiles.Contains(SelectedTile))
                    SelectedTile = Package.AllTiles.FirstOrDefault();
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalQuestionsInfo));
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                NotifyStatus(HasBonusCategory
                    ? $"Board auf {Package.Categories.Count} Kategorien angepasst (Bonus-Kategorie bleibt ganz rechts)."
                    : $"Board auf {Package.Categories.Count} Kategorien angepasst.");
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
        }

        public int QuestionsPerCategory
        {
            get => Package.Categories.FirstOrDefault()?.Questions.Count ?? 5;
            set
            {
                int clamped = Math.Clamp(value, 1, 10);
                if (QuestionsPerCategory == clamped) return;
                RecordEditorUndo($"Fragen/Kategorie → {clamped}");
                Package.ResizeBoard(CategoryCount, clamped);
                if (SelectedTile == null || !Package.AllTiles.Contains(SelectedTile))
                    SelectedTile = Package.AllTiles.FirstOrDefault();
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalQuestionsInfo));
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
        }

        public int PointStep
        {
            get => Package.PointStep;
            set
            {
                int clamped = Math.Max(10, value);
                if (Package.PointStep == clamped) return;

                RecordEditorUndo($"Punktestaffel +{clamped}");
                bool hadCustom = Package.HasAnyCustomPointTiles();
                Package.PointStep = clamped;
                Package.RecalculatePointsAndPenalties(overwriteCustomPoints: false);
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(StepPlusLabel));
                OnPropertyChanged(nameof(StepMinusLabel));
                SyncEditorAndMediaUi();

                if (hadCustom)
                {
                    NotifyToast(
                        $"Punktestaffel auf +{clamped} angepasst (manuelle Kacheln behalten).",
                        ToastKind.Info,
                        "Alle überschreiben",
                        () =>
                        {
                            RecordEditorUndo("Alle Kachelpunkte zurücksetzen");
                            Package.RecalculatePointsAndPenalties(overwriteCustomPoints: true);
                            _store.MarkDirty();
                            SyncEditorAndMediaUi();
                            NotifyToast($"Alle Kacheln auf +{clamped}-Staffel zurückgesetzt.", ToastKind.Success);
                        },
                        durationSeconds: 6.0);
                }
            }
        }

        public string StepPlusLabel => $"+{PointStep}";
        public string StepMinusLabel => $"-{PointStep}";

        public bool HasBonusCategory
        {
            get => Package.HasBonusCategory;
            set
            {
                if (Package.HasBonusCategory == value) return;
                RecordEditorUndo(value ? "Bonus-Kategorie aktivieren" : "Bonus-Kategorie deaktivieren");
                Package.HasBonusCategory = value;
                Package.ApplyRightmostBonusRule(forceUpdateRightmost: true);
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                NotifyStatus(value
                    ? $"Bonus-Kategorie (ganz rechts) aktiviert – alle Fragen dort haben Wert {Package.MinusValue} (±)."
                    : "Bonus-Kategorie deaktiviert – alle Kategorien laufen regulär ohne automatische Minuspunkte.");
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
        }

        public int MinusValue
        {
            get => Package.MinusValue;
            set
            {
                int clamped = Math.Max(0, value);
                if (Package.MinusValue == clamped) return;
                RecordEditorUndo($"Minus-Wert → {clamped}");
                Package.MinusValue = clamped;
                Package.ApplyRightmostBonusRule(forceUpdateRightmost: true);
                _store.MarkDirty();
                OnPropertyChanged();
                NotifyStatus($"Minus-Wert der ganz rechten Bonus-Kategorie auf {Package.MinusValue} gesetzt.");
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
        }

        public string TotalQuestionsInfo => LocalizationService.T(
            $"{CategoryCount} Kategorien × {QuestionsPerCategory} Fragen = {Package.AllTiles.Count()} Kacheln",
            $"{CategoryCount} Categories × {QuestionsPerCategory} Questions = {Package.AllTiles.Count()} Tiles");

        public bool CanEditorUndo => EditorHistory.CanUndo;
        public bool CanRedo => _store.IsEditorMode && EditorHistory.CanRedo;
        public string EditorUndoTooltip => EditorHistory.CanUndo
            ? LocalizationService.T($"Rückgängig (Strg+Z): {EditorHistory.NextUndoLabel}", $"Undo (Ctrl+Z): {EditorHistory.NextUndoLabel}")
            : LocalizationService.T("Rückgängig (Strg+Z)", "Undo (Ctrl+Z)");
        public string RedoTooltip => CanRedo
            ? LocalizationService.T($"Wiederholen (Strg+Y): {EditorHistory.NextRedoLabel}", $"Redo (Ctrl+Y): {EditorHistory.NextRedoLabel}")
            : LocalizationService.T("Wiederholen (Strg+Y)", "Redo (Ctrl+Y)");

        public ICommand SelectFormatCommand { get; }
        public ICommand ToggleTileInspectorCommand { get; }
        public ICommand SelectInspectorTabCommand { get; }
        public ICommand SelectPreviousTileCommand { get; }
        public ICommand SelectNextTileCommand { get; }
        public ICommand JumpToNextIncompleteTileCommand { get; }
        public ICommand CopyTileCommand { get; }
        public ICommand PasteTileCommand { get; }
        public ICommand DuplicateTileCommand { get; }
        public ICommand ToggleTileSpecialCommand { get; }
        public ICommand ClearSpecificTileCommand { get; }
        public ICommand ClearSelectedTileCommand { get; }
        public ICommand TrimSpecificTileCommand { get; }
        public ICommand AutoGainSelectedTileAudioCommand { get; }
        public ICommand BrowseQuestionImageCommand { get; }
        public ICommand ClearQuestionImageCommand { get; }
        public ICommand ResetImageAdjustmentsCommand { get; }
        public ICommand BrowseRevealImageCommand { get; }
        public ICommand ClearRevealImageCommand { get; }
        public ICommand BrowseAudioForSelectedTileCommand { get; }
        public ICommand ClearQuestionMediaCommand { get; }
        public ICommand PreviewSelectedTileAudioCommand { get; }
        public ICommand TrimSelectedTileMediaCommand { get; }
        public ICommand BrowseRevealVideoForSelectedTileCommand { get; }
        public ICommand ClearRevealMediaCommand { get; }
        public ICommand CopyQuestionMediaToRevealCommand { get; }
        public ICommand PreviewSelectedTileRevealAudioCommand { get; }
        public ICommand TrimSelectedTileRevealVideoCommand { get; }
        public ICommand MoveCategoryLeftCommand { get; }
        public ICommand MoveCategoryRightCommand { get; }
        public ICommand IncrementCategoryCountCommand { get; }
        public ICommand DecrementCategoryCountCommand { get; }
        public ICommand IncrementQuestionsPerCategoryCommand { get; }
        public ICommand DecrementQuestionsPerCategoryCommand { get; }
        public ICommand IncrementPointStepCommand { get; }
        public ICommand DecrementPointStepCommand { get; }
        public ICommand IncrementMinusValueCommand { get; }
        public ICommand DecrementMinusValueCommand { get; }
        public ICommand CycleCategoryColorCommand { get; }
        public ICommand AddTeamCommand { get; }
        public ICommand RemoveTeamCommand { get; }
        public ICommand CycleTeamColorCommand { get; }
        public ICommand RunQuizCheckCommand { get; }
        public ICommand JumpToQuizCheckIssueCommand { get; }
        public ICommand RedoCommand { get; }
        public ICommand BrowseStreamLogoCommand { get; }
        public ICommand ClearStreamLogoCommand { get; }
        public ICommand SetWorkspaceViewModeCommand { get; }
        public ICommand SetEditorFilterModeCommand { get; }
        public ICommand ClearEditorFilterCommand { get; }
        public ICommand SelectAllTableRowsCommand { get; }
        public ICommand ClearBulkSelectionCommand { get; }
        public ICommand BulkSetTimerCommand { get; }
        public ICommand BulkToggleSpecialCommand { get; }
        public ICommand BulkClearTilesCommand { get; }
        public ICommand RefreshMediaLibraryCommand { get; }
        public ICommand AssignMediaFromLibraryCommand { get; }
        public ICommand AssignMediaAsRevealFromLibraryCommand { get; }

        public BoardEditorViewModel(
            QuizSessionStore store,
            IQuizStorageService storage,
            AudioEngine audio,
            Func<int> getHostMonitorDevice,
            Func<GamePhase> getGamePhase,
            IDialogService dialogService,
            IWindowService windowService,
            IUiDispatcher dispatcher,
            IMessenger messenger)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _getHostMonitorDevice = getHostMonitorDevice ?? throw new ArgumentNullException(nameof(getHostMonitorDevice));
            _getGamePhase = getGamePhase ?? throw new ArgumentNullException(nameof(getGamePhase));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));

            TileEditor = new TileEditorViewModel(
                () => SelectedTile,
                t => SelectedTile = t,
                () => Package,
                _audio,
                _getHostMonitorDevice,
                () => _messenger.Send(new CancelCountdownRequestMessage()),
                vol =>
                {
                    if (SelectedTile != null)
                        _messenger.Send(new TileVolumeChangedMessage(SelectedTile, vol, IsRevealVolume: false));
                },
                NotifyStatus,
                _store.MarkDirty,
                () => SyncEditorAndMediaUi(syncStreamIfLive: true, invalidateCommands: true),
                (msg, kind, actionLabel, action) => NotifyToast(msg, kind, actionLabel, action),
                RecordEditorUndo,
                _dialogService,
                _windowService,
                _dispatcher);

            SelectFormatCommand = new RelayCommand(p => { if (p != null && Enum.TryParse<QuizFormat>(p.ToString(), true, out var fmt)) SelectedFormat = fmt; });
            ToggleTileInspectorCommand = new RelayCommand(_ => IsTileInspectorOpen = !IsTileInspectorOpen);
            SelectInspectorTabCommand = new RelayCommand(p => { if (p != null && int.TryParse(p.ToString(), out int tab)) TileInspectorTab = tab; });
            SelectPreviousTileCommand = new RelayCommand(_ => NavigateSelectedTile(-1), _ => TotalTilesCount > 1);
            SelectNextTileCommand = new RelayCommand(_ => NavigateSelectedTile(+1), _ => TotalTilesCount > 1);
            JumpToNextIncompleteTileCommand = new RelayCommand(_ => JumpToNextIncompleteTile());
            CopyTileCommand = new RelayCommand(p => TileEditor.CopyTileContent(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            PasteTileCommand = new RelayCommand(p => TileEditor.PasteTileContent(p as QuestionTile ?? SelectedTile), p => TileEditor.HasCopiedTile && (p as QuestionTile ?? SelectedTile) != null);
            DuplicateTileCommand = new RelayCommand(p => TileEditor.DuplicateTile(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            ToggleTileSpecialCommand = new RelayCommand(p => TileEditor.ToggleSpecialQuestion(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            ClearSpecificTileCommand = new RelayCommand(p => TileEditor.ClearTile(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            ClearSelectedTileCommand = new RelayCommand(_ => TileEditor.ClearSelectedTile(), _ => SelectedTile != null && _store.IsEditorMode);
            TrimSpecificTileCommand = new RelayCommand(p =>
            {
                if (p is QuestionTile tile) SelectedTile = tile;
                if (SelectedTile?.HasAudio == true) TileEditor.OpenAudioTrimmer();
                else if (SelectedTile?.HasRevealVideo == true) TileEditor.OpenRevealVideoTrimmer();
            }, p =>
            {
                var t = p as QuestionTile ?? SelectedTile;
                return t != null && (t.HasAudio || t.HasRevealVideo);
            });
            AutoGainSelectedTileAudioCommand = new RelayCommand(_ => _ = TileEditor.AutoGainSelectedTileAudioAsync(), _ => SelectedTile != null && SelectedTile.HasAudio);

            BrowseQuestionImageCommand = new RelayCommand(_ => TileEditor.BrowseQuestionImage(), _ => SelectedTile != null);
            ClearQuestionImageCommand = new RelayCommand(_ => TileEditor.ClearQuestionImage(), _ => SelectedTile != null && SelectedTile.HasQuestionImage);
            ResetImageAdjustmentsCommand = new RelayCommand(_ => TileEditor.ResetImageAdjustments(), _ => SelectedTile != null && SelectedTile.HasQuestionImage);
            BrowseRevealImageCommand = new RelayCommand(_ => TileEditor.BrowseRevealImage(), _ => SelectedTile != null);
            ClearRevealImageCommand = new RelayCommand(_ => TileEditor.ClearRevealImage(), _ => SelectedTile != null && SelectedTile.HasRevealImage);

            BrowseAudioForSelectedTileCommand = new RelayCommand(_ => TileEditor.BrowseAudio(), _ => SelectedTile != null);
            ClearQuestionMediaCommand = new RelayCommand(_ => TileEditor.ClearQuestionMedia(), _ => SelectedTile != null && SelectedTile.HasAudio);
            PreviewSelectedTileAudioCommand = new RelayCommand(_ => TileEditor.PreviewSelectedTileAudio(), _ => SelectedTile != null && SelectedTile.HasAudio);
            TrimSelectedTileMediaCommand = new RelayCommand(_ => TileEditor.OpenAudioTrimmer(), _ => SelectedTile != null && SelectedTile.HasAudio);
            BrowseRevealVideoForSelectedTileCommand = new RelayCommand(_ => TileEditor.BrowseRevealVideo(), _ => SelectedTile != null);
            ClearRevealMediaCommand = new RelayCommand(_ => TileEditor.ClearRevealMedia(), _ => SelectedTile != null && SelectedTile.HasRevealVideo);
            CopyQuestionMediaToRevealCommand = new RelayCommand(_ => TileEditor.CopyQuestionMediaToReveal(), _ => SelectedTile != null && SelectedTile.HasAudio);
            PreviewSelectedTileRevealAudioCommand = new RelayCommand(_ => TileEditor.PreviewSelectedTileRevealAudio(), _ => SelectedTile != null && SelectedTile.IsRevealMediaAudio);
            TrimSelectedTileRevealVideoCommand = new RelayCommand(_ => TileEditor.OpenRevealVideoTrimmer(), _ => SelectedTile != null && SelectedTile.HasRevealVideo);

            MoveCategoryLeftCommand = new RelayCommand(p => MoveCategoryByOffset(p as QuizCategory, -1), p => CanMoveCategory(p as QuizCategory, -1));
            MoveCategoryRightCommand = new RelayCommand(p => MoveCategoryByOffset(p as QuizCategory, +1), p => CanMoveCategory(p as QuizCategory, +1));
            IncrementCategoryCountCommand = new RelayCommand(_ => CategoryCount = Math.Min(10, CategoryCount + 1), _ => CategoryCount < 10);
            DecrementCategoryCountCommand = new RelayCommand(_ => CategoryCount = Math.Max(1, CategoryCount - 1), _ => CategoryCount > 1);
            IncrementQuestionsPerCategoryCommand = new RelayCommand(_ => QuestionsPerCategory = Math.Min(10, QuestionsPerCategory + 1), _ => QuestionsPerCategory < 10);
            DecrementQuestionsPerCategoryCommand = new RelayCommand(_ => QuestionsPerCategory = Math.Max(1, QuestionsPerCategory - 1), _ => QuestionsPerCategory > 1);
            IncrementPointStepCommand = new RelayCommand(_ => PointStep += 50);
            DecrementPointStepCommand = new RelayCommand(_ => PointStep = Math.Max(10, PointStep - 50), _ => PointStep > 10);
            IncrementMinusValueCommand = new RelayCommand(_ => MinusValue += 50, _ => HasBonusCategory);
            DecrementMinusValueCommand = new RelayCommand(_ => MinusValue = Math.Max(0, MinusValue - 50), _ => HasBonusCategory && MinusValue > 0);
            CycleCategoryColorCommand = new RelayCommand(p =>
            {
                if (p is QuizCategory cat)
                {
                    cat.AccentColorHex = ColorPaletteHelper.GetNextColorFromPalette(cat.AccentColorHex, QuizPackage.CategoryColorPalette);
                    _store.MarkDirty();
                    SyncDesignAndBoardPreviewUi();
                }
            });

            AddTeamCommand = new RelayCommand(_ => AddTeam(), _ => IsSetupPhase && Teams.Count < 6);
            RemoveTeamCommand = new RelayCommand(p => RemoveTeam(p as Team), _ => IsSetupPhase && Teams.Count > 2);
            CycleTeamColorCommand = new RelayCommand(p =>
            {
                if (p is Team team)
                {
                    team.ColorHex = ColorPaletteHelper.GetNextColorFromPalette(team.ColorHex, ColorPaletteHelper.TeamColorPalette);
                    _store.MarkDirty();
                    _messenger.Send(new BuzzerStateDirtyMessage());
                }
            });

            RunQuizCheckCommand = new RelayCommand(_ => RunQuizCheck(isPreStartCheck: false));
            JumpToQuizCheckIssueCommand = new RelayCommand(p => JumpToQuizCheckIssue(p as QuizCheckIssue));
            RedoCommand = new RelayCommand(_ => EditorRedo(), _ => CanRedo);
            BrowseStreamLogoCommand = new RelayCommand(_ => BrowseStreamLogo());
            ClearStreamLogoCommand = new RelayCommand(_ => ClearStreamLogo(), _ => Package.Design.HasStreamLogo);

            // U4: Board-Filter, Tabellen-Quick-Editor & Medien-Bibliothek
            SetWorkspaceViewModeCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<EditorWorkspaceViewMode>(p.ToString(), true, out var mode))
                    WorkspaceViewMode = mode;
            });
            SetEditorFilterModeCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<EditorTileFilterMode>(p.ToString(), true, out var filter))
                    EditorFilterMode = filter;
            });
            ClearEditorFilterCommand = new RelayCommand(_ =>
            {
                _editorFilterQuery = string.Empty;
                _editorFilterMode = EditorTileFilterMode.All;
                OnPropertyChanged(nameof(EditorFilterQuery));
                OnPropertyChanged(nameof(EditorFilterMode));
                OnPropertyChanged(nameof(HasActiveEditorFilter));
                RefreshEditorWorkspace();
            }, _ => HasActiveEditorFilter);
            SelectAllTableRowsCommand = new RelayCommand(_ =>
            {
                foreach (var row in FilteredTableRows) row.IsSelectedForBulk = true;
                NotifyBulkSelectionChanged();
            }, _ => FilteredTableRows.Count > 0);
            ClearBulkSelectionCommand = new RelayCommand(_ =>
            {
                foreach (var row in FilteredTableRows) row.IsSelectedForBulk = false;
                NotifyBulkSelectionChanged();
            }, _ => HasBulkSelection);
            BulkSetTimerCommand = new RelayCommand(_ => ApplyBulkTimer(), _ => HasBulkSelection);
            BulkToggleSpecialCommand = new RelayCommand(_ => ApplyBulkToggleSpecial(), _ => HasBulkSelection);
            BulkClearTilesCommand = new RelayCommand(_ => ApplyBulkClearTiles(), _ => HasBulkSelection);
            RefreshMediaLibraryCommand = new RelayCommand(_ => RebuildMediaLibrary());
            AssignMediaFromLibraryCommand = new RelayCommand(p => AssignMediaFromLibrary(p as MediaLibraryEntry, asReveal: false), p => p is MediaLibraryEntry && SelectedTile != null);
            AssignMediaAsRevealFromLibraryCommand = new RelayCommand(p => AssignMediaFromLibrary(p as MediaLibraryEntry, asReveal: true), p => p is MediaLibraryEntry && SelectedTile != null);

            _store.PropertyChanged += OnStorePropertyChanged;

            _messenger.Register<BoardEditorViewModel, PackageLoadedMessage>(this, static (r, _) => r.OnPackageLoaded());
            _messenger.Register<BoardEditorViewModel, CategoryTitleChangedMessage>(this, static (r, _) =>
            {
                r.OnPropertyChanged(nameof(SelectedTileCategoryTitle));
                r.OnPropertyChanged(nameof(SelectedTileContextHeader));
            });
            _messenger.Register<BoardEditorViewModel, RecordEditorUndoRequestMessage>(this, static (r, m) => r.RecordEditorUndo(m.ActionLabel));
            _messenger.Register<BoardEditorViewModel, PreStartQuizCheckRequestedMessage>(this, static (r, m) => r.PopulateQuizCheckDrawer(m.Issues.ToList(), isPreStartCheck: true));
            _messenger.Register<BoardEditorViewModel, GamePhaseChangedMessage>(this, static (r, _) =>
            {
                r.OnPropertyChanged(nameof(CanMoveCategories));
                r.OnPropertyChanged(nameof(ShowDockedTileInspector));
            });
            _messenger.Register<BoardEditorViewModel, AudioPlaybackStateChangedMessage>(this, static (r, _) =>
            {
                r.OnPropertyChanged(nameof(PreviewAudioButtonLabel));
                r.OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
            });
            _messenger.Register<BoardEditorViewModel, LanguageChangedMessage>(this, static (r, _) => r.RefreshLocalizedLabels());
        }

        private void OnStorePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(QuizSessionStore.IsEditorMode))
            {
                if (!_store.IsEditorMode)
                {
                    foreach (var t in Package.AllTiles) t.IsEditorFilteredOut = false;
                }
                else
                {
                    RefreshEditorWorkspace();
                }
                OnPropertyChanged(nameof(ShowDockedTileInspector));
                OnPropertyChanged(nameof(IsBoardViewActive));
                OnPropertyChanged(nameof(IsTableViewActive));
                OnPropertyChanged(nameof(IsMediaLibraryViewActive));
                OnPropertyChanged(nameof(PreviewAudioButtonLabel));
                NotifyUndoRedoStateChanged();
            }
            else if (e.PropertyName == nameof(QuizSessionStore.Package))
            {
                OnPropertyChanged(nameof(SelectedFormat));
                NotifyPackageMetadataChanged();
                RefreshEditorWorkspace();
            }
        }

        private void OnPackageLoaded()
        {
            EditorHistory.Clear();
            SelectedTile = Package.AllTiles.FirstOrDefault();
            NotifyPackageMetadataChanged();
            RefreshEditorWorkspace();
            NotifyUndoRedoStateChanged();
        }

        private void NotifyStatus(string text) => _messenger.Send(new UserNotificationMessage(StatusText: text));

        private void NotifyToast(
            string message,
            ToastKind kind = ToastKind.Info,
            string? actionLabel = null,
            Action? actionCallback = null,
            double durationSeconds = 4.5,
            string? statusText = null) =>
            _messenger.Send(new UserNotificationMessage(
                StatusText: statusText,
                ToastMessage: message,
                ToastKind: kind,
                ToastActionLabel: actionLabel,
                ToastActionCallback: actionCallback,
                ToastDurationSeconds: durationSeconds));

        private void OnSelectedTilePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(QuestionTile.State)) return;
            _store.MarkDirty();
            NotifyReadinessChanged();

            if (e.PropertyName == nameof(QuestionTile.Points))
            {
                OnPropertyChanged(nameof(SelectedTileContextHeader));
                if (SelectedTile != null && IsSelectedTileRegular)
                    SelectedTile.HasCustomPoints = true;
            }

            if (e.PropertyName is nameof(QuestionTile.IsSpecialQuestion) or nameof(QuestionTile.IsRiskQuestion))
            {
                Package.ApplyRightmostBonusRule(forceUpdateRightmost: false);
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
            else if (e.PropertyName is nameof(QuestionTile.IsDoublePoints)
                or nameof(QuestionTile.IsAllTeamsBuzzer)
                or nameof(QuestionTile.IsOneShotAudio)
                or nameof(QuestionTile.SpecialQuestionNote)
                or nameof(QuestionTile.IsMultipleChoice)
                or nameof(QuestionTile.Kind)
                or nameof(QuestionTile.EstimationTargetValue)
                or nameof(QuestionTile.EstimationUnit)
                or nameof(QuestionTile.OrderingItemsRaw)
                or nameof(QuestionTile.HotSeatNotes)
                or nameof(QuestionTile.OptionA)
                or nameof(QuestionTile.OptionB)
                or nameof(QuestionTile.OptionC)
                or nameof(QuestionTile.OptionD)
                or nameof(QuestionTile.CorrectOptionIndex))
            {
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            }
            else if (e.PropertyName == nameof(QuestionTile.AudioVolume) && SelectedTile != null)
            {
                _messenger.Send(new TileVolumeChangedMessage(SelectedTile, SelectedTile.AudioVolume, IsRevealVolume: false));
            }
            else if (e.PropertyName == nameof(QuestionTile.RevealVideoVolume) && SelectedTile != null)
            {
                _messenger.Send(new TileVolumeChangedMessage(SelectedTile, SelectedTile.RevealVideoVolume, IsRevealVolume: true));
            }
        }

        // ===== U3: EDITOR UNDO / REDO =====
        public void RecordEditorUndo(string actionLabel)
        {
            if (_store.SuppressDirtyTracking || !_store.IsEditorMode) return;
            EditorHistory.RecordSnapshot(actionLabel, Package, SelectedTile?.Id);
            NotifyUndoRedoStateChanged();
        }

        public bool EditorUndo()
        {
            if (!_store.IsEditorMode || !EditorHistory.CanUndo) return false;
            var res = EditorHistory.Undo(Package, SelectedTile?.Id);
            if (res == null) return false;
            ApplyEditorHistoryRestore(res.Value.Package, res.Value.SelectedTileId, $"↩ Rückgängig: {res.Value.Label}");
            return true;
        }

        public bool EditorRedo()
        {
            if (!_store.IsEditorMode || !EditorHistory.CanRedo) return false;
            var res = EditorHistory.Redo(Package, SelectedTile?.Id);
            if (res == null) return false;
            ApplyEditorHistoryRestore(res.Value.Package, res.Value.SelectedTileId, $"↪ Wiederholt: {res.Value.Label}");
            return true;
        }

        private void ApplyEditorHistoryRestore(QuizPackage restored, string? selectedTileId, string toastText)
        {
            _store.SuppressDirtyTracking = true;
            try
            {
                _store.Package = restored;
                SelectedTile = (!string.IsNullOrEmpty(selectedTileId)
                    ? Package.AllTiles.FirstOrDefault(t => string.Equals(t.Id, selectedTileId, StringComparison.Ordinal))
                    : null) ?? Package.AllTiles.FirstOrDefault();
            }
            finally
            {
                _store.SuppressDirtyTracking = false;
            }

            _store.MarkDirty();
            NotifyPackageMetadataChanged();
            NotifyUndoRedoStateChanged();
            _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true, ResetPreviewEngine: true));
            NotifyToast(toastText, ToastKind.Info);
        }

        public void NotifyUndoRedoStateChanged()
        {
            OnPropertyChanged(nameof(CanEditorUndo));
            OnPropertyChanged(nameof(CanRedo));
            OnPropertyChanged(nameof(EditorUndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            _messenger.Send(new EditorUndoStateChangedMessage());
            _dispatcher.InvalidateCommands();
        }

        // ===== KATEGORIEN, KACHELN & TEAMS =====
        public bool CanMoveCategory(QuizCategory? category, int offset)
        {
            if (!CanMoveCategories || category == null) return false;
            int idx = Package.Categories.IndexOf(category);
            int target = idx + offset;
            return idx >= 0 && target >= 0 && target < Package.Categories.Count;
        }

        private void MoveCategoryByOffset(QuizCategory? category, int offset)
        {
            if (category == null) return;
            MoveCategoryToIndex(category, Package.Categories.IndexOf(category) + offset);
        }

        public void MoveCategory(QuizCategory? source, QuizCategory? target)
        {
            if (source == null || target == null || ReferenceEquals(source, target)) return;
            MoveCategoryToIndex(source, Package.Categories.IndexOf(target));
        }

        private void MoveCategoryToIndex(QuizCategory category, int targetIndex)
        {
            if (!CanMoveCategories) return;
            int oldIndex = Package.Categories.IndexOf(category);
            if (oldIndex < 0 || oldIndex == targetIndex || targetIndex < 0 || targetIndex >= Package.Categories.Count) return;

            RecordEditorUndo($"Kategorie „{category.Title}“ verschieben");
            if (!Package.MoveCategory(oldIndex, targetIndex)) return;

            _store.MarkDirty();
            string bonusNote = category.IsRightmostBonus
                ? " – jetzt ganz rechts (Bonus/Minuspunkte aktiv)"
                : $" – Position {targetIndex + 1}";
            NotifyStatus($"Kategorie „{category.Title}“ verschoben{bonusNote}.");
            _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
        }

        public void AssignAudioFileToTile(QuestionTile tile, string filePath) => TileEditor.AssignDroppedFile(tile, filePath);
        public void SwapTiles(QuestionTile source, QuestionTile target) => TileEditor.SwapTiles(source, target);

        public void AddTeam()
        {
            if (!IsSetupPhase) return;
            int nextId = Teams.Count == 0 ? 1 : Teams.Max(t => t.Id) + 1;
            Teams.Add(new Team
            {
                Id = nextId,
                Name = $"Team {nextId}",
                ColorHex = ColorPaletteHelper.TeamColorPalette[(nextId - 1) % ColorPaletteHelper.TeamColorPalette.Length],
                BuzzerKey = Team.GetDefaultBuzzerKey(Teams.Count)
            });
            _store.MarkDirty();
            _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true, PushBuzzerState: true, ResetPreviewEngine: true));
        }

        public void RemoveTeam(Team? team)
        {
            if (!IsSetupPhase || team == null || Teams.Count <= 2) return;
            Teams.Remove(team);
            _store.MarkDirty();
            _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true, PushBuzzerState: true, ResetPreviewEngine: true));
        }

        public bool NavigateSelectedTile(int delta)
        {
            var all = Package.AllTiles.ToList();
            if (all.Count == 0) return false;
            int idx = SelectedTile != null ? all.IndexOf(SelectedTile) : 0;
            if (idx < 0) idx = 0;
            int next = (idx + delta + all.Count) % all.Count;
            SelectedTile = all[next];
            if (_store.IsEditorMode) IsTileInspectorOpen = true;
            return true;
        }

        public bool JumpToNextIncompleteTile()
        {
            var all = Package.AllTiles.ToList();
            if (all.Count == 0) return false;

            int startIdx = SelectedTile != null ? all.IndexOf(SelectedTile) : -1;
            for (int offset = 1; offset <= all.Count; offset++)
            {
                var candidate = all[(startIdx + offset) % all.Count];
                var check = candidate.EvaluateReadiness(SelectedFormat);
                if (!check.IsReady)
                {
                    SelectedTile = candidate;
                    _store.IsEditorMode = true;
                    IsTileInspectorOpen = true;
                    _messenger.Send(new NavigationRequestMessage(Stage: 2));
                    NotifyStatus($"⚠ Nächste offene Kachel ({SelectedTileContextHeader}): {check.TooltipText}");
                    return true;
                }
            }

            NotifyStatus($"✔ Alle {all.Count} Kacheln sind vollständig vorbereitet und show-bereit!");
            return false;
        }

        // ===== U2: KLICKBARER QUIZ-CHECK =====
        public void RunQuizCheck(bool isPreStartCheck = false)
        {
            var issues = _storage.RunStructuredQuizCheck(Package);
            PopulateQuizCheckDrawer(issues, isPreStartCheck);

            if (issues.Count == 0)
            {
                NotifyToast(
                    LocalizationService.T(
                        $"✔ Quiz-Check bestanden – alle {Package.AllTiles.Count()} Kacheln sind startklar!",
                        $"✔ Quiz check passed – all {Package.AllTiles.Count()} tiles are ready!"),
                    ToastKind.Success,
                    statusText: "✔ Quiz-Check bestanden – alle Kacheln sind startklar!");
            }
            else
            {
                NotifyStatus(LocalizationService.T(
                    $"⚠ Quiz-Check: {issues.Count} offene Punkte gefunden – im Drawer anklicken zum Beheben.",
                    $"⚠ Quiz check: {issues.Count} open issues found – click in drawer to fix."));
            }
        }

        public void PopulateQuizCheckDrawer(List<QuizCheckIssue> issues, bool isPreStartCheck)
        {
            QuizCheckIssues.Clear();
            foreach (var issue in issues) QuizCheckIssues.Add(issue);
            IsQuizCheckPreStartMode = isPreStartCheck && issues.Count > 0;

            OnPropertyChanged(nameof(HasQuizCheckIssues));
            OnPropertyChanged(nameof(IsQuizCheckAllReady));
            OnPropertyChanged(nameof(QuizCheckHeadline));
            OnPropertyChanged(nameof(QuizCheckSubline));
            NotifyReadinessChanged();

            _messenger.Send(new NavigationRequestMessage(Drawer: StudioOverlayDrawer.QuizCheck));
        }

        public void JumpToQuizCheckIssue(QuizCheckIssue? issue)
        {
            if (issue == null) return;
            IsQuizCheckPreStartMode = false;

            if (issue.IsBackgroundIssue)
            {
                _messenger.Send(new NavigationRequestMessage(Stage: 1, Drawer: StudioOverlayDrawer.None));
                NotifyToast(
                    "🎨 Zum Design-Studio gesprungen – Hintergrundbild neu wählen.",
                    ToastKind.Info,
                    statusText: $"🎨 Hintergrundbild im Design-Studio prüfen ({issue.Summary}).");
                return;
            }

            _messenger.Send(new NavigationRequestMessage(Stage: 2, Drawer: StudioOverlayDrawer.None));
            if (IsSetupPhase) _store.IsEditorMode = true;
            if (issue.Tile != null) SelectedTile = issue.Tile;
            IsTileInspectorOpen = true;
            TileInspectorTab = issue.FocusSolutionTab ? 1 : 0;
            NotifyToast(
                $"🎯 {issue.LocationBadge}: {issue.Summary}",
                ToastKind.Info,
                statusText: $"🎯 Kachel gewählt: {issue.LocationBadge} – {issue.Summary}");
        }

        private void BrowseStreamLogo()
        {
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T(
                    "Stream-Logo / Wasserzeichen auswählen (PNG mit Transparenz empfohlen)",
                    "Select stream logo / watermark (transparent PNG recommended)"),
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|Alle Dateien (*.*)|*.*"
            });
            if (string.IsNullOrWhiteSpace(selected)) return;

            MediaIndex.MarkKnownExists(selected);
            Package.Design.StreamLogoPath = selected;
            _store.MarkDirty();
            _messenger.Send(new DesignChangedMessage(RefreshStreamExtras: true));
            _dispatcher.InvalidateCommands();
            NotifyToast($"🖼️ Stream-Logo gesetzt: {Path.GetFileName(selected)}", ToastKind.Success);
        }

        private void ClearStreamLogo()
        {
            Package.Design.StreamLogoPath = string.Empty;
            _store.MarkDirty();
            _messenger.Send(new DesignChangedMessage(RefreshStreamExtras: true));
            _dispatcher.InvalidateCommands();
            NotifyStatus("Stream-Logo entfernt.");
        }

        // ===== U4: FILTER, TABELLEN-BULK-AKTIONEN & MEDIEN-BIBLIOTHEK =====
        public bool MatchesEditorFilter(QuizCategory category, QuestionTile tile)
        {
            bool modeOk = EditorFilterMode switch
            {
                EditorTileFilterMode.Incomplete => !tile.EvaluateReadiness(SelectedFormat).IsReady,
                EditorTileFilterMode.Special => tile.IsSpecialQuestion,
                EditorTileFilterMode.MultipleChoice => tile.HasMultipleChoiceOptions,
                _ => true
            };
            if (!modeOk) return false;

            string q = EditorFilterQuery?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(q)) return true;

            return category.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.QuestionPromptText.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.AnswerTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.AnswerSubtitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.OptionA.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.OptionB.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.OptionC.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.OptionD.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.AudioFileName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.RevealVideoFileName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.QuestionImageFileName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || tile.Points.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        public void RefreshEditorWorkspace()
        {
            var previouslyChecked = new HashSet<QuestionTile>(
                FilteredTableRows.Where(r => r.IsSelectedForBulk).Select(r => r.Tile));

            FilteredTableRows.Clear();
            bool applyDim = _store.IsEditorMode && HasActiveEditorFilter;

            foreach (var cat in Package.Categories)
            {
                foreach (var tile in cat.Questions)
                {
                    bool matches = MatchesEditorFilter(cat, tile);
                    tile.IsEditorFilteredOut = applyDim && !matches;

                    if (matches)
                    {
                        bool isReady = tile.EvaluateReadiness(SelectedFormat).IsReady;
                        var row = new EditableTileRow(cat, tile, isReady, NotifyBulkSelectionChanged);
                        if (previouslyChecked.Contains(tile)) row.IsSelectedForBulk = true;
                        FilteredTableRows.Add(row);
                    }
                }
            }

            RebuildMediaLibrary();
            OnPropertyChanged(nameof(EditorFilterSummary));
            NotifyBulkSelectionChanged();
        }

        public void RebuildMediaLibrary()
        {
            var counts = new Dictionary<string, (string Path, string Kind, int Count)>(StringComparer.OrdinalIgnoreCase);

            void Register(string? path, string kind)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string normalized = path.Trim();
                if (counts.TryGetValue(normalized, out var existing))
                    counts[normalized] = (existing.Path, existing.Kind, existing.Count + 1);
                else
                    counts[normalized] = (normalized, kind, 1);
            }

            foreach (var tile in Package.AllTiles)
            {
                if (tile.HasAudio)
                    Register(tile.AudioFilePath, QuestionTile.IsVideoExtension(tile.AudioFilePath) ? "Video" : "Audio");
                if (tile.HasRevealVideo)
                    Register(tile.RevealVideoFilePath, QuestionTile.IsVideoExtension(tile.RevealVideoFilePath) ? "Video" : "Audio");
                if (tile.HasQuestionImage)
                    Register(tile.QuestionImagePath, "Image");
                if (tile.HasRevealImage)
                    Register(tile.RevealImagePath, "Image");
            }

            MediaLibraryItems.Clear();
            foreach (var entry in counts.Values.OrderBy(v => v.Kind).ThenBy(v => Path.GetFileName(v.Path), StringComparer.OrdinalIgnoreCase))
            {
                MediaLibraryItems.Add(new MediaLibraryEntry
                {
                    FilePath = entry.Path,
                    MediaKind = entry.Kind,
                    UsageCount = entry.Count,
                    Exists = MediaIndex.Exists(entry.Path)
                });
            }

            OnPropertyChanged(nameof(HasMediaLibraryItems));
            OnPropertyChanged(nameof(MediaLibrarySummary));
        }

        private void NotifyBulkSelectionChanged()
        {
            OnPropertyChanged(nameof(BulkSelectedCount));
            OnPropertyChanged(nameof(HasBulkSelection));
            OnPropertyChanged(nameof(BulkSelectionSummary));
            _dispatcher.InvalidateCommands();
        }

        public int ApplyBulkTimer()
        {
            var targets = FilteredTableRows.Where(r => r.IsSelectedForBulk).Select(r => r.Tile).ToList();
            if (targets.Count == 0) return 0;

            RecordEditorUndo($"Bulk-Timer ({BulkTimerSeconds}s) für {targets.Count} Kacheln");
            foreach (var tile in targets) tile.AnswerTimerSeconds = BulkTimerSeconds;
            _store.MarkDirty();
            SyncEditorAndMediaUi();
            NotifyToast(
                LocalizationService.T($"⏱ Timer ({BulkTimerSeconds}s) auf {targets.Count} Kacheln gesetzt.", $"⏱ Timer ({BulkTimerSeconds}s) applied to {targets.Count} tiles."),
                ToastKind.Success);
            return targets.Count;
        }

        public int ApplyBulkToggleSpecial()
        {
            var targets = FilteredTableRows.Where(r => r.IsSelectedForBulk).Select(r => r.Tile).ToList();
            if (targets.Count == 0) return 0;

            bool targetState = !targets.All(t => t.IsSpecialQuestion);
            RecordEditorUndo(targetState ? $"Bulk-Sonderfrage an ({targets.Count})" : $"Bulk-Sonderfrage aus ({targets.Count})");
            foreach (var tile in targets) tile.IsSpecialQuestion = targetState;
            _store.MarkDirty();
            SyncEditorAndMediaUi();
            RefreshEditorWorkspace();
            NotifyToast(
                LocalizationService.T(
                    targetState ? $"★ {targets.Count} Kacheln als Sonderfrage markiert." : $"★ Sonderfrage für {targets.Count} Kacheln entfernt.",
                    targetState ? $"★ Marked {targets.Count} tiles as special." : $"★ Cleared special flag on {targets.Count} tiles."),
                ToastKind.Info);
            return targets.Count;
        }

        public int ApplyBulkClearTiles()
        {
            var targets = FilteredTableRows.Where(r => r.IsSelectedForBulk).Select(r => r.Tile).ToList();
            if (targets.Count == 0) return 0;

            RecordEditorUndo($"Bulk-Leeren ({targets.Count} Kacheln)");
            foreach (var tile in targets) tile.ClearContent();
            Package.ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _store.MarkDirty();
            SyncEditorAndMediaUi();
            RefreshEditorWorkspace();
            NotifyToast(
                LocalizationService.T($"🗑 {targets.Count} Kacheln geleert (Punkte behalten).", $"🗑 Cleared {targets.Count} tiles (points preserved)."),
                ToastKind.Info);
            return targets.Count;
        }

        public bool AssignMediaFromLibrary(MediaLibraryEntry? entry, bool asReveal)
        {
            if (entry == null || SelectedTile == null || string.IsNullOrWhiteSpace(entry.FilePath)) return false;

            RecordEditorUndo($"Medium „{entry.FileName}“ zuweisen");
            if (entry.MediaKind == "Image")
            {
                if (asReveal) SelectedTile.RevealImagePath = entry.FilePath;
                else SelectedTile.QuestionImagePath = entry.FilePath;
            }
            else
            {
                if (asReveal)
                {
                    SelectedTile.RevealVideoFilePath = entry.FilePath;
                }
                else
                {
                    SelectedTile.AudioFilePath = entry.FilePath;
                    SelectedTile.ShowQuestionVideoVisual = entry.MediaKind == "Video";
                }
            }

            _store.MarkDirty();
            SyncEditorAndMediaUi();
            RebuildMediaLibrary();
            NotifyToast(
                LocalizationService.T(
                    $"✔ „{entry.FileName}“ der gewählten Kachel ({SelectedTileContextHeader}) zugewiesen.",
                    $"✔ Assigned \"{entry.FileName}\" to selected tile ({SelectedTileContextHeader})."),
                ToastKind.Success);
            return true;
        }

        // ===== GEZIELTE EDITOR-SYNC-METHODEN (L2 / W1) =====
        public void SyncDesignAndBoardPreviewUi()
        {
            NotifyReadinessChanged();
            _messenger.Send(new DesignChangedMessage());
        }

        public void SyncEditorAndMediaUi(bool syncStreamIfLive = true, bool invalidateCommands = true)
        {
            OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
            OnPropertyChanged(nameof(IsSelectedTileRegular));
            OnPropertyChanged(nameof(SelectedTileCategoryTitle));
            OnPropertyChanged(nameof(SelectedTileContextHeader));
            OnPropertyChanged(nameof(SelectedTileIndexLabel));
            OnPropertyChanged(nameof(PreviewAudioButtonLabel));
            OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
            NotifyReadinessChanged();
            OnPropertyChanged(nameof(ShowDockedTileInspector));

            if (syncStreamIfLive && _store.IsLiveShowMode)
                _messenger.Send(new BoardStructureChangedMessage(RefreshStreamPreview: true));
            if (invalidateCommands)
                _dispatcher.InvalidateCommands();
        }

        public void NotifyReadinessChanged()
        {
            OnPropertyChanged(nameof(TotalTilesCount));
            OnPropertyChanged(nameof(ReadyTilesCount));
            OnPropertyChanged(nameof(AreAllTilesReady));
            OnPropertyChanged(nameof(ReadinessPillLabel));
        }

        public void NotifyFormatProperties()
        {
            OnPropertyChanged(nameof(SelectedFormatDisplayName));
            OnPropertyChanged(nameof(ShowAudioVideoEditor));
            OnPropertyChanged(nameof(ShowImageEditor));
            OnPropertyChanged(nameof(ShowTextPromptEditor));
            OnPropertyChanged(nameof(ShowRevealImageEditor));
            OnPropertyChanged(nameof(ShortcutFooterText));
            NotifyReadinessChanged();
        }

        public void NotifyPackageMetadataChanged()
        {
            OnPropertyChanged(nameof(CategoryCount));
            OnPropertyChanged(nameof(QuestionsPerCategory));
            OnPropertyChanged(nameof(PointStep));
            OnPropertyChanged(nameof(StepPlusLabel));
            OnPropertyChanged(nameof(StepMinusLabel));
            OnPropertyChanged(nameof(HasBonusCategory));
            OnPropertyChanged(nameof(MinusValue));
            OnPropertyChanged(nameof(TotalQuestionsInfo));
            OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
            OnPropertyChanged(nameof(IsSelectedTileRegular));
            NotifyFormatProperties();
            _messenger.Send(new DesignChangedMessage(RefreshDesignStudio: true));
        }

        public void RefreshLocalizedLabels(bool forceRefreshQuizCheck = false)
        {
            foreach (var tile in Package.AllTiles) tile.RefreshLocalizedLabels();
            foreach (var team in Teams) team.RefreshLocalizedLabels();

            if (QuizCheckIssues.Count > 0 || forceRefreshQuizCheck)
            {
                var refreshed = _storage.RunStructuredQuizCheck(Package);
                QuizCheckIssues.Clear();
                foreach (var issue in refreshed) QuizCheckIssues.Add(issue);
                OnPropertyChanged(nameof(HasQuizCheckIssues));
                OnPropertyChanged(nameof(IsQuizCheckAllReady));
            }

            OnPropertyChanged(nameof(QuizCheckHeadline));
            OnPropertyChanged(nameof(QuizCheckSubline));
            OnPropertyChanged(nameof(SelectedFormatDisplayName));
            OnPropertyChanged(nameof(ShortcutFooterText));
            OnPropertyChanged(nameof(ReadinessPillLabel));
            OnPropertyChanged(nameof(PreviewAudioButtonLabel));
            OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
            OnPropertyChanged(nameof(TotalQuestionsInfo));
            OnPropertyChanged(nameof(SelectedTileContextHeader));
            OnPropertyChanged(nameof(SelectedTileIndexLabel));
            OnPropertyChanged(nameof(EditorUndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            OnPropertyChanged(nameof(AvailableQuestionKinds));
            OnPropertyChanged(nameof(EditorFilterSummary));
            OnPropertyChanged(nameof(BulkSelectionSummary));
            OnPropertyChanged(nameof(MediaLibrarySummary));
            RebuildMediaLibrary();
        }

        public void Dispose()
        {
            _messenger.UnregisterAll(this);
            _store.PropertyChanged -= OnStorePropertyChanged;
            if (_selectedTile != null) _selectedTile.PropertyChanged -= OnSelectedTilePropertyChanged;
        }
    }
}
