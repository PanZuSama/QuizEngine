// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.QuestionKinds;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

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

    // W1 / W2 / W3: Schlanke Shell-Fassade (< 800 Zeilen) auf CommunityToolkit.Mvvm – orchestriert FileIo, BoardEditor, Live & Sub-VMs
    public partial class MainHostViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly UserSettingsService _settingsService = new();
        private readonly UserAppSettings _userSettings;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly IUiDispatcher _dispatcher;
        private readonly StrongReferenceMessenger _messenger = new();
        private readonly CancellationTokenSource _lifecycleCts = new();
        private readonly QuizSessionStore _store;

        private int _activeStage;
        private StudioOverlayDrawer _activeOverlayDrawer = StudioOverlayDrawer.None;

        [ObservableProperty]
        private string _statusMessage = LocalizationService.T(
            "Bereit – Wähle dein Quiz-Format, gestalte das Design oder lade ein Quiz-Paket.",
            "Ready – choose your quiz format, customize the design, or load a quiz package.");

        // ===== SUB-VIEWMODELS =====
        public FileIoViewModel FileIo { get; }
        public BoardEditorViewModel BoardEditor { get; }
        public LiveShowViewModel Live { get; }
        public StreamViewModel StreamVM => Live.StreamVM;
        public DesignStudioViewModel DesignStudio { get; }
        public TileEditorViewModel TileEditor => BoardEditor.TileEditor;
        public LiveShowController LiveShow => Live.LiveShow;
        public UpdateViewModel Updater { get; }
        public BuzzerHubViewModel BuzzerHub { get; }
        public ToastManager Toasts { get; }
        public EditorHistoryService EditorHistory => BoardEditor.EditorHistory;
        public CommandPaletteViewModel CommandPalette { get; }
        public PlatformIntegrationsViewModel Platform { get; }
        public ShellExperienceViewModel Shell { get; }
        public LocalizationService L10n => LocalizationService.Instance;

        public event Action<StudioOverlayDrawer>? OverlayDrawerChanged;

        // ===== SHELL-STATE (3-EBENEN NAVIGATION, DRAWERS, STATUS, UNDO) =====
        public int ActiveStage
        {
            get => _activeStage;
            set
            {
                int c = Math.Clamp(value, 0, 2);
                if (_activeStage == c) return;
                _activeStage = c;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStageFormat));
                OnPropertyChanged(nameof(IsStageDesign));
                OnPropertyChanged(nameof(IsStageBoard));
                if (_activeStage == 1) DesignStudio.RefreshFromPackage();
            }
        }

        public bool IsStageFormat => ActiveStage == 0;
        public bool IsStageDesign => ActiveStage == 1;
        public bool IsStageBoard => ActiveStage == 2;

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

        public bool CanUndo => IsEditorMode ? BoardEditor.CanEditorUndo : Live.CanLiveUndo;
        public bool CanRedo => BoardEditor.CanRedo;
        public string UndoTooltip => IsEditorMode
            ? BoardEditor.EditorUndoTooltip
            : LocalizationService.T("Letzte Live-Aktion rückgängig (Strg+Z)", "Undo last live action (Ctrl+Z)");
        public string RedoTooltip => BoardEditor.RedoTooltip;

        // ===== STORE-, FILE-IO-, BOARD-EDITOR-, LIVE- & SUB-VM-WEITERLEITUNGEN (XAML- & TEST-KOMPATIBILITÄT) =====
        public QuizPackage Package => _store.Package;
        public QuizDesignSettings Design => _store.Design;
        public ObservableCollection<Team> Teams => _store.Teams;
        public bool IsDirty => _store.IsDirty;
        public string WindowTitle => _store.WindowTitle;
        public bool IsEditorMode { get => _store.IsEditorMode; set => _store.IsEditorMode = value; }
        public bool IsLiveShowMode => _store.IsLiveShowMode;

        // FileIo
        public ObservableCollection<string> RecentQuizFiles => FileIo.RecentQuizFiles;
        public bool IsExportingArchive => FileIo.IsExportingArchive;
        public double ExportArchiveProgress => FileIo.ExportArchiveProgress;
        public string ExportArchiveStatusLabel => FileIo.ExportArchiveStatusLabel;
        public bool HasRecentQuizzes => FileIo.HasRecentQuizzes;
        public string SavegamesFolderPath => FileIo.SavegamesFolderPath;
        public bool AreFileAssociationsRegistered => FileIo.AreFileAssociationsRegistered;
        public string FileAssociationButtonLabel => FileIo.FileAssociationButtonLabel;

        // BoardEditor
        public ObservableCollection<QuizCheckIssue> QuizCheckIssues => BoardEditor.QuizCheckIssues;
        public IReadOnlyList<IQuestionKindPlugin> AvailableQuestionKinds => BoardEditor.AvailableQuestionKinds;
        public bool IsTileInspectorOpen { get => BoardEditor.IsTileInspectorOpen; set => BoardEditor.IsTileInspectorOpen = value; }
        public bool ShowDockedTileInspector => BoardEditor.ShowDockedTileInspector;
        public int TileInspectorTab { get => BoardEditor.TileInspectorTab; set => BoardEditor.TileInspectorTab = value; }
        public bool IsInspectorTabMedia => BoardEditor.IsInspectorTabMedia;
        public bool IsInspectorTabRules => BoardEditor.IsInspectorTabRules;
        public QuizFormat SelectedFormat { get => BoardEditor.SelectedFormat; set => BoardEditor.SelectedFormat = value; }
        public string SelectedFormatDisplayName => BoardEditor.SelectedFormatDisplayName;
        public bool ShowAudioVideoEditor => BoardEditor.ShowAudioVideoEditor;
        public bool ShowImageEditor => BoardEditor.ShowImageEditor;
        public bool ShowTextPromptEditor => BoardEditor.ShowTextPromptEditor;
        public bool ShowRevealImageEditor => BoardEditor.ShowRevealImageEditor;
        public string ShortcutFooterText => BoardEditor.ShortcutFooterText;
        public QuestionTile? SelectedTile { get => BoardEditor.SelectedTile; set => BoardEditor.SelectedTile = value; }
        public string SelectedTileCategoryTitle => BoardEditor.SelectedTileCategoryTitle;
        public string SelectedTileContextHeader => BoardEditor.SelectedTileContextHeader;
        public string SelectedTileIndexLabel => BoardEditor.SelectedTileIndexLabel;
        public bool IsSelectedTileInBonusCategory => BoardEditor.IsSelectedTileInBonusCategory;
        public bool IsSelectedTileRegular => BoardEditor.IsSelectedTileRegular;
        public int TotalTilesCount => BoardEditor.TotalTilesCount;
        public int ReadyTilesCount => BoardEditor.ReadyTilesCount;
        public bool AreAllTilesReady => BoardEditor.AreAllTilesReady;
        public string ReadinessPillLabel => BoardEditor.ReadinessPillLabel;
        public bool HasQuizCheckIssues => BoardEditor.HasQuizCheckIssues;
        public bool IsQuizCheckAllReady => BoardEditor.IsQuizCheckAllReady;
        public bool IsQuizCheckPreStartMode => BoardEditor.IsQuizCheckPreStartMode;
        public string QuizCheckHeadline => BoardEditor.QuizCheckHeadline;
        public string QuizCheckSubline => BoardEditor.QuizCheckSubline;
        public string PreviewAudioButtonLabel => BoardEditor.PreviewAudioButtonLabel;
        public string PreviewRevealAudioButtonLabel => BoardEditor.PreviewRevealAudioButtonLabel;
        public int CategoryCount { get => BoardEditor.CategoryCount; set => BoardEditor.CategoryCount = value; }
        public int QuestionsPerCategory { get => BoardEditor.QuestionsPerCategory; set => BoardEditor.QuestionsPerCategory = value; }
        public int PointStep { get => BoardEditor.PointStep; set => BoardEditor.PointStep = value; }
        public string StepPlusLabel => BoardEditor.StepPlusLabel;
        public string StepMinusLabel => BoardEditor.StepMinusLabel;
        public bool HasBonusCategory { get => BoardEditor.HasBonusCategory; set => BoardEditor.HasBonusCategory = value; }
        public int MinusValue { get => BoardEditor.MinusValue; set => BoardEditor.MinusValue = value; }
        public string TotalQuestionsInfo => BoardEditor.TotalQuestionsInfo;
        public bool CanMoveCategories => BoardEditor.CanMoveCategories;

        // Live
        public ObservableCollection<AudioOutputDeviceInfo> AvailableOutputDevices => Live.AvailableOutputDevices;
        public ObservableCollection<Team> EligibleStealTeams => Live.EligibleStealTeams;
        public ObservableCollection<BuzzerEntry> BuzzerQueue => Live.BuzzerQueue;
        public List<int> TimerPresetOptions => Live.TimerPresetOptions;
        public List<string> MultipleChoiceLetters => Live.MultipleChoiceLetters;
        public GamePhase Phase => Live.Phase;
        public bool IsSetupPhase => Live.IsSetupPhase;
        public bool IsBoardPhase => Live.IsBoardPhase;
        public bool IsQuestionPhase => Live.IsQuestionPhase;
        public bool IsRevealPhase => Live.IsRevealPhase;
        public bool IsFinishedPhase => Live.IsFinishedPhase;
        public bool IsLiveActionDockVisible => Live.IsLiveActionDockVisible;
        public double LastSyncAllDurationMs => Live.LastSyncAllDurationMs;
        public Team? CurrentTeam => Live.CurrentTeam;
        public QuestionTile? ActiveQuestion => Live.ActiveQuestion;
        public string LiveProgressSummary => Live.LiveProgressSummary;
        public bool HasLiveShowProgress => Live.HasLiveShowProgress;
        public bool IsStreamWindowOpen => Live.IsStreamWindowOpen;
        public string StreamButtonLabel => Live.StreamButtonLabel;
        public bool IsIntermissionActive { get => Live.IsIntermissionActive; set => Live.IsIntermissionActive = value; }
        public string IntermissionButtonLabel => Live.IntermissionButtonLabel;
        public bool StreamWindowTopmost { get => Live.StreamWindowTopmost; set => Live.StreamWindowTopmost = value; }
        public bool ShowLiveImageHintControls => Live.ShowLiveImageHintControls;
        public bool ShowLiveMediaPlayer => Live.ShowLiveMediaPlayer;
        public AudioOutputDeviceInfo? SelectedStreamOutputDevice { get => Live.SelectedStreamOutputDevice; set => Live.SelectedStreamOutputDevice = value; }
        public AudioOutputDeviceInfo? SelectedHostMonitorDevice { get => Live.SelectedHostMonitorDevice; set => Live.SelectedHostMonitorDevice = value; }
        public bool EnableSoundEffects { get => Live.EnableSoundEffects; set => Live.EnableSoundEffects = value; }
        public float SoundEffectsVolume { get => Live.SoundEffectsVolume; set => Live.SoundEffectsVolume = value; }
        public int SoundEffectsVolumePercent => Live.SoundEffectsVolumePercent;
        public bool UseAudioCountdown { get => Live.UseAudioCountdown; set => Live.UseAudioCountdown = value; }
        public int DefaultQuestionTimerSeconds { get => Live.DefaultQuestionTimerSeconds; set => Live.DefaultQuestionTimerSeconds = value; }
        public bool IsAudioTestRunning => Live.IsAudioTestRunning;
        public string AudioTestButtonLabel => Live.AudioTestButtonLabel;
        public bool IsAudioPlaying => Live.IsAudioPlaying;
        public string PlayPauseLabel => Live.PlayPauseLabel;
        public double AudioPeakPercent => Live.AudioPeakPercent;
        public float AudioVolume { get => Live.AudioVolume; set => Live.AudioVolume = value; }
        public int AudioVolumePercent => Live.AudioVolumePercent;
        public double AudioPositionSeconds { get => Live.AudioPositionSeconds; set => Live.AudioPositionSeconds = value; }
        public double AudioDurationSeconds => Live.AudioDurationSeconds;
        public string AudioTimeFormatted => Live.AudioTimeFormatted;
        public bool IsAnswerTimerRunning => Live.IsAnswerTimerRunning;
        public string AnswerTimerToggleLabel => Live.AnswerTimerToggleLabel;
        public bool IsAudioCountdownActive => Live.IsAudioCountdownActive;
        public string CountdownStatusText => Live.CountdownStatusText;
        public bool IsRollingStartingTeam => Live.IsRollingStartingTeam;
        public string StartingTeamStatusText => Live.StartingTeamStatusText;
        public bool IsOneShotReplayBlocked => Live.IsOneShotReplayBlocked;
        public bool EnableAnswerSteal { get => Live.EnableAnswerSteal; set => Live.EnableAnswerSteal = value; }
        public bool StealHalfPoints { get => Live.StealHalfPoints; set => Live.StealHalfPoints = value; }
        public bool EnableGlobalBuzzer { get => Live.EnableGlobalBuzzer; set => Live.EnableGlobalBuzzer = value; }
        public bool PauseAudioOnBuzz { get => Live.PauseAudioOnBuzz; set => Live.PauseAudioOnBuzz = value; }
        public bool EnableKeyboardBuzzer { get => Live.EnableKeyboardBuzzer; set => Live.EnableKeyboardBuzzer = value; }
        public bool ShowTeamBuzzerKeyBadges => Live.ShowTeamBuzzerKeyBadges;
        public bool IsBuzzerActiveForCurrentQuestion => Live.IsBuzzerActiveForCurrentQuestion;
        public bool IsStealRoundActive => Live.IsStealRoundActive;
        public bool IsBuzzerArmed => Live.IsBuzzerArmed;
        public bool HasBuzzerWinner => Live.HasBuzzerWinner;
        public BuzzerEntry? ActiveBuzzerWinner => Live.ActiveBuzzerWinner;
        public string BuzzerDockHeadline => Live.BuzzerDockHeadline;
        public string BuzzerWinnerSummary => Live.BuzzerWinnerSummary;
        public string BuzzerArmToggleLabel => Live.BuzzerArmToggleLabel;
        public bool ShowStealOrBuzzerPanel => Live.ShowStealOrBuzzerPanel;
        public bool ShowLiveMultipleChoicePanel => Live.ShowLiveMultipleChoicePanel;
        public int SelectedMultipleChoiceIndex => Live.SelectedMultipleChoiceIndex;
        public bool HasSelectedMultipleChoice => Live.HasSelectedMultipleChoice;
        public string SelectedMcHostHint => Live.SelectedMcHostHint;
        public bool IsSelectedMcCorrect => Live.IsSelectedMcCorrect;
        public bool CanEvaluatePrimaryAnswer => Live.CanEvaluatePrimaryAnswer;
        public bool CanEvaluateWrongAnswer => Live.CanEvaluateWrongAnswer;
        public string AnswerCorrectButtonLabel => Live.AnswerCorrectButtonLabel;
        public string AnswerWrongButtonLabel => Live.AnswerWrongButtonLabel;

        // Updater, BuzzerHub & Toasts
        public string AppVersionText => Updater.AppVersionText;
        public bool CheckUpdatesOnStartup { get => Updater.CheckUpdatesOnStartup; set => Updater.CheckUpdatesOnStartup = value; }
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
        public bool ShowCloudflaredInstallHint => BuzzerHub.ShowCloudflaredInstallHint;
        public bool IsDownloadingCloudflared => BuzzerHub.IsDownloadingCloudflared;
        public string CloudflaredInstallButtonLabel => BuzzerHub.CloudflaredInstallButtonLabel;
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
        public bool ShowBuzzerQrOnStream { get => BuzzerHub.ShowQrOnStream; set => BuzzerHub.ShowQrOnStream = value; }
        public ToastNotification? ActiveToast => Toasts.ActiveToast;
        public bool HasActiveToast => Toasts.HasActiveToast;

        // ===== COMMANDS (SHELL + WEITERLEITUNG AN SUB-VMS) =====
        public ICommand SelectStageCommand { get; }
        public ICommand OpenDrawerCommand { get; }
        public ICommand CloseDrawersCommand { get; }
        public ICommand SetEditorModeCommand { get; }
        public ICommand TileClickCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand DismissToastCommand { get; }
        public ICommand InvokeToastActionCommand { get; }
        public ICommand ShowAboutDialogCommand { get; }
        public ICommand CheckForUpdatesCommand { get; }
        public ICommand InstallAvailableUpdateCommand { get; }
        public ICommand DismissUpdateBannerCommand { get; }
        public ICommand SkipAvailableUpdateCommand { get; }
        public ICommand OpenReleasesPageCommand { get; }
        public ICommand ToggleBuzzerServerCommand { get; }
        public ICommand ToggleBuzzerTunnelCommand { get; }
        public ICommand CopyBuzzerUrlCommand { get; }
        public ICommand DownloadCloudflaredCommand { get; }
        public ICommand OpenCommandPaletteCommand { get; }
        public ICommand ExecuteCommandPaletteItemCommand { get; }
        public ICommand ToggleLanguageCommand { get; }

        public ICommand SaveQuizCommand => FileIo.SaveQuizCommand;
        public ICommand SaveQuizAsCommand => FileIo.SaveQuizAsCommand;
        public ICommand LoadQuizCommand => FileIo.LoadQuizCommand;
        public ICommand OpenRecentQuizCommand => FileIo.OpenRecentQuizCommand;
        public ICommand ExportZipCommand => FileIo.ExportZipCommand;
        public ICommand CancelExportArchiveCommand => FileIo.CancelExportArchiveCommand;
        public ICommand ImportZipCommand => FileIo.ImportZipCommand;
        public ICommand ExportCsvCommand => FileIo.ExportCsvCommand;
        public ICommand ImportCsvCommand => FileIo.ImportCsvCommand;
        public ICommand NewQuizCommand => FileIo.NewQuizCommand;
        public ICommand LoadDemoQuizCommand => FileIo.LoadDemoQuizCommand;
        public ICommand ExportThemePackageCommand => FileIo.ExportThemePackageCommand;
        public ICommand ImportThemePackageCommand => FileIo.ImportThemePackageCommand;
        public ICommand OpenSavegamesFolderCommand => FileIo.OpenSavegamesFolderCommand;
        public ICommand ExportDiagnosticBundleCommand => FileIo.ExportDiagnosticBundleCommand;
        public ICommand ToggleFileAssociationsCommand => FileIo.ToggleFileAssociationsCommand;

        public ICommand SelectFormatCommand => BoardEditor.SelectFormatCommand;
        public ICommand ToggleTileInspectorCommand => BoardEditor.ToggleTileInspectorCommand;
        public ICommand SelectInspectorTabCommand => BoardEditor.SelectInspectorTabCommand;
        public ICommand SelectPreviousTileCommand => BoardEditor.SelectPreviousTileCommand;
        public ICommand SelectNextTileCommand => BoardEditor.SelectNextTileCommand;
        public ICommand JumpToNextIncompleteTileCommand => BoardEditor.JumpToNextIncompleteTileCommand;
        public ICommand CopyTileCommand => BoardEditor.CopyTileCommand;
        public ICommand PasteTileCommand => BoardEditor.PasteTileCommand;
        public ICommand DuplicateTileCommand => BoardEditor.DuplicateTileCommand;
        public ICommand ToggleTileSpecialCommand => BoardEditor.ToggleTileSpecialCommand;
        public ICommand ClearSpecificTileCommand => BoardEditor.ClearSpecificTileCommand;
        public ICommand ClearSelectedTileCommand => BoardEditor.ClearSelectedTileCommand;
        public ICommand TrimSpecificTileCommand => BoardEditor.TrimSpecificTileCommand;
        public ICommand AutoGainSelectedTileAudioCommand => BoardEditor.AutoGainSelectedTileAudioCommand;
        public ICommand BrowseQuestionImageCommand => BoardEditor.BrowseQuestionImageCommand;
        public ICommand ClearQuestionImageCommand => BoardEditor.ClearQuestionImageCommand;
        public ICommand ResetImageAdjustmentsCommand => BoardEditor.ResetImageAdjustmentsCommand;
        public ICommand BrowseRevealImageCommand => BoardEditor.BrowseRevealImageCommand;
        public ICommand ClearRevealImageCommand => BoardEditor.ClearRevealImageCommand;
        public ICommand BrowseAudioForSelectedTileCommand => BoardEditor.BrowseAudioForSelectedTileCommand;
        public ICommand ClearQuestionMediaCommand => BoardEditor.ClearQuestionMediaCommand;
        public ICommand PreviewSelectedTileAudioCommand => BoardEditor.PreviewSelectedTileAudioCommand;
        public ICommand TrimSelectedTileMediaCommand => BoardEditor.TrimSelectedTileMediaCommand;
        public ICommand BrowseRevealVideoForSelectedTileCommand => BoardEditor.BrowseRevealVideoForSelectedTileCommand;
        public ICommand ClearRevealMediaCommand => BoardEditor.ClearRevealMediaCommand;
        public ICommand CopyQuestionMediaToRevealCommand => BoardEditor.CopyQuestionMediaToRevealCommand;
        public ICommand PreviewSelectedTileRevealAudioCommand => BoardEditor.PreviewSelectedTileRevealAudioCommand;
        public ICommand TrimSelectedTileRevealVideoCommand => BoardEditor.TrimSelectedTileRevealVideoCommand;
        public ICommand MoveCategoryLeftCommand => BoardEditor.MoveCategoryLeftCommand;
        public ICommand MoveCategoryRightCommand => BoardEditor.MoveCategoryRightCommand;
        public ICommand IncrementCategoryCountCommand => BoardEditor.IncrementCategoryCountCommand;
        public ICommand DecrementCategoryCountCommand => BoardEditor.DecrementCategoryCountCommand;
        public ICommand IncrementQuestionsPerCategoryCommand => BoardEditor.IncrementQuestionsPerCategoryCommand;
        public ICommand DecrementQuestionsPerCategoryCommand => BoardEditor.DecrementQuestionsPerCategoryCommand;
        public ICommand IncrementPointStepCommand => BoardEditor.IncrementPointStepCommand;
        public ICommand DecrementPointStepCommand => BoardEditor.DecrementPointStepCommand;
        public ICommand IncrementMinusValueCommand => BoardEditor.IncrementMinusValueCommand;
        public ICommand DecrementMinusValueCommand => BoardEditor.DecrementMinusValueCommand;
        public ICommand CycleCategoryColorCommand => BoardEditor.CycleCategoryColorCommand;
        public ICommand AddTeamCommand => BoardEditor.AddTeamCommand;
        public ICommand RemoveTeamCommand => BoardEditor.RemoveTeamCommand;
        public ICommand CycleTeamColorCommand => BoardEditor.CycleTeamColorCommand;
        public ICommand RunQuizCheckCommand => BoardEditor.RunQuizCheckCommand;
        public ICommand JumpToQuizCheckIssueCommand => BoardEditor.JumpToQuizCheckIssueCommand;
        public ICommand RedoCommand => BoardEditor.RedoCommand;
        public ICommand BrowseStreamLogoCommand => BoardEditor.BrowseStreamLogoCommand;
        public ICommand ClearStreamLogoCommand => BoardEditor.ClearStreamLogoCommand;

        public ICommand OpenStreamWindowCommand => Live.OpenStreamWindowCommand;
        public ICommand ToggleStreamBorderlessCommand => Live.ToggleStreamBorderlessCommand;
        public ICommand ToggleIntermissionCommand => Live.ToggleIntermissionCommand;
        public ICommand RollStartingTeamCommand => Live.RollStartingTeamCommand;
        public ICommand ToggleAudioTestCommand => Live.ToggleAudioTestCommand;
        public ICommand StartGameCommand => Live.StartGameCommand;
        public ICommand StartGameIgnoringIssuesCommand => Live.StartGameIgnoringIssuesCommand;
        public ICommand BackToSetupCommand => Live.BackToSetupCommand;
        public ICommand ToggleTilePlayedStateCommand => Live.ToggleTilePlayedStateCommand;
        public ICommand AnswerCorrectCommand => Live.AnswerCorrectCommand;
        public ICommand AnswerWrongCommand => Live.AnswerWrongCommand;
        public ICommand SelectMultipleChoiceOptionCommand => Live.SelectMultipleChoiceOptionCommand;
        public ICommand AwardTeamDirectlyCommand => Live.AwardTeamDirectlyCommand;
        public ICommand RevealWithoutWinnerCommand => Live.RevealWithoutWinnerCommand;
        public ICommand ToggleBuzzerArmCommand => Live.ToggleBuzzerArmCommand;
        public ICommand ResetBuzzerCommand => Live.ResetBuzzerCommand;
        public ICommand CancelQuestionCommand => Live.CancelQuestionCommand;
        public ICommand ReturnToBoardCommand => Live.ReturnToBoardCommand;
        public ICommand ActivateTeamCommand => Live.ActivateTeamCommand;
        public ICommand AddStepPointsCommand => Live.AddStepPointsCommand;
        public ICommand SubtractStepPointsCommand => Live.SubtractStepPointsCommand;
        public ICommand PlayPauseAudioCommand => Live.PlayPauseAudioCommand;
        public ICommand ReplayAudioCommand => Live.ReplayAudioCommand;
        public ICommand StopAudioCommand => Live.StopAudioCommand;
        public ICommand ForceUnlockOneShotCommand => Live.ForceUnlockOneShotCommand;
        public ICommand ToggleAnswerTimerCommand => Live.ToggleAnswerTimerCommand;
        public ICommand ResetAnswerTimerCommand => Live.ResetAnswerTimerCommand;
        public ICommand LiveReduceImageBlurCommand => Live.LiveReduceImageBlurCommand;
        public ICommand LiveZoomOutImageCommand => Live.LiveZoomOutImageCommand;

        public MainHostViewModel() : this(null, null, null, null, null, null, null) { }

        internal MainHostViewModel(
            IUpdateService? updateService,
            IDialogService? dialogService,
            IBuzzerServer? buzzerServer,
            IBuzzerTunnelService? buzzerTunnel,
            IQuizStorageService? storageService = null,
            IUiDispatcher? uiDispatcher = null,
            IWindowService? windowService = null)
        {
            _dialogService = dialogService ?? new WpfDialogService();
            _dispatcher = uiDispatcher ?? ImmediateUiDispatcher.Instance;
            _windowService = windowService ?? new WpfWindowService();
            var storage = storageService ?? new QuizStorageService();
            _userSettings = _settingsService.Load();
            _store = new QuizSessionStore(_messenger);

            Toasts = new ToastManager(_dispatcher);
            Toasts.PropertyChanged += (_, e) => { if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName); };

            FileIo = new FileIoViewModel(_store, storage, _settingsService, _userSettings, _dialogService, _dispatcher, _messenger, _lifecycleCts.Token);

            Live = new LiveShowViewModel(
                _store, storage, _settingsService, _userSettings, _dialogService, _windowService, _dispatcher, _messenger,
                () => IsStageBoard,
                () => BoardEditor?.SelectedTile,
                GetStreamWindowPlacement,
                SaveStreamWindowPlacement);

            BoardEditor = new BoardEditorViewModel(
                _store, storage, Live.Audio,
                () => Live.SelectedHostMonitorDevice?.DeviceNumber ?? -1,
                () => Live.Phase,
                _dialogService, _windowService, _dispatcher, _messenger);

            DesignStudio = new DesignStudioViewModel(
                () => _store.Design,
                msg => StatusMessage = msg,
                () => { _store.MarkDirty(); BoardEditor.SyncDesignAndBoardPreviewUi(); },
                _dialogService, _dispatcher);

            Updater = new UpdateViewModel(
                updateService ?? new UpdateService(), _dialogService, _settingsService, _userSettings,
                msg => StatusMessage = msg,
                (msg, kind, dur) => ShowToast(msg, kind, durationSeconds: dur),
                FileIo.ConfirmCanDiscardChanges,
                () => _store.IsDirty = false,
                () => ActiveOverlayDrawer = StudioOverlayDrawer.None,
                _lifecycleCts.Token,
                _dispatcher);

            BuzzerHub = new BuzzerHubViewModel(
                buzzerServer ?? new BuzzerWebServer(),
                buzzerTunnel ?? new BuzzerTunnelService(),
                _dialogService, StreamVM,
                msg => StatusMessage = msg,
                (msg, kind) => ShowToast(msg, kind),
                (teamId, playerName, ticks) => Live.LiveShow.TryRegisterBuzz(teamId, playerName, "Web", ticks),
                a => _dispatcher.BeginInvoke(a),
                Live.PushBuzzerWebState,
                _lifecycleCts.Token,
                _dispatcher);

            Live.BuzzerStatePublished += state => { if (BuzzerHub.IsServerRunning) BuzzerHub.PushState(state); };

            CommandPalette = new CommandPaletteViewModel(
                BuildCommandPaletteItems,
                () => { if (ActiveOverlayDrawer == StudioOverlayDrawer.CommandPalette) ActiveOverlayDrawer = StudioOverlayDrawer.None; });

            Platform = new PlatformIntegrationsViewModel(
                _settingsService, _userSettings,
                idx => (idx >= 0 && idx < Teams.Count) ? Teams[idx].Id : null,
                (teamId, label, srcName, ticks) => Live.LiveShow.TryRegisterBuzz(teamId, label, srcName, ticks),
                Live.BuildRemoteApiStatusSnapshot,
                HandleRemoteApiAction,
                msg => StatusMessage = msg,
                (msg, kind) => ShowToast(msg, kind),
                a => _dispatcher.BeginInvoke(a),
                _dialogService,
                _dispatcher,
                () => Live.StreamVM.RefreshVideoBackendRouting());

            Shell = new ShellExperienceViewModel(
                _settingsService, _userSettings, _dialogService, _dispatcher,
                msg => StatusMessage = msg,
                () => FileIo.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow),
                () => ActiveOverlayDrawer = StudioOverlayDrawer.AudioShow,
                () => { if (!BuzzerHub.IsServerRunning) BuzzerHub.ToggleServer(); ActiveOverlayDrawer = StudioOverlayDrawer.AudioShow; });

            WirePropertyForwarding();
            WireShellMessages();
            LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

            // Default-Startdokument anlegen
            _store.ReplaceDocument(
                storage.CreateDefaultPackage(5, 5),
                [
                    new Team { Id = 1, Name = "Rotes Team", ColorHex = "#F43F5E", BuzzerKey = Team.GetDefaultBuzzerKey(0) },
                    new Team { Id = 2, Name = "Blaues Team", ColorHex = "#38BDF8", BuzzerKey = Team.GetDefaultBuzzerKey(1) },
                    new Team { Id = 3, Name = "Grünes Team", ColorHex = "#22C55E", BuzzerKey = Team.GetDefaultBuzzerKey(2) }
                ],
                filePath: null, markDirty: false, enterEditorMode: true);
            BoardEditor.SelectedTile = Package.AllTiles.FirstOrDefault();
            Live.InitializePreviewEngine();

            // Shell-Commands
            SelectStageCommand = new RelayCommand(p => { if (p != null && int.TryParse(p.ToString(), out int stage)) { ActiveOverlayDrawer = StudioOverlayDrawer.None; ActiveStage = stage; } });
            OpenDrawerCommand = new RelayCommand(p => { if (p != null && Enum.TryParse<StudioOverlayDrawer>(p.ToString(), true, out var d)) ActiveOverlayDrawer = ActiveOverlayDrawer == d ? StudioOverlayDrawer.None : d; });
            CloseDrawersCommand = new RelayCommand(_ => ActiveOverlayDrawer = StudioOverlayDrawer.None);
            SetEditorModeCommand = new RelayCommand(p => { if (p != null && bool.TryParse(p.ToString(), out bool ed)) { IsEditorMode = ed; if (!ed) ActiveOverlayDrawer = StudioOverlayDrawer.None; } });
            TileClickCommand = new RelayCommand(p => HandleTileClick(p as QuestionTile));
            UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo);
            DismissToastCommand = new RelayCommand(_ => DismissToast());
            InvokeToastActionCommand = new RelayCommand(_ => InvokeToastAction(), _ => ActiveToast?.HasAction == true);
            ShowAboutDialogCommand = new RelayCommand(_ => { ActiveOverlayDrawer = StudioOverlayDrawer.None; ShowAboutDialog(); });
            CheckForUpdatesCommand = new RelayCommand(_ => _ = Updater.CheckForUpdatesAsync(userInitiated: true), _ => !IsCheckingForUpdates && !IsDownloadingUpdate);
            InstallAvailableUpdateCommand = new RelayCommand(_ => _ = Updater.InstallAvailableUpdateAsync(), _ => HasAvailableUpdate && !IsDownloadingUpdate);
            DismissUpdateBannerCommand = new RelayCommand(_ => Updater.DismissBanner());
            SkipAvailableUpdateCommand = new RelayCommand(_ => Updater.SkipAvailableUpdate());
            OpenReleasesPageCommand = new RelayCommand(_ => Updater.OpenReleasesPage());
            ToggleBuzzerServerCommand = new RelayCommand(_ => BuzzerHub.ToggleServer());
            ToggleBuzzerTunnelCommand = new RelayCommand(_ => _ = BuzzerHub.ToggleTunnelAsync(), _ => IsBuzzerServerRunning && !IsTunnelStarting);
            CopyBuzzerUrlCommand = new RelayCommand(_ => BuzzerHub.CopyUrl(), _ => HasBuzzerJoinUrl);
            DownloadCloudflaredCommand = new RelayCommand(_ => _ = BuzzerHub.DownloadCloudflaredAsync(), _ => !IsDownloadingCloudflared && ShowCloudflaredInstallHint);
            OpenCommandPaletteCommand = new RelayCommand(_ => OpenCommandPalette());
            ExecuteCommandPaletteItemCommand = new RelayCommand(p => CommandPalette.ExecuteItem(p as CommandPaletteItem));
            ToggleLanguageCommand = new RelayCommand(_ => ToggleLanguage());

            SyncAll();
            DesignStudio.RefreshFromPackage();
            _store.IsDirty = false;
        }

        private void WirePropertyForwarding()
        {
            _store.PropertyChanged += (_, e) => { if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName); };
            FileIo.PropertyChanged += (_, e) => { if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName); };
            BoardEditor.PropertyChanged += (_, e) => { if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName); };
            Live.PropertyChanged += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName);
                if (e.PropertyName == nameof(LiveShowViewModel.CanLiveUndo))
                {
                    OnPropertyChanged(nameof(CanUndo));
                    OnPropertyChanged(nameof(UndoTooltip));
                }
            };
            Updater.PropertyChanged += (_, e) => { if (!string.IsNullOrEmpty(e.PropertyName)) OnPropertyChanged(e.PropertyName); };
            BuzzerHub.PropertyChanged += (_, e) =>
            {
                string? mapped = e.PropertyName switch
                {
                    nameof(BuzzerHubViewModel.IsServerRunning) => nameof(IsBuzzerServerRunning),
                    nameof(BuzzerHubViewModel.ServerButtonLabel) => nameof(BuzzerServerButtonLabel),
                    nameof(BuzzerHubViewModel.LanUrl) => nameof(BuzzerLanUrl),
                    nameof(BuzzerHubViewModel.PublicUrl) => nameof(BuzzerPublicUrl),
                    nameof(BuzzerHubViewModel.HasPublicUrl) => nameof(HasBuzzerPublicUrl),
                    nameof(BuzzerHubViewModel.ActiveJoinUrl) => nameof(BuzzerActiveJoinUrl),
                    nameof(BuzzerHubViewModel.HasJoinUrl) => nameof(HasBuzzerJoinUrl),
                    nameof(BuzzerHubViewModel.TunnelStatus) => nameof(BuzzerTunnelStatus),
                    nameof(BuzzerHubViewModel.IsTunnelRunning) => nameof(IsBuzzerTunnelRunning),
                    nameof(BuzzerHubViewModel.IsTunnelStarting) => nameof(IsTunnelStarting),
                    nameof(BuzzerHubViewModel.TunnelButtonLabel) => nameof(BuzzerTunnelButtonLabel),
                    nameof(BuzzerHubViewModel.QrBitmap) => nameof(BuzzerQrBitmap),
                    nameof(BuzzerHubViewModel.ConnectedPlayersCount) => nameof(ConnectedBuzzerPlayersCount),
                    nameof(BuzzerHubViewModel.ConnectedPlayersBadge) => nameof(ConnectedBuzzerPlayersBadge),
                    nameof(BuzzerHubViewModel.ShowQrOnStream) => nameof(ShowBuzzerQrOnStream),
                    nameof(BuzzerHubViewModel.ShowCloudflaredInstallHint) => nameof(ShowCloudflaredInstallHint),
                    nameof(BuzzerHubViewModel.IsDownloadingCloudflared) => nameof(IsDownloadingCloudflared),
                    nameof(BuzzerHubViewModel.CloudflaredInstallButtonLabel) => nameof(CloudflaredInstallButtonLabel),
                    _ => null
                };
                if (mapped != null) OnPropertyChanged(mapped);
            };
        }

        private void WireShellMessages()
        {
            _messenger.Register<MainHostViewModel, NavigationRequestMessage>(this, static (r, m) =>
            {
                if (m.Stage.HasValue) r.ActiveStage = m.Stage.Value;
                if (m.Drawer.HasValue) r.ActiveOverlayDrawer = m.Drawer.Value;
            });
            _messenger.Register<MainHostViewModel, PackageLoadedMessage>(this, static (r, m) =>
            {
                if (m.TargetStage.HasValue) r.ActiveStage = m.TargetStage.Value;
                r.DesignStudio.RefreshFromPackage();
            });
            _messenger.Register<MainHostViewModel, DesignChangedMessage>(this, static (r, m) =>
            {
                r.OnPropertyChanged(nameof(Design));
                if (m.RefreshDesignStudio) r.DesignStudio.RefreshFromPackage();
            });
            _messenger.Register<MainHostViewModel, GamePhaseChangedMessage>(this, static (r, m) =>
                r.Platform.NotifyShowStateForObs(m.Phase, m.IsIntermission));
            _messenger.Register<MainHostViewModel, EditorUndoStateChangedMessage>(this, static (r, _) =>
            {
                r.OnPropertyChanged(nameof(CanUndo));
                r.OnPropertyChanged(nameof(CanRedo));
                r.OnPropertyChanged(nameof(UndoTooltip));
                r.OnPropertyChanged(nameof(RedoTooltip));
            });
            _messenger.Register<MainHostViewModel, UserNotificationMessage>(this, static (r, m) =>
            {
                if (!string.IsNullOrEmpty(m.StatusText)) r.StatusMessage = m.StatusText;
                if (!string.IsNullOrEmpty(m.ToastMessage))
                    r.ShowToast(m.ToastMessage, m.ToastKind, m.ToastActionLabel, m.ToastActionCallback, m.ToastDurationSeconds);
            });
        }

        // ===== SHELL-OPERATIONEN & KOMPATIBILITÄTS-APIS =====
        public void ShowToast(string message, ToastKind kind = ToastKind.Info, string? actionLabel = null, Action? actionCallback = null, double durationSeconds = 4.5) =>
            Toasts.Show(message, kind, actionLabel, actionCallback, durationSeconds);
        public void DismissToast() => Toasts.Dismiss();
        public void InvokeToastAction() => Toasts.InvokeAction();

        public WindowPlacementSettings? GetHostWindowPlacement() => _userSettings.HostWindowPlacement;
        public void SaveHostWindowPlacement(WindowPlacementSettings? placement) { if (placement == null || !placement.IsValid) return; _userSettings.HostWindowPlacement = placement; _settingsService.Save(_userSettings); }
        public WindowPlacementSettings? GetStreamWindowPlacement() => _userSettings.StreamWindowPlacement;
        public void SaveStreamWindowPlacement(WindowPlacementSettings? placement) { if (placement == null || !placement.IsValid) return; _userSettings.StreamWindowPlacement = placement; _settingsService.Save(_userSettings); }

        public void CheckAndOfferStartupRecovery() => FileIo.CheckAndOfferStartupRecovery();
        public bool ConfirmCanDiscardChanges() => FileIo.ConfirmCanDiscardChanges();
        public void StartBackgroundMaintenance() => FileIo.StartBackgroundMaintenance();
        public bool OpenFileFromCommandLine(string filePath) => FileIo.OpenFileFromCommandLine(filePath);
        internal bool SaveQuizToPath(string targetPath) => FileIo.SaveQuizToPath(targetPath);
        internal Task<(bool Success, int MediaCount, string ErrorMessage)> ExportQuizZipToPathAsync(string targetPath, bool showCompletionDialog = false) =>
            FileIo.ExportQuizZipToPathAsync(targetPath, showCompletionDialog);
        public bool LoadDemoQuiz(DemoQuizPreset preset) => FileIo.LoadDemoQuiz(preset);

        public void StartBackgroundUpdateCheckIfEnabled() => Updater.StartBackgroundCheckIfEnabled();
        public Task CheckForUpdatesAsync(bool userInitiated) => Updater.CheckForUpdatesAsync(userInitiated);
        internal void ApplySimulatedAvailableUpdateForTesting(UpdateReleaseInfo release) => Updater.ApplySimulatedAvailableUpdateForTesting(release);

        public void OpenStreamWindow() => Live.OpenStreamWindow();
        public bool SelectMultipleChoiceOption(int index) => Live.SelectMultipleChoiceOption(index);
        public bool HandleKeyboardBuzzer(Key key) => Live.HandleKeyboardBuzzer(key);
        internal (bool Ok, string Message) HandleRemoteApiAction(string actionName) => Live.HandleRemoteApiAction(actionName, Undo);

        public void RecordEditorUndo(string actionLabel) => BoardEditor.RecordEditorUndo(actionLabel);
        public bool EditorUndo() => BoardEditor.EditorUndo();
        public bool EditorRedo() => BoardEditor.EditorRedo();
        public bool CanMoveCategory(QuizCategory? category, int offset) => BoardEditor.CanMoveCategory(category, offset);
        public void MoveCategory(QuizCategory? source, QuizCategory? target) => BoardEditor.MoveCategory(source, target);
        public void AssignAudioFileToTile(QuestionTile tile, string filePath) => BoardEditor.AssignAudioFileToTile(tile, filePath);
        public void SwapTiles(QuestionTile source, QuestionTile target) => BoardEditor.SwapTiles(source, target);
        public void RunQuizCheck(bool isPreStartCheck = false) => BoardEditor.RunQuizCheck(isPreStartCheck);
        public void JumpToQuizCheckIssue(QuizCheckIssue? issue) => BoardEditor.JumpToQuizCheckIssue(issue);
        public bool NavigateSelectedTile(int delta) => BoardEditor.NavigateSelectedTile(delta);
        public bool JumpToNextIncompleteTile() => BoardEditor.JumpToNextIncompleteTile();

        private void HandleTileClick(QuestionTile? tile)
        {
            if (tile == null) return;
            BoardEditor.SelectedTile = tile;
            if (IsEditorMode || IsSetupPhase)
            {
                if (IsEditorMode) BoardEditor.IsTileInspectorOpen = true;
                StatusMessage = $"Kachel ausgewählt ({tile.Points} Punkte) – bereit zur Bearbeitung.";
                return;
            }
            Live.OpenQuestionTile(tile);
        }

        private void Undo()
        {
            if (IsEditorMode) { BoardEditor.EditorUndo(); return; }
            Live.LiveUndo();
        }

        public void OpenCommandPalette()
        {
            CommandPalette.RefreshAndReset();
            ActiveOverlayDrawer = StudioOverlayDrawer.CommandPalette;
        }

        private List<CommandPaletteItem> BuildCommandPaletteItems() => CommandPaletteCatalog.Build(this, Undo);

        private void ShowAboutDialog()
        {
            _dialogService.ShowMessage(
                $"QuizEngine {AppVersionText}\nEntwickelt von PanZuSama · Multi-Format Quiz-Show-Engine\n\n" +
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

        public void ToggleLanguage()
        {
            L10n.CurrentLanguage = L10n.CurrentLanguage == AppLanguage.German ? AppLanguage.English : AppLanguage.German;
            _userSettings.UiLanguage = L10n.LanguageCode;
            _settingsService.Save(_userSettings);
            ShowToast(L10n.IsEnglish ? "🌍 Language switched to English." : "🌍 Sprache auf Deutsch umgestellt.", ToastKind.Info);
        }

        private void OnLanguageChanged(AppLanguage lang)
        {
            DesignStudio.RefreshLocalizedLabels();
            BuzzerHub.RefreshLocalizedLabels();
            Updater.RefreshLocalizedLabels();
            Platform.RefreshLocalizedLabels();
            Design.RefreshLocalizedLabels();
            _messenger.Send(new LanguageChangedMessage(lang));
            if (IsQuizCheckDrawerOpen) BoardEditor.RefreshLocalizedLabels(forceRefreshQuizCheck: true);
            if (IsCommandPaletteOpen) CommandPalette.RefreshAndReset();
            OnPropertyChanged(nameof(UndoTooltip));
            OnPropertyChanged(nameof(RedoTooltip));
            StatusMessage = LocalizationService.T("Sprache auf Deutsch umgestellt.", "Language switched to English.");
        }

        internal void RequestSyncAll() => Live.RequestSyncAll();

        internal void SyncAll()
        {
            Live.SyncLiveAll();
            BoardEditor.SyncEditorAndMediaUi(syncStreamIfLive: false, invalidateCommands: false);
            _dispatcher.InvalidateCommands();
        }

        public void Dispose()
        {
            LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
            _messenger.UnregisterAll(this);
            Toasts.Dispose();
            try { _lifecycleCts.Cancel(); } catch (ObjectDisposedException) { /* shutdown */ }
            try { _lifecycleCts.Dispose(); } catch (ObjectDisposedException) { /* shutdown */ }
            FileIo.Dispose();
            BoardEditor.Dispose();
            Live.Dispose();
            _store.Dispose();
            BuzzerHub.Dispose();
            Platform.Dispose();
            _windowService.Dispose();
            _messenger.Reset();
            GC.SuppressFinalize(this);
        }
    }
}
