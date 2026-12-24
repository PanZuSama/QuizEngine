// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Models.QuestionKinds;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.Views;
using Microsoft.Win32;

namespace QuizEngine.ViewModels
{
    public enum StudioOverlayDrawer
    {
        None,
        FileMenu,
        BoardSetup,
        AudioShow,
        ShortcutsHelp,
        QuizCheck,
        CommandPalette
    }

    public class MainHostViewModel : ObservableObject, IDisposable
    {
        private readonly GameEngine _engine = new();
        private readonly AudioEngine _audio = new();
        private readonly SoundEffectEngine _sfx = new();
        private readonly QuizStorageService _storage = new();
        private readonly UserSettingsService _settingsService = new();
        private readonly IDialogService _dialogService;
        private readonly UserAppSettings _userSettings;
        private readonly DispatcherTimer _autosaveTimer;
        private readonly CancellationTokenSource _lifecycleCts = new();
        private bool _isQuizCheckPreStartMode;
        private bool _syncPending;
        private double _lastSyncAllDurationMs;
        private bool _isExportingArchive;
        private double _exportArchiveProgress;
        private string _exportArchiveTargetName = string.Empty;
        private CancellationTokenSource? _exportArchiveCts;

        private StreamWindow? _streamWindow;
        private QuizPackage _package = new();
        private QuestionTile? _selectedTile;
        private string? _currentQuizFilePath;
        private bool _isDirty;
        private bool _suppressDirtyTracking;
        private int _activeStage; // 0 = Quiz-Format, 1 = Design-Studio, 2 = Editor-Board & Regie
        private bool _isEditorMode = true;
        private StudioOverlayDrawer _activeOverlayDrawer = StudioOverlayDrawer.None;
        private bool _isTileInspectorOpen = true;
        private int _tileInspectorTab; // 0 = Frage & Medien, 1 = Lösung & Regeln
        private bool _useAudioCountdown;
        private int _defaultQuestionTimerSeconds;

        private AudioOutputDeviceInfo? _selectedStreamOutputDevice;
        private AudioOutputDeviceInfo? _selectedHostMonitorDevice;
        private double _audioPositionSeconds;
        private double _audioDurationSeconds;
        private double _audioPeakPercent;
        private string _statusMessage = LocalizationService.T(
            "Bereit – Wähle dein Quiz-Format, gestalte das Design oder lade ein Quiz-Paket.",
            "Ready – choose your quiz format, customize the design, or load a quiz package.");

        public StreamViewModel StreamVM { get; } = new();
        public DesignStudioViewModel DesignStudio { get; }
        public TileEditorViewModel TileEditor { get; }
        public LiveShowController LiveShow { get; }
        public UpdateViewModel Updater { get; }
        public BuzzerHubViewModel BuzzerHub { get; }
        public ToastManager Toasts { get; }
        public EditorHistoryService EditorHistory { get; } = new();
        public CommandPaletteViewModel CommandPalette { get; }
        public PlatformIntegrationsViewModel Platform { get; }
        public LocalizationService L10n => LocalizationService.Instance;
        public IReadOnlyList<IQuestionKindPlugin> AvailableQuestionKinds => QuestionKindRegistry.All;

        public ObservableCollection<Team> Teams { get; } = new();
        public ObservableCollection<AudioOutputDeviceInfo> AvailableOutputDevices { get; } = new();
        public ObservableCollection<string> RecentQuizFiles { get; } = new();
        public ObservableCollection<QuizCheckIssue> QuizCheckIssues { get; } = new();
        public ObservableCollection<Team> EligibleStealTeams => LiveShow.EligibleStealTeams;
        public List<int> TimerPresetOptions { get; } = new() { 0, 15, 30, 45, 60 };
        public List<string> MultipleChoiceLetters { get; } = new() { "A", "B", "C", "D" };

        public QuizPackage Package
        {
            get => _package;
            private set
            {
                if (ReferenceEquals(_package, value)) return;
                DetachPackageSubscriptions(_package);
                _package = value;
                AttachPackageSubscriptions(_package);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Design));
                OnPropertyChanged(nameof(SelectedFormat));
                OnPropertyChanged(nameof(WindowTitle));
                DesignStudio?.RefreshFromPackage();
            }
        }

        public QuizDesignSettings Design => Package.Design;

        public bool IsDirty
        {
            get => _isDirty;
            private set
            {
                if (_isDirty == value) return;
                _isDirty = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WindowTitle));
            }
        }

        public string WindowTitle => string.IsNullOrWhiteSpace(Package.Title)
            ? $"QuizEngine{(IsDirty ? " *" : "")}"
            : $"QuizEngine – {Package.Title.Trim()}{(IsDirty ? " *" : "")}";

        public string AppVersionText => Updater.AppVersionText;

        public bool CheckUpdatesOnStartup
        {
            get => Updater.CheckUpdatesOnStartup;
            set => Updater.CheckUpdatesOnStartup = value;
        }

        public UpdateReleaseInfo? AvailableUpdate => Updater.AvailableUpdate;
        public bool HasAvailableUpdate => Updater.HasAvailableUpdate;
        public bool ShowUpdateBanner => Updater.ShowUpdateBanner;
        public string AvailableUpdateVersionLabel => Updater.AvailableUpdateVersionLabel;
        public string AvailableUpdateTooltip => Updater.AvailableUpdateTooltip;
        public bool IsCheckingForUpdates => Updater.IsCheckingForUpdates;
        public bool IsDownloadingUpdate => Updater.IsDownloadingUpdate;
        public double UpdateDownloadProgress => Updater.UpdateDownloadProgress;
        public string UpdateDownloadButtonLabel => Updater.UpdateDownloadButtonLabel;
        public string CheckUpdatesMenuLabel => Updater.CheckUpdatesMenuLabel;

        public bool IsExportingArchive
        {
            get => _isExportingArchive;
            private set
            {
                if (_isExportingArchive == value) return;
                _isExportingArchive = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExportArchiveStatusLabel));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public double ExportArchiveProgress
        {
            get => _exportArchiveProgress;
            private set
            {
                if (Math.Abs(_exportArchiveProgress - value) < 0.01) return;
                _exportArchiveProgress = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExportArchiveStatusLabel));
            }
        }

        public string ExportArchiveStatusLabel => IsExportingArchive
            ? LocalizationService.T(
                $"📦 Packe teilbares Quiz-Paket „{_exportArchiveTargetName}“… {(int)Math.Round(ExportArchiveProgress)}%",
                $"📦 Packing shareable quiz package \"{_exportArchiveTargetName}\"… {(int)Math.Round(ExportArchiveProgress)}%")
            : string.Empty;

        public bool ShowCloudflaredInstallHint => BuzzerHub.ShowCloudflaredInstallHint;
        public bool IsDownloadingCloudflared => BuzzerHub.IsDownloadingCloudflared;
        public string CloudflaredInstallButtonLabel => BuzzerHub.CloudflaredInstallButtonLabel;

        public bool AreFileAssociationsRegistered => FileAssociationService.AreFileAssociationsRegistered();
        public string FileAssociationButtonLabel => AreFileAssociationsRegistered
            ? LocalizationService.T("✔  .quiz / .qez mit Windows verknüpft", "✔  .quiz / .qez associated with Windows")
            : LocalizationService.T("🔗  .quiz / .qez mit Windows verknüpfen", "🔗  Associate .quiz / .qez with Windows");
        public bool HasRecentQuizzes => RecentQuizFiles.Count > 0;
        public bool IsStreamWindowOpen => _streamWindow != null && _streamWindow.IsLoaded;
        public string StreamButtonLabel => IsStreamWindowOpen
            ? LocalizationService.T("🟢 Stream aktiv", "🟢 Stream Live")
            : LocalizationService.T("📺 Stream", "📺 Stream");

        // ===== 3-EBENEN NAVIGATION =====
        public int ActiveStage
        {
            get => _activeStage;
            set
            {
                int clamped = Math.Clamp(value, 0, 2);
                if (_activeStage == clamped) return;
                _activeStage = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStageFormat));
                OnPropertyChanged(nameof(IsStageDesign));
                OnPropertyChanged(nameof(IsStageBoard));
                if (_activeStage == 1) DesignStudio.LoadSlidersFromActiveColorSlot();
            }
        }

        public bool IsStageFormat => ActiveStage == 0;
        public bool IsStageDesign => ActiveStage == 1;
        public bool IsStageBoard => ActiveStage == 2;

        // ===== DRAWERS & INSPECTOR-TABS =====
        public event Action<StudioOverlayDrawer>? OverlayDrawerChanged;

        public StudioOverlayDrawer ActiveOverlayDrawer
        {
            get => _activeOverlayDrawer;
            set
            {
                if (_activeOverlayDrawer == value) return;
                _activeOverlayDrawer = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAnyOverlayDrawerOpen));
                OnPropertyChanged(nameof(IsFileMenuDrawerOpen));
                OnPropertyChanged(nameof(IsBoardSetupDrawerOpen));
                OnPropertyChanged(nameof(IsAudioShowDrawerOpen));
                OnPropertyChanged(nameof(IsShortcutsDrawerOpen));
                OnPropertyChanged(nameof(IsQuizCheckDrawerOpen));
                OnPropertyChanged(nameof(IsCommandPaletteOpen));
                OverlayDrawerChanged?.Invoke(_activeOverlayDrawer);
            }
        }

        public bool IsAnyOverlayDrawerOpen => ActiveOverlayDrawer != StudioOverlayDrawer.None;
        public bool IsFileMenuDrawerOpen => ActiveOverlayDrawer == StudioOverlayDrawer.FileMenu;
        public bool IsBoardSetupDrawerOpen => ActiveOverlayDrawer == StudioOverlayDrawer.BoardSetup;
        public bool IsAudioShowDrawerOpen => ActiveOverlayDrawer == StudioOverlayDrawer.AudioShow;
        public bool IsShortcutsDrawerOpen => ActiveOverlayDrawer == StudioOverlayDrawer.ShortcutsHelp;
        public bool IsQuizCheckDrawerOpen => ActiveOverlayDrawer == StudioOverlayDrawer.QuizCheck;
        public bool IsCommandPaletteOpen => ActiveOverlayDrawer == StudioOverlayDrawer.CommandPalette;

        // ===== U7: STREAM-PAUSE / INTERMISSION =====
        public bool IsIntermissionActive
        {
            get => StreamVM.IsIntermissionActive;
            set
            {
                if (StreamVM.IsIntermissionActive == value) return;
                StreamVM.IsIntermissionActive = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IntermissionButtonLabel));
                Platform.NotifyShowStateForObs(Phase, value);
                StatusMessage = value
                    ? LocalizationService.T("⏸ Show-Pause (Intermission) auf dem Stream-Fenster aktiv.", "⏸ Show break (intermission) active on stream window.")
                    : LocalizationService.T("▶ Show-Pause beendet – Live-Ansicht wieder sichtbar.", "▶ Show break ended – live view visible again.");
            }
        }

        public string IntermissionButtonLabel => IsIntermissionActive
            ? LocalizationService.T("▶ Pause beenden", "▶ End Break")
            : LocalizationService.T("⏸ Show-Pause", "⏸ Show Break");

        // ===== U1 (K6): NICHT-BLOCKIERENDE TOASTS / SNACKBARS (delegiert an ToastManager) =====
        public ToastNotification? ActiveToast => Toasts.ActiveToast;
        public bool HasActiveToast => Toasts.HasActiveToast;

        // ===== U2: KLICKBARER QUIZ-CHECK =====
        public bool HasQuizCheckIssues => QuizCheckIssues.Count > 0;
        public bool IsQuizCheckAllReady => QuizCheckIssues.Count == 0;

        public bool IsQuizCheckPreStartMode
        {
            get => _isQuizCheckPreStartMode;
            private set { if (_isQuizCheckPreStartMode != value) { _isQuizCheckPreStartMode = value; OnPropertyChanged(); } }
        }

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

        // ===== L2: PERFORMANCE-METRIK FÜR SYNCALL =====
        public double LastSyncAllDurationMs => _lastSyncAllDurationMs;

        public bool IsTileInspectorOpen
        {
            get => _isTileInspectorOpen;
            set
            {
                if (_isTileInspectorOpen == value) return;
                _isTileInspectorOpen = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowDockedTileInspector));
            }
        }

        public bool ShowDockedTileInspector => IsEditorMode && IsTileInspectorOpen;

        public int TileInspectorTab
        {
            get => _tileInspectorTab;
            set
            {
                int c = Math.Clamp(value, 0, 1);
                if (_tileInspectorTab == c) return;
                _tileInspectorTab = c;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsInspectorTabMedia));
                OnPropertyChanged(nameof(IsInspectorTabRules));
            }
        }

        public bool IsInspectorTabMedia => TileInspectorTab == 0;
        public bool IsInspectorTabRules => TileInspectorTab == 1;
        public bool IsLiveActionDockVisible => IsLiveShowMode && (IsQuestionPhase || IsRevealPhase);

        // ===== EBENE 1: QUIZ-FORMAT =====
        public QuizFormat SelectedFormat
        {
            get => Package.Format;
            set
            {
                if (Package.Format == value) return;
                Package.Format = value;
                ApplyDefaultCategoryTitlesIfUntouched(value);
                MarkDirty();
                OnPropertyChanged();
                NotifyFormatProperties();
                StatusMessage = $"Quiz-Format gewählt: {SelectedFormatDisplayName}";
                SyncAll();
            }
        }

        public string SelectedFormatDisplayName => QuizFormatRegistry.Get(SelectedFormat).DisplayName;
        public bool ShowAudioVideoEditor => QuizFormatRegistry.Get(SelectedFormat).ShowAudioVideoEditor;
        public bool ShowImageEditor => QuizFormatRegistry.Get(SelectedFormat).ShowImageEditor;
        public bool ShowTextPromptEditor => QuizFormatRegistry.Get(SelectedFormat).ShowTextPromptEditor;
        public bool ShowRevealImageEditor => QuizFormatRegistry.Get(SelectedFormat).ShowRevealImageEditor;
        public bool ShowLiveImageHintControls => QuizFormatRegistry.Get(SelectedFormat).SupportsLiveImageHints && IsQuestionPhase && (ActiveQuestion?.HasQuestionImage ?? false);
        public bool ShowLiveMediaPlayer => ShowAudioVideoEditor || (ActiveQuestion?.HasAudio ?? false) || (ActiveQuestion?.HasRevealVideo ?? false);
        public string PreviewRevealAudioButtonLabel => _audio.IsPlaying
            ? LocalizationService.T("⏹ Stopp", "⏹ Stop")
            : LocalizationService.T("🎧 Hören", "🎧 Listen");

        public string ShortcutFooterText => QuizFormatRegistry.Get(SelectedFormat).ShortcutFooterText;

        // ===== AUDIO-GERÄTE & SFX =====
        public AudioOutputDeviceInfo? SelectedStreamOutputDevice
        {
            get => _selectedStreamOutputDevice;
            set
            {
                if (ReferenceEquals(_selectedStreamOutputDevice, value)) return;
                _selectedStreamOutputDevice = value;
                int dev = value?.DeviceNumber ?? -1;
                _audio.OutputDeviceNumber = dev;
                _sfx.OutputDeviceNumber = dev;
                _userSettings.StreamOutputDeviceNumber = dev;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public AudioOutputDeviceInfo? SelectedHostMonitorDevice
        {
            get => _selectedHostMonitorDevice;
            set
            {
                if (ReferenceEquals(_selectedHostMonitorDevice, value)) return;
                _selectedHostMonitorDevice = value;
                _userSettings.HostMonitorDeviceNumber = value?.DeviceNumber ?? -1;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public bool EnableSoundEffects
        {
            get => _sfx.IsEnabled;
            set
            {
                if (_sfx.IsEnabled == value) return;
                _sfx.IsEnabled = value;
                _userSettings.EnableSoundEffects = value;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public float SoundEffectsVolume
        {
            get => _sfx.Volume;
            set
            {
                float c = Math.Clamp(value, 0f, 1f);
                _sfx.Volume = c;
                _userSettings.SoundEffectsVolume = c;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(SoundEffectsVolumePercent));
            }
        }

        public int SoundEffectsVolumePercent => (int)Math.Round(SoundEffectsVolume * 100f);

        public bool StreamWindowTopmost
        {
            get => StreamVM.IsAlwaysOnTop;
            set
            {
                StreamVM.IsAlwaysOnTop = value;
                _userSettings.StreamWindowTopmost = value;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public int DefaultQuestionTimerSeconds
        {
            get => _defaultQuestionTimerSeconds;
            set
            {
                _defaultQuestionTimerSeconds = Math.Clamp(value, 0, 300);
                _userSettings.DefaultQuestionTimerSeconds = _defaultQuestionTimerSeconds;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        // Proxy-Properties an LiveShowController für schlanke XAML-Bindings
        public bool IsAnswerTimerRunning => LiveShow.IsAnswerTimerRunning;
        public string AnswerTimerToggleLabel => LiveShow.AnswerTimerToggleLabel;
        public bool IsAudioCountdownActive => LiveShow.IsAudioCountdownActive;
        public string CountdownStatusText => LiveShow.CountdownStatusText;
        public bool IsRollingStartingTeam => LiveShow.IsRollingStartingTeam;
        public string StartingTeamStatusText => LiveShow.StartingTeamStatusText;
        public bool IsOneShotReplayBlocked => LiveShow.IsOneShotReplayBlocked;

        // ===== SELECTED TILE & EDITOR =====
        public QuestionTile? SelectedTile
        {
            get => _selectedTile;
            set
            {
                if (_selectedTile != null) _selectedTile.PropertyChanged -= OnSelectedTilePropertyChanged;
                _selectedTile = value;
                if (_selectedTile != null) _selectedTile.PropertyChanged += OnSelectedTilePropertyChanged;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                OnPropertyChanged(nameof(SelectedTileCategoryTitle));
                OnPropertyChanged(nameof(SelectedTileContextHeader));
                OnPropertyChanged(nameof(SelectedTileIndexLabel));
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

        // ===== LIVE SHOW-READINESS & FORTSCHRITT =====
        public int TotalTilesCount => Package.AllTiles.Count();
        public int ReadyTilesCount => Package.AllTiles.Count(t => t.EvaluateReadiness(SelectedFormat).IsReady);
        public bool AreAllTilesReady => TotalTilesCount > 0 && ReadyTilesCount == TotalTilesCount;
        public string ReadinessPillLabel => AreAllTilesReady
            ? LocalizationService.T($"✔ {ReadyTilesCount}/{TotalTilesCount} bereit", $"✔ {ReadyTilesCount}/{TotalTilesCount} ready")
            : LocalizationService.T($"⚠ {ReadyTilesCount}/{TotalTilesCount} bereit", $"⚠ {ReadyTilesCount}/{TotalTilesCount} ready");
        public string LiveProgressSummary => LocalizationService.T(
            $"Gespielt: {_engine.PlayedQuestionsCount} / {_engine.TotalQuestionsCount}",
            $"Played: {_engine.PlayedQuestionsCount} / {_engine.TotalQuestionsCount}");
        public bool HasLiveShowProgress => !IsSetupPhase && (_engine.PlayedQuestionsCount > 0 || Teams.Any(t => t.Score != 0));
        public bool ShowTeamBuzzerKeyBadges => EnableKeyboardBuzzer && (EnableGlobalBuzzer || EnableAnswerSteal || IsBuzzerActiveForCurrentQuestion || IsStealRoundActive);
        public string PreviewAudioButtonLabel => IsAudioPlaying && IsEditorMode
            ? LocalizationService.T("⏹ Stopp", "⏹ Stop")
            : LocalizationService.T("🎧 Hören", "🎧 Listen");

        private void OnSelectedTilePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(QuestionTile.State)) return;
            MarkDirty();
            NotifyReadinessChanged();

            if (e.PropertyName == nameof(QuestionTile.Points))
            {
                OnPropertyChanged(nameof(SelectedTileContextHeader));
                if (SelectedTile != null && IsSelectedTileRegular)
                {
                    SelectedTile.HasCustomPoints = true;
                }
            }

            if (e.PropertyName is nameof(QuestionTile.IsSpecialQuestion) or nameof(QuestionTile.IsRiskQuestion))
            {
                Package.ApplyRightmostBonusRule(forceUpdateRightmost: false);
                StreamVM.SyncFromEngine(_engine);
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
                StreamVM.SyncFromEngine(_engine);
            }
            else if (e.PropertyName == nameof(QuestionTile.AudioVolume) && SelectedTile != null)
            {
                if (IsEditorMode || IsSetupPhase || ReferenceEquals(ActiveQuestion, SelectedTile))
                {
                    SyncHostAudioVolume(SelectedTile.AudioVolume);
                }
            }
            else if (e.PropertyName == nameof(QuestionTile.RevealVideoVolume) && SelectedTile != null)
            {
                if (IsRevealPhase && ReferenceEquals(ActiveQuestion, SelectedTile))
                {
                    StreamVM.SetRevealVideoVolume(SelectedTile.RevealVideoVolume);
                    SyncHostAudioVolume(SelectedTile.RevealVideoVolume);
                }
            }
        }

        public bool IsSelectedTileInBonusCategory => Package.IsTileInRightmostCategory(SelectedTile);
        public bool IsSelectedTileRegular => SelectedTile != null && !IsSelectedTileInBonusCategory;

        public bool IsEditorMode
        {
            get => _isEditorMode;
            set
            {
                if (_isEditorMode == value) return;
                _isEditorMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsLiveShowMode));
                OnPropertyChanged(nameof(ShowDockedTileInspector));
                OnPropertyChanged(nameof(IsLiveActionDockVisible));
                OnPropertyChanged(nameof(PreviewAudioButtonLabel));
                NotifyUndoRedoStateChanged();
            }
        }

        public bool IsLiveShowMode => !IsEditorMode;

        public bool UseAudioCountdown
        {
            get => _useAudioCountdown;
            set
            {
                _useAudioCountdown = value;
                _userSettings.UseAudioCountdown = value;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                StatusMessage = value
                    ? "Frage-Audio startet ab sofort mit 5-Sekunden-Vorlauf (Countdown)."
                    : "Frage-Audio startet manuell per Leertaste / ▶ Play (kein Autostart).";
            }
        }

        public bool IsAudioTestRunning => _audio.IsAudioTestRunning;
        public string AudioTestButtonLabel => IsAudioTestRunning
            ? LocalizationService.T("⏹ Audio-Test stoppen", "⏹ Stop Audio Test")
            : LocalizationService.T("🔊 Stream Audio-Test", "🔊 Stream Audio Test");

        // ===== BOARD DIMENSIONEN =====
        public int CategoryCount
        {
            get => Package.Categories.Count;
            set
            {
                if (!IsSetupPhase && !IsEditorMode) return;
                int clamped = Math.Clamp(value, 1, 10);
                if (Package.Categories.Count == clamped) return;
                RecordEditorUndo($"Kategorien → {clamped}");
                Package.ResizeBoard(clamped, QuestionsPerCategory);
                if (SelectedTile == null || !Package.AllTiles.Contains(SelectedTile))
                    SelectedTile = Package.AllTiles.FirstOrDefault();
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalQuestionsInfo));
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                StatusMessage = HasBonusCategory
                    ? $"Board auf {Package.Categories.Count} Kategorien angepasst (Bonus-Kategorie bleibt ganz rechts)."
                    : $"Board auf {Package.Categories.Count} Kategorien angepasst.";
                SyncAll();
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
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalQuestionsInfo));
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                SyncAll();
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
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(StepPlusLabel));
                OnPropertyChanged(nameof(StepMinusLabel));
                SyncEditorAndMediaUi();

                if (hadCustom)
                {
                    ShowToast(
                        $"Punktestaffel auf +{clamped} angepasst (manuelle Kacheln behalten).",
                        ToastKind.Info,
                        "Alle überschreiben",
                        () =>
                        {
                            RecordEditorUndo("Alle Kachelpunkte zurücksetzen");
                            Package.RecalculatePointsAndPenalties(overwriteCustomPoints: true);
                            MarkDirty();
                            SyncEditorAndMediaUi();
                            ShowToast($"Alle Kacheln auf +{clamped}-Staffel zurückgesetzt.", ToastKind.Success);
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
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
                OnPropertyChanged(nameof(IsSelectedTileRegular));
                StatusMessage = value
                    ? $"Bonus-Kategorie (ganz rechts) aktiviert – alle Fragen dort haben Wert {Package.MinusValue} (±)."
                    : "Bonus-Kategorie deaktiviert – alle Kategorien laufen regulär ohne automatische Minuspunkte.";
                SyncAll();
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
                MarkDirty();
                OnPropertyChanged();
                StatusMessage = $"Minus-Wert der ganz rechten Bonus-Kategorie auf {Package.MinusValue} gesetzt.";
                SyncAll();
            }
        }

        public string TotalQuestionsInfo => LocalizationService.T(
            $"{CategoryCount} Kategorien × {QuestionsPerCategory} Fragen = {Package.AllTiles.Count()} Kacheln",
            $"{CategoryCount} Categories × {QuestionsPerCategory} Questions = {Package.AllTiles.Count()} Tiles");

        public GamePhase Phase => _engine.Phase;
        public bool IsSetupPhase => Phase == GamePhase.Setup;
        public bool IsBoardPhase => Phase == GamePhase.Board;
        public bool IsQuestionPhase => Phase == GamePhase.Question;
        public bool IsRevealPhase => Phase == GamePhase.Reveal;
        public bool IsFinishedPhase => Phase == GamePhase.Finished;
        public bool CanMoveCategories => !IsQuestionPhase && !IsRevealPhase;

        // ===== BUZZER & SPOILERFREIES ANTWORT-KLAUEN (STEAL) =====
        public bool EnableAnswerSteal
        {
            get => Package.EnableAnswerSteal;
            set
            {
                if (Package.EnableAnswerSteal == value) return;
                Package.EnableAnswerSteal = value;
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                StatusMessage = value
                    ? "⚡ Antwort klauen (Steal) aktiviert: Bei falscher Antwort bleibt die Lösung verdeckt und andere Teams können abstauben!"
                    : "Antwort klauen deaktiviert – nach falscher Antwort erfolgt direkt die Auflösung.";
                SyncAll();
            }
        }

        public bool StealHalfPoints
        {
            get => Package.StealHalfPoints;
            set
            {
                if (Package.StealHalfPoints == value) return;
                Package.StealHalfPoints = value;
                MarkDirty();
                OnPropertyChanged();
                StatusMessage = value
                    ? "Abstauber-Regel: Erfolgreiches Antwort-Klauen bringt 50% der Punkte."
                    : "Abstauber-Regel: Erfolgreiches Antwort-Klauen bringt 100% der Punkte.";
            }
        }

        public bool EnableGlobalBuzzer
        {
            get => Package.EnableGlobalBuzzer;
            set
            {
                if (Package.EnableGlobalBuzzer == value) return;
                Package.EnableGlobalBuzzer = value;
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsBuzzerActiveForCurrentQuestion));
                OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                StatusMessage = value
                    ? "🔔 Globaler Buzzer-Modus aktiv: Alle Teams können bei jeder Frage buzzern!"
                    : "Globaler Buzzer-Modus aus (Buzzer nur noch bei Sonderfragen „Alle Teams“ oder im Steal).";
                SyncAll();
            }
        }

        public bool PauseAudioOnBuzz
        {
            get => Package.PauseAudioOnBuzz;
            set
            {
                if (Package.PauseAudioOnBuzz == value) return;
                Package.PauseAudioOnBuzz = value;
                MarkDirty();
                OnPropertyChanged();
            }
        }

        public bool EnableKeyboardBuzzer
        {
            get => Package.EnableKeyboardBuzzer;
            set
            {
                if (Package.EnableKeyboardBuzzer == value) return;
                Package.EnableKeyboardBuzzer = value;
                MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
            }
        }

        public bool IsBuzzerActiveForCurrentQuestion => IsQuestionPhase && LiveShow.IsBuzzerModeQuestion(ActiveQuestion);
        public bool IsStealRoundActive => LiveShow.IsStealRoundActive;
        public bool IsBuzzerArmed => LiveShow.IsBuzzerArmed;
        public bool HasBuzzerWinner => LiveShow.HasBuzzerWinner;
        public BuzzerEntry? ActiveBuzzerWinner => LiveShow.ActiveBuzzerWinner;
        public ObservableCollection<BuzzerEntry> BuzzerQueue => LiveShow.BuzzerQueue;
        public string BuzzerDockHeadline => LiveShow.BuzzerDockHeadline;
        public string BuzzerWinnerSummary => LiveShow.BuzzerWinnerSummary;
        public string BuzzerArmToggleLabel => LiveShow.BuzzerArmToggleLabel;

        // Wird STRIKT nur angezeigt, wenn Buzzer (global oder Sonderfrage) oder Steal-Runde tatsächlich aktiv ist!
        public bool ShowStealOrBuzzerPanel =>
            IsQuestionPhase && (IsBuzzerActiveForCurrentQuestion || IsStealRoundActive);

        public bool ShowLiveMultipleChoicePanel =>
            IsQuestionPhase && (ActiveQuestion?.HasMultipleChoiceOptions ?? false);

        public int SelectedMultipleChoiceIndex => StreamVM.SelectedMultipleChoiceIndex;
        public bool HasSelectedMultipleChoice => StreamVM.HasSelectedMultipleChoice;

        public string SelectedMcHostHint
        {
            get
            {
                if (ActiveQuestion == null || SelectedMultipleChoiceIndex < 0)
                    return LocalizationService.T("1. Klick = Antwort einloggen", "1st click = lock in option");
                string letter = SelectedMultipleChoiceIndex switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "?" };
                return SelectedMultipleChoiceIndex == ActiveQuestion.CorrectOptionIndex
                    ? LocalizationService.T($"Eingeloggt: {letter} (✔ richtig)", $"Locked in: {letter} (✔ correct)")
                    : LocalizationService.T($"Eingeloggt: {letter} (✖ falsch)", $"Locked in: {letter} (✖ wrong)");
            }
        }

        public bool IsSelectedMcCorrect =>
            ActiveQuestion != null && SelectedMultipleChoiceIndex >= 0 && SelectedMultipleChoiceIndex == ActiveQuestion.CorrectOptionIndex;

        public bool CanEvaluatePrimaryAnswer => IsQuestionPhase && (!IsStealRoundActive || HasBuzzerWinner);
        public bool CanEvaluateWrongAnswer => CanEvaluatePrimaryAnswer || (IsQuestionPhase && IsStealRoundActive && HasSelectedMultipleChoice);

        public string AnswerCorrectButtonLabel => ActiveBuzzerWinner != null
            ? LocalizationService.T($"✔ Richtig: {ActiveBuzzerWinner.TeamName}", $"✔ Correct: {ActiveBuzzerWinner.TeamName}")
            : LocalizationService.T("✔ Richtig (1)", "✔ Correct (1)");

        public string AnswerWrongButtonLabel => ActiveBuzzerWinner != null
            ? LocalizationService.T($"✖ Falsch: {ActiveBuzzerWinner.TeamName}", $"✖ Wrong: {ActiveBuzzerWinner.TeamName}")
            : LocalizationService.T("✖ Falsch (2)", "✖ Wrong (2)");

        // ===== WEB-BUZZER SERVER, QR-CODE & DISCORD-TUNNEL (delegiert an BuzzerHubViewModel) =====
        public bool IsBuzzerServerRunning => BuzzerHub.IsServerRunning;
        public string BuzzerServerButtonLabel => BuzzerHub.ServerButtonLabel;
        public string BuzzerLanUrl => BuzzerHub.LanUrl;
        public string BuzzerPublicUrl => BuzzerHub.PublicUrl;
        public bool HasBuzzerPublicUrl => BuzzerHub.HasPublicUrl;
        public string BuzzerActiveJoinUrl => BuzzerHub.ActiveJoinUrl;
        public bool HasBuzzerJoinUrl => BuzzerHub.HasJoinUrl;
        public string BuzzerTunnelStatus => BuzzerHub.TunnelStatus;
        public bool IsBuzzerTunnelRunning => BuzzerHub.IsTunnelRunning;
        public bool IsTunnelStarting => BuzzerHub.IsTunnelStarting;
        public string BuzzerTunnelButtonLabel => BuzzerHub.TunnelButtonLabel;
        public BitmapImage? BuzzerQrBitmap => BuzzerHub.QrBitmap;
        public int ConnectedBuzzerPlayersCount => BuzzerHub.ConnectedPlayersCount;
        public string ConnectedBuzzerPlayersBadge => BuzzerHub.ConnectedPlayersBadge;

        public bool ShowBuzzerQrOnStream
        {
            get => BuzzerHub.ShowQrOnStream;
            set => BuzzerHub.ShowQrOnStream = value;
        }

        public Team? CurrentTeam =>
            (Teams.Count > 0 && _engine.CurrentTeamIndex < Teams.Count)
                ? Teams[_engine.CurrentTeamIndex]
                : null;

        public QuestionTile? ActiveQuestion => _engine.ActiveQuestion;
        public bool CanUndo => IsEditorMode ? EditorHistory.CanUndo : _engine.CanUndo;
        public bool CanRedo => IsEditorMode && EditorHistory.CanRedo;
        public string UndoTooltip => IsEditorMode
            ? (EditorHistory.CanUndo
                ? LocalizationService.T($"Rückgängig: {EditorHistory.NextUndoLabel} (Strg+Z)", $"Undo: {EditorHistory.NextUndoLabel} (Ctrl+Z)")
                : LocalizationService.T("Keine Editor-Aktion zum Rückgängigmachen (Strg+Z)", "No editor action to undo (Ctrl+Z)"))
            : LocalizationService.T("Letzte Live-Aktion rückgängig (Strg+Z)", "Undo last live action (Ctrl+Z)");
        public string RedoTooltip => CanRedo
            ? LocalizationService.T($"Wiederholen: {EditorHistory.NextRedoLabel} (Strg+Y)", $"Redo: {EditorHistory.NextRedoLabel} (Ctrl+Y)")
            : LocalizationService.T("Keine Aktion zum Wiederholen (Strg+Y)", "Nothing to redo (Ctrl+Y)");
        public bool IsAudioPlaying => (IsQuestionPhase && StreamVM.HasActiveQuestionVideo)
            ? StreamVM.IsQuestionVideoPlaying
            : _audio.IsPlaying;
        public string PlayPauseLabel => IsAudioPlaying ? "⏸ Pause" : "▶ Play";

        public double AudioPeakPercent { get => _audioPeakPercent; private set { _audioPeakPercent = value; OnPropertyChanged(); } }

        public float AudioVolume
        {
            get => _audio.Volume;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                _audio.Volume = clamped;
                StreamVM.SetQuestionVideoVolume(clamped);
                StreamVM.SetRevealVideoVolume(clamped);

                if ((IsEditorMode || IsSetupPhase) && !IsAudioTestRunning && SelectedTile != null && Math.Abs(SelectedTile.AudioVolume - clamped) > 0.005f)
                {
                    SelectedTile.AudioVolume = clamped;
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(AudioVolumePercent));
            }
        }

        public int AudioVolumePercent => (int)Math.Round(AudioVolume * 100f);

        public double AudioPositionSeconds
        {
            get => _audioPositionSeconds;
            set
            {
                if (Math.Abs(_audioPositionSeconds - value) > 0.25)
                {
                    if (IsRevealPhase && StreamVM.HasRevealVideoVisual)
                        StreamVM.SeekRevealVideo(value);
                    else if (IsQuestionPhase && StreamVM.HasActiveQuestionVideo)
                        StreamVM.SeekQuestionVideo(value);
                    else
                        _audio.Seek(value);
                }
                _audioPositionSeconds = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AudioTimeFormatted));
            }
        }

        public double AudioDurationSeconds
        {
            get => _audioDurationSeconds;
            private set { _audioDurationSeconds = value; OnPropertyChanged(); OnPropertyChanged(nameof(AudioTimeFormatted)); }
        }

        public string AudioTimeFormatted =>
            $"{TimeSpan.FromSeconds(AudioPositionSeconds):mm\\:ss} / {TimeSpan.FromSeconds(AudioDurationSeconds):mm\\:ss}";

        public string StatusMessage { get => _statusMessage; set { _statusMessage = value; OnPropertyChanged(); } }

        // ===== COMMANDS =====
        public ICommand OpenStreamWindowCommand { get; }
        public ICommand ToggleStreamBorderlessCommand { get; }
        public ICommand SelectStageCommand { get; }
        public ICommand SelectFormatCommand { get; }
        public ICommand OpenDrawerCommand { get; }
        public ICommand CloseDrawersCommand { get; }
        public ICommand ToggleTileInspectorCommand { get; }
        public ICommand SelectInspectorTabCommand { get; }
        public ICommand SelectPreviousTileCommand { get; }
        public ICommand SelectNextTileCommand { get; }
        public ICommand JumpToNextIncompleteTileCommand { get; }
        public ICommand CopyTileCommand { get; }
        public ICommand PasteTileCommand { get; }
        public ICommand ToggleTileSpecialCommand { get; }
        public ICommand ClearSpecificTileCommand { get; }
        public ICommand TrimSpecificTileCommand { get; }
        public ICommand ToggleTilePlayedStateCommand { get; }
        public ICommand AutoGainSelectedTileAudioCommand { get; }
        public ICommand SetEditorModeCommand { get; }
        public ICommand BrowseQuestionImageCommand { get; }
        public ICommand ClearQuestionImageCommand { get; }
        public ICommand ResetImageAdjustmentsCommand { get; }
        public ICommand LiveReduceImageBlurCommand { get; }
        public ICommand LiveZoomOutImageCommand { get; }
        public ICommand BrowseRevealImageCommand { get; }
        public ICommand ClearRevealImageCommand { get; }
        public ICommand ClearSelectedTileCommand { get; }
        public ICommand RollStartingTeamCommand { get; }
        public ICommand ToggleAudioTestCommand { get; }
        public ICommand AddTeamCommand { get; }
        public ICommand RemoveTeamCommand { get; }
        public ICommand CycleTeamColorCommand { get; }
        public ICommand CycleCategoryColorCommand { get; }
        public ICommand StartGameCommand { get; }
        public ICommand BackToSetupCommand { get; }
        public ICommand TileClickCommand { get; }
        public ICommand AnswerCorrectCommand { get; }
        public ICommand AnswerWrongCommand { get; }
        public ICommand SelectMultipleChoiceOptionCommand { get; }
        public ICommand AwardTeamDirectlyCommand { get; }
        public ICommand RevealWithoutWinnerCommand { get; }
        public ICommand ToggleBuzzerArmCommand { get; }
        public ICommand ResetBuzzerCommand { get; }
        public ICommand ToggleBuzzerServerCommand { get; }
        public ICommand ToggleBuzzerTunnelCommand { get; }
        public ICommand CopyBuzzerUrlCommand { get; }
        public ICommand CancelQuestionCommand { get; }
        public ICommand ReturnToBoardCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand ActivateTeamCommand { get; }
        public ICommand AddStepPointsCommand { get; }
        public ICommand SubtractStepPointsCommand { get; }
        public ICommand PlayPauseAudioCommand { get; }
        public ICommand ReplayAudioCommand { get; }
        public ICommand StopAudioCommand { get; }
        public ICommand ForceUnlockOneShotCommand { get; }
        public ICommand ToggleAnswerTimerCommand { get; }
        public ICommand ResetAnswerTimerCommand { get; }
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
        public ICommand RunQuizCheckCommand { get; }
        public ICommand JumpToQuizCheckIssueCommand { get; }
        public ICommand StartGameIgnoringIssuesCommand { get; }
        public ICommand DismissToastCommand { get; }
        public ICommand InvokeToastActionCommand { get; }
        public ICommand SaveQuizCommand { get; }
        public ICommand SaveQuizAsCommand { get; }
        public ICommand LoadQuizCommand { get; }
        public ICommand OpenRecentQuizCommand { get; }
        public ICommand ExportZipCommand { get; }
        public ICommand CancelExportArchiveCommand { get; }
        public ICommand ImportZipCommand { get; }
        public ICommand ExportCsvCommand { get; }
        public ICommand ImportCsvCommand { get; }
        public ICommand NewQuizCommand { get; }
        public ICommand OpenSavegamesFolderCommand { get; }
        public ICommand ExportDiagnosticBundleCommand { get; }
        public ICommand ToggleFileAssociationsCommand { get; }
        public ICommand ShowAboutDialogCommand { get; }
        public ICommand CheckForUpdatesCommand { get; }
        public ICommand InstallAvailableUpdateCommand { get; }
        public ICommand DismissUpdateBannerCommand { get; }
        public ICommand SkipAvailableUpdateCommand { get; }
        public ICommand OpenReleasesPageCommand { get; }
        public ICommand DownloadCloudflaredCommand { get; }
        public ICommand OpenCommandPaletteCommand { get; }
        public ICommand ExecuteCommandPaletteItemCommand { get; }
        public ICommand RedoCommand { get; }
        public ICommand DuplicateTileCommand { get; }
        public ICommand LoadDemoQuizCommand { get; }
        public ICommand ExportThemePackageCommand { get; }
        public ICommand ImportThemePackageCommand { get; }
        public ICommand ToggleIntermissionCommand { get; }
        public ICommand BrowseStreamLogoCommand { get; }
        public ICommand ClearStreamLogoCommand { get; }
        public ICommand ToggleLanguageCommand { get; }

        public MainHostViewModel() : this(null, null, null, null)
        {
        }

        internal MainHostViewModel(
            IUpdateService? updateService,
            IDialogService? dialogService,
            IBuzzerServer? buzzerServer,
            IBuzzerTunnelService? buzzerTunnel)
        {
            _dialogService = dialogService ?? new WpfDialogService();
            _userSettings = _settingsService.Load();
            if (Application.Current != null)
            {
                LocalizationService.Instance.SetLanguageCode(_userSettings.UiLanguage);
            }
            _useAudioCountdown = _userSettings.UseAudioCountdown;
            _defaultQuestionTimerSeconds = _userSettings.DefaultQuestionTimerSeconds;
            _sfx.IsEnabled = _userSettings.EnableSoundEffects;
            _sfx.Volume = _userSettings.SoundEffectsVolume;
            StreamVM.IsAlwaysOnTop = _userSettings.StreamWindowTopmost;

            Toasts = new ToastManager(DispatchToUi);
            Toasts.PropertyChanged += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.PropertyName))
                    OnPropertyChanged(e.PropertyName);
            };

            Updater = new UpdateViewModel(
                updateService ?? new UpdateService(),
                _dialogService,
                _settingsService,
                _userSettings,
                msg => StatusMessage = msg,
                (msg, kind, dur) => ShowToast(msg, kind, durationSeconds: dur),
                ConfirmCanDiscardChanges,
                () => IsDirty = false,
                () => ActiveOverlayDrawer = StudioOverlayDrawer.None,
                _lifecycleCts.Token);

            Updater.PropertyChanged += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.PropertyName))
                    OnPropertyChanged(e.PropertyName);
            };

            foreach (var recent in _userSettings.RecentQuizFiles)
                RecentQuizFiles.Add(recent);

            foreach (var dev in AudioEngine.GetOutputDevices())
                AvailableOutputDevices.Add(dev);

            _selectedStreamOutputDevice = AvailableOutputDevices.FirstOrDefault(d => d.DeviceNumber == _userSettings.StreamOutputDeviceNumber)
                                          ?? AvailableOutputDevices.FirstOrDefault();
            _selectedHostMonitorDevice = AvailableOutputDevices.FirstOrDefault(d => d.DeviceNumber == _userSettings.HostMonitorDeviceNumber)
                                         ?? AvailableOutputDevices.FirstOrDefault();
            _audio.OutputDeviceNumber = _selectedStreamOutputDevice?.DeviceNumber ?? -1;
            _sfx.OutputDeviceNumber = _audio.OutputDeviceNumber;

            DesignStudio = new DesignStudioViewModel(
                () => Package.Design,
                msg => StatusMessage = msg,
                () => { MarkDirty(); SyncDesignAndBoardPreviewUi(); });

            LiveShow = new LiveShowController(
                _engine,
                _audio,
                _sfx,
                StreamVM,
                Teams,
                () => Package,
                msg => StatusMessage = msg,
                SyncAll,
                () => OnPropertyChanged(nameof(CurrentTeam)));

            LiveShow.PropertyChanged += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.PropertyName))
                    OnPropertyChanged(e.PropertyName);
                if (e.PropertyName is nameof(LiveShowController.ActiveBuzzerWinner)
                    or nameof(LiveShowController.IsStealRoundActive)
                    or nameof(LiveShowController.IsBuzzerArmed))
                {
                    OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                    OnPropertyChanged(nameof(CanEvaluatePrimaryAnswer));
                    OnPropertyChanged(nameof(AnswerCorrectButtonLabel));
                    OnPropertyChanged(nameof(AnswerWrongButtonLabel));
                }
            };

            LiveShow.BuzzerLocked += _ =>
            {
                if (PauseAudioOnBuzz)
                {
                    if (IsQuestionPhase && StreamVM.HasActiveQuestionVideo && StreamVM.IsQuestionVideoPlaying)
                        StreamVM.PauseQuestionVideo();
                    else if (_audio.IsPlaying)
                        _audio.TogglePlayPause();
                }
                SyncBuzzerAndAnswerUi();
            };

            LiveShow.BuzzerStateChanged += PushBuzzerWebState;

            BuzzerHub = new BuzzerHubViewModel(
                buzzerServer ?? new BuzzerWebServer(),
                buzzerTunnel ?? new BuzzerTunnelService(),
                _dialogService,
                StreamVM,
                msg => StatusMessage = msg,
                (msg, kind) => ShowToast(msg, kind),
                (teamId, playerName, ticks) => LiveShow.TryRegisterBuzz(teamId, playerName, "Web", ticks),
                DispatchToUi,
                PushBuzzerWebState,
                _lifecycleCts.Token);

            BuzzerHub.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(BuzzerHubViewModel.IsServerRunning): OnPropertyChanged(nameof(IsBuzzerServerRunning)); break;
                    case nameof(BuzzerHubViewModel.ServerButtonLabel): OnPropertyChanged(nameof(BuzzerServerButtonLabel)); break;
                    case nameof(BuzzerHubViewModel.LanUrl): OnPropertyChanged(nameof(BuzzerLanUrl)); break;
                    case nameof(BuzzerHubViewModel.PublicUrl): OnPropertyChanged(nameof(BuzzerPublicUrl)); break;
                    case nameof(BuzzerHubViewModel.HasPublicUrl): OnPropertyChanged(nameof(HasBuzzerPublicUrl)); break;
                    case nameof(BuzzerHubViewModel.ActiveJoinUrl): OnPropertyChanged(nameof(BuzzerActiveJoinUrl)); break;
                    case nameof(BuzzerHubViewModel.HasJoinUrl): OnPropertyChanged(nameof(HasBuzzerJoinUrl)); break;
                    case nameof(BuzzerHubViewModel.TunnelStatus): OnPropertyChanged(nameof(BuzzerTunnelStatus)); break;
                    case nameof(BuzzerHubViewModel.IsTunnelRunning): OnPropertyChanged(nameof(IsBuzzerTunnelRunning)); break;
                    case nameof(BuzzerHubViewModel.IsTunnelStarting): OnPropertyChanged(nameof(IsTunnelStarting)); break;
                    case nameof(BuzzerHubViewModel.TunnelButtonLabel): OnPropertyChanged(nameof(BuzzerTunnelButtonLabel)); break;
                    case nameof(BuzzerHubViewModel.QrBitmap): OnPropertyChanged(nameof(BuzzerQrBitmap)); break;
                    case nameof(BuzzerHubViewModel.ConnectedPlayersCount): OnPropertyChanged(nameof(ConnectedBuzzerPlayersCount)); break;
                    case nameof(BuzzerHubViewModel.ConnectedPlayersBadge): OnPropertyChanged(nameof(ConnectedBuzzerPlayersBadge)); break;
                    case nameof(BuzzerHubViewModel.ShowQrOnStream): OnPropertyChanged(nameof(ShowBuzzerQrOnStream)); break;
                    case nameof(BuzzerHubViewModel.ShowCloudflaredInstallHint): OnPropertyChanged(nameof(ShowCloudflaredInstallHint)); break;
                    case nameof(BuzzerHubViewModel.IsDownloadingCloudflared): OnPropertyChanged(nameof(IsDownloadingCloudflared)); break;
                    case nameof(BuzzerHubViewModel.CloudflaredInstallButtonLabel): OnPropertyChanged(nameof(CloudflaredInstallButtonLabel)); break;
                }
            };

            TileEditor = new TileEditorViewModel(
                () => SelectedTile,
                t => SelectedTile = t,
                () => Package,
                _audio,
                () => _selectedHostMonitorDevice?.DeviceNumber ?? -1,
                () => LiveShow.CancelAudioCountdown(),
                SyncHostAudioVolume,
                msg => StatusMessage = msg,
                MarkDirty,
                SyncEditorAndMediaUi,
                (msg, kind, actionLabel, action) => ShowToast(msg, kind, actionLabel, action),
                RecordEditorUndo);

            CommandPalette = new CommandPaletteViewModel(
                BuildCommandPaletteItems,
                () =>
                {
                    if (ActiveOverlayDrawer == StudioOverlayDrawer.CommandPalette)
                        ActiveOverlayDrawer = StudioOverlayDrawer.None;
                });

            Platform = new PlatformIntegrationsViewModel(
                _settingsService,
                _userSettings,
                idx => (idx >= 0 && idx < Teams.Count) ? Teams[idx].Id : null,
                (teamId, label, srcName, ticks) => LiveShow.TryRegisterBuzz(teamId, label, srcName, ticks),
                BuildRemoteApiStatusSnapshot,
                HandleRemoteApiAction,
                msg => StatusMessage = msg,
                (msg, kind) => ShowToast(msg, kind),
                DispatchToUi);

            StreamVM.PhaseChanged += phase => Platform.NotifyShowStateForObs(phase, IsIntermissionActive);
            LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

            Teams.CollectionChanged += OnTeamsCollectionChanged;

            _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _autosaveTimer.Tick += (_, _) => SaveDraftAutosaveIfDirty();
            _autosaveTimer.Start();

            _audio.PlaybackStateChanged += () =>
            {
                OnPropertyChanged(nameof(IsAudioPlaying));
                OnPropertyChanged(nameof(PlayPauseLabel));
                OnPropertyChanged(nameof(PreviewAudioButtonLabel));
                OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
                OnPropertyChanged(nameof(IsAudioTestRunning));
                OnPropertyChanged(nameof(AudioTestButtonLabel));
                StreamVM.IsAudioPlaying = _audio.IsPlaying;
                StreamVM.IsAudioTestRunning = _audio.IsAudioTestRunning;
                CommandManager.InvalidateRequerySuggested();
            };

            _audio.PlaybackCompleted += () => LiveShow.NotifyAudioPlaybackFinishedInQuestion();

            _audio.ProgressUpdated += (pos, dur, peak, bands) =>
            {
                _audioPositionSeconds = pos;
                AudioDurationSeconds = dur;
                AudioPeakPercent = Math.Clamp(peak * 100.0, 0.0, 100.0);
                OnPropertyChanged(nameof(AudioPositionSeconds));
                OnPropertyChanged(nameof(AudioTimeFormatted));
                StreamVM.UpdateVisualizer(peak, bands);
            };

            // Frage-Video Fortschritt, Play-Status & Abschluss (für Nur-1×-Hören & Auto-Timer!) synchronisieren
            StreamVM.QuestionVideoProgressReported += (pos, dur) =>
            {
                if (!IsQuestionPhase || !StreamVM.HasActiveQuestionVideo) return;
                _audioPositionSeconds = pos;
                AudioDurationSeconds = dur;
                OnPropertyChanged(nameof(AudioPositionSeconds));
                OnPropertyChanged(nameof(AudioTimeFormatted));
            };

            StreamVM.QuestionVideoPlaybackStateChanged += _ =>
            {
                OnPropertyChanged(nameof(IsAudioPlaying));
                OnPropertyChanged(nameof(PlayPauseLabel));
                CommandManager.InvalidateRequerySuggested();
            };

            StreamVM.QuestionVideoPlaybackCompleted += () => LiveShow.NotifyAudioPlaybackFinishedInQuestion();

            // Reveal-Video Fortschritt vom StreamWindow live im Host-Media-Player anzeigen!
            StreamVM.RevealVideoProgressReported += (pos, dur) =>
            {
                if (!IsRevealPhase || !StreamVM.HasRevealVideoVisual) return;
                _audioPositionSeconds = pos;
                AudioDurationSeconds = dur;
                OnPropertyChanged(nameof(AudioPositionSeconds));
                OnPropertyChanged(nameof(AudioTimeFormatted));
            };

            _suppressDirtyTracking = true;
            Teams.Add(new Team { Id = 1, Name = "Rotes Team", ColorHex = "#F43F5E", BuzzerKey = Team.GetDefaultBuzzerKey(0) });
            Teams.Add(new Team { Id = 2, Name = "Blaues Team", ColorHex = "#38BDF8", BuzzerKey = Team.GetDefaultBuzzerKey(1) });
            Teams.Add(new Team { Id = 3, Name = "Grünes Team", ColorHex = "#22C55E", BuzzerKey = Team.GetDefaultBuzzerKey(2) });

            Package = _storage.CreateDefaultPackage(5, 5);
            SelectedTile = Package.AllTiles.FirstOrDefault();
            _engine.InitializePreview(Package, Teams.ToList());
            _suppressDirtyTracking = false;

            // Commands
            OpenStreamWindowCommand = new RelayCommand(_ => OpenStreamWindow());
            ToggleStreamBorderlessCommand = new RelayCommand(_ =>
            {
                StreamVM.IsBorderlessFullscreen = !StreamVM.IsBorderlessFullscreen;
                StatusMessage = StreamVM.IsBorderlessFullscreen
                    ? "Stream-Fenster auf randloses 16:9-Vollbild umgestellt (F11 zum Beenden)."
                    : "Stream-Fenster im normalen Fenstermodus.";
            });
            SelectStageCommand = new RelayCommand(p => { if (p != null && int.TryParse(p.ToString(), out int stage)) { ActiveOverlayDrawer = StudioOverlayDrawer.None; ActiveStage = stage; } });
            SelectFormatCommand = new RelayCommand(p => { if (p != null && Enum.TryParse<QuizFormat>(p.ToString(), true, out var fmt)) SelectedFormat = fmt; });
            OpenDrawerCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<StudioOverlayDrawer>(p.ToString(), true, out var drawer))
                {
                    ActiveOverlayDrawer = ActiveOverlayDrawer == drawer ? StudioOverlayDrawer.None : drawer;
                }
            });
            CloseDrawersCommand = new RelayCommand(_ => ActiveOverlayDrawer = StudioOverlayDrawer.None);
            ToggleTileInspectorCommand = new RelayCommand(_ => IsTileInspectorOpen = !IsTileInspectorOpen);
            SelectInspectorTabCommand = new RelayCommand(p => { if (p != null && int.TryParse(p.ToString(), out int tab)) TileInspectorTab = tab; });
            SelectPreviousTileCommand = new RelayCommand(_ => NavigateSelectedTile(-1), _ => TotalTilesCount > 1);
            SelectNextTileCommand = new RelayCommand(_ => NavigateSelectedTile(+1), _ => TotalTilesCount > 1);
            JumpToNextIncompleteTileCommand = new RelayCommand(_ => JumpToNextIncompleteTile());
            CopyTileCommand = new RelayCommand(p => TileEditor.CopyTileContent(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            PasteTileCommand = new RelayCommand(p => TileEditor.PasteTileContent(p as QuestionTile ?? SelectedTile), p => TileEditor.HasCopiedTile && (p as QuestionTile ?? SelectedTile) != null);
            ToggleTileSpecialCommand = new RelayCommand(p => TileEditor.ToggleSpecialQuestion(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
            ClearSpecificTileCommand = new RelayCommand(p => TileEditor.ClearTile(p as QuestionTile ?? SelectedTile), p => (p as QuestionTile ?? SelectedTile) != null);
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
            ToggleTilePlayedStateCommand = new RelayCommand(p =>
            {
                if (p is QuestionTile tile && _engine.ToggleTilePlayedState(tile))
                {
                    StatusMessage = tile.State == TileState.Played
                        ? $"Kachel ({tile.Points} Pkt) manuell als gespielt markiert."
                        : $"Kachel ({tile.Points} Pkt) wieder als offen freigegeben.";
                    SyncAll();
                    PersistLiveSessionIfPlaying();
                }
            }, p => p is QuestionTile && IsBoardPhase);
            AutoGainSelectedTileAudioCommand = new RelayCommand(_ => _ = TileEditor.AutoGainSelectedTileAudioAsync(), _ => SelectedTile != null && SelectedTile.HasAudio);
            SetEditorModeCommand = new RelayCommand(p =>
            {
                if (p != null && bool.TryParse(p.ToString(), out bool editor))
                {
                    IsEditorMode = editor;
                    if (!editor) ActiveOverlayDrawer = StudioOverlayDrawer.None;
                }
            });

            BrowseQuestionImageCommand = new RelayCommand(_ => TileEditor.BrowseQuestionImage(), _ => SelectedTile != null);
            ClearQuestionImageCommand = new RelayCommand(_ => TileEditor.ClearQuestionImage(), _ => SelectedTile != null && SelectedTile.HasQuestionImage);
            ResetImageAdjustmentsCommand = new RelayCommand(_ => TileEditor.ResetImageAdjustments(), _ => SelectedTile != null && SelectedTile.HasQuestionImage);
            LiveReduceImageBlurCommand = new RelayCommand(_ => { StreamVM.ReduceLiveImageBlur(); StatusMessage = $"Tipp: Bildschärfe erhöht ({StreamVM.LiveImageStatusText})."; }, _ => ShowLiveImageHintControls && StreamVM.ActiveImageBlurRadius > 0.5);
            LiveZoomOutImageCommand = new RelayCommand(_ => { StreamVM.ReduceLiveImageZoom(); StatusMessage = $"Tipp: Bild weiter rausgezoomt ({StreamVM.LiveImageStatusText})."; }, _ => ShowLiveImageHintControls && StreamVM.ActiveImageZoom > 1.05);
            BrowseRevealImageCommand = new RelayCommand(_ => TileEditor.BrowseRevealImage(), _ => SelectedTile != null);
            ClearRevealImageCommand = new RelayCommand(_ => TileEditor.ClearRevealImage(), _ => SelectedTile != null && SelectedTile.HasRevealImage);
            ClearSelectedTileCommand = new RelayCommand(_ => TileEditor.ClearSelectedTile(), _ => SelectedTile != null && IsEditorMode);

            RollStartingTeamCommand = new RelayCommand(_ => LiveShow.StartTeamRoll(), _ => Teams.Count >= 2 && !IsRollingStartingTeam && IsSetupPhase);
            ToggleAudioTestCommand = new RelayCommand(_ => ToggleAudioTest(), _ => !IsQuestionPhase && !IsRevealPhase);
            AddTeamCommand = new RelayCommand(_ => AddTeam(), _ => IsSetupPhase && Teams.Count < 6);
            RemoveTeamCommand = new RelayCommand(p => RemoveTeam(p as Team), _ => IsSetupPhase && Teams.Count > 2);
            CycleTeamColorCommand = new RelayCommand(p =>
            {
                if (p is Team team)
                {
                    team.ColorHex = ColorPaletteHelper.GetNextColorFromPalette(team.ColorHex, ColorPaletteHelper.TeamColorPalette);
                    MarkDirty();
                    PushBuzzerWebState();
                }
            });
            CycleCategoryColorCommand = new RelayCommand(p =>
            {
                if (p is QuizCategory cat)
                {
                    cat.AccentColorHex = ColorPaletteHelper.GetNextColorFromPalette(cat.AccentColorHex, QuizPackage.CategoryColorPalette);
                    MarkDirty();
                    SyncDesignAndBoardPreviewUi();
                }
            });

            StartGameCommand = new RelayCommand(_ => StartGame(skipPreStartCheck: false));
            StartGameIgnoringIssuesCommand = new RelayCommand(_ => StartGame(skipPreStartCheck: true));
            BackToSetupCommand = new RelayCommand(_ => BackToSetup());
            TileClickCommand = new RelayCommand(p => HandleTileClick(p as QuestionTile));
            AnswerCorrectCommand = new RelayCommand(_ => EvaluateAnswer(true), _ => CanEvaluatePrimaryAnswer);
            AnswerWrongCommand = new RelayCommand(_ => EvaluateAnswer(false), _ => CanEvaluateWrongAnswer);
            SelectMultipleChoiceOptionCommand = new RelayCommand(p =>
            {
                if (p != null && int.TryParse(p.ToString(), out int idx))
                    SelectMultipleChoiceOption(idx);
            }, p =>
            {
                if (!ShowLiveMultipleChoicePanel || p == null || !int.TryParse(p.ToString(), out int idx)) return false;
                return !StreamVM.IsMultipleChoiceOptionEliminated(idx);
            });
            AwardTeamDirectlyCommand = new RelayCommand(p => AwardPointsDirectly(p as Team), p => p is Team && IsQuestionPhase && ShowStealOrBuzzerPanel);
            RevealWithoutWinnerCommand = new RelayCommand(_ => RevealWithoutWinner(), _ => IsQuestionPhase && ShowStealOrBuzzerPanel);
            ToggleBuzzerArmCommand = new RelayCommand(_ => LiveShow.ToggleManualBuzzerArm(), _ => IsQuestionPhase);
            ResetBuzzerCommand = new RelayCommand(_ => LiveShow.ResetBuzzerForRemainingTeams(arm: true), _ => IsQuestionPhase && (HasBuzzerWinner || ShowStealOrBuzzerPanel));
            ToggleBuzzerServerCommand = new RelayCommand(_ => BuzzerHub.ToggleServer());
            ToggleBuzzerTunnelCommand = new RelayCommand(_ => _ = BuzzerHub.ToggleTunnelAsync(), _ => IsBuzzerServerRunning && !IsTunnelStarting);
            CopyBuzzerUrlCommand = new RelayCommand(_ => BuzzerHub.CopyUrl(), _ => HasBuzzerJoinUrl);
            CancelQuestionCommand = new RelayCommand(_ => CancelQuestion(), _ => IsQuestionPhase);
            ReturnToBoardCommand = new RelayCommand(_ => ReturnToBoard(), _ => IsRevealPhase);
            UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo);
            ActivateTeamCommand = new RelayCommand(p => ActivateTeam(p as Team));
            AddStepPointsCommand = new RelayCommand(p => AdjustScore(p as Team, PointStep));
            SubtractStepPointsCommand = new RelayCommand(p => AdjustScore(p as Team, -PointStep));

            PlayPauseAudioCommand = new RelayCommand(_ => ExecutePlayPauseAudio());
            ReplayAudioCommand = new RelayCommand(_ => ExecuteReplayAudio(), _ => !IsOneShotReplayBlocked);
            StopAudioCommand = new RelayCommand(_ =>
            {
                LiveShow.CancelAudioCountdown();
                if (IsRevealPhase && StreamVM.HasRevealVideoVisual) StreamVM.StopRevealVideoPlayback();
                else if (IsQuestionPhase && StreamVM.HasActiveQuestionVideo) StreamVM.PauseQuestionVideo();
                else _audio.Stop();
            });
            ForceUnlockOneShotCommand = new RelayCommand(_ => LiveShow.UnlockOneShotReplay(), _ => IsOneShotReplayBlocked);

            ToggleAnswerTimerCommand = new RelayCommand(_ => LiveShow.ToggleAnswerTimer(), _ => IsQuestionPhase && StreamVM.AnswerTimerTotalSeconds > 0);
            ResetAnswerTimerCommand = new RelayCommand(_ => LiveShow.ResetAnswerTimer(), _ => IsQuestionPhase && StreamVM.AnswerTimerTotalSeconds > 0);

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

            RunQuizCheckCommand = new RelayCommand(_ => RunQuizCheck(isPreStartCheck: false));
            JumpToQuizCheckIssueCommand = new RelayCommand(p => JumpToQuizCheckIssue(p as QuizCheckIssue));
            DismissToastCommand = new RelayCommand(_ => DismissToast());
            InvokeToastActionCommand = new RelayCommand(_ => InvokeToastAction(), _ => ActiveToast?.HasAction == true);
            SaveQuizCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; SaveQuiz(forceSaveAs: false); });
            SaveQuizAsCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; SaveQuiz(forceSaveAs: true); });
            LoadQuizCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; LoadQuiz(); });
            OpenRecentQuizCommand = new RelayCommand(p =>
            {
                ActiveOverlayDrawer = StudioOverlayDrawer.None;
                if (p is string path && ConfirmCanDiscardChanges())
                    OpenQuizAnyFormat(path);
            });
            ExportZipCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; _ = ExportQuizZipAsync(); }, _ => !IsExportingArchive);
            CancelExportArchiveCommand = new RelayCommand(_ => CancelExportArchive(), _ => IsExportingArchive);
            ImportZipCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ImportQuizZip(); });
            ExportCsvCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ExportQuizCsv(); });
            ImportCsvCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ImportQuizCsv(); });
            NewQuizCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; NewQuiz(); });
            OpenSavegamesFolderCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; OpenSavegamesFolder(); });
            ExportDiagnosticBundleCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ExportDiagnosticBundle(); });
            ToggleFileAssociationsCommand = new RelayCommand(_ => ToggleFileAssociations());
            ShowAboutDialogCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ShowAboutDialog(); });
            CheckForUpdatesCommand = new RelayCommand(_ => _ = Updater.CheckForUpdatesAsync(userInitiated: true), _ => !IsCheckingForUpdates && !IsDownloadingUpdate);
            InstallAvailableUpdateCommand = new RelayCommand(_ => _ = Updater.InstallAvailableUpdateAsync(), _ => HasAvailableUpdate && !IsDownloadingUpdate);
            DismissUpdateBannerCommand = new RelayCommand(_ => Updater.DismissBanner());
            SkipAvailableUpdateCommand = new RelayCommand(_ => Updater.SkipAvailableUpdate());
            OpenReleasesPageCommand = new RelayCommand(_ => Updater.OpenReleasesPage());
            DownloadCloudflaredCommand = new RelayCommand(_ => _ = BuzzerHub.DownloadCloudflaredAsync(), _ => !IsDownloadingCloudflared && ShowCloudflaredInstallHint);
            OpenCommandPaletteCommand = new RelayCommand(_ => OpenCommandPalette());
            ExecuteCommandPaletteItemCommand = new RelayCommand(p => CommandPalette.ExecuteItem(p as CommandPaletteItem));
            RedoCommand = new RelayCommand(_ => EditorRedo(), _ => CanRedo);
            DuplicateTileCommand = new RelayCommand(p => TileEditor.DuplicateTile(p as QuestionTile ?? SelectedTile), p => IsEditorMode && (p as QuestionTile ?? SelectedTile) != null);
            LoadDemoQuizCommand = new RelayCommand(p =>
            {
                ActiveOverlayDrawer = StudioOverlayDrawer.None;
                if (p != null && Enum.TryParse<DemoQuizPreset>(p.ToString(), true, out var preset))
                    LoadDemoQuiz(preset);
                else
                    LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow);
            });
            ExportThemePackageCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ExportThemePackage(); });
            ImportThemePackageCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ImportThemePackage(); });
            ToggleIntermissionCommand = new RelayCommand(_ => IsIntermissionActive = !IsIntermissionActive);
            BrowseStreamLogoCommand = new RelayCommand(_ => BrowseStreamLogo());
            ClearStreamLogoCommand = new RelayCommand(_ => ClearStreamLogo(), _ => Design.HasStreamLogo);
            ToggleLanguageCommand = new RelayCommand(_ => ToggleLanguage());

            SyncAll();
            DesignStudio.RefreshFromPackage();
            IsDirty = false;
        }

        // ===== ZENTRALISIERTES DIRTY-TRACKING (OHNE EVENT-LEAKS!) =====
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
                StreamVM.SyncFromEngine(_engine);
            }
        }

        private void OnDesignPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            MarkDirty();
            if (e.PropertyName is nameof(QuizDesignSettings.StreamLogoPath)
                or nameof(QuizDesignSettings.StreamSponsorText)
                or nameof(QuizDesignSettings.UseChromaKeyBackground)
                or nameof(QuizDesignSettings.ShowSafeAreaGuides)
                or nameof(QuizDesignSettings.IntermissionHeadline)
                or nameof(QuizDesignSettings.IntermissionSubtitle))
            {
                StreamVM.RefreshStreamExtras();
            }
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
                if (Package.Design.PresetName != "Benutzerdefiniert")
                    Package.Design.PresetName = "Benutzerdefiniert";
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
                    OnPropertyChanged(nameof(SelectedTileCategoryTitle));
                    OnPropertyChanged(nameof(SelectedTileContextHeader));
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
                PushBuzzerWebState();
            }
        }

        private void MarkDirty()
        {
            if (!_suppressDirtyTracking) IsDirty = true;
        }

        // ===== STARTUP RECOVERY (LIVE-SESSION + AUTOSAVE-ENTWURF) =====
        public void CheckAndOfferStartupRecovery()
        {
            // 1. Unterbrochene Live-Show hat Vorrang
            var snap = _storage.TryLoadLiveSession();
            if (snap != null && snap.Teams.Count > 0)
            {
                var res = StudioDialogWindow.Show(
                    $"Es wurde eine unterbrochene Live-Show gefunden:\n\n" +
                    $"• Show: {snap.Package.Title}\n" +
                    $"• Gespeichert: {snap.SavedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}\n" +
                    $"• Gespielt: {snap.Package.AllTiles.Count(t => t.State == TileState.Played)} / {snap.Package.AllTiles.Count()} Kacheln\n\n" +
                    "Möchtest du diese Show genau an der letzten Stelle fortsetzen?",
                    "Unterbrochene Live-Show fortsetzen?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    _suppressDirtyTracking = true;
                    _currentQuizFilePath = snap.SourcePackagePath;
                    Package = snap.Package;
                    Teams.Clear();
                    foreach (var t in snap.Teams) Teams.Add(t);
                    SelectedTile = Package.AllTiles.FirstOrDefault();
                    _engine.RestoreSession(Package, Teams.ToList(), snap.Phase, snap.CurrentTeamIndex, snap.ActiveQuestionId);
                    IsEditorMode = false;
                    ActiveStage = 2;
                    _suppressDirtyTracking = false;
                    IsDirty = false;
                    NotifyPackageMetadataChanged();
                    SyncAll();
                    ReloadActiveQuestionAudioIfNeeded();
                    StatusMessage = $"Live-Show „{Package.Title}“ erfolgreich wiederhergestellt!";
                    return;
                }
                else
                {
                    _storage.ClearLiveSession();
                }
            }

            // 2. Ungespeicherten Autosave-Entwurf prüfen (falls Editor abgestürzt war)
            if (UserSettingsService.HasAutosaveDraft())
            {
                DateTime draftTime = File.GetLastWriteTime(UserSettingsService.AutosaveDraftFilePath);
                var res = StudioDialogWindow.Show(
                    $"Es wurde ein automatisch gesicherter Entwurf vom {draftTime:dd.MM.yyyy HH:mm} gefunden.\n\n" +
                    "Möchtest du diesen Entwurf wiederherstellen?",
                    "Autosave-Entwurf wiederherstellen?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    LoadQuizFromPath(UserSettingsService.AutosaveDraftFilePath, markAsDraft: true);
                    StatusMessage = "Autosave-Entwurf wiederhergestellt (bitte regulär speichern!).";
                }
                else
                {
                    UserSettingsService.ClearAutosaveDraft();
                }
            }
        }

        public bool ConfirmCanDiscardChanges()
        {
            if (!IsDirty)
            {
                UserSettingsService.ClearAutosaveDraft();
                return true;
            }

            var res = StudioDialogWindow.Show(
                "Du hast ungespeicherte Änderungen am aktuellen Quiz.\nMöchtest du sie vorher speichern?",
                "Ungespeicherte Änderungen",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Cancel) return false;
            if (res == MessageBoxResult.Yes) return SaveQuiz(forceSaveAs: false);

            UserSettingsService.ClearAutosaveDraft();
            return true;
        }

        private void SaveDraftAutosaveIfDirty()
        {
            if (!IsDirty) return;
            try
            {
                _storage.SavePackage(Package, UserSettingsService.AutosaveDraftFilePath, Teams);
            }
            catch (Exception ex)
            {
                AppLog.Warn("MainHostVM", "Autosave-Entwurf konnte nicht geschrieben werden.", ex);
            }
        }

        private void PersistLiveSessionIfPlaying()
        {
            if (Phase is GamePhase.Board or GamePhase.Question or GamePhase.Reveal)
                _storage.SaveLiveSession(_engine, _currentQuizFilePath);
            else
                _storage.ClearLiveSession();
        }

        // ===== U10: FENSTER-ZUSTAND SPEICHERN & WIEDERHERSTELLEN =====
        public WindowPlacementSettings? GetHostWindowPlacement() => _userSettings.HostWindowPlacement;

        public void SaveHostWindowPlacement(WindowPlacementSettings? placement)
        {
            if (placement == null || !placement.IsValid) return;
            _userSettings.HostWindowPlacement = placement;
            _settingsService.Save(_userSettings);
        }

        public WindowPlacementSettings? GetStreamWindowPlacement() => _userSettings.StreamWindowPlacement;

        public void SaveStreamWindowPlacement(WindowPlacementSettings? placement)
        {
            if (placement == null || !placement.IsValid) return;
            _userSettings.StreamWindowPlacement = placement;
            _settingsService.Save(_userSettings);
        }

        private static void DispatchToUi(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
                dispatcher.BeginInvoke(action);
            else
                action();
        }

        // ===== U1 (K6): TOASTS / SNACKBARS (delegiert an ToastManager) =====
        public void ShowToast(
            string message,
            ToastKind kind = ToastKind.Info,
            string? actionLabel = null,
            Action? actionCallback = null,
            double durationSeconds = 4.5) =>
            Toasts.Show(message, kind, actionLabel, actionCallback, durationSeconds);

        public void DismissToast() => Toasts.Dismiss();
        public void InvokeToastAction() => Toasts.InvokeAction();

        // ===== STREAM-FENSTER =====
        public void OpenStreamWindow()
        {
            if (_streamWindow == null || !_streamWindow.IsLoaded)
            {
                _streamWindow = new StreamWindow { DataContext = StreamVM };
                WindowPlacementHelper.ApplyPlacement(_streamWindow, GetStreamWindowPlacement());
                _streamWindow.Closing += (_, _) =>
                {
                    if (_streamWindow != null && !StreamVM.IsBorderlessFullscreen)
                    {
                        SaveStreamWindowPlacement(WindowPlacementHelper.CapturePlacement(_streamWindow));
                    }
                };
                _streamWindow.Closed += (_, _) =>
                {
                    _streamWindow = null;
                    OnPropertyChanged(nameof(IsStreamWindowOpen));
                    OnPropertyChanged(nameof(StreamButtonLabel));
                };
                _streamWindow.Show();
                OnPropertyChanged(nameof(IsStreamWindowOpen));
                OnPropertyChanged(nameof(StreamButtonLabel));
                StatusMessage = "Stream-Fenster geöffnet (16:9 Broadcast-Bühne bereit für Discord/OBS · F11 = Vollbild).";
            }
            else
            {
                _streamWindow.Activate();
            }
        }

        // ===== AUDIO- & VIDEO-STEUERUNG (FRAGE-AUDIO, FRAGE-VIDEO, AUFLÖSUNGS-AUDIO & AUFLÖSUNGS-VIDEO) =====
        private void ExecutePlayPauseAudio()
        {
            if (IsRevealPhase && StreamVM.HasRevealVideoVisual)
            {
                StreamVM.ToggleRevealVideoPlayPause();
                return;
            }

            if (IsQuestionPhase && StreamVM.HasActiveQuestionVideo)
            {
                if (LiveShow.IsAudioCountdownActive)
                {
                    LiveShow.CancelAudioCountdown();
                    StreamVM.PlayQuestionVideo();
                    StatusMessage = $"🎬 Frage-Video sofort gestartet ({ActiveQuestion?.AudioFileName}).";
                    return;
                }

                if (!StreamVM.IsQuestionVideoPlaying && IsOneShotReplayBlocked)
                {
                    StatusMessage = "🎧 Nur 1× Hören/Sehen aktiv: Clip lief bereits (nutze „🔓 Entsperren“ bei Bedarf).";
                    return;
                }

                StreamVM.ToggleQuestionVideoPlayPause();
                return;
            }

            if (LiveShow.IsAudioCountdownActive)
            {
                LiveShow.CancelAudioCountdown();
                if (!_audio.IsPlaying)
                {
                    _audio.TogglePlayPause();
                    StatusMessage = $"Audio sofort gestartet ({ActiveQuestion?.AudioFileName}).";
                }
                return;
            }

            if (!_audio.IsPlaying && IsOneShotReplayBlocked)
            {
                StatusMessage = "🎧 Nur 1× Hören aktiv: Clip lief bereits (nutze „🔓 Entsperren“ bei Bedarf).";
                return;
            }

            _audio.TogglePlayPause();
        }

        private void ExecuteReplayAudio()
        {
            if (IsOneShotReplayBlocked)
            {
                StatusMessage = "🎧 Nur 1× Hören aktiv: Replay ist gesperrt.";
                return;
            }

            LiveShow.CancelAudioCountdown();
            if (IsRevealPhase && StreamVM.HasRevealVideoVisual)
                StreamVM.ReplayRevealVideo();
            else if (IsQuestionPhase && StreamVM.HasActiveQuestionVideo)
                StreamVM.ReplayQuestionVideo();
            else
                _audio.Replay();
        }

        private void StartRevealAudioIfNeeded()
        {
            if (!IsRevealPhase || ActiveQuestion == null) return;
            if (!ActiveQuestion.IsRevealMediaAudio || !File.Exists(ActiveQuestion.RevealVideoFilePath)) return;

            SyncHostAudioVolume(ActiveQuestion.RevealVideoVolume);
            bool ok = _audio.LoadAndPlay(
                ActiveQuestion.RevealVideoFilePath,
                ActiveQuestion.RevealStartSeconds,
                ActiveQuestion.EffectiveRevealDurationSeconds,
                _selectedStreamOutputDevice?.DeviceNumber ?? -1);
            if (!ok)
            {
                StatusMessage = $"Auflösungs-Audio konnte nicht abgespielt werden: {ActiveQuestion.RevealVideoFilePath}";
            }
        }

        private void SyncHostAudioVolume(float vol)
        {
            _audio.Volume = vol;
            StreamVM.SetQuestionVideoVolume(vol);
            OnPropertyChanged(nameof(AudioVolume));
            OnPropertyChanged(nameof(AudioVolumePercent));
        }

        private void ReloadActiveQuestionAudioIfNeeded()
        {
            if (!IsQuestionPhase || ActiveQuestion == null) return;

            LiveShow.ConfigureBuzzerForOpenedQuestion(ActiveQuestion);
            LiveShow.SetupAnswerTimerForTile(ActiveQuestion, DefaultQuestionTimerSeconds);
            if (ActiveQuestion.IsQuestionVideoActive)
            {
                SyncHostAudioVolume(ActiveQuestion.AudioVolume);
            }
            else if (ActiveQuestion.HasAudio)
            {
                SyncHostAudioVolume(ActiveQuestion.AudioVolume);
                _audio.LoadPaused(
                    ActiveQuestion.AudioFilePath,
                    ActiveQuestion.CueStartSeconds,
                    ActiveQuestion.EffectiveCueDurationSeconds,
                    _selectedStreamOutputDevice?.DeviceNumber ?? -1);
            }
        }

        // ===== SPIELABLAUF =====
        private void AddTeam()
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
            MarkDirty();
            LiveShow.ResetStartingTeamRoll();
            _engine.InitializePreview(Package, Teams.ToList());
            SyncAll();
        }

        private void RemoveTeam(Team? team)
        {
            if (!IsSetupPhase || team == null || Teams.Count <= 2) return;
            Teams.Remove(team);
            if (LiveShow.StartingTeamIndex >= Teams.Count) LiveShow.StartingTeamIndex = 0;
            MarkDirty();
            LiveShow.ResetStartingTeamRoll();
            _engine.InitializePreview(Package, Teams.ToList());
            SyncAll();
        }

        private void ToggleAudioTest()
        {
            if (_audio.IsAudioTestRunning)
            {
                _audio.Stop();
                StatusMessage = "Stream Audio-Test gestoppt.";
            }
            else
            {
                LiveShow.CancelAudioCountdown();
                bool ok = _audio.StartAudioTest(_selectedStreamOutputDevice?.DeviceNumber ?? -1);
                StatusMessage = ok
                    ? $"🔊 Stream Audio-Test läuft ({AudioVolumePercent}% Pegel über {_selectedStreamOutputDevice?.Name})."
                    : "Audio-Test konnte nicht gestartet werden.";
            }
            OnPropertyChanged(nameof(IsAudioTestRunning));
            OnPropertyChanged(nameof(AudioTestButtonLabel));
        }

        private void StartGame(bool skipPreStartCheck = false)
        {
            // K6: Modale Sicherheitsabfrage bei Show-Reset mit laufendem Fortschritt bleibt erhalten!
            if (HasLiveShowProgress && Application.Current?.MainWindow != null)
            {
                var confirmRestart = StudioDialogWindow.Show(
                    $"Die laufende Show hat bereits Fortschritt ({LiveProgressSummary}).\nMöchtest du wirklich ein komplett neues Spiel starten und alle Punkte zurücksetzen?",
                    "Show neu starten?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirmRestart != MessageBoxResult.Yes) return;
            }

            // U2: Vor Show-Start automatisch klickbaren Quiz-Check anbieten, wenn noch Kacheln/Medien fehlen
            if (!skipPreStartCheck && Application.Current?.MainWindow != null)
            {
                var issues = _storage.RunStructuredQuizCheck(Package);
                if (issues.Count > 0)
                {
                    PopulateQuizCheckDrawer(issues, isPreStartCheck: true);
                    ShowToast(
                        $"⚠ {issues.Count} offene Punkte vor Show-Start gefunden – klicken zum Beheben oder direkt starten.",
                        ToastKind.Warning);
                    return;
                }
            }

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            if (_audio.IsAudioTestRunning) _audio.Stop();

            int startIdx = LiveShow.ResolveStartingTeamForGameStart(IsSetupPhase);
            StreamVM.ClearTeamRollState();
            StreamVM.ResetMultipleChoiceLiveState();
            ActiveOverlayDrawer = StudioOverlayDrawer.None;
            IsQuizCheckPreStartMode = false;
            IsEditorMode = false;
            StreamVM.ClearLastAnswerResult();
            _engine.StartNewGame(Package, Teams.ToList(), startIdx);
            StatusMessage = $"🎲 Quiz gestartet! {CurrentTeam?.Name} beginnt (danach reihum weiter).";
            SyncAll();
            PersistLiveSessionIfPlaying();
        }

        private void BackToSetup()
        {
            if (HasLiveShowProgress && Application.Current?.MainWindow != null)
            {
                var confirmSetup = StudioDialogWindow.Show(
                    $"Die laufende Show hat bereits Fortschritt ({LiveProgressSummary}).\nMöchtest du wirklich ins Setup zurückkehren? (Punktestände werden beim nächsten Start zurückgesetzt.)",
                    "Zurück ins Setup?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirmSetup != MessageBoxResult.Yes) return;
            }

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            LiveShow.ResetStartingTeamRoll();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            IsEditorMode = true;
            _engine.ReturnToSetup();
            _storage.ClearLiveSession();
            StatusMessage = "Zurück im Setup- & Editor-Modus.";
            SyncAll();
        }

        private void HandleTileClick(QuestionTile? tile)
        {
            if (tile == null) return;
            SelectedTile = tile;

            if (IsEditorMode || IsSetupPhase)
            {
                if (IsEditorMode) IsTileInspectorOpen = true;
                StatusMessage = $"Kachel ausgewählt ({tile.Points} Punkte) – bereit zur Bearbeitung.";
                return;
            }

            if (Phase != GamePhase.Board) return;

            bool reopenedPlayedTile = tile.State == TileState.Played;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.OpenQuestion(tile);
            LiveShow.ConfigureBuzzerForOpenedQuestion(tile);
            LiveShow.SetupAnswerTimerForTile(tile, DefaultQuestionTimerSeconds);
            SyncAll();
            PersistLiveSessionIfPlaying();

            if (reopenedPlayedTile)
            {
                ShowToast(
                    $"Bereits gespielte Kachel ({tile.Points} Pkt) erneut geöffnet.",
                    ToastKind.Info,
                    "↩ Abbrechen",
                    CancelQuestion);
            }

            if (tile.IsQuestionVideoActive)
            {
                SyncHostAudioVolume(tile.AudioVolume);
                if (!File.Exists(tile.AudioFilePath))
                {
                    StatusMessage = $"Video-Datei konnte nicht geladen werden: {tile.AudioFilePath}";
                }
                else if (UseAudioCountdown)
                {
                    LiveShow.StartAudioCountdown(5);
                    StatusMessage = $"🎬 Video-Frage geöffnet ({tile.EffectivePoints} Pkt) – Video startet nach 5s Vorlauf (Leertaste = sofort).";
                }
                else
                {
                    StatusMessage = $"🎬 Video-Frage geöffnet ({tile.EffectivePoints} Pkt) – bereit ({(tile.MuteQuestionVideo ? "Stumm" : $"{tile.AudioVolumePercent}%")} · Leertaste / ▶ Play zum Starten).";
                }
            }
            else if (tile.HasAudio)
            {
                SyncHostAudioVolume(tile.AudioVolume);
                bool ok = _audio.LoadPaused(tile.AudioFilePath, tile.CueStartSeconds, tile.EffectiveCueDurationSeconds, _selectedStreamOutputDevice?.DeviceNumber ?? -1);
                if (!ok)
                {
                    StatusMessage = $"Audio-Datei konnte nicht geladen werden: {tile.AudioFilePath}";
                }
                else if (UseAudioCountdown)
                {
                    LiveShow.StartAudioCountdown(5);
                    StatusMessage = $"Frage geöffnet ({tile.EffectivePoints} Pkt) – Audio startet nach 5s Vorlauf (Leertaste = sofort).";
                }
                else
                {
                    StatusMessage = $"Frage geöffnet ({tile.EffectivePoints} Pkt) – Audio bereit ({tile.AudioVolumePercent}% · Leertaste / ▶ Play zum Starten).";
                }
            }
            else if (tile.HasQuestionImage)
            {
                StatusMessage = $"Bilder-Frage geöffnet ({tile.EffectivePoints} Punkte) – {tile.QuestionImageFileName}";
                if (StreamVM.AnswerTimerTotalSeconds > 0) LiveShow.StartAnswerTimer();
            }
            else if (tile.HasQuestionPrompt || tile.HasMultipleChoiceOptions)
            {
                StatusMessage = $"Frage geöffnet ({tile.EffectivePoints} Punkte).";
                if (StreamVM.AnswerTimerTotalSeconds > 0) LiveShow.StartAnswerTimer();
            }
            else
            {
                StatusMessage = $"Frage geöffnet ({tile.EffectivePoints} Punkte) – noch kein Frage-Inhalt hinterlegt.";
            }
        }

        public bool SelectMultipleChoiceOption(int index)
        {
            if (!ShowLiveMultipleChoicePanel || ActiveQuestion == null) return false;
            string optText = index switch
            {
                0 => ActiveQuestion.OptionA,
                1 => ActiveQuestion.OptionB,
                2 => ActiveQuestion.OptionC,
                3 => ActiveQuestion.OptionD,
                _ => string.Empty
            };
            if (string.IsNullOrWhiteSpace(optText)) return false;
            if (!StreamVM.SelectMultipleChoiceOption(index)) return false;

            if (StreamVM.SelectedMultipleChoiceIndex == index)
            {
                string letter = index switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "?" };
                _sfx.Play(SoundEffectType.OptionLockIn);
                StatusMessage = $"🔒 Antwort {letter} eingeloggt – jetzt per ✔ Richtig (1) oder ✖ Falsch (2) auflösen!";
            }
            else
            {
                StatusMessage = "Antwort-Auswahl zurückgesetzt.";
            }

            NotifyMultipleChoiceSelectionChanged();
            CommandManager.InvalidateRequerySuggested();
            return true;
        }

        private void NotifyMultipleChoiceSelectionChanged()
        {
            OnPropertyChanged(nameof(ShowLiveMultipleChoicePanel));
            OnPropertyChanged(nameof(SelectedMultipleChoiceIndex));
            OnPropertyChanged(nameof(HasSelectedMultipleChoice));
            OnPropertyChanged(nameof(SelectedMcHostHint));
            OnPropertyChanged(nameof(IsSelectedMcCorrect));
            OnPropertyChanged(nameof(CanEvaluateWrongAnswer));
        }

        private void EvaluateAnswer(bool isCorrect)
        {
            if (ActiveQuestion == null) return;
            if (isCorrect && !CanEvaluatePrimaryAnswer) return;
            if (!isCorrect && !CanEvaluateWrongAnswer) return;

            LiveShow.CancelAudioCountdown();

            // Spezialfall: Mündlicher Steal ohne Buzzer – eingeloggt MC-Option ist falsch -> ausgrauen & spoilerfrei weiter!
            if (!isCorrect && IsStealRoundActive && !HasBuzzerWinner && HasSelectedMultipleChoice)
            {
                int wrongOpt = StreamVM.SelectedMultipleChoiceIndex;
                string wrongLetter = wrongOpt switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "?" };
                StreamVM.EliminateMultipleChoiceOption(wrongOpt);
                _sfx.Play(SoundEffectType.Wrong);
                StatusMessage = $"✖ Option {wrongLetter} war falsch und wurde ausgegraut – nächstes Team darf raten!";
                SyncAll();
                return;
            }

            var buzzWinner = ActiveBuzzerWinner;
            var targetTeam = buzzWinner != null
                ? Teams.FirstOrDefault(t => t.Id == buzzWinner.TeamId)
                : CurrentTeam;
            if (targetTeam == null) return;

            bool isStealAttempt = IsStealRoundActive;
            int gain = isStealAttempt ? _engine.GetStealPoints(ActiveQuestion) : _engine.GetEffectivePoints(ActiveQuestion);
            int penalty = _engine.GetEffectivePenalty(ActiveQuestion);
            string teamName = targetTeam.Name;
            float revealVol = ActiveQuestion.RevealVideoVolume;

            if (isCorrect)
            {
                LiveShow.StopAnswerTimer();
                _audio.Stop();
                SyncHostAudioVolume(revealVol);
                StreamVM.SetRevealVideoVolume(revealVol);
                StreamVM.ClearSelectedMultipleChoice();

                if (buzzWinner != null || isStealAttempt)
                    _engine.EvaluateAnswerForTeam(targetTeam.Id, true, isStealAward: isStealAttempt);
                else
                    _engine.EvaluateAnswer(true);

                LiveShow.ResetQuestionTransientState();
                StreamVM.SetLastAnswerResult(true, teamName, gain, isSteal: isStealAttempt);
                StreamVM.NotifyScoreDelta(teamName, gain);
                _sfx.Play(SoundEffectType.Correct);

                StatusMessage = isStealAttempt
                    ? $"⚡ Steal! +{gain} Punkte für {teamName}."
                    : $"✔ Richtig! +{gain} Punkte für {teamName}.";
                SyncAll();
                StartRevealAudioIfNeeded();
                PersistLiveSessionIfPlaying();
                return;
            }

            // ===== FALSCHE ANTWORT: SPOILERFREIE ABSTAUBER-RUNDE vs. DIREKTE AUFLÖSUNG =====
            int chosenMcIdx = StreamVM.SelectedMultipleChoiceIndex;
            string eliminatedHint = string.Empty;
            if (chosenMcIdx >= 0)
            {
                StreamVM.EliminateMultipleChoiceOption(chosenMcIdx);
                string wrongLetter = chosenMcIdx switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "?" };
                eliminatedHint = $" (Option {wrongLetter} ausgegraut)";
            }

            bool shouldOfferSpoilerFreeSteal = EnableAnswerSteal || IsBuzzerActiveForCurrentQuestion;
            int remainingOtherTeams = Teams.Count(t => t.Id != targetTeam.Id && !LiveShow.LockedOutTeamIds.Contains(t.Id));

            if (shouldOfferSpoilerFreeSteal && remainingOtherTeams > 0)
            {
                // Spoilerfrei bleiben! Ggf. Risiko-/Bonus-Minuspunkte abziehen, Frage bleibt OFFEN!
                _engine.RecordWrongAttemptKeepQuestionOpen(targetTeam.Id);
                if (penalty > 0)
                {
                    StreamVM.NotifyScoreDelta(teamName, -penalty);
                }

                LiveShow.EnterSpoilerFreeStealRound(targetTeam.Id, StealHalfPoints);
                _sfx.Play(SoundEffectType.Wrong);
                _sfx.Play(SoundEffectType.StealOpen);

                string penText = penalty > 0 ? $" (-{penalty} Pkt)" : "";
                StatusMessage = $"✖ {teamName} lag falsch{penText}{eliminatedHint} – ⚡ ABSTAUBER-RUNDE OFFEN (spoilerfrei!).";
                SyncAll();
                PersistLiveSessionIfPlaying();
                return;
            }

            // Kein Steal aktiviert ODER kein weiteres Team mehr übrig -> direkt auflösen!
            LiveShow.StopAnswerTimer();
            _audio.Stop();
            SyncHostAudioVolume(revealVol);
            StreamVM.SetRevealVideoVolume(revealVol);

            if (buzzWinner != null || isStealAttempt)
                _engine.EvaluateAnswerForTeam(targetTeam.Id, false);
            else
                _engine.EvaluateAnswer(false);

            LiveShow.ResetQuestionTransientState();
            StreamVM.SetLastAnswerResult(false, teamName, -penalty);
            if (penalty > 0) StreamVM.NotifyScoreDelta(teamName, -penalty);
            _sfx.Play(SoundEffectType.Wrong);

            StatusMessage = penalty > 0
                ? $"✖ Falsch! -{penalty} Punkte für {teamName}{eliminatedHint} – Auflösung wird gezeigt."
                : $"✖ Falsch ({teamName}){eliminatedHint} – Auflösung wird gezeigt.";
            SyncAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        private void AwardPointsDirectly(Team? team)
        {
            if (team == null || ActiveQuestion == null || !IsQuestionPhase) return;
            if (LiveShow.LockedOutTeamIds.Contains(team.Id)) return;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            _audio.Stop();

            bool isSteal = IsStealRoundActive;
            int gain = isSteal ? _engine.GetStealPoints(ActiveQuestion) : _engine.GetEffectivePoints(ActiveQuestion);
            float revealVol = ActiveQuestion.RevealVideoVolume;
            SyncHostAudioVolume(revealVol);
            StreamVM.SetRevealVideoVolume(revealVol);

            _engine.EvaluateAnswerForTeam(team.Id, true, isStealAward: isSteal);
            LiveShow.ResetQuestionTransientState();
            StreamVM.ClearSelectedMultipleChoice();
            StreamVM.SetLastAnswerResult(true, team.Name, gain, isSteal: isSteal);
            StreamVM.NotifyScoreDelta(team.Name, gain);
            _sfx.Play(SoundEffectType.Correct);
            StatusMessage = isSteal
                ? $"⚡ Steal! +{gain} Punkte für {team.Name}."
                : $"🔔 Buzzer-Treffer! +{gain} Punkte für {team.Name}.";
            SyncAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        private void RevealWithoutWinner()
        {
            if (ActiveQuestion == null || !IsQuestionPhase) return;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            _audio.Stop();

            float revealVol = ActiveQuestion.RevealVideoVolume;
            SyncHostAudioVolume(revealVol);
            StreamVM.SetRevealVideoVolume(revealVol);

            _engine.RevealActiveQuestionWithoutWinner();
            LiveShow.ResetQuestionTransientState();
            StreamVM.ClearSelectedMultipleChoice();
            StreamVM.SetLastAnswerResult(false, "Kein Team", 0);
            StatusMessage = "👁 Niemand hat geklaut – Auflösung wird gezeigt.";
            SyncAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        public bool HandleKeyboardBuzzer(Key key)
        {
            if (!IsStageBoard || !IsLiveShowMode || !IsQuestionPhase || !EnableKeyboardBuzzer || !IsBuzzerArmed)
                return false;

            string keyName = key.ToString();
            var match = Teams.FirstOrDefault(t =>
                !string.IsNullOrWhiteSpace(t.BuzzerKey) &&
                t.BuzzerKey.Equals(keyName, StringComparison.OrdinalIgnoreCase));

            if (match == null) return false;
            return LiveShow.TryRegisterBuzz(match.Id, string.Empty, $"Taste {match.BuzzerKey}");
        }

        private void PushBuzzerWebState()
        {
            if (!BuzzerHub.IsServerRunning) return;

            var winner = LiveShow.ActiveBuzzerWinner;
            var lockedOut = LiveShow.LockedOutTeamIds;

            var snapshot = new BuzzerPublicState
            {
                Language = L10n.IsEnglish ? "en" : "de",
                ShowTitle = Package.Title,
                Phase = Phase.ToString(),
                CategoryTitle = StreamVM.ActiveCategoryTitle,
                ActivePoints = StreamVM.ActiveQuestionPoints,
                IsArmed = LiveShow.IsBuzzerArmed,
                IsStealRound = LiveShow.IsStealRoundActive,
                HasWinner = winner != null,
                WinnerTeamId = winner?.TeamId,
                WinnerTeamName = winner?.TeamName ?? string.Empty,
                WinnerPlayerName = winner?.PlayerName ?? string.Empty,
                WinnerColorHex = winner?.TeamColorHex ?? "#38BDF8",
                Teams = Teams.Select(t => new BuzzerTeamDto
                {
                    Id = t.Id,
                    Name = t.Name,
                    ColorHex = t.ColorHex,
                    Score = t.Score,
                    IsLockedOut = lockedOut.Contains(t.Id)
                }).ToList(),
                Queue = LiveShow.BuzzerQueue.Select(q => new BuzzerQueueDto
                {
                    Order = q.Order,
                    TeamId = q.TeamId,
                    TeamName = q.TeamName,
                    PlayerName = q.PlayerName,
                    DeltaSeconds = q.DeltaSeconds
                }).ToList()
            };

            BuzzerHub.PushState(snapshot);
        }

        private void CancelQuestion()
        {
            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.CancelActiveQuestion();
            StatusMessage = $"Frage abgebrochen – Kachel wieder offen, {CurrentTeam?.Name} bleibt dran.";
            SyncAll();
            PersistLiveSessionIfPlaying();
        }

        private void ReturnToBoard()
        {
            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.ReturnToBoard();
            if (IsFinishedPhase)
            {
                _sfx.Play(SoundEffectType.VictoryFanfare);
                StatusMessage = "🏆 Alle Fragen gespielt – Siegertreppchen wird angezeigt!";
            }
            else
            {
                StatusMessage = $"Nächste Auswahl: {CurrentTeam?.Name}";
            }
            SyncAll();
            PersistLiveSessionIfPlaying();
        }

        private void Undo()
        {
            if (IsEditorMode)
            {
                EditorUndo();
                return;
            }

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.Undo();
            SyncAll();

            // Falls Undo zurück in die Frage-Phase ging, Audio & Timer wiederherstellen!
            ReloadActiveQuestionAudioIfNeeded();

            StatusMessage = "Letzter Schritt rückgängig gemacht.";
            PersistLiveSessionIfPlaying();
        }

        // ===== U3: EDITOR UNDO / REDO =====
        public void RecordEditorUndo(string actionLabel)
        {
            if (_suppressDirtyTracking || !IsEditorMode) return;
            EditorHistory.RecordSnapshot(actionLabel, Package, SelectedTile?.Id);
            NotifyUndoRedoStateChanged();
        }

        public bool EditorUndo()
        {
            if (!IsEditorMode || !EditorHistory.CanUndo) return false;
            var res = EditorHistory.Undo(Package, SelectedTile?.Id);
            if (res == null) return false;
            ApplyEditorHistoryRestore(res.Value.Package, res.Value.SelectedTileId, $"↩ Rückgängig: {res.Value.Label}");
            return true;
        }

        public bool EditorRedo()
        {
            if (!IsEditorMode || !EditorHistory.CanRedo) return false;
            var res = EditorHistory.Redo(Package, SelectedTile?.Id);
            if (res == null) return false;
            ApplyEditorHistoryRestore(res.Value.Package, res.Value.SelectedTileId, $"↪ Wiederholt: {res.Value.Label}");
            return true;
        }

        private void ApplyEditorHistoryRestore(QuizPackage restored, string? selectedTileId, string toastText)
        {
            _suppressDirtyTracking = true;
            Package = restored;
            SelectedTile = (!string.IsNullOrEmpty(selectedTileId)
                ? Package.AllTiles.FirstOrDefault(t => string.Equals(t.Id, selectedTileId, StringComparison.Ordinal))
                : null) ?? Package.AllTiles.FirstOrDefault();
            _engine.InitializePreview(Package, Teams.ToList());
            _suppressDirtyTracking = false;
            MarkDirty();
            NotifyPackageMetadataChanged();
            NotifyUndoRedoStateChanged();
            SyncAll();
            ShowToast(toastText, ToastKind.Info);
        }

        private void NotifyUndoRedoStateChanged()
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            OnPropertyChanged(nameof(UndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ActivateTeam(Team? team)
        {
            if (team == null) return;
            int idx = Teams.IndexOf(team);
            if (idx >= 0)
            {
                _engine.SetCurrentTeam(idx);
                StatusMessage = $"Aktives Team gewechselt auf: {team.Name}";
                SyncAll();
                PersistLiveSessionIfPlaying();
            }
        }

        private void AdjustScore(Team? team, int delta)
        {
            if (team == null) return;
            _engine.AdjustTeamScore(team.Id, delta);
            StreamVM.NotifyScoreDelta(team.Name, delta);
            StatusMessage = $"{team.Name}: {(delta >= 0 ? "+" : "")}{delta} Punkte.";
            SyncAll();
            PersistLiveSessionIfPlaying();
        }

        // ===== KATEGORIEN & KACHELN =====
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

            MarkDirty();
            string bonusNote = category.IsRightmostBonus
                ? " – jetzt ganz rechts (Bonus/Minuspunkte aktiv)"
                : $" – Position {targetIndex + 1}";
            StatusMessage = $"Kategorie „{category.Title}“ verschoben{bonusNote}.";
            SyncAll();
        }

        public void AssignAudioFileToTile(QuestionTile tile, string filePath) => TileEditor.AssignDroppedFile(tile, filePath);
        public void SwapTiles(QuestionTile source, QuestionTile target) => TileEditor.SwapTiles(source, target);

        // ===== U2: KLICKBARER QUIZ-CHECK & DATEI / ZIP / CSV I/O =====
        public void RunQuizCheck(bool isPreStartCheck = false)
        {
            var issues = _storage.RunStructuredQuizCheck(Package);
            PopulateQuizCheckDrawer(issues, isPreStartCheck);

            if (issues.Count == 0)
            {
                StatusMessage = "✔ Quiz-Check bestanden – alle Kacheln sind startklar!";
                ShowToast(LocalizationService.T(
                    $"✔ Quiz-Check bestanden – alle {Package.AllTiles.Count()} Kacheln sind startklar!",
                    $"✔ Quiz check passed – all {Package.AllTiles.Count()} tiles are ready!"), ToastKind.Success);
            }
            else
            {
                StatusMessage = LocalizationService.T(
                    $"⚠ Quiz-Check: {issues.Count} offene Punkte gefunden – im Drawer anklicken zum Beheben.",
                    $"⚠ Quiz check: {issues.Count} open issues found – click in drawer to fix.");
            }
        }

        private void PopulateQuizCheckDrawer(List<QuizCheckIssue> issues, bool isPreStartCheck)
        {
            QuizCheckIssues.Clear();
            foreach (var issue in issues) QuizCheckIssues.Add(issue);
            IsQuizCheckPreStartMode = isPreStartCheck && issues.Count > 0;

            OnPropertyChanged(nameof(HasQuizCheckIssues));
            OnPropertyChanged(nameof(IsQuizCheckAllReady));
            OnPropertyChanged(nameof(QuizCheckHeadline));
            OnPropertyChanged(nameof(QuizCheckSubline));
            NotifyReadinessChanged();

            ActiveOverlayDrawer = StudioOverlayDrawer.QuizCheck;
        }

        public void JumpToQuizCheckIssue(QuizCheckIssue? issue)
        {
            if (issue == null) return;
            ActiveOverlayDrawer = StudioOverlayDrawer.None;
            IsQuizCheckPreStartMode = false;

            if (issue.IsBackgroundIssue)
            {
                ActiveStage = 1;
                StatusMessage = $"🎨 Hintergrundbild im Design-Studio prüfen ({issue.Summary}).";
                ShowToast("🎨 Zum Design-Studio gesprungen – Hintergrundbild neu wählen.", ToastKind.Info);
                return;
            }

            ActiveStage = 2;
            if (IsSetupPhase) IsEditorMode = true;
            if (issue.Tile != null)
            {
                SelectedTile = issue.Tile;
            }
            IsTileInspectorOpen = true;
            TileInspectorTab = issue.FocusSolutionTab ? 1 : 0;
            StatusMessage = $"🎯 Kachel gewählt: {issue.LocationBadge} – {issue.Summary}";
            ShowToast($"🎯 {issue.LocationBadge}: {issue.Summary}", ToastKind.Info);
        }

        public string SavegamesFolderPath => UserSettingsService.SavegamesDirectory;

        private string ResolveInitialSaveDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_currentQuizFilePath))
            {
                string? currentDir = Path.GetDirectoryName(_currentQuizFilePath);
                if (!string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir))
                    return currentDir;
            }
            return UserSettingsService.EnsureSavegamesDirectory();
        }

        private void OpenSavegamesFolder()
        {
            string dir = UserSettingsService.EnsureSavegamesDirectory();
            try
            {
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
                StatusMessage = $"📁 Savegames-Ordner geöffnet: {dir}";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Savegames-Ordner ({dir}) konnte nicht geöffnet werden: {ex.Message}";
            }
        }

        internal bool SaveQuizToPath(string targetPath)
        {
            try
            {
                if (FileAssociationService.IsArchiveExtension(targetPath))
                {
                    int mediaCount = _storage.ExportPackageAsZip(Package, Teams, targetPath);
                    _currentQuizFilePath = targetPath;
                    AddToRecentQuizzes(targetPath);
                    UserSettingsService.ClearAutosaveDraft();
                    IsDirty = false;
                    StatusMessage = $"📦 Teilbares Quiz-Paket gespeichert ({mediaCount} Medien eingebettet): {Path.GetFileName(targetPath)}";
                    return true;
                }

                _storage.SavePackage(Package, targetPath, Teams);
                _currentQuizFilePath = targetPath;
                AddToRecentQuizzes(targetPath);
                UserSettingsService.ClearAutosaveDraft();
                IsDirty = false;
                StatusMessage = $"💾 Quiz-Projekt gespeichert (atomar + Backup): {Path.GetFileName(targetPath)}";
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", "Speichern fehlgeschlagen.", ex);
                StatusMessage = $"Speichern fehlgeschlagen: {ex.Message}";
                ShowToast($"Speichern fehlgeschlagen: {ex.Message}", ToastKind.Error);
                return false;
            }
        }

        private bool SaveQuiz(bool forceSaveAs)
        {
            string? targetPath = forceSaveAs ? null : _currentQuizFilePath;
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                // K1: Strg+S speichert standardmäßig blitzschnell als .quiz (JSON); .qez inkl. Medien über Teilen/Exportieren (async)
                var dlg = new SaveFileDialog
                {
                    Title = forceSaveAs ? "Quiz speichern unter… (Savegames)" : "Quiz schnell speichern (.quiz)",
                    InitialDirectory = ResolveInitialSaveDirectory(),
                    Filter = "QuizEngine Projekt – schnell (*.quiz)|*.quiz|Quiz-JSON (*.json)|*.json|Teilbares Quiz-Paket inkl. Medien (*.qez)|*.qez",
                    DefaultExt = ".quiz",
                    FileName = $"{SanitizeFileName(Package.Title)}.quiz"
                };
                if (dlg.ShowDialog() != true) return false;
                targetPath = dlg.FileName;
            }

            if (FileAssociationService.IsArchiveExtension(targetPath))
            {
                _ = ExportQuizZipToPathAsync(targetPath, showCompletionDialog: false);
                return true;
            }

            return SaveQuizToPath(targetPath);
        }

        private void LoadQuiz()
        {
            if (!ConfirmCanDiscardChanges()) return;

            var dlg = new OpenFileDialog
            {
                Title = "Quiz öffnen (.qez / .quiz / .json)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Alle QuizEngine Dateien (*.qez;*.quiz;*.json;*.zip)|*.qez;*.quiz;*.json;*.zip|Teilbares Quiz-Paket (*.qez)|*.qez|QuizEngine Projekt (*.quiz)|*.quiz|Quiz-JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog() == true)
            {
                OpenQuizAnyFormat(dlg.FileName);
            }
        }

        private void OpenQuizAnyFormat(string filePath)
        {
            if (FileAssociationService.IsArchiveExtension(filePath))
            {
                ImportArchiveFromPath(filePath);
            }
            else
            {
                LoadQuizFromPath(filePath);
            }
        }

        private void LoadQuizFromPath(string filePath, bool markAsDraft = false)
        {
            if (!File.Exists(filePath))
            {
                ShowToast($"Datei nicht gefunden: {Path.GetFileName(filePath)}", ToastKind.Warning);
                RecentQuizFiles.Remove(filePath);
                OnPropertyChanged(nameof(HasRecentQuizzes));
                return;
            }

            try
            {
                LiveShow.CancelAudioCountdown();
                LiveShow.StopAnswerTimer();
                LiveShow.ResetQuestionTransientState();
                LiveShow.ResetStartingTeamRoll();
                _audio.Stop();

                var loaded = _storage.LoadPackage(filePath);

                _suppressDirtyTracking = true;
                EditorHistory.Clear();
                Package = loaded;
                _currentQuizFilePath = markAsDraft ? null : filePath;

                if (Package.SavedTeams.Count >= 2)
                {
                    Teams.Clear();
                    int idx = 0;
                    foreach (var t in Package.SavedTeams)
                    {
                        string key = string.IsNullOrWhiteSpace(t.BuzzerKey) ? Team.GetDefaultBuzzerKey(idx) : t.BuzzerKey;
                        Teams.Add(new Team { Id = t.Id, Name = t.Name, ColorHex = t.ColorHex, BuzzerKey = key, Score = 0 });
                        idx++;
                    }
                }

                SelectedTile = Package.AllTiles.FirstOrDefault();
                _engine.InitializePreview(Package, Teams.ToList());
                IsEditorMode = true;
                ActiveStage = 2;
                _suppressDirtyTracking = false;

                if (!markAsDraft)
                {
                    AddToRecentQuizzes(filePath);
                    IsDirty = false;
                }
                else
                {
                    IsDirty = true;
                }

                NotifyPackageMetadataChanged();
                SyncAll();
                StatusMessage = $"Quiz geladen: {(string.IsNullOrWhiteSpace(Package.Title) ? Path.GetFileName(filePath) : Package.Title)}";
            }
            catch (Exception ex)
            {
                _suppressDirtyTracking = false;
                AppLog.Error("MainHostVM", $"Quiz-Datei '{filePath}' konnte nicht geladen werden.", ex);
                ShowToast($"Quiz konnte nicht geladen werden: {ex.Message}", ToastKind.Error);
            }
        }

        private async Task ExportQuizZipAsync()
        {
            if (IsExportingArchive) return;

            var dlg = new SaveFileDialog
            {
                Title = "Teilbares Quiz-Paket mit allen Medien exportieren (.qez / .zip)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Teilbares QuizEngine Paket (*.qez)|*.qez|ZIP-Archiv (*.zip)|*.zip",
                DefaultExt = ".qez",
                FileName = $"{SanitizeFileName(Package.Title)}.qez"
            };
            if (dlg.ShowDialog() != true) return;

            await ExportQuizZipToPathAsync(dlg.FileName, showCompletionDialog: true);
        }

        internal async Task<(bool Success, int MediaCount, string ErrorMessage)> ExportQuizZipToPathAsync(
            string targetPath,
            bool showCompletionDialog = false)
        {
            if (IsExportingArchive)
                return (false, 0, "Es läuft bereits ein Paket-Export.");

            _exportArchiveCts?.Dispose();
            _exportArchiveCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycleCts.Token);
            var ct = _exportArchiveCts.Token;

            _exportArchiveTargetName = Path.GetFileName(targetPath);
            ExportArchiveProgress = 0;
            IsExportingArchive = true;
            StatusMessage = $"📦 Packe teilbares Quiz-Paket „{_exportArchiveTargetName}“…";

            try
            {
                var progress = new Progress<double>(p =>
                {
                    ExportArchiveProgress = Math.Clamp(p * 100.0, 0.0, 100.0);
                    StatusMessage = ExportArchiveStatusLabel;
                });

                int mediaCount = await _storage.ExportPackageAsZipAsync(Package, Teams, targetPath, progress, ct);
                ExportArchiveProgress = 100;
                AddToRecentQuizzes(targetPath);
                AppLog.Info("MainHostVM", $"Teilbares Paket exportiert ({mediaCount} Medien): {Path.GetFileName(targetPath)}");
                StatusMessage = $"📦 Teilbares Paket exportiert ({mediaCount} Mediendateien eingebettet): {Path.GetFileName(targetPath)}";

                if (showCompletionDialog)
                {
                    string? outDir = Path.GetDirectoryName(targetPath);
                    ShowToast(
                        $"📦 Teilbares Paket exportiert ({mediaCount} Medien): {Path.GetFileName(targetPath)}",
                        ToastKind.Success,
                        !string.IsNullOrEmpty(outDir) ? "📁 Ordner öffnen" : null,
                        !string.IsNullOrEmpty(outDir)
                            ? () => { try { Process.Start(new ProcessStartInfo { FileName = outDir, UseShellExecute = true }); } catch { } }
                            : null);
                }
                return (true, mediaCount, string.Empty);
            }
            catch (OperationCanceledException)
            {
                AppLog.Info("MainHostVM", $"Paket-Export abgebrochen: {Path.GetFileName(targetPath)}");
                StatusMessage = "Paket-Export abgebrochen.";
                ShowToast("Paket-Export abgebrochen.", ToastKind.Info);
                return (false, 0, "Export abgebrochen.");
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", "Paket-Export fehlgeschlagen.", ex);
                StatusMessage = $"Paket-Export fehlgeschlagen: {ex.Message}";
                ShowToast($"Paket-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
                return (false, 0, ex.Message);
            }
            finally
            {
                IsExportingArchive = false;
                _exportArchiveCts?.Dispose();
                _exportArchiveCts = null;
            }
        }

        private void CancelExportArchive()
        {
            try { _exportArchiveCts?.Cancel(); } catch { /* already cancelled */ }
        }

        private void ImportQuizZip()
        {
            if (!ConfirmCanDiscardChanges()) return;

            var dlg = new OpenFileDialog
            {
                Title = "Portables Quiz-Paket (.qez / .zip) importieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Pakete (*.qez;*.zip)|*.qez;*.zip|QuizEngine Paket (*.qez)|*.qez|ZIP-Archiv (*.zip)|*.zip"
            };
            if (dlg.ShowDialog() != true) return;

            ImportArchiveFromPath(dlg.FileName);
        }

        private bool ImportArchiveFromPath(string archivePath)
        {
            try
            {
                string? sourceDir = Path.GetDirectoryName(archivePath);
                string tempRoot = Path.GetFullPath(Path.GetTempPath());
                bool isTempArchive = !string.IsNullOrWhiteSpace(sourceDir) &&
                                     Path.GetFullPath(sourceDir).StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase);

                string baseTarget = isTempArchive
                    ? Path.Combine(sourceDir!, "_imported")
                    : Path.Combine(UserSettingsService.EnsureSavegamesDirectory(), "Imported");
                if (!CanWriteToDirectory(baseTarget))
                {
                    try { Directory.CreateDirectory(baseTarget); } catch (Exception ex) { AppLog.Warn("MainHostVM", $"Import-Ordner '{baseTarget}' konnte nicht angelegt werden.", ex); }
                }
                if (!CanWriteToDirectory(baseTarget))
                {
                    baseTarget = Path.Combine(UserSettingsService.AppDataDirectory, "Imported");
                }

                // K2: Deterministischer Paket-Hash-Ordner (Wiederverwendung ohne Duplikate) + 30-Tage-Cleanup im Hintergrund
                var (_, jsonPath, reusedExisting) = _storage.ImportPackageFromZipCached(archivePath, baseTarget);
                string? activeExtractDir = Path.GetDirectoryName(jsonPath);

                LoadQuizFromPath(jsonPath);
                // K1: Strg+S speichert blitzschnell lokal in der entpackten Arbeitskopie statt synchron riesige .qez-ZIPs neu zu packen
                _currentQuizFilePath = jsonPath;
                AddToRecentQuizzes(archivePath);

                if (!isTempArchive)
                {
                    _ = Task.Run(() => QuizStorageService.CleanupStaleImportedArchives(baseTarget, TimeSpan.FromDays(30), activeExtractDir));
                }

                StatusMessage = reusedExisting
                    ? $"📦 Quiz-Paket sofort aus Import-Cache geladen ({Path.GetFileName(archivePath)} · Strg+S speichert schnell lokal)"
                    : $"📦 Quiz-Paket entpackt & geladen ({Path.GetFileName(archivePath)} · Strg+S speichert schnell lokal)";
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", $"Paket-Import fehlgeschlagen für '{archivePath}'.", ex);
                StatusMessage = $"Paket-Import fehlgeschlagen: {ex.Message}";
                ShowToast($"Paket-Import fehlgeschlagen: {ex.Message}", ToastKind.Error);
                return false;
            }
        }

        // K2 + W6: Räumt im Hintergrund veraltete Import-Ordner (> 30 Tage) & alte Logs (> 7 Tage) auf
        public void StartBackgroundMaintenance()
        {
            _ = Task.Run(() =>
            {
                try
                {
                    AppLog.PruneOldLogs(keepDays: 7);
                    string importedDir = Path.Combine(UserSettingsService.EnsureSavegamesDirectory(), "Imported");
                    QuizStorageService.CleanupStaleImportedArchives(importedDir, TimeSpan.FromDays(30));

                    string fallbackImported = Path.Combine(UserSettingsService.AppDataDirectory, "Imported");
                    if (!string.Equals(importedDir, fallbackImported, StringComparison.OrdinalIgnoreCase))
                    {
                        QuizStorageService.CleanupStaleImportedArchives(fallbackImported, TimeSpan.FromDays(30));
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn("MainHostVM", "Hintergrund-Wartung fehlgeschlagen.", ex);
                }
            });
        }

        private void ExportDiagnosticBundle()
        {
            var dlg = new SaveFileDialog
            {
                Title = "Diagnose-Paket (Logs & Systeminfo) exportieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Diagnose-Archiv (*.zip)|*.zip",
                DefaultExt = ".zip",
                FileName = $"QuizEngine-Diagnose-{DateTime.Now:yyyyMMdd-HHmm}.zip"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                AppLog.ExportDiagnosticBundle(dlg.FileName);
                StatusMessage = $"🩺 Diagnose-Paket gespeichert: {Path.GetFileName(dlg.FileName)}";
                string? diagDir = Path.GetDirectoryName(dlg.FileName);
                ShowToast(
                    $"🩺 Diagnose-Paket erstellt: {Path.GetFileName(dlg.FileName)}",
                    ToastKind.Success,
                    !string.IsNullOrEmpty(diagDir) ? "📁 Ordner öffnen" : null,
                    !string.IsNullOrEmpty(diagDir)
                        ? () => { try { Process.Start(new ProcessStartInfo { FileName = diagDir, UseShellExecute = true }); } catch { } }
                        : null);
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", "Diagnose-Paket konnte nicht erstellt werden.", ex);
                ShowToast($"Diagnose-Paket fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        // Öffnet eine übergebene Datei direkt beim Programmstart (z. B. per Doppelklick auf .quiz / .qez / .json / .zip / .csv)
        public bool OpenFileFromCommandLine(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;

            if (FileAssociationService.IsArchiveExtension(filePath))
            {
                return ImportArchiveFromPath(filePath);
            }

            if (FileAssociationService.IsCsvExtension(filePath))
            {
                try
                {
                    var imported = _storage.ImportPackageFromCsv(filePath, Design);
                    _suppressDirtyTracking = true;
                    Package = imported;
                    _currentQuizFilePath = null;
                    SelectedTile = Package.AllTiles.FirstOrDefault();
                    _engine.InitializePreview(Package, Teams.ToList());
                    IsEditorMode = true;
                    ActiveStage = 2;
                    _suppressDirtyTracking = false;
                    IsDirty = true;
                    NotifyPackageMetadataChanged();
                    SyncAll();
                    StatusMessage = $"📊 CSV direkt geöffnet: {Path.GetFileName(filePath)}";
                    return true;
                }
                catch (Exception ex)
                {
                    _suppressDirtyTracking = false;
                    AppLog.Warn("MainHostVM", $"CSV-Startdatei '{filePath}' konnte nicht geöffnet werden.", ex);
                    return false;
                }
            }

            if (FileAssociationService.IsSupportedOpenExtension(filePath))
            {
                LoadQuizFromPath(filePath);
                return true;
            }

            return false;
        }

        // ===== OPTIONALER AUTO-UPDATER (delegiert an UpdateViewModel) =====
        public void StartBackgroundUpdateCheckIfEnabled() => Updater.StartBackgroundCheckIfEnabled();
        public Task CheckForUpdatesAsync(bool userInitiated) => Updater.CheckForUpdatesAsync(userInitiated);
        internal void ApplySimulatedAvailableUpdateForTesting(UpdateReleaseInfo release) => Updater.ApplySimulatedAvailableUpdateForTesting(release);

        private void ToggleFileAssociations()
        {
            if (FileAssociationService.AreFileAssociationsRegistered())
            {
                if (FileAssociationService.UnregisterForCurrentUser(out string err))
                {
                    StatusMessage = "Windows-Dateiverknüpfungen für .quiz und .qez wurden entfernt.";
                }
                else
                {
                    StatusMessage = $"Entfernen fehlgeschlagen: {err}";
                }
            }
            else
            {
                if (FileAssociationService.RegisterForCurrentUser(out string err))
                {
                    StatusMessage = "✔ .quiz & .qez wurden mit QuizEngine verknüpft (Doppelklick im Explorer aktiv!).";
                    ShowToast("✔ .quiz & .qez sind jetzt per Doppelklick mit QuizEngine verknüpft.", ToastKind.Success);
                }
                else
                {
                    StatusMessage = $"Verknüpfung nicht möglich: {err}";
                    ShowToast($"Dateiverknüpfung nicht möglich: {err}", ToastKind.Warning);
                }
            }

            OnPropertyChanged(nameof(AreFileAssociationsRegistered));
            OnPropertyChanged(nameof(FileAssociationButtonLabel));
        }

        private void ShowAboutDialog()
        {
            StudioDialogWindow.Show(
                $"QuizEngine {AppVersionText}\n" +
                "Entwickelt von PanZuSama · Multi-Format Quiz-Show-Engine\n\n" +
                "• 4 Quiz-Formate: Audio/Video, Bilder-Quiz, Klassisch/MC & Show-Mix\n" +
                "• Voll dynamisches Design-Studio & 16:9 Broadcast-Stream-Fenster\n" +
                "• Echtzeit Web-Buzzer (Handy/Browser/Discord-Link) & Tastatur-Buzzer\n" +
                "• Teilbare .qez-Pakete, Savegames-Ordner & Excel/CSV-Import\n\n" +
                $"Savegames-Ordner:\n{UserSettingsService.SavegamesDirectory}\n\n" +
                $"Daten & Fehlerprotokolle:\n{UserSettingsService.AppDataDirectory}\n\n" +
                "Original-Projekt: https://github.com/PanZuSama/QuizEngine\n" +
                "Copyright © 2026 PanZuSama · Lizenz: GNU GPLv3 (GPL-3.0-or-later)",
                $"Über QuizEngine {AppVersionText}",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return false;
                string probe = Path.Combine(dir, $".qe_write_{Guid.NewGuid():N}.tmp");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ExportQuizCsv()
        {
            var dlg = new SaveFileDialog
            {
                Title = "Fragen als CSV für Excel / Google Sheets exportieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "CSV-Tabelle (*.csv)|*.csv",
                FileName = $"{SanitizeFileName(Package.Title)}.csv"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                _storage.ExportPackageToCsv(Package, dlg.FileName);
                StatusMessage = $"📊 CSV-Export gespeichert: {Path.GetFileName(dlg.FileName)}";
                ShowToast($"📊 CSV-Export gespeichert ({Package.AllTiles.Count()} Kacheln): {Path.GetFileName(dlg.FileName)}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", "CSV-Export fehlgeschlagen.", ex);
                ShowToast($"CSV-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        private void ImportQuizCsv()
        {
            if (!ConfirmCanDiscardChanges()) return;

            var dlg = new OpenFileDialog
            {
                Title = "Fragen aus CSV/TSV-Tabelle importieren (Excel / Google Sheets)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "CSV / TSV Tabellen (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                LiveShow.CancelAudioCountdown();
                LiveShow.StopAnswerTimer();
                LiveShow.ResetQuestionTransientState();
                LiveShow.ResetStartingTeamRoll();
                _audio.Stop();

                var imported = _storage.ImportPackageFromCsv(dlg.FileName, Design);

                _suppressDirtyTracking = true;
                EditorHistory.Clear();
                Package = imported;
                _currentQuizFilePath = null;
                SelectedTile = Package.AllTiles.FirstOrDefault();
                _engine.InitializePreview(Package, Teams.ToList());
                IsEditorMode = true;
                ActiveStage = 2;
                _suppressDirtyTracking = false;

                IsDirty = true;
                NotifyPackageMetadataChanged();
                SyncAll();
                StatusMessage = $"📊 CSV importiert: {Package.Categories.Count} Kategorien, {Package.AllTiles.Count()} Fragen geladen!";
            }
            catch (Exception ex)
            {
                _suppressDirtyTracking = false;
                AppLog.Warn("MainHostVM", "CSV-Import fehlgeschlagen.", ex);
                ShowToast($"CSV-Import fehlgeschlagen: {ex.Message}", ToastKind.Warning, durationSeconds: 6.0);
            }
        }

        private void NewQuiz()
        {
            if (!ConfirmCanDiscardChanges()) return;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            LiveShow.ResetStartingTeamRoll();
            _audio.Stop();
            _storage.ClearLiveSession();
            UserSettingsService.ClearAutosaveDraft();

            var keepFormat = SelectedFormat;
            var keepDesign = new QuizDesignSettings();
            keepDesign.CopyFrom(Design);

            _suppressDirtyTracking = true;
            EditorHistory.Clear();
            Package = _storage.CreateDefaultPackage(5, 5);
            Package.Format = keepFormat;
            Package.Design.CopyFrom(keepDesign);
            ApplyDefaultCategoryTitlesIfUntouched(keepFormat);
            _currentQuizFilePath = null;

            SelectedTile = Package.AllTiles.FirstOrDefault();
            _engine.InitializePreview(Package, Teams.ToList());
            IsEditorMode = true;
            _suppressDirtyTracking = false;
            IsDirty = false;
            NotifyPackageMetadataChanged();
            SyncAll();
            StatusMessage = "Neues leeres Quiz-Board erstellt.";
        }

        public bool NavigateSelectedTile(int delta)
        {
            var all = Package.AllTiles.ToList();
            if (all.Count == 0) return false;
            int idx = SelectedTile != null ? all.IndexOf(SelectedTile) : 0;
            if (idx < 0) idx = 0;
            int next = (idx + delta + all.Count) % all.Count;
            SelectedTile = all[next];
            if (IsEditorMode) IsTileInspectorOpen = true;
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
                    IsEditorMode = true;
                    IsTileInspectorOpen = true;
                    ActiveStage = 2;
                    StatusMessage = $"⚠ Nächste offene Kachel ({SelectedTileContextHeader}): {check.TooltipText}";
                    return true;
                }
            }

            StatusMessage = $"✔ Alle {all.Count} Kacheln sind vollständig vorbereitet und show-bereit!";
            return false;
        }

        private void NotifyReadinessChanged()
        {
            OnPropertyChanged(nameof(TotalTilesCount));
            OnPropertyChanged(nameof(ReadyTilesCount));
            OnPropertyChanged(nameof(AreAllTilesReady));
            OnPropertyChanged(nameof(ReadinessPillLabel));
        }

        // ===== HILFSMETHODEN =====
        private void NotifyFormatProperties()
        {
            OnPropertyChanged(nameof(SelectedFormatDisplayName));
            OnPropertyChanged(nameof(ShowAudioVideoEditor));
            OnPropertyChanged(nameof(ShowImageEditor));
            OnPropertyChanged(nameof(ShowTextPromptEditor));
            OnPropertyChanged(nameof(ShowRevealImageEditor));
            OnPropertyChanged(nameof(ShowLiveImageHintControls));
            OnPropertyChanged(nameof(ShowLiveMediaPlayer));
            OnPropertyChanged(nameof(ShortcutFooterText));
            NotifyReadinessChanged();
        }

        private void NotifyPackageMetadataChanged()
        {
            OnPropertyChanged(nameof(CategoryCount));
            OnPropertyChanged(nameof(QuestionsPerCategory));
            OnPropertyChanged(nameof(PointStep));
            OnPropertyChanged(nameof(StepPlusLabel));
            OnPropertyChanged(nameof(StepMinusLabel));
            OnPropertyChanged(nameof(HasBonusCategory));
            OnPropertyChanged(nameof(MinusValue));
            OnPropertyChanged(nameof(EnableAnswerSteal));
            OnPropertyChanged(nameof(StealHalfPoints));
            OnPropertyChanged(nameof(EnableGlobalBuzzer));
            OnPropertyChanged(nameof(PauseAudioOnBuzz));
            OnPropertyChanged(nameof(EnableKeyboardBuzzer));
            OnPropertyChanged(nameof(TotalQuestionsInfo));
            OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
            OnPropertyChanged(nameof(IsSelectedTileRegular));
            OnPropertyChanged(nameof(WindowTitle));
            NotifyFormatProperties();
            DesignStudio.RefreshFromPackage();
        }

        private void ApplyDefaultCategoryTitlesIfUntouched(QuizFormat newFormat)
        {
            var knownDefaults = QuizFormatRegistry.GetAllKnownDefaultCategoryTitles();
            if (!Package.Categories.All(c => knownDefaults.Contains(c.Title))) return;

            var titles = QuizFormatRegistry.Get(newFormat).DefaultCategoryTitles;
            int last = Package.Categories.Count - 1;
            for (int i = 0; i < Package.Categories.Count; i++)
            {
                if (Package.HasBonusCategory && i == last) Package.Categories[i].Title = "Bonus-Runde";
                else if (i < titles.Count) Package.Categories[i].Title = titles[i];
            }
        }

        private void AddToRecentQuizzes(string filePath)
        {
            _settingsService.AddRecentQuiz(_userSettings, filePath);
            RecentQuizFiles.Clear();
            foreach (var p in _userSettings.RecentQuizFiles) RecentQuizFiles.Add(p);
            OnPropertyChanged(nameof(HasRecentQuizzes));
        }

        private static string SanitizeFileName(string name)
        {
            string cleaned = string.IsNullOrWhiteSpace(name) ? "Quiz" : name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) cleaned = cleaned.Replace(c, '_');
            return cleaned;
        }

        // ===== L2: ZERLEGTES SYNC-SYSTEM (GEZIELTE TEIL-UPDATES + COALESCING + ZEITMESSUNG) =====
        internal void RequestSyncAll()
        {
            if (_syncPending) return;
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
            {
                SyncAll();
                return;
            }

            _syncPending = true;
            dispatcher.BeginInvoke(() =>
            {
                _syncPending = false;
                SyncAll();
            }, DispatcherPriority.DataBind);
        }

        private void SyncDesignAndBoardPreviewUi()
        {
            OnPropertyChanged(nameof(Design));
            NotifyReadinessChanged();
        }

        private void SyncEditorAndMediaUi() => SyncEditorAndMediaUi(syncStreamIfLive: true, invalidateCommands: true);

        private void SyncEditorAndMediaUi(bool syncStreamIfLive, bool invalidateCommands)
        {
            OnPropertyChanged(nameof(IsSelectedTileInBonusCategory));
            OnPropertyChanged(nameof(IsSelectedTileRegular));
            OnPropertyChanged(nameof(ShowLiveImageHintControls));
            OnPropertyChanged(nameof(ShowLiveMediaPlayer));
            OnPropertyChanged(nameof(IsOneShotReplayBlocked));
            OnPropertyChanged(nameof(SelectedTileCategoryTitle));
            OnPropertyChanged(nameof(SelectedTileContextHeader));
            OnPropertyChanged(nameof(SelectedTileIndexLabel));
            OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
            OnPropertyChanged(nameof(PreviewAudioButtonLabel));
            OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
            NotifyReadinessChanged();
            OnPropertyChanged(nameof(ShowDockedTileInspector));

            if (syncStreamIfLive && IsLiveShowMode)
            {
                StreamVM.SyncFromEngine(_engine);
            }
            if (invalidateCommands)
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void SyncBuzzerAndAnswerUi() => SyncBuzzerAndAnswerUi(invalidateCommands: true);

        private void SyncBuzzerAndAnswerUi(bool invalidateCommands)
        {
            LiveShow.RebuildEligibleStealTeams();

            OnPropertyChanged(nameof(IsBuzzerActiveForCurrentQuestion));
            OnPropertyChanged(nameof(IsStealRoundActive));
            OnPropertyChanged(nameof(IsBuzzerArmed));
            OnPropertyChanged(nameof(HasBuzzerWinner));
            OnPropertyChanged(nameof(ActiveBuzzerWinner));
            OnPropertyChanged(nameof(BuzzerDockHeadline));
            OnPropertyChanged(nameof(BuzzerWinnerSummary));
            OnPropertyChanged(nameof(BuzzerArmToggleLabel));
            OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
            OnPropertyChanged(nameof(CanEvaluatePrimaryAnswer));
            NotifyMultipleChoiceSelectionChanged();
            OnPropertyChanged(nameof(AnswerCorrectButtonLabel));
            OnPropertyChanged(nameof(AnswerWrongButtonLabel));

            PushBuzzerWebState();
            if (invalidateCommands)
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }

        // ===== U5: BEFEHLSPALETTE (STRG+K), U6: DEMO-QUIZZE, U7: STREAM-EXTRAS, E6: THEMES, E4: REMOTE-API, U11: SPRACHE =====
        public void OpenCommandPalette()
        {
            CommandPalette.RefreshAndReset();
            ActiveOverlayDrawer = StudioOverlayDrawer.CommandPalette;
        }

        private List<CommandPaletteItem> BuildCommandPaletteItems()
        {
            static string T(string de, string en) => LocalizationService.T(de, en);
            var items = new List<CommandPaletteItem>
            {
                new() { Icon = "💾", Title = T("Schnell speichern (.quiz)", "Quick Save (.quiz)"), Category = T("Datei", "File"), Shortcut = T("Strg+S", "Ctrl+S"), Keywords = "save speichern quiz", Execute = () => SaveQuiz(false) },
                new() { Icon = "📦", Title = T("Teilbares Paket exportieren (.qez)", "Export Shareable Package (.qez)"), Category = T("Datei", "File"), Keywords = "export zip qez teilen", CanExecute = () => !IsExportingArchive, Execute = () => _ = ExportQuizZipAsync() },
                new() { Icon = "📂", Title = T("Quiz öffnen (.qez / .quiz)", "Open Quiz (.qez / .quiz)"), Category = T("Datei", "File"), Shortcut = T("Strg+O", "Ctrl+O"), Keywords = "load open laden", Execute = LoadQuiz },
                new() { Icon = "✔", Title = T("Quiz-Check ausführen", "Run Quiz Check"), Category = T("Prüfung", "Check"), Keywords = "check validation medien", Execute = () => RunQuizCheck(false) },
                new() { Icon = "📺", Title = T("Stream-Fenster öffnen / fokussieren", "Open / Focus Stream Window"), Category = "Show", Keywords = "stream discord obs fenster", Execute = OpenStreamWindow },
                new() { Icon = "▶", Title = T("Live-Show starten", "Start Live Show"), Category = "Show", Keywords = "start play los", Execute = () => StartGame(false) },
                new() { Icon = "⏸", Title = IsIntermissionActive ? T("Show-Pause beenden", "End Show Break") : T("Show-Pause (Intermission) einblenden", "Show Break / Intermission"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "pause break intermission", Execute = () => IsIntermissionActive = !IsIntermissionActive },
                new() { Icon = "🟩", Title = Design.UseChromaKeyBackground ? T("OBS Chroma-Key ausschalten", "Disable OBS Chroma Key") : T("OBS Chroma-Key (Greenscreen) einschalten", "Enable OBS Chroma Key (Greenscreen)"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "chroma green obs key", Execute = () => Design.UseChromaKeyBackground = !Design.UseChromaKeyBackground },
                new() { Icon = "📐", Title = Design.ShowSafeAreaGuides ? T("Broadcast Safe-Area ausblenden", "Hide Broadcast Safe Area") : T("Broadcast Safe-Area einblenden", "Show Broadcast Safe Area"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "safe area guide", Execute = () => Design.ShowSafeAreaGuides = !Design.ShowSafeAreaGuides },
                new() { Icon = "🔊", Title = AudioTestButtonLabel, Category = "Audio", Keywords = "audio test sound", CanExecute = () => !IsQuestionPhase && !IsRevealPhase, Execute = ToggleAudioTest },
                new() { Icon = "📡", Title = BuzzerServerButtonLabel, Category = "Buzzer", Keywords = "web buzzer server qr", Execute = () => BuzzerHub.ToggleServer() },
                new() { Icon = "🎛", Title = Platform.RemoteApiButtonLabel, Category = T("Plattform", "Platform"), Keywords = "stream deck companion remote api", Execute = () => Platform.ToggleRemoteApi() },
                new() { Icon = "🎯", Title = T("Demo-Quiz laden: Klassisch & Multiple Choice", "Load Demo Quiz: Classic & Multiple Choice"), Category = "Demo", Keywords = "demo beispiel vorlage", Execute = () => LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow) },
                new() { Icon = "✨", Title = T("Demo-Quiz laden: Studio Show-Mix", "Load Demo Quiz: Studio Mixed Show"), Category = "Demo", Keywords = "demo mix buzzer", Execute = () => LoadDemoQuiz(DemoQuizPreset.MixedStudioShow) },
                new() { Icon = "🎨", Title = T("Design als Theme exportieren (.qetheme)", "Export Design as Theme (.qetheme)"), Category = "Design", Keywords = "theme export design", Execute = ExportThemePackage },
                new() { Icon = "🖌", Title = T("Design-Theme importieren (.qetheme)", "Import Design Theme (.qetheme)"), Category = "Design", Keywords = "theme import design", Execute = ImportThemePackage },
                new() { Icon = "📄", Title = T("Ausgewählte Kachel duplizieren", "Duplicate Selected Tile"), Category = "Editor", Keywords = "duplicate copy kachel", CanExecute = () => IsEditorMode && SelectedTile != null, Execute = () => TileEditor.DuplicateTile(SelectedTile) },
                new() { Icon = "↩", Title = T("Rückgängig", "Undo"), Category = T("Verlauf", "History"), Shortcut = T("Strg+Z", "Ctrl+Z"), CanExecute = () => CanUndo, Execute = Undo },
                new() { Icon = "↪", Title = T("Wiederholen", "Redo"), Category = T("Verlauf", "History"), Shortcut = T("Strg+Y", "Ctrl+Y"), CanExecute = () => CanRedo, Execute = () => EditorRedo() },
                new() { Icon = "🌍", Title = L10n["Menu.LanguageToggle"], Category = T("Sprache", "Language"), Keywords = "language deutsch english sprache", Execute = ToggleLanguage },
                new() { Icon = "①", Title = T("Zu Ebene 1: Quiz-Format wechseln", "Switch to Stage 1: Quiz Format"), Category = "Navigation", Keywords = "format ebene stage", Execute = () => ActiveStage = 0 },
                new() { Icon = "②", Title = T("Zu Ebene 2: Design-Studio wechseln", "Switch to Stage 2: Design Studio"), Category = "Navigation", Keywords = "design studio farben", Execute = () => ActiveStage = 1 },
                new() { Icon = "③", Title = T("Zu Ebene 3: Board & Regie wechseln", "Switch to Stage 3: Board & Control"), Category = "Navigation", Keywords = "board regie editor", Execute = () => ActiveStage = 2 },
                new() { Icon = "⚙", Title = T("Drawer: Board, Kategorien & Teams", "Drawer: Board, Categories & Teams"), Category = "Drawer", Keywords = "setup teams kategorien", Execute = () => ActiveOverlayDrawer = StudioOverlayDrawer.BoardSetup },
                new() { Icon = "🎛", Title = T("Drawer: Audio, Buzzer, Stream-Extras & OBS", "Drawer: Audio, Buzzer, Stream Extras & OBS"), Category = "Drawer", Keywords = "audio buzzer obs streamdeck", Execute = () => ActiveOverlayDrawer = StudioOverlayDrawer.AudioShow }
            };

            // Kacheln direkt durchsuchbar & anspringbar machen!
            foreach (var cat in Package.Categories)
            {
                foreach (var tile in cat.Questions)
                {
                    string summary = !string.IsNullOrWhiteSpace(tile.AnswerTitle)
                        ? tile.AnswerTitle.Trim()
                        : (!string.IsNullOrWhiteSpace(tile.QuestionPromptText)
                            ? tile.QuestionPromptText.Trim()
                            : (tile.HasAudio ? tile.AudioFileName : "Leere Kachel"));
                    if (summary.Length > 46) summary = summary[..45] + "…";

                    var capturedTile = tile;
                    items.Add(new CommandPaletteItem
                    {
                        Icon = tile.IsSpecialQuestion ? "★" : "🧩",
                        Title = $"{cat.Title} · {tile.Points} Pkt — {summary}",
                        Category = "Kachel",
                        Keywords = $"{cat.Title} {tile.Points} {tile.AnswerTitle} {tile.QuestionPromptText} {tile.AudioFileName}",
                        Execute = () =>
                        {
                            ActiveStage = 2;
                            SelectedTile = capturedTile;
                            if (IsEditorMode) IsTileInspectorOpen = true;
                            StatusMessage = $"🎯 Zur Kachel gesprungen: {cat.Title} · {capturedTile.Points} Pkt";
                        }
                    });
                }
            }

            return items;
        }

        public bool LoadDemoQuiz(DemoQuizPreset preset)
        {
            if (Application.Current?.MainWindow != null && !ConfirmCanDiscardChanges()) return false;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            LiveShow.ResetStartingTeamRoll();
            _audio.Stop();
            _storage.ClearLiveSession();
            UserSettingsService.ClearAutosaveDraft();

            var (demoPkg, demoTeams) = DemoQuizFactory.CreateDemo(preset);

            _suppressDirtyTracking = true;
            EditorHistory.Clear();
            Package = demoPkg;
            _currentQuizFilePath = null;
            Teams.Clear();
            foreach (var t in demoTeams) Teams.Add(t);
            SelectedTile = Package.AllTiles.FirstOrDefault();
            _engine.InitializePreview(Package, Teams.ToList());
            IsEditorMode = true;
            ActiveStage = 2;
            _suppressDirtyTracking = false;

            IsDirty = false;
            NotifyPackageMetadataChanged();
            NotifyUndoRedoStateChanged();
            SyncAll();
            ShowToast($"🎯 Demo geladen: „{Package.Title}“ – sofort spielbereit!", ToastKind.Success);
            return true;
        }

        private void ExportThemePackage()
        {
            var dlg = new SaveFileDialog
            {
                Title = "Aktuelles Design als portables Theme exportieren (.qetheme)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Theme (*.qetheme)|*.qetheme",
                DefaultExt = ThemePackageService.ThemeExtension,
                FileName = $"{SanitizeFileName(Design.PresetName)}{ThemePackageService.ThemeExtension}"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                ThemePackageService.ExportTheme(Design, dlg.FileName, Design.PresetName);
                ShowToast($"🎨 Theme exportiert: {Path.GetFileName(dlg.FileName)}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Error("MainHostVM", "Theme-Export fehlgeschlagen.", ex);
                ShowToast($"Theme-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        private void ImportThemePackage()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Design-Theme importieren (.qetheme)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Theme (*.qetheme)|*.qetheme|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var theme = ThemePackageService.ImportTheme(dlg.FileName);
                RecordEditorUndo($"Theme „{theme.Name}“ importieren");
                Package.Design.CopyFrom(theme.Design);
                Package.Design.PresetName = theme.Name;
                DesignStudio.RefreshFromPackage();
                StreamVM.RefreshStreamExtras();
                MarkDirty();
                SyncDesignAndBoardPreviewUi();
                ShowToast($"🖌 Theme „{theme.Name}“ angewendet!", ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Warn("MainHostVM", "Theme-Import fehlgeschlagen.", ex);
                ShowToast($"Theme-Import fehlgeschlagen: {ex.Message}", ToastKind.Warning);
            }
        }

        private void BrowseStreamLogo()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Stream-Logo / Wasserzeichen auswählen (PNG mit Transparenz empfohlen)",
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            MediaIndex.MarkKnownExists(dlg.FileName);
            Design.StreamLogoPath = dlg.FileName;
            StreamVM.RefreshStreamExtras();
            MarkDirty();
            CommandManager.InvalidateRequerySuggested();
            ShowToast($"🖼️ Stream-Logo gesetzt: {Path.GetFileName(dlg.FileName)}", ToastKind.Success);
        }

        private void ClearStreamLogo()
        {
            Design.StreamLogoPath = string.Empty;
            StreamVM.RefreshStreamExtras();
            MarkDirty();
            CommandManager.InvalidateRequerySuggested();
            StatusMessage = "Stream-Logo entfernt.";
        }

        public void ToggleLanguage()
        {
            L10n.CurrentLanguage = L10n.CurrentLanguage == AppLanguage.German
                ? AppLanguage.English
                : AppLanguage.German;
            _userSettings.UiLanguage = L10n.LanguageCode;
            _settingsService.Save(_userSettings);
            ShowToast(
                L10n.CurrentLanguage == AppLanguage.English
                    ? "🌍 Language switched to English."
                    : "🌍 Sprache auf Deutsch umgestellt.",
                ToastKind.Info);
        }

        private void OnLanguageChanged(AppLanguage _)
        {
            DesignStudio.RefreshLocalizedLabels();
            BuzzerHub.RefreshLocalizedLabels();
            Updater.RefreshLocalizedLabels();
            Platform.RefreshLocalizedLabels();
            LiveShow.RefreshLocalizedLabels();
            StreamVM.RefreshLocalizedLabels();
            Design.RefreshLocalizedLabels();
            foreach (var tile in Package.AllTiles)
            {
                tile.RefreshLocalizedLabels();
            }
            foreach (var team in Teams)
            {
                team.RefreshLocalizedLabels();
            }
            if (QuizCheckIssues.Count > 0 || IsQuizCheckDrawerOpen)
            {
                var refreshedIssues = _storage.RunStructuredQuizCheck(Package);
                QuizCheckIssues.Clear();
                foreach (var issue in refreshedIssues) QuizCheckIssues.Add(issue);
                OnPropertyChanged(nameof(HasQuizCheckIssues));
                OnPropertyChanged(nameof(IsQuizCheckAllReady));
            }
            if (AvailableOutputDevices.Count > 0 && AvailableOutputDevices[0].DeviceNumber == -1)
            {
                int prevStreamId = SelectedStreamOutputDevice?.DeviceNumber ?? -1;
                int prevHostId = SelectedHostMonitorDevice?.DeviceNumber ?? -1;
                AvailableOutputDevices[0] = new AudioOutputDeviceInfo
                {
                    DeviceNumber = -1,
                    Name = LocalizationService.T("System-Standard (Standardgerät)", "System Default (Default Device)")
                };
                if (prevStreamId == -1) SelectedStreamOutputDevice = AvailableOutputDevices[0];
                if (prevHostId == -1) SelectedHostMonitorDevice = AvailableOutputDevices[0];
            }

            OnPropertyChanged(nameof(StreamButtonLabel));
            OnPropertyChanged(nameof(IntermissionButtonLabel));
            OnPropertyChanged(nameof(FileAssociationButtonLabel));
            OnPropertyChanged(nameof(QuizCheckHeadline));
            OnPropertyChanged(nameof(QuizCheckSubline));
            OnPropertyChanged(nameof(SelectedFormatDisplayName));
            OnPropertyChanged(nameof(ShortcutFooterText));
            OnPropertyChanged(nameof(ReadinessPillLabel));
            OnPropertyChanged(nameof(LiveProgressSummary));
            OnPropertyChanged(nameof(PreviewAudioButtonLabel));
            OnPropertyChanged(nameof(PreviewRevealAudioButtonLabel));
            OnPropertyChanged(nameof(AudioTestButtonLabel));
            OnPropertyChanged(nameof(TotalQuestionsInfo));
            OnPropertyChanged(nameof(SelectedTileContextHeader));
            OnPropertyChanged(nameof(SelectedTileIndexLabel));
            OnPropertyChanged(nameof(SelectedMcHostHint));
            OnPropertyChanged(nameof(AnswerCorrectButtonLabel));
            OnPropertyChanged(nameof(AnswerWrongButtonLabel));
            OnPropertyChanged(nameof(UndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            OnPropertyChanged(nameof(ExportArchiveStatusLabel));
            OnPropertyChanged(nameof(AvailableQuestionKinds));

            if (IsCommandPaletteOpen)
            {
                CommandPalette.RefreshAndReset();
            }

            StreamVM.SyncFromEngine(_engine);
            PushBuzzerWebState();
            StatusMessage = LocalizationService.T(
                "Sprache auf Deutsch umgestellt.",
                "Language switched to English.");
        }

        private object BuildRemoteApiStatusSnapshot() => InvokeOnUi(() => (object)new
        {
            ok = true,
            title = Package.Title,
            phase = Phase.ToString(),
            isIntermission = IsIntermissionActive,
            useChromaKey = Design.UseChromaKeyBackground,
            showSafeArea = Design.ShowSafeAreaGuides,
            currentTeam = CurrentTeam?.Name ?? string.Empty,
            activeCategory = StreamVM.ActiveCategoryTitle,
            activePoints = StreamVM.ActiveQuestionPoints,
            buzzerArmed = IsBuzzerArmed,
            buzzerWinner = ActiveBuzzerWinner?.TeamName ?? string.Empty,
            teams = Teams.Select(t => new { id = t.Id, name = t.Name, score = t.Score, color = t.ColorHex }).ToList()
        });

        internal (bool Ok, string Message) HandleRemoteApiAction(string actionName) => InvokeOnUi(() =>
        {
            string norm = actionName.Trim().ToLowerInvariant();
            switch (norm)
            {
                case "correct":
                    if (!CanEvaluatePrimaryAnswer) return (false, "Keine aktive Frage zum Bewerten.");
                    EvaluateAnswer(true);
                    return (true, "Als richtig gewertet.");
                case "wrong":
                    if (!CanEvaluateWrongAnswer) return (false, "Keine aktive Frage zum Bewerten.");
                    EvaluateAnswer(false);
                    return (true, "Als falsch gewertet.");
                case "next":
                case "return-to-board":
                    if (!IsRevealPhase) return (false, "Aktuell nicht in der Auflösungs-Phase.");
                    ReturnToBoard();
                    return (true, "Zurück zum Spielfeld.");
                case "cancel":
                    if (!IsQuestionPhase) return (false, "Aktuell keine offene Frage.");
                    CancelQuestion();
                    return (true, "Frage abgebrochen.");
                case "undo":
                    if (!CanUndo) return (false, "Kein Schritt zum Rückgängigmachen.");
                    Undo();
                    return (true, "Rückgängig ausgeführt.");
                case "play-pause":
                    ExecutePlayPauseAudio();
                    return (true, "Play/Pause umgeschaltet.");
                case "replay":
                    if (IsOneShotReplayBlocked) return (false, "Replay durch Nur-1x-Hören gesperrt.");
                    ExecuteReplayAudio();
                    return (true, "Replay gestartet.");
                case "timer-toggle":
                    if (!IsQuestionPhase || StreamVM.AnswerTimerTotalSeconds <= 0) return (false, "Kein Timer für aktuelle Frage aktiv.");
                    LiveShow.ToggleAnswerTimer();
                    return (true, "Timer umgeschaltet.");
                case "buzzer-arm":
                    if (!IsQuestionPhase) return (false, "Buzzer nur während aktiver Frage steuerbar.");
                    LiveShow.ToggleManualBuzzerArm();
                    return (true, IsBuzzerArmed ? "Buzzer scharf." : "Buzzer gesperrt.");
                case "buzzer-reset":
                    if (!IsQuestionPhase) return (false, "Buzzer nur während aktiver Frage zurücksetzbar.");
                    LiveShow.ResetBuzzerForRemainingTeams(arm: true);
                    return (true, "Buzzer zurückgesetzt.");
                case "intermission-toggle":
                    IsIntermissionActive = !IsIntermissionActive;
                    return (true, IsIntermissionActive ? "Show-Pause aktiviert." : "Show-Pause beendet.");
                case "chromakey-toggle":
                    Design.UseChromaKeyBackground = !Design.UseChromaKeyBackground;
                    return (true, Design.UseChromaKeyBackground ? "Chroma-Key aktiviert." : "Chroma-Key deaktiviert.");
                case "safearea-toggle":
                    Design.ShowSafeAreaGuides = !Design.ShowSafeAreaGuides;
                    return (true, Design.ShowSafeAreaGuides ? "Safe-Area aktiv." : "Safe-Area aus.");
                default:
                    return (false, $"Unbekannte Aktion: {actionName}");
            }
        });

        private static T InvokeOnUi<T>(Func<T> func)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
                return dispatcher.Invoke(func);
            return func();
        }

        private void SyncGamePhaseUi()
        {
            OnPropertyChanged(nameof(Phase));
            OnPropertyChanged(nameof(IsSetupPhase));
            OnPropertyChanged(nameof(IsBoardPhase));
            OnPropertyChanged(nameof(IsQuestionPhase));
            OnPropertyChanged(nameof(IsRevealPhase));
            OnPropertyChanged(nameof(IsFinishedPhase));
            OnPropertyChanged(nameof(CanMoveCategories));
            OnPropertyChanged(nameof(CurrentTeam));
            OnPropertyChanged(nameof(ActiveQuestion));
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            OnPropertyChanged(nameof(UndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            OnPropertyChanged(nameof(LiveProgressSummary));
            OnPropertyChanged(nameof(HasLiveShowProgress));
            OnPropertyChanged(nameof(IsLiveActionDockVisible));
        }

        internal void SyncAll()
        {
            long startTicks = Stopwatch.GetTimestamp();
            StreamVM.SyncFromEngine(_engine);
            SyncGamePhaseUi();
            SyncBuzzerAndAnswerUi(invalidateCommands: false);
            SyncEditorAndMediaUi(syncStreamIfLive: false, invalidateCommands: false);
            CommandManager.InvalidateRequerySuggested();
            _lastSyncAllDurationMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
        }

        public void Dispose()
        {
            LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
            Toasts.Dispose();
            try { _exportArchiveCts?.Cancel(); } catch { /* shutdown */ }
            try { _exportArchiveCts?.Dispose(); } catch { /* shutdown */ }
            try { _lifecycleCts.Cancel(); } catch { /* shutdown */ }
            try { _lifecycleCts.Dispose(); } catch { /* shutdown */ }
            DetachPackageSubscriptions(_package);
            LiveShow.Dispose();
            _autosaveTimer.Stop();
            BuzzerHub.Dispose();
            Platform.Dispose();
            _audio.Dispose();
            _sfx.Dispose();
            _streamWindow?.Close();
            GC.SuppressFinalize(this);
        }
    }
}
