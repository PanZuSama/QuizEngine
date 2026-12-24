// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Services;

namespace QuizEngine.ViewModels
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Predicate<object?>? _canExecute;

        public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
        public void Execute(object? parameter) => _execute(parameter);
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }

    public sealed class VisualizerBarItem : ObservableObject
    {
        public const double MaxBarHeight = 162.0;
        private double _height = 12.0;

        public double Height
        {
            get => _height;
            set
            {
                if (Math.Abs(_height - value) < 0.35) return;
                _height = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ScaleY));
            }
        }

        // L5: GPU-freundlicher ScaleY-Faktor (0.06..1.0) für RenderTransform ohne Layout-Pass pro Audio-Frame
        public double ScaleY => Math.Clamp(_height / MaxBarHeight, 0.06, 1.0);
    }

    public class RankedTeamItem : ObservableObject
    {
        public int Rank { get; set; }
        public string RankLabel => LocalizationService.T($"{Rank}. Platz", $"#{Rank} Place");
        public string MedalHex { get; set; } = "#787878";
        public string TeamName { get; set; } = string.Empty;
        public string TeamColorHex { get; set; } = "#38BDF8";
        public int Score { get; set; }
        public string ScoreShortLabel => LocalizationService.T($"{Score} Pkt", $"{Score} pts");
        public string ScoreLongLabel => LocalizationService.T($"{Score} Punkte", $"{Score} Points");

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(RankLabel));
            OnPropertyChanged(nameof(ScoreShortLabel));
            OnPropertyChanged(nameof(ScoreLongLabel));
        }
    }

    public class StreamViewModel : ObservableObject
    {
        private string _quizTitle = string.Empty;
        private QuizFormat _format = QuizFormat.AudioVideo;
        private QuizDesignSettings _design = new();
        private GamePhase _phase = GamePhase.Setup;
        private Team? _currentTeam;
        private int _activeQuestionPoints;
        private int _activeQuestionPenalty;
        private string _activeCategoryTitle = string.Empty;
        private string _activeCategoryAccentHex = "#06B6D4";
        private bool _activeIsSpecialQuestion;
        private bool _activeIsDoublePoints;
        private bool _activeIsAllTeamsBuzzer;
        private bool _activeIsOneShotAudio;
        private string _activeSpecialNote = string.Empty;
        private string _activeQuestionPrompt = string.Empty;
        private string _activeQuestionImagePath = string.Empty;
        private double _activeImageBlurRadius;
        private double _activeImageZoom = 1.0;
        private double _activeImageOffsetX;
        private double _activeImageOffsetY;
        private bool _activeHasAudio;

        // Frage-Video (sichtbares Video in der Rate-Phase!)
        private string _activeQuestionVideoFilePath = string.Empty;
        private string _activeQuestionVideoKey = string.Empty;
        private string _questionVideoErrorText = string.Empty;
        private double _activeQuestionVideoVolume = 0.85;
        private bool _activeQuestionVideoMuted;
        private bool _isQuestionVideoPlaying;
        private bool _hasQuestionVideoStartedOnce;

        // Multiple Choice (inkl. TV-Einlogg-Highlight & Steal-Eliminierung)
        private bool _activeHasMultipleChoice;
        private string _activeOptionA = string.Empty;
        private string _activeOptionB = string.Empty;
        private string _activeOptionC = string.Empty;
        private string _activeOptionD = string.Empty;
        private int _activeCorrectOptionIndex = -1;
        private int _selectedMultipleChoiceIndex = -1;
        private bool _isOptionAEliminated;
        private bool _isOptionBEliminated;
        private bool _isOptionCEliminated;
        private bool _isOptionDEliminated;

        // Antwort-Timer
        private int _answerTimerTotalSeconds;
        private int _answerTimerRemainingSeconds;

        // Auflösung
        private string _revealAnswerTitle = string.Empty;
        private string _revealAnswerSubtitle = string.Empty;
        private string _revealVideoFilePath = string.Empty;
        private string _revealVideoErrorText = string.Empty;
        private string _revealImagePath = string.Empty;
        private string _activeRevealPlaybackKey = string.Empty;
        private double _revealVideoVolume = 0.85;
        private string _lastAnswerResultText = string.Empty;
        private bool? _lastAnswerWasCorrect;

        // Finale Podium
        private RankedTeamItem? _podiumFirst;
        private RankedTeamItem? _podiumSecond;
        private RankedTeamItem? _podiumThird;

        // Audio & Lobby States
        private bool _isAudioPlaying;
        private bool _isAudioTestRunning;
        private int _countdownSecondsRemaining;
        private bool _isRollingStartingTeam;
        private bool _hasRolledStartingTeam;
        private string _rolledTeamName = string.Empty;
        private string _rolledTeamColorHex = "#38BDF8";
        private string _progressText = "Bereit";
        private bool _isAlwaysOnTop;
        private bool _isBorderlessFullscreen;

        // Live Buzzer, Spoilerfreie Abstauber-Runde & Stream QR-Overlay
        private bool _hasActiveBuzzerWinner;
        private string _buzzerWinnerTeamName = string.Empty;
        private string _buzzerWinnerPlayerName = string.Empty;
        private string _buzzerWinnerColorHex = "#38BDF8";
        private bool _isStealRoundActive;
        private string _stealRoundSubtitle = string.Empty;
        private bool _showBuzzerQrOverlay;
        private string _buzzerJoinUrl = string.Empty;
        private BitmapImage? _buzzerQrBitmap;
        private int _connectedBuzzerPlayersCount;

        // U7: Stream-Extras (Pause/Intermission, Logo, Sponsor, Chroma-Key, Safe-Area)
        private bool _isIntermissionActive;
        private string _streamLogoPath = string.Empty;
        private string _streamSponsorText = string.Empty;

        // E2: Fragetyp-Plugin-Anzeige im Stream
        private string _activeQuestionKindBadge = string.Empty;
        private string _activeQuestionKindInstruction = string.Empty;
        private string _revealQuestionKindSummary = string.Empty;

        public event Action<string, double, double, double, bool>? QuestionVideoLoadPausedRequested;
        public event Action? QuestionVideoPlayRequested;
        public event Action? QuestionVideoPauseRequested;
        public event Action? QuestionVideoTogglePlayPauseRequested;
        public event Action? QuestionVideoReplayRequested;
        public event Action? QuestionVideoStopRequested;
        public event Action<double>? QuestionVideoVolumeChanged;
        public event Action<double>? QuestionVideoSeekRequested;
        public event Action<double, double>? QuestionVideoProgressReported;
        public event Action<bool>? QuestionVideoPlaybackStateChanged;
        public event Action? QuestionVideoPlaybackCompleted;

        public event Action<string, double, double>? RevealVideoRequested;
        public event Action? RevealVideoTogglePlayPauseRequested;
        public event Action? RevealVideoReplayRequested;
        public event Action? RevealVideoStopRequested;
        public event Action<double>? RevealVideoVolumeChanged;
        public event Action<double>? RevealVideoSeekRequested;
        public event Action<double, double>? RevealVideoProgressReported;
        public event Action<GamePhase>? PhaseChanged;
        public event Action<string, int>? ScoreDeltaNotified; // TeamName, Delta

        public string QuizTitle
        {
            get => _quizTitle;
            private set { if (_quizTitle != value) { _quizTitle = value; OnPropertyChanged(); } }
        }

        public QuizFormat Format
        {
            get => _format;
            private set
            {
                if (_format == value) return;
                _format = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LobbySubtitle));
                OnPropertyChanged(nameof(LobbyBadgeText));
            }
        }

        public QuizDesignSettings Design
        {
            get => _design;
            private set { if (!ReferenceEquals(_design, value)) { _design = value; OnPropertyChanged(); } }
        }

        public string LobbyBadgeText => QuizFormatRegistry.Get(Format).LobbyBadgeText;
        public string LobbySubtitle => QuizFormatRegistry.Get(Format).LobbySubtitle;

        public GamePhase Phase
        {
            get => _phase;
            private set
            {
                bool changed = _phase != value;
                _phase = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSetupPhase));
                OnPropertyChanged(nameof(IsBoardPhase));
                OnPropertyChanged(nameof(IsQuestionPhase));
                OnPropertyChanged(nameof(IsRevealPhase));
                OnPropertyChanged(nameof(IsFinishedPhase));
                if (changed) PhaseChanged?.Invoke(_phase);
            }
        }

        public bool IsSetupPhase => Phase == GamePhase.Setup;
        public bool IsBoardPhase => Phase == GamePhase.Board;
        public bool IsQuestionPhase => Phase == GamePhase.Question;
        public bool IsRevealPhase => Phase == GamePhase.Reveal;
        public bool IsFinishedPhase => Phase == GamePhase.Finished;

        public ObservableCollection<QuizCategory> Categories { get; } = new();
        public ObservableCollection<Team> Teams { get; } = new();
        public ObservableCollection<RankedTeamItem> Ranking { get; } = new();
        public ObservableCollection<RankedTeamItem> RemainingRanking { get; } = new();
        public ObservableCollection<VisualizerBarItem> VisualizerBars { get; } = new();

        public RankedTeamItem? PodiumFirst { get => _podiumFirst; private set { _podiumFirst = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasPodium)); } }
        public RankedTeamItem? PodiumSecond { get => _podiumSecond; private set { _podiumSecond = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSecondPlace)); } }
        public RankedTeamItem? PodiumThird { get => _podiumThird; private set { _podiumThird = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasThirdPlace)); } }
        public bool HasPodium => PodiumFirst != null;
        public bool HasSecondPlace => PodiumSecond != null;
        public bool HasThirdPlace => PodiumThird != null;
        public bool HasRemainingRanking => RemainingRanking.Count > 0;

        public Team? CurrentTeam
        {
            get => _currentTeam;
            private set
            {
                if (!ReferenceEquals(_currentTeam, value))
                {
                    _currentTeam = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CurrentTeamNameOrPending));
                }
            }
        }

        public string CurrentTeamNameOrPending => CurrentTeam?.Name ?? LocalizationService.T("Wird ausgelost...", "Rolling...");

        public int ActiveQuestionPoints
        {
            get => _activeQuestionPoints;
            private set
            {
                if (_activeQuestionPoints == value) return;
                _activeQuestionPoints = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveQuestionPointsBadge));
                OnPropertyChanged(nameof(ActiveQuestionPointsShortParen));
                OnPropertyChanged(nameof(ActiveQuestionPointsLongParen));
            }
        }

        public int ActiveQuestionPenalty
        {
            get => _activeQuestionPenalty;
            private set
            {
                if (_activeQuestionPenalty == value) return;
                _activeQuestionPenalty = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActivePenalty));
                OnPropertyChanged(nameof(ActiveQuestionPenaltyBadge));
            }
        }

        public bool HasActivePenalty => ActiveQuestionPenalty > 0;
        public string ActiveQuestionPenaltyBadge => LocalizationService.T(
            $"⚡ Risiko: -{ActiveQuestionPenalty} bei Falsch",
            $"⚡ Risk: -{ActiveQuestionPenalty} if wrong");
        public string ActiveQuestionPointsBadge => LocalizationService.T(
            $"{ActiveQuestionPoints} PUNKTE",
            $"{ActiveQuestionPoints} POINTS");
        public string ActiveQuestionPointsShortParen => LocalizationService.T(
            $" ({ActiveQuestionPoints} Pkt)",
            $" ({ActiveQuestionPoints} pts)");
        public string ActiveQuestionPointsLongParen => LocalizationService.T(
            $" ({ActiveQuestionPoints} Punkte)",
            $" ({ActiveQuestionPoints} Points)");

        public string ActiveCategoryTitle { get => _activeCategoryTitle; private set { if (_activeCategoryTitle != value) { _activeCategoryTitle = value; OnPropertyChanged(); } } }
        public string ActiveCategoryAccentHex { get => _activeCategoryAccentHex; private set { if (_activeCategoryAccentHex != value) { _activeCategoryAccentHex = value; OnPropertyChanged(); } } }
        public bool ActiveIsSpecialQuestion { get => _activeIsSpecialQuestion; private set { _activeIsSpecialQuestion = value; OnPropertyChanged(); } }
        public bool ActiveIsDoublePoints { get => _activeIsDoublePoints; private set { _activeIsDoublePoints = value; OnPropertyChanged(); } }
        public bool ActiveIsAllTeamsBuzzer { get => _activeIsAllTeamsBuzzer; private set { _activeIsAllTeamsBuzzer = value; OnPropertyChanged(); } }
        public bool ActiveIsOneShotAudio { get => _activeIsOneShotAudio; private set { _activeIsOneShotAudio = value; OnPropertyChanged(); } }
        public string ActiveSpecialNote { get => _activeSpecialNote; private set { _activeSpecialNote = value; OnPropertyChanged(); } }

        public string ActiveQuestionPrompt
        {
            get => _activeQuestionPrompt;
            private set
            {
                if (_activeQuestionPrompt == value) return;
                _activeQuestionPrompt = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveQuestionPrompt));
                NotifyQuestionViewLayoutChanged();
            }
        }
        public bool HasActiveQuestionPrompt => !string.IsNullOrWhiteSpace(ActiveQuestionPrompt);

        public string ActiveQuestionImagePath
        {
            get => _activeQuestionImagePath;
            private set
            {
                if (_activeQuestionImagePath == value) return;
                _activeQuestionImagePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveQuestionImage));
                NotifyQuestionViewLayoutChanged();
            }
        }
        public bool HasActiveQuestionImage => !string.IsNullOrWhiteSpace(ActiveQuestionImagePath);

        public string ActiveQuestionVideoFilePath
        {
            get => _activeQuestionVideoFilePath;
            private set
            {
                if (_activeQuestionVideoFilePath == value) return;
                _activeQuestionVideoFilePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveQuestionVideo));
                OnPropertyChanged(nameof(AudioStatusHint));
                NotifyQuestionViewLayoutChanged();
            }
        }
        public bool HasActiveQuestionVideo => !string.IsNullOrWhiteSpace(ActiveQuestionVideoFilePath);
        public double ActiveQuestionVideoStartSeconds { get; private set; }
        public double ActiveQuestionVideoEndSeconds { get; private set; }
        public double ActiveQuestionVideoVolume => _activeQuestionVideoVolume;

        public bool ActiveQuestionVideoMuted
        {
            get => _activeQuestionVideoMuted;
            private set { if (_activeQuestionVideoMuted != value) { _activeQuestionVideoMuted = value; OnPropertyChanged(); OnPropertyChanged(nameof(AudioStatusHint)); } }
        }

        public bool IsQuestionVideoPlaying
        {
            get => _isQuestionVideoPlaying;
            private set
            {
                if (_isQuestionVideoPlaying == value) return;
                _isQuestionVideoPlaying = value;
                if (value) HasQuestionVideoStartedOnce = true;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowQuestionVideoCurtain));
                OnPropertyChanged(nameof(AudioStatusHint));
                QuestionVideoPlaybackStateChanged?.Invoke(value);
            }
        }

        public bool HasQuestionVideoStartedOnce
        {
            get => _hasQuestionVideoStartedOnce;
            private set
            {
                if (_hasQuestionVideoStartedOnce == value) return;
                _hasQuestionVideoStartedOnce = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowQuestionVideoCurtain));
            }
        }

        public bool ShowQuestionVideoCurtain => HasActiveQuestionVideo && !HasQuestionVideoStartedOnce && !IsQuestionVideoPlaying;

        public string QuestionVideoErrorText
        {
            get => _questionVideoErrorText;
            private set { _questionVideoErrorText = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasQuestionVideoError)); }
        }
        public bool HasQuestionVideoError => !string.IsNullOrWhiteSpace(QuestionVideoErrorText);

        public double ActiveImageBlurRadius
        {
            get => _activeImageBlurRadius;
            set { _activeImageBlurRadius = Math.Clamp(value, 0.0, 45.0); OnPropertyChanged(); OnPropertyChanged(nameof(LiveImageStatusText)); }
        }

        public double ActiveImageZoom
        {
            get => _activeImageZoom;
            set { _activeImageZoom = Math.Clamp(value, 1.0, 3.5); OnPropertyChanged(); OnPropertyChanged(nameof(LiveImageStatusText)); }
        }

        public double ActiveImageOffsetX { get => _activeImageOffsetX; set { _activeImageOffsetX = Math.Clamp(value, -1.0, 1.0); OnPropertyChanged(); } }
        public double ActiveImageOffsetY { get => _activeImageOffsetY; set { _activeImageOffsetY = Math.Clamp(value, -1.0, 1.0); OnPropertyChanged(); } }

        public string LiveImageStatusText => $"Blur: {ActiveImageBlurRadius:0}  ·  Zoom: {(int)Math.Round(ActiveImageZoom * 100)}%";

        public bool ActiveHasAudio
        {
            get => _activeHasAudio;
            private set
            {
                if (_activeHasAudio == value) return;
                _activeHasAudio = value;
                OnPropertyChanged();
                NotifyQuestionViewLayoutChanged();
            }
        }

        public bool ShowQuestionImageView => HasActiveQuestionImage && !HasActiveQuestionVideo;
        public bool ShowLargeAudioVisualizer => !HasActiveQuestionVideo && !HasActiveQuestionImage && !HasActiveQuestionPrompt && !ActiveHasMultipleChoice && !HasActiveQuestionKindInstruction;
        public bool ShowCompactAudioVisualizer => !HasActiveQuestionVideo && (HasActiveQuestionImage || HasActiveQuestionPrompt || ActiveHasMultipleChoice || HasActiveQuestionKindInstruction) && ActiveHasAudio;
        public bool ShowTextOrMcOnlyView => !HasActiveQuestionVideo && !HasActiveQuestionImage && !ShowLargeAudioVisualizer;

        // E2: Fragetyp-Plugin Eigenschaften
        public string ActiveQuestionKindBadge
        {
            get => _activeQuestionKindBadge;
            private set
            {
                if (_activeQuestionKindBadge == value) return;
                _activeQuestionKindBadge = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveQuestionKindBadge));
            }
        }
        public bool HasActiveQuestionKindBadge => !string.IsNullOrWhiteSpace(ActiveQuestionKindBadge);

        public string ActiveQuestionKindInstruction
        {
            get => _activeQuestionKindInstruction;
            private set
            {
                if (_activeQuestionKindInstruction == value) return;
                _activeQuestionKindInstruction = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveQuestionKindInstruction));
                NotifyQuestionViewLayoutChanged();
            }
        }
        public bool HasActiveQuestionKindInstruction => !string.IsNullOrWhiteSpace(ActiveQuestionKindInstruction);

        public string RevealQuestionKindSummary
        {
            get => _revealQuestionKindSummary;
            private set
            {
                if (_revealQuestionKindSummary == value) return;
                _revealQuestionKindSummary = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasRevealQuestionKindSummary));
            }
        }
        public bool HasRevealQuestionKindSummary => !string.IsNullOrWhiteSpace(RevealQuestionKindSummary);

        // U7: Stream-Extras (Pause/Intermission, Logo/Sponsor-Overlay, OBS Chroma-Key, Safe-Area)
        public bool IsIntermissionActive
        {
            get => _isIntermissionActive;
            set { if (_isIntermissionActive != value) { _isIntermissionActive = value; OnPropertyChanged(); } }
        }

        public string IntermissionHeadline =>
            string.Equals(Design.IntermissionHeadline, "GLEICH GEHT'S WEITER", StringComparison.Ordinal)
                ? LocalizationService.T("GLEICH GEHT'S WEITER", "WE'LL BE RIGHT BACK")
                : Design.IntermissionHeadline;
        public string IntermissionSubtitle =>
            string.Equals(Design.IntermissionSubtitle, "Kurze Show-Pause – schnappt euch ein Getränk!", StringComparison.Ordinal)
                ? LocalizationService.T("Kurze Show-Pause – schnappt euch ein Getränk!", "Short show break – grab a drink!")
                : Design.IntermissionSubtitle;
        public bool UseChromaKeyBackground => Design.UseChromaKeyBackground;
        public bool ShowSafeAreaGuides => Design.ShowSafeAreaGuides;

        public string StreamLogoPath
        {
            get => _streamLogoPath;
            private set
            {
                if (_streamLogoPath == value) return;
                _streamLogoPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasStreamLogo));
                OnPropertyChanged(nameof(HasStreamBrandOverlay));
            }
        }
        public bool HasStreamLogo => !string.IsNullOrWhiteSpace(StreamLogoPath);

        public string StreamSponsorText
        {
            get => _streamSponsorText;
            private set
            {
                if (_streamSponsorText == value) return;
                _streamSponsorText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasStreamSponsor));
                OnPropertyChanged(nameof(HasStreamBrandOverlay));
            }
        }
        public bool HasStreamSponsor => !string.IsNullOrWhiteSpace(StreamSponsorText);
        public bool HasStreamBrandOverlay => HasStreamLogo || HasStreamSponsor;

        public void RefreshStreamExtras()
        {
            StreamLogoPath = (Design.HasStreamLogo && MediaIndex.Exists(Design.StreamLogoPath))
                ? Design.StreamLogoPath
                : string.Empty;
            StreamSponsorText = Design.StreamSponsorText.Trim();
            OnPropertyChanged(nameof(UseChromaKeyBackground));
            OnPropertyChanged(nameof(ShowSafeAreaGuides));
            OnPropertyChanged(nameof(IntermissionHeadline));
            OnPropertyChanged(nameof(IntermissionSubtitle));
            OnPropertyChanged(nameof(HasStreamBrandOverlay));
        }

        private void NotifyQuestionViewLayoutChanged()
        {
            OnPropertyChanged(nameof(ShowQuestionImageView));
            OnPropertyChanged(nameof(ShowLargeAudioVisualizer));
            OnPropertyChanged(nameof(ShowCompactAudioVisualizer));
            OnPropertyChanged(nameof(ShowTextOrMcOnlyView));
        }

        // Multiple Choice
        public bool ActiveHasMultipleChoice
        {
            get => _activeHasMultipleChoice;
            private set
            {
                if (_activeHasMultipleChoice == value) return;
                _activeHasMultipleChoice = value;
                OnPropertyChanged();
                NotifyQuestionViewLayoutChanged();
            }
        }
        public string ActiveOptionA { get => _activeOptionA; private set { if (_activeOptionA != value) { _activeOptionA = value; OnPropertyChanged(); } } }
        public string ActiveOptionB { get => _activeOptionB; private set { if (_activeOptionB != value) { _activeOptionB = value; OnPropertyChanged(); } } }
        public string ActiveOptionC { get => _activeOptionC; private set { if (_activeOptionC != value) { _activeOptionC = value; OnPropertyChanged(); } } }
        public string ActiveOptionD { get => _activeOptionD; private set { if (_activeOptionD != value) { _activeOptionD = value; OnPropertyChanged(); } } }
        public int ActiveCorrectOptionIndex { get => _activeCorrectOptionIndex; private set { if (_activeCorrectOptionIndex != value) { _activeCorrectOptionIndex = value; OnPropertyChanged(); } } }

        // Antwort-Timer
        public int AnswerTimerTotalSeconds
        {
            get => _answerTimerTotalSeconds;
            set
            {
                _answerTimerTotalSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAnswerTimerVisible));
                OnPropertyChanged(nameof(AnswerTimerProgressPercent));
            }
        }

        public int AnswerTimerRemainingSeconds
        {
            get => _answerTimerRemainingSeconds;
            set
            {
                _answerTimerRemainingSeconds = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAnswerTimerVisible));
                OnPropertyChanged(nameof(IsAnswerTimerCritical));
                OnPropertyChanged(nameof(AnswerTimerProgressPercent));
                OnPropertyChanged(nameof(AnswerTimerFormatted));
            }
        }

        public bool IsAnswerTimerVisible => AnswerTimerTotalSeconds > 0 && IsQuestionPhase;
        public bool IsAnswerTimerCritical => IsAnswerTimerVisible && AnswerTimerRemainingSeconds <= 5;
        public double AnswerTimerProgressPercent => AnswerTimerTotalSeconds > 0
            ? Math.Clamp((double)AnswerTimerRemainingSeconds / AnswerTimerTotalSeconds * 100.0, 0.0, 100.0)
            : 0.0;
        public string AnswerTimerFormatted => $"{AnswerTimerRemainingSeconds:00}s";

        public void ReduceLiveImageBlur(double step = 7.0) => ActiveImageBlurRadius = Math.Max(0.0, ActiveImageBlurRadius - step);
        public void ReduceLiveImageZoom(double step = 0.45)
        {
            double next = Math.Max(1.0, ActiveImageZoom - step);
            ActiveImageZoom = next;
            if (next <= 1.05) { ActiveImageOffsetX = 0; ActiveImageOffsetY = 0; }
        }

        // Frage-Video Steuerung
        public void PrepareQuestionVideoPaused(string tileId, string filePath, double startSeconds, double endSeconds, double volume, bool muted)
        {
            double start = Math.Max(0, startSeconds);
            double end = endSeconds > start ? endSeconds : 0;
            string key = $"{tileId}|{filePath}|{start:0.###}|{end:0.###}|{(muted ? 1 : 0)}";

            ActiveQuestionVideoStartSeconds = start;
            ActiveQuestionVideoEndSeconds = end;
            _activeQuestionVideoVolume = Math.Clamp(volume, 0.0, 1.0);
            ActiveQuestionVideoMuted = muted;
            ActiveQuestionVideoFilePath = filePath;

            if (!string.Equals(_activeQuestionVideoKey, key, StringComparison.Ordinal))
            {
                ClearQuestionVideoError();
                HasQuestionVideoStartedOnce = false;
                IsQuestionVideoPlaying = false;
                _activeQuestionVideoKey = key;
                QuestionVideoLoadPausedRequested?.Invoke(filePath, start, end, _activeQuestionVideoVolume, muted);
            }
        }

        public void PlayQuestionVideo()
        {
            if (!HasActiveQuestionVideo) return;
            HasQuestionVideoStartedOnce = true;
            QuestionVideoPlayRequested?.Invoke();
        }

        public void PauseQuestionVideo()
        {
            if (!HasActiveQuestionVideo) return;
            QuestionVideoPauseRequested?.Invoke();
        }

        public void ToggleQuestionVideoPlayPause()
        {
            if (!HasActiveQuestionVideo) return;
            HasQuestionVideoStartedOnce = true;
            QuestionVideoTogglePlayPauseRequested?.Invoke();
        }

        public void ReplayQuestionVideo()
        {
            if (!HasActiveQuestionVideo) return;
            HasQuestionVideoStartedOnce = true;
            QuestionVideoReplayRequested?.Invoke();
        }

        public void StopQuestionVideoPlayback() => QuestionVideoStopRequested?.Invoke();
        public void SeekQuestionVideo(double seconds) => QuestionVideoSeekRequested?.Invoke(seconds);
        public void ReportQuestionVideoProgress(double pos, double dur) => QuestionVideoProgressReported?.Invoke(pos, dur);
        public void ReportQuestionVideoPlayingState(bool isPlaying) => IsQuestionVideoPlaying = isPlaying;
        public void ReportQuestionVideoCompleted() => QuestionVideoPlaybackCompleted?.Invoke();
        public void ReportQuestionVideoError(string message) => QuestionVideoErrorText = message;
        public void ClearQuestionVideoError() => QuestionVideoErrorText = string.Empty;

        public void SetQuestionVideoVolume(double volume)
        {
            _activeQuestionVideoVolume = Math.Clamp(volume, 0.0, 1.0);
            QuestionVideoVolumeChanged?.Invoke(_activeQuestionVideoVolume);
        }

        // Auflösung
        public string RevealAnswerTitle { get => _revealAnswerTitle; private set { if (_revealAnswerTitle != value) { _revealAnswerTitle = value; OnPropertyChanged(); } } }
        public string RevealAnswerSubtitle { get => _revealAnswerSubtitle; private set { if (_revealAnswerSubtitle != value) { _revealAnswerSubtitle = value; OnPropertyChanged(); } } }
        public string RevealVideoFilePath
        {
            get => _revealVideoFilePath;
            private set
            {
                if (_revealVideoFilePath == value) return;
                _revealVideoFilePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasRevealVideo));
                OnPropertyChanged(nameof(HasRevealVideoVisual));
                OnPropertyChanged(nameof(HasRevealAudio));
                OnPropertyChanged(nameof(HasRevealImage));
                OnPropertyChanged(nameof(HasTextOnlyReveal));
                OnPropertyChanged(nameof(RevealBadgeText));
            }
        }
        public bool HasRevealVideoVisual => !string.IsNullOrWhiteSpace(RevealVideoFilePath) && QuestionTile.IsVideoExtension(RevealVideoFilePath);
        public bool HasRevealVideo => HasRevealVideoVisual;
        public bool HasRevealAudio => !string.IsNullOrWhiteSpace(RevealVideoFilePath) && !QuestionTile.IsVideoExtension(RevealVideoFilePath);
        public string RevealBadgeText => HasRevealAudio
            ? LocalizationService.T("🎵 AUDIO-AUFLÖSUNG  ·  ", "🎵 AUDIO REVEAL  ·  ")
            : LocalizationService.T("✦  AUFLÖSUNG  ·  ", "✦  REVEAL  ·  ");

        public string RevealVideoErrorText
        {
            get => _revealVideoErrorText;
            private set { _revealVideoErrorText = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasRevealVideoError)); }
        }
        public bool HasRevealVideoError => !string.IsNullOrWhiteSpace(RevealVideoErrorText);

        public string RevealImagePath
        {
            get => _revealImagePath;
            private set
            {
                if (_revealImagePath == value) return;
                _revealImagePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasRevealImage));
                OnPropertyChanged(nameof(HasTextOnlyReveal));
            }
        }
        public bool HasRevealImage => !HasRevealVideoVisual && !string.IsNullOrWhiteSpace(RevealImagePath);
        public bool HasTextOnlyReveal => !HasRevealVideoVisual && !HasRevealImage;

        public double RevealVideoStartSeconds { get; private set; }
        public double RevealVideoEndSeconds { get; private set; }
        public double RevealVideoVolume => _revealVideoVolume;

        public void ToggleRevealVideoPlayPause() => RevealVideoTogglePlayPauseRequested?.Invoke();
        public void ReplayRevealVideo() => RevealVideoReplayRequested?.Invoke();
        public void StopRevealVideoPlayback() => RevealVideoStopRequested?.Invoke();
        public void SeekRevealVideo(double seconds) => RevealVideoSeekRequested?.Invoke(seconds);
        public void ReportRevealVideoProgress(double pos, double dur) => RevealVideoProgressReported?.Invoke(pos, dur);
        public void ReportRevealVideoError(string message) => RevealVideoErrorText = message;
        public void ClearRevealVideoError() => RevealVideoErrorText = string.Empty;

        public void SetRevealVideoVolume(double volume)
        {
            _revealVideoVolume = Math.Clamp(volume, 0.0, 1.0);
            RevealVideoVolumeChanged?.Invoke(_revealVideoVolume);
        }

        public void NotifyScoreDelta(string teamName, int delta)
        {
            if (delta == 0) return;
            ScoreDeltaNotified?.Invoke(teamName, delta);
        }

        public string LastAnswerResultText
        {
            get => _lastAnswerResultText;
            private set { _lastAnswerResultText = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasLastAnswerResult)); }
        }
        public bool HasLastAnswerResult => !string.IsNullOrWhiteSpace(LastAnswerResultText);
        public bool? LastAnswerWasCorrect { get => _lastAnswerWasCorrect; private set { _lastAnswerWasCorrect = value; OnPropertyChanged(); } }

        public bool IsAudioPlaying { get => _isAudioPlaying; set { _isAudioPlaying = value; OnPropertyChanged(); OnPropertyChanged(nameof(AudioStatusHint)); } }
        public bool IsAudioTestRunning { get => _isAudioTestRunning; set { if (_isAudioTestRunning != value) { _isAudioTestRunning = value; OnPropertyChanged(); } } }

        public bool IsRollingStartingTeam
        {
            get => _isRollingStartingTeam;
            private set { _isRollingStartingTeam = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowTeamRollBanner)); OnPropertyChanged(nameof(TeamRollHeadline)); }
        }

        public bool HasRolledStartingTeam
        {
            get => _hasRolledStartingTeam;
            private set { _hasRolledStartingTeam = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShowTeamRollBanner)); OnPropertyChanged(nameof(TeamRollHeadline)); }
        }

        public bool ShowTeamRollBanner => IsRollingStartingTeam || HasRolledStartingTeam;
        public string TeamRollHeadline => IsRollingStartingTeam
            ? LocalizationService.T("🎲 START-TEAM WIRD AUSGEWÜRFELT...", "🎲 ROLLING STARTING TEAM...")
            : LocalizationService.T("🎲 AUSGELOST – ES BEGINNT:", "🎲 SELECTED – STARTING FIRST:");
        public string RolledTeamName { get => _rolledTeamName; private set { _rolledTeamName = value; OnPropertyChanged(); } }
        public string RolledTeamColorHex { get => _rolledTeamColorHex; private set { _rolledTeamColorHex = value; OnPropertyChanged(); } }

        public void SetTeamRollState(bool isRolling, bool isRolled, Team? highlightedTeam)
        {
            IsRollingStartingTeam = isRolling;
            HasRolledStartingTeam = isRolled;
            RolledTeamName = highlightedTeam?.Name ?? string.Empty;
            RolledTeamColorHex = string.IsNullOrWhiteSpace(highlightedTeam?.ColorHex) ? "#38BDF8" : highlightedTeam.ColorHex;
            CurrentTeam = highlightedTeam;
        }

        public void ClearTeamRollState()
        {
            IsRollingStartingTeam = false;
            HasRolledStartingTeam = false;
            RolledTeamName = string.Empty;
            RolledTeamColorHex = "#38BDF8";
        }

        public int CountdownSecondsRemaining
        {
            get => _countdownSecondsRemaining;
            set
            {
                if (_countdownSecondsRemaining == value) return;
                _countdownSecondsRemaining = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAudioCountdownActive));
                OnPropertyChanged(nameof(AudioStatusHint));
            }
        }

        public bool IsAudioCountdownActive => CountdownSecondsRemaining > 0;

        public string AudioStatusHint
        {
            get
            {
                if (HasActiveQuestionVideo)
                {
                    if (IsAudioCountdownActive)
                        return LocalizationService.T(
                            $"Video startet in {CountdownSecondsRemaining} Sek. – Augen auf!",
                            $"Video starts in {CountdownSecondsRemaining}s – eyes on the screen!");
                    if (IsQuestionVideoPlaying)
                        return ActiveQuestionVideoMuted
                            ? LocalizationService.T("Stummer Video-Clip läuft – genau hinschauen...", "Muted video clip playing – watch closely...")
                            : LocalizationService.T("Video-Clip läuft – schaut & hört genau hin...", "Video clip playing – watch & listen closely...");
                    return LocalizationService.T("Bereit – Video startet auf Signal der Regie...", "Ready – video starts on host signal...");
                }

                return IsAudioCountdownActive
                    ? LocalizationService.T(
                        $"Hörprobe startet in {CountdownSecondsRemaining} Sek. – spitzt die Ohren!",
                        $"Audio starts in {CountdownSecondsRemaining}s – listen closely!")
                    : (IsAudioPlaying
                        ? LocalizationService.T("Hörprobe läuft – hört genau hin...", "Audio playing – listen closely...")
                        : LocalizationService.T("Bereit – Audio startet auf Signal der Regie...", "Ready – audio starts on host signal..."));
            }
        }

        public string ProgressText { get => _progressText; private set { if (_progressText != value) { _progressText = value; OnPropertyChanged(); } } }
        public bool IsAlwaysOnTop { get => _isAlwaysOnTop; set { if (_isAlwaysOnTop != value) { _isAlwaysOnTop = value; OnPropertyChanged(); } } }
        public bool IsBorderlessFullscreen { get => _isBorderlessFullscreen; set { if (_isBorderlessFullscreen != value) { _isBorderlessFullscreen = value; OnPropertyChanged(); } } }

        public StreamViewModel()
        {
            for (int i = 0; i < AudioEngine.SpectrumBandCount; i++)
            {
                VisualizerBars.Add(new VisualizerBarItem { Height = 14.0 });
            }
        }

        public void SetLastAnswerResult(bool isCorrect, string teamName, int pointsDelta, bool isSteal = false)
        {
            LastAnswerWasCorrect = isCorrect;
            if (isSteal)
            {
                LastAnswerResultText = LocalizationService.T(
                    $"⚡ STEAL! {teamName} schnappt sich +{pointsDelta} Punkte!",
                    $"⚡ STEAL! {teamName} steals +{pointsDelta} points!");
            }
            else if (isCorrect)
            {
                LastAnswerResultText = LocalizationService.T(
                    $"✔ RICHTIG · {teamName} (+{pointsDelta} Punkte)",
                    $"✔ CORRECT · {teamName} (+{pointsDelta} pts)");
            }
            else if (pointsDelta < 0)
            {
                LastAnswerResultText = LocalizationService.T(
                    $"✖ FALSCH · {teamName} ({pointsDelta} Punkte)",
                    $"✖ WRONG · {teamName} ({pointsDelta} pts)");
            }
            else
            {
                LastAnswerResultText = LocalizationService.T(
                    $"✖ FALSCH · {teamName} (kein Punktabzug)",
                    $"✖ WRONG · {teamName} (no penalty)");
            }
        }

        public void ClearLastAnswerResult()
        {
            LastAnswerWasCorrect = null;
            LastAnswerResultText = string.Empty;
        }

        // ===== LIVE BUZZER, SPOILERFREIER STEAL & QR-OVERLAY =====
        public bool HasActiveBuzzerWinner
        {
            get => _hasActiveBuzzerWinner;
            private set { if (_hasActiveBuzzerWinner != value) { _hasActiveBuzzerWinner = value; OnPropertyChanged(); OnPropertyChanged(nameof(BuzzerWinnerBannerTitle)); } }
        }

        public string BuzzerWinnerTeamName
        {
            get => _buzzerWinnerTeamName;
            private set { if (_buzzerWinnerTeamName != value) { _buzzerWinnerTeamName = value; OnPropertyChanged(); OnPropertyChanged(nameof(BuzzerWinnerBannerTitle)); } }
        }

        public string BuzzerWinnerPlayerName
        {
            get => _buzzerWinnerPlayerName;
            private set { if (_buzzerWinnerPlayerName != value) { _buzzerWinnerPlayerName = value; OnPropertyChanged(); OnPropertyChanged(nameof(BuzzerWinnerBannerTitle)); OnPropertyChanged(nameof(HasBuzzerWinnerPlayerName)); } }
        }

        public bool HasBuzzerWinnerPlayerName => !string.IsNullOrWhiteSpace(BuzzerWinnerPlayerName);

        public string BuzzerWinnerColorHex
        {
            get => _buzzerWinnerColorHex;
            private set { if (_buzzerWinnerColorHex != value) { _buzzerWinnerColorHex = value; OnPropertyChanged(); } }
        }

        public string BuzzerWinnerBannerTitle => HasBuzzerWinnerPlayerName
            ? LocalizationService.T(
                $"⚡ {BuzzerWinnerTeamName.ToUpperInvariant()} HAT GEBUZZERT! ({BuzzerWinnerPlayerName})",
                $"⚡ {BuzzerWinnerTeamName.ToUpperInvariant()} BUZZED IN! ({BuzzerWinnerPlayerName})")
            : LocalizationService.T(
                $"⚡ {BuzzerWinnerTeamName.ToUpperInvariant()} HAT GEBUZZERT!",
                $"⚡ {BuzzerWinnerTeamName.ToUpperInvariant()} BUZZED IN!");

        public bool IsStealRoundActive
        {
            get => _isStealRoundActive;
            private set { if (_isStealRoundActive != value) { _isStealRoundActive = value; OnPropertyChanged(); } }
        }

        public string StealRoundSubtitle
        {
            get => _stealRoundSubtitle;
            private set { if (_stealRoundSubtitle != value) { _stealRoundSubtitle = value; OnPropertyChanged(); } }
        }

        public bool ShowBuzzerQrOverlay
        {
            get => _showBuzzerQrOverlay;
            set { if (_showBuzzerQrOverlay != value) { _showBuzzerQrOverlay = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsBuzzerQrVisibleInStream)); } }
        }

        public string BuzzerJoinUrl
        {
            get => _buzzerJoinUrl;
            set { if (_buzzerJoinUrl != value) { _buzzerJoinUrl = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsBuzzerQrVisibleInStream)); } }
        }

        public BitmapImage? BuzzerQrBitmap
        {
            get => _buzzerQrBitmap;
            set { if (!ReferenceEquals(_buzzerQrBitmap, value)) { _buzzerQrBitmap = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsBuzzerQrVisibleInStream)); } }
        }

        public int ConnectedBuzzerPlayersCount
        {
            get => _connectedBuzzerPlayersCount;
            set { if (_connectedBuzzerPlayersCount != value) { _connectedBuzzerPlayersCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(ConnectedBuzzerPlayersBadge)); } }
        }

        public string ConnectedBuzzerPlayersBadge => ConnectedBuzzerPlayersCount == 1
            ? LocalizationService.T("🟢 1 Buzzer verbunden", "🟢 1 buzzer connected")
            : LocalizationService.T($"🟢 {ConnectedBuzzerPlayersCount} Buzzer verbunden", $"🟢 {ConnectedBuzzerPlayersCount} buzzers connected");

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(LobbyBadgeText));
            OnPropertyChanged(nameof(LobbySubtitle));
            OnPropertyChanged(nameof(CurrentTeamNameOrPending));
            OnPropertyChanged(nameof(ActiveQuestionPenaltyBadge));
            OnPropertyChanged(nameof(ActiveQuestionPointsBadge));
            OnPropertyChanged(nameof(ActiveQuestionPointsShortParen));
            OnPropertyChanged(nameof(ActiveQuestionPointsLongParen));
            OnPropertyChanged(nameof(RevealBadgeText));
            OnPropertyChanged(nameof(TeamRollHeadline));
            OnPropertyChanged(nameof(AudioStatusHint));
            OnPropertyChanged(nameof(BuzzerWinnerBannerTitle));
            OnPropertyChanged(nameof(ConnectedBuzzerPlayersBadge));
            OnPropertyChanged(nameof(IntermissionHeadline));
            OnPropertyChanged(nameof(IntermissionSubtitle));
            foreach (var item in Ranking) item.RefreshLocalizedLabels();
            foreach (var team in Teams) team.RefreshLocalizedLabels();
        }

        public bool IsBuzzerQrVisibleInStream =>
            ShowBuzzerQrOverlay && !string.IsNullOrWhiteSpace(BuzzerJoinUrl) && BuzzerQrBitmap != null;

        public void SetBuzzerWinner(string teamName, string colorHex, string playerName = "")
        {
            BuzzerWinnerTeamName = teamName;
            BuzzerWinnerColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#38BDF8" : colorHex;
            BuzzerWinnerPlayerName = playerName?.Trim() ?? string.Empty;
            HasActiveBuzzerWinner = true;
        }

        public void ClearBuzzerWinner()
        {
            HasActiveBuzzerWinner = false;
            BuzzerWinnerTeamName = string.Empty;
            BuzzerWinnerPlayerName = string.Empty;
        }

        public void SetStealRoundState(bool active, string subtitle = "")
        {
            IsStealRoundActive = active;
            StealRoundSubtitle = subtitle;
        }

        public void ClearStealAndBuzzerOverlays()
        {
            ClearBuzzerWinner();
            SetStealRoundState(false, string.Empty);
        }

        // ===== MULTIPLE-CHOICE LIVE-HIGHLIGHT & ELIMINIERUNG =====
        public int SelectedMultipleChoiceIndex
        {
            get => _selectedMultipleChoiceIndex;
            private set { if (_selectedMultipleChoiceIndex != value) { _selectedMultipleChoiceIndex = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSelectedMultipleChoice)); } }
        }

        public bool HasSelectedMultipleChoice => SelectedMultipleChoiceIndex >= 0;

        public bool IsOptionAEliminated { get => _isOptionAEliminated; private set { if (_isOptionAEliminated != value) { _isOptionAEliminated = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsOptionAAvailable)); } } }
        public bool IsOptionBEliminated { get => _isOptionBEliminated; private set { if (_isOptionBEliminated != value) { _isOptionBEliminated = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsOptionBAvailable)); } } }
        public bool IsOptionCEliminated { get => _isOptionCEliminated; private set { if (_isOptionCEliminated != value) { _isOptionCEliminated = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsOptionCAvailable)); } } }
        public bool IsOptionDEliminated { get => _isOptionDEliminated; private set { if (_isOptionDEliminated != value) { _isOptionDEliminated = value; OnPropertyChanged(); OnPropertyChanged(nameof(IsOptionDAvailable)); } } }

        public bool IsOptionAAvailable => !IsOptionAEliminated;
        public bool IsOptionBAvailable => !IsOptionBEliminated;
        public bool IsOptionCAvailable => !IsOptionCEliminated;
        public bool IsOptionDAvailable => !IsOptionDEliminated;

        public bool IsMultipleChoiceOptionEliminated(int index) => index switch
        {
            0 => IsOptionAEliminated,
            1 => IsOptionBEliminated,
            2 => IsOptionCEliminated,
            3 => IsOptionDEliminated,
            _ => true
        };

        public bool SelectMultipleChoiceOption(int index)
        {
            if (index < 0 || index > 3 || IsMultipleChoiceOptionEliminated(index)) return false;
            SelectedMultipleChoiceIndex = SelectedMultipleChoiceIndex == index ? -1 : index;
            return true;
        }

        public void ClearSelectedMultipleChoice()
        {
            SelectedMultipleChoiceIndex = -1;
        }

        public bool EliminateMultipleChoiceOption(int index)
        {
            if (index < 0 || index > 3) return false;
            switch (index)
            {
                case 0: IsOptionAEliminated = true; break;
                case 1: IsOptionBEliminated = true; break;
                case 2: IsOptionCEliminated = true; break;
                case 3: IsOptionDEliminated = true; break;
            }
            if (SelectedMultipleChoiceIndex == index)
            {
                SelectedMultipleChoiceIndex = -1;
            }
            return true;
        }

        public void ResetMultipleChoiceLiveState()
        {
            SelectedMultipleChoiceIndex = -1;
            IsOptionAEliminated = false;
            IsOptionBEliminated = false;
            IsOptionCEliminated = false;
            IsOptionDEliminated = false;
        }

        public void SyncFromEngine(GameEngine engine)
        {
            QuizTitle = engine.Package.Title?.Trim() ?? string.Empty;
            Format = engine.Package.Format;
            Design = engine.Package.Design;
            RefreshStreamExtras();

            if (!Categories.SequenceEqual(engine.Package.Categories))
            {
                Categories.Clear();
                foreach (var cat in engine.Package.Categories) Categories.Add(cat);
            }

            if (!Teams.SequenceEqual(engine.Teams))
            {
                Teams.Clear();
                foreach (var team in engine.Teams) Teams.Add(team);
            }

            if (engine.Phase == GamePhase.Setup && !HasRolledStartingTeam && !IsRollingStartingTeam)
            {
                CurrentTeam = null;
            }
            else
            {
                CurrentTeam = (engine.Teams.Count > 0 && engine.CurrentTeamIndex < engine.Teams.Count)
                    ? engine.Teams[engine.CurrentTeamIndex]
                    : null;
            }

            ProgressText = LocalizationService.T(
                $"Gespielt: {engine.PlayedQuestionsCount} / {engine.TotalQuestionsCount}",
                $"Played: {engine.PlayedQuestionsCount} / {engine.TotalQuestionsCount}");

            if (engine.ActiveQuestion != null)
            {
                var q = engine.ActiveQuestion;
                ActiveQuestionPoints = engine.GetEffectivePoints(q);
                ActiveQuestionPenalty = engine.GetEffectivePenalty(q);
                ActiveIsSpecialQuestion = q.IsSpecialQuestion;
                ActiveIsDoublePoints = q.IsSpecialQuestion && q.IsDoublePoints;
                ActiveIsAllTeamsBuzzer = engine.Package.EnableGlobalBuzzer || (q.IsSpecialQuestion && q.IsAllTeamsBuzzer);
                ActiveIsOneShotAudio = q.IsSpecialQuestion && q.IsOneShotAudio;
                ActiveSpecialNote = q.IsSpecialQuestion ? q.SpecialQuestionNote.Trim() : string.Empty;
                ActiveQuestionPrompt = q.QuestionPromptText.Trim();
                bool isSpecialKind = q.Kind is Models.QuestionKinds.QuestionKind.Estimation
                    or Models.QuestionKinds.QuestionKind.Ordering
                    or Models.QuestionKinds.QuestionKind.HotSeat;
                ActiveQuestionKindBadge = isSpecialKind ? q.QuestionKindBadge : string.Empty;
                ActiveQuestionKindInstruction = isSpecialKind ? q.QuestionKindStreamInstruction : string.Empty;
                ActiveHasMultipleChoice = q.HasMultipleChoiceOptions;
                ActiveOptionA = q.OptionA;
                ActiveOptionB = q.OptionB;
                ActiveOptionC = q.OptionC;
                ActiveOptionD = q.OptionD;
                ActiveCorrectOptionIndex = engine.Phase == GamePhase.Reveal ? q.CorrectOptionIndex : -1;

                string newImgPath = (q.HasQuestionImage && MediaIndex.Exists(q.QuestionImagePath))
                    ? q.QuestionImagePath
                    : string.Empty;
                bool imageChanged = !string.Equals(ActiveQuestionImagePath, newImgPath, StringComparison.OrdinalIgnoreCase);
                ActiveQuestionImagePath = newImgPath;
                if (imageChanged || engine.Phase != GamePhase.Question)
                {
                    ActiveImageBlurRadius = q.ImageBlurRadius;
                    ActiveImageZoom = q.ImageZoom;
                    ActiveImageOffsetX = q.ImageOffsetX;
                    ActiveImageOffsetY = q.ImageOffsetY;
                }
                ActiveHasAudio = q.HasAudio;

                if (engine.Phase == GamePhase.Question && q.IsQuestionVideoActive && MediaIndex.Exists(q.AudioFilePath))
                {
                    double qStart = q.CueStartSeconds;
                    double qEnd = q.CueEndSeconds > qStart
                        ? q.CueEndSeconds
                        : (q.CueDurationSeconds > 0 ? qStart + q.CueDurationSeconds : 0);
                    PrepareQuestionVideoPaused(q.Id, q.AudioFilePath, qStart, qEnd, q.AudioVolume, q.MuteQuestionVideo);
                }
                else
                {
                    ClearQuestionVideo();
                }

                var ownerCat = engine.Package.Categories.FirstOrDefault(c => c.Questions.Contains(q));
                ActiveCategoryTitle = ownerCat?.Title ?? string.Empty;
                ActiveCategoryAccentHex = string.IsNullOrWhiteSpace(ownerCat?.AccentColorHex) ? "#06B6D4" : ownerCat.AccentColorHex;

                if (engine.Phase == GamePhase.Reveal)
                {
                    RevealAnswerTitle = string.IsNullOrWhiteSpace(q.AnswerTitle)
                        ? LocalizationService.T("Auflösung", "Answer")
                        : q.AnswerTitle;
                    RevealAnswerSubtitle = q.AnswerSubtitle;
                    RevealQuestionKindSummary = isSpecialKind ? q.QuestionKindSolutionSummary : string.Empty;

                    if (q.HasRevealVideo && MediaIndex.Exists(q.RevealVideoFilePath))
                    {
                        double start = q.RevealStartSeconds;
                        double end = q.RevealEndSeconds > start ? q.RevealEndSeconds : 0;
                        RevealVideoStartSeconds = start;
                        RevealVideoEndSeconds = end;
                        SetRevealVideoVolume(q.RevealVideoVolume);

                        if (q.IsRevealMediaVideo)
                        {
                            string key = $"{q.Id}|{q.RevealVideoFilePath}|{start:0.###}|{end:0.###}";
                            RevealVideoFilePath = q.RevealVideoFilePath;
                            RevealImagePath = string.Empty;

                            if (!string.Equals(_activeRevealPlaybackKey, key, StringComparison.Ordinal))
                            {
                                ClearRevealVideoError();
                                _activeRevealPlaybackKey = key;
                                RevealVideoRequested?.Invoke(RevealVideoFilePath, start, end);
                            }
                        }
                        else
                        {
                            // Auflösungs-Audio (z. B. längerer Song-Ausschnitt + Lösungstext & optionales Lösungsbild!)
                            if (!string.IsNullOrEmpty(_activeRevealPlaybackKey))
                            {
                                _activeRevealPlaybackKey = string.Empty;
                                RevealVideoStopRequested?.Invoke();
                            }
                            ClearRevealVideoError();
                            RevealVideoFilePath = q.RevealVideoFilePath;
                            if (q.HasRevealImage && MediaIndex.Exists(q.RevealImagePath))
                                RevealImagePath = q.RevealImagePath;
                            else if (q.HasQuestionImage && MediaIndex.Exists(q.QuestionImagePath))
                                RevealImagePath = q.QuestionImagePath;
                            else
                                RevealImagePath = string.Empty;
                        }
                    }
                    else
                    {
                        ClearRevealVideo();
                        if (q.HasRevealImage && MediaIndex.Exists(q.RevealImagePath))
                            RevealImagePath = q.RevealImagePath;
                        else if (q.HasQuestionImage && MediaIndex.Exists(q.QuestionImagePath))
                            RevealImagePath = q.QuestionImagePath;
                        else
                            RevealImagePath = string.Empty;
                    }
                }
                else
                {
                    RevealAnswerTitle = string.Empty;
                    RevealAnswerSubtitle = string.Empty;
                    RevealQuestionKindSummary = string.Empty;
                    RevealImagePath = string.Empty;
                    ClearRevealVideo();
                }
            }
            else
            {
                ActiveQuestionPenalty = 0;
                ActiveIsSpecialQuestion = false;
                ActiveIsDoublePoints = false;
                ActiveIsAllTeamsBuzzer = false;
                ActiveIsOneShotAudio = false;
                ActiveSpecialNote = string.Empty;
                ActiveQuestionPrompt = string.Empty;
                ActiveQuestionKindBadge = string.Empty;
                ActiveQuestionKindInstruction = string.Empty;
                RevealQuestionKindSummary = string.Empty;
                ActiveQuestionImagePath = string.Empty;
                ActiveImageBlurRadius = 0;
                ActiveImageZoom = 1.0;
                ActiveImageOffsetX = 0;
                ActiveImageOffsetY = 0;
                ActiveHasAudio = false;
                ActiveHasMultipleChoice = false;
                ActiveCorrectOptionIndex = -1;
                ResetMultipleChoiceLiveState();
                RevealAnswerTitle = string.Empty;
                RevealAnswerSubtitle = string.Empty;
                RevealImagePath = string.Empty;
                CountdownSecondsRemaining = 0;
                ClearQuestionVideo();
                ClearRevealVideo();
            }

            if (engine.Phase != GamePhase.Question)
            {
                CountdownSecondsRemaining = 0;
                ClearQuestionVideo();
                ClearStealAndBuzzerOverlays();
            }

            Phase = engine.Phase;
            OnPropertyChanged(nameof(IsAnswerTimerVisible));

            if (engine.Phase == GamePhase.Finished)
            {
                BuildRanking(engine.GetDenseRanking());
            }
        }

        public void UpdateVisualizer(float peakLevel, float[]? spectrumBands = null)
        {
            int count = VisualizerBars.Count;
            bool hasFft = spectrumBands != null && spectrumBands.Length >= count;

            for (int i = 0; i < count; i++)
            {
                double target;
                if (peakLevel <= 0.008f)
                {
                    target = 10.0;
                }
                else if (hasFft)
                {
                    double bandVal = spectrumBands![i];
                    target = Math.Clamp(12.0 + bandVal * 150.0, 10.0, 162.0);
                }
                else
                {
                    double half = count / 2.0;
                    double centerFactor = 1.0 - Math.Abs((i - half) / half) * 0.45;
                    target = Math.Clamp(14.0 + peakLevel * 140.0 * centerFactor, 10.0, 156.0);
                }

                double current = VisualizerBars[i].Height;
                double smooth = target > current
                    ? current * 0.25 + target * 0.75
                    : current * 0.62 + target * 0.38;
                VisualizerBars[i].Height = Math.Max(10.0, smooth);
            }
        }

        private void ClearQuestionVideo()
        {
            bool hadVideo = !string.IsNullOrEmpty(ActiveQuestionVideoFilePath) || !string.IsNullOrEmpty(_activeQuestionVideoKey);
            _activeQuestionVideoKey = string.Empty;
            ClearQuestionVideoError();
            IsQuestionVideoPlaying = false;
            HasQuestionVideoStartedOnce = false;
            ActiveQuestionVideoMuted = false;
            if (!string.IsNullOrEmpty(ActiveQuestionVideoFilePath))
            {
                ActiveQuestionVideoFilePath = string.Empty;
            }
            if (hadVideo)
            {
                QuestionVideoStopRequested?.Invoke();
            }
        }

        private void ClearRevealVideo()
        {
            bool hadVideo = !string.IsNullOrEmpty(RevealVideoFilePath) || !string.IsNullOrEmpty(_activeRevealPlaybackKey);
            _activeRevealPlaybackKey = string.Empty;
            ClearRevealVideoError();
            if (!string.IsNullOrEmpty(RevealVideoFilePath))
            {
                RevealVideoFilePath = string.Empty;
            }
            if (hadVideo)
            {
                RevealVideoStopRequested?.Invoke();
            }
            OnPropertyChanged(nameof(HasRevealImage));
            OnPropertyChanged(nameof(HasTextOnlyReveal));
            OnPropertyChanged(nameof(HasRevealAudio));
            OnPropertyChanged(nameof(HasRevealVideoVisual));
        }

        private void BuildRanking(List<(int Rank, Team Team)> denseRanking)
        {
            Ranking.Clear();
            RemainingRanking.Clear();
            string[] medals = { "#FACC15", "#CBD5E1", "#FB923C" };

            foreach (var (rank, team) in denseRanking)
            {
                int medalIdx = rank - 1;
                Ranking.Add(new RankedTeamItem
                {
                    Rank = rank,
                    MedalHex = medalIdx >= 0 && medalIdx < medals.Length ? medals[medalIdx] : "#64748B",
                    TeamName = team.Name,
                    TeamColorHex = team.ColorHex,
                    Score = team.Score
                });
            }

            PodiumFirst = Ranking.Count > 0 ? Ranking[0] : null;
            PodiumSecond = Ranking.Count > 1 ? Ranking[1] : null;
            PodiumThird = Ranking.Count > 2 ? Ranking[2] : null;

            for (int i = 3; i < Ranking.Count; i++)
            {
                RemainingRanking.Add(Ranking[i]);
            }
            OnPropertyChanged(nameof(HasRemainingRanking));
        }
    }
}
