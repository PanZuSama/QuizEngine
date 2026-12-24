// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2 / W3: Vollständig entkoppeltes Live-Show-, Audio/Video-, Buzzer-, Multiple-Choice-, Stream- & Remote-API-ViewModel
    public sealed partial class LiveShowViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly QuizSessionStore _store;
        private readonly IQuizStorageService _storage;
        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly IUiDispatcher _dispatcher;
        private readonly IMessenger _messenger;
        private readonly Func<bool> _isStageBoard;
        private readonly Func<QuestionTile?> _getSelectedTile;
        private readonly Func<WindowPlacementSettings?> _getStreamPlacement;
        private readonly Action<WindowPlacementSettings?> _saveStreamPlacement;

        private readonly GameEngine _engine = new();
        private readonly AudioEngine _audio = new();
        private readonly SoundEffectEngine _sfx = new();

        private AudioOutputDeviceInfo? _selectedStreamOutputDevice;
        private AudioOutputDeviceInfo? _selectedHostMonitorDevice;
        private bool _useAudioCountdown;
        private int _defaultQuestionTimerSeconds;
        private double _audioPositionSeconds;
        private double _audioDurationSeconds;
        private double _audioPeakPercent;
        private bool _syncPending;
        private double _lastSyncAllDurationMs;

        public StreamViewModel StreamVM { get; } = new();
        public LiveShowController LiveShow { get; }
        public AudioEngine Audio => _audio;

        public ObservableCollection<AudioOutputDeviceInfo> AvailableOutputDevices { get; } = [];
        public ObservableCollection<Team> EligibleStealTeams => LiveShow.EligibleStealTeams;
        public ObservableCollection<BuzzerEntry> BuzzerQueue => LiveShow.BuzzerQueue;
        public List<int> TimerPresetOptions { get; } = [0, 15, 30, 45, 60];
        public List<string> MultipleChoiceLetters { get; } = ["A", "B", "C", "D"];

        private QuizPackage Package => _store.Package;
        private ObservableCollection<Team> Teams => _store.Teams;

        // ===== PHASEN & FORTSCHRITT =====
        public GamePhase Phase => _engine.Phase;
        public bool IsSetupPhase => Phase == GamePhase.Setup;
        public bool IsBoardPhase => Phase == GamePhase.Board;
        public bool IsQuestionPhase => Phase == GamePhase.Question;
        public bool IsRevealPhase => Phase == GamePhase.Reveal;
        public bool IsFinishedPhase => Phase == GamePhase.Finished;
        public bool IsLiveActionDockVisible => _store.IsLiveShowMode && (IsQuestionPhase || IsRevealPhase);
        public double LastSyncAllDurationMs => _lastSyncAllDurationMs;

        public Team? CurrentTeam =>
            (Teams.Count > 0 && _engine.CurrentTeamIndex < Teams.Count)
                ? Teams[_engine.CurrentTeamIndex]
                : null;

        public QuestionTile? ActiveQuestion => _engine.ActiveQuestion;
        public bool CanLiveUndo => _engine.CanUndo;

        public string LiveProgressSummary => LocalizationService.T(
            $"Gespielt: {_engine.PlayedQuestionsCount} / {_engine.TotalQuestionsCount}",
            $"Played: {_engine.PlayedQuestionsCount} / {_engine.TotalQuestionsCount}");

        public bool HasLiveShowProgress => !IsSetupPhase && (_engine.PlayedQuestionsCount > 0 || Teams.Any(t => t.Score != 0));

        // ===== STREAM-FENSTER & INTERMISSION =====
        public bool IsStreamWindowOpen => _windowService.IsStreamWindowOpen;

        public string StreamButtonLabel => IsStreamWindowOpen
            ? LocalizationService.T("📺 Stream aktiv", "📺 Stream Active")
            : LocalizationService.T("📺 Stream öffnen", "📺 Open Stream");

        public bool IsIntermissionActive
        {
            get => StreamVM.IsIntermissionActive;
            set
            {
                if (StreamVM.IsIntermissionActive == value) return;
                StreamVM.IsIntermissionActive = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IntermissionButtonLabel));
                _messenger.Send(new GamePhaseChangedMessage(Phase, value));
                NotifyStatus(value
                    ? LocalizationService.T("⏸ Show-Pause (Intermission) auf dem Stream-Fenster aktiv.", "⏸ Show break (intermission) active on stream window.")
                    : LocalizationService.T("▶ Show-Pause beendet – Live-Ansicht wieder sichtbar.", "▶ Show break ended – live view visible again."));
            }
        }

        public string IntermissionButtonLabel => IsIntermissionActive
            ? LocalizationService.T("▶ Pause beenden", "▶ End Break")
            : LocalizationService.T("⏸ Show-Pause", "⏸ Show Break");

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

        // ===== AUDIO, VIDEO & SFX =====
        public bool ShowLiveImageHintControls =>
            QuizFormatRegistry.Get(Package.Format).SupportsLiveImageHints && IsQuestionPhase && (ActiveQuestion?.HasQuestionImage ?? false);

        public bool ShowLiveMediaPlayer =>
            QuizFormatRegistry.Get(Package.Format).ShowAudioVideoEditor || (ActiveQuestion?.HasAudio ?? false) || (ActiveQuestion?.HasRevealVideo ?? false);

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
                StreamVM.StreamAudioOutputDeviceNumber = dev;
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

        public bool UseAudioCountdown
        {
            get => _useAudioCountdown;
            set
            {
                if (_useAudioCountdown == value) return;
                _useAudioCountdown = value;
                _userSettings.UseAudioCountdown = value;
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

        public bool IsAudioTestRunning => _audio.IsAudioTestRunning;
        public string AudioTestButtonLabel => IsAudioTestRunning
            ? LocalizationService.T("⏹ Audio-Test stoppen", "⏹ Stop Audio Test")
            : LocalizationService.T("🔊 Stream Audio-Test", "🔊 Stream Audio Test");

        public bool IsAudioPlaying => (IsQuestionPhase && StreamVM.HasActiveQuestionVideo)
            ? StreamVM.IsQuestionVideoPlaying
            : _audio.IsPlaying;

        public string PlayPauseLabel => IsAudioPlaying ? "⏸ Pause" : "▶ Play";

        public double AudioPeakPercent
        {
            get => _audioPeakPercent;
            private set { _audioPeakPercent = value; OnPropertyChanged(); }
        }

        public float AudioVolume
        {
            get => _audio.Volume;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                _audio.Volume = clamped;
                StreamVM.SetQuestionVideoVolume(clamped);
                StreamVM.SetRevealVideoVolume(clamped);

                var selectedTile = _getSelectedTile();
                if ((_store.IsEditorMode || IsSetupPhase) && !IsAudioTestRunning && selectedTile != null && Math.Abs(selectedTile.AudioVolume - clamped) > 0.005f)
                {
                    selectedTile.AudioVolume = clamped;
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

        // ===== TIMER, ROLL, ONE-SHOT, BUZZER & STEAL =====
        public bool IsAnswerTimerRunning => LiveShow.IsAnswerTimerRunning;
        public string AnswerTimerToggleLabel => LiveShow.AnswerTimerToggleLabel;
        public bool IsAudioCountdownActive => LiveShow.IsAudioCountdownActive;
        public string CountdownStatusText => LiveShow.CountdownStatusText;
        public bool IsRollingStartingTeam => LiveShow.IsRollingStartingTeam;
        public string StartingTeamStatusText => LiveShow.StartingTeamStatusText;
        public bool IsOneShotReplayBlocked => LiveShow.IsOneShotReplayBlocked;

        public bool EnableAnswerSteal
        {
            get => Package.EnableAnswerSteal;
            set
            {
                if (Package.EnableAnswerSteal == value) return;
                Package.EnableAnswerSteal = value;
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
                NotifyStatus(value
                    ? "⚡ Antwort klauen (Steal) aktiviert: Bei falscher Antwort bleibt die Lösung verdeckt und andere Teams können abstauben!"
                    : "Antwort klauen deaktiviert – nach falscher Antwort erfolgt direkt die Auflösung.");
                SyncLiveAll();
            }
        }

        public bool StealHalfPoints
        {
            get => Package.StealHalfPoints;
            set
            {
                if (Package.StealHalfPoints == value) return;
                Package.StealHalfPoints = value;
                _store.MarkDirty();
                OnPropertyChanged();
                NotifyStatus(value
                    ? "Abstauber-Regel: Erfolgreiches Antwort-Klauen bringt 50% der Punkte."
                    : "Abstauber-Regel: Erfolgreiches Antwort-Klauen bringt 100% der Punkte.");
            }
        }

        public bool EnableGlobalBuzzer
        {
            get => Package.EnableGlobalBuzzer;
            set
            {
                if (Package.EnableGlobalBuzzer == value) return;
                Package.EnableGlobalBuzzer = value;
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsBuzzerActiveForCurrentQuestion));
                OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
                NotifyStatus(value
                    ? "🔔 Globaler Buzzer-Modus aktiv: Alle Teams können bei jeder Frage buzzern!"
                    : "Globaler Buzzer-Modus aus (Buzzer nur noch bei Sonderfragen „Alle Teams“ oder im Steal).");
                SyncLiveAll();
            }
        }

        public bool PauseAudioOnBuzz
        {
            get => Package.PauseAudioOnBuzz;
            set
            {
                if (Package.PauseAudioOnBuzz == value) return;
                Package.PauseAudioOnBuzz = value;
                _store.MarkDirty();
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
                _store.MarkDirty();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
            }
        }

        public bool ShowTeamBuzzerKeyBadges =>
            EnableKeyboardBuzzer && (EnableGlobalBuzzer || EnableAnswerSteal || IsBuzzerActiveForCurrentQuestion || IsStealRoundActive);

        public bool IsBuzzerActiveForCurrentQuestion => IsQuestionPhase && LiveShow.IsBuzzerModeQuestion(ActiveQuestion);
        public bool IsStealRoundActive => LiveShow.IsStealRoundActive;
        public bool IsBuzzerArmed => LiveShow.IsBuzzerArmed;
        public bool HasBuzzerWinner => LiveShow.HasBuzzerWinner;
        public BuzzerEntry? ActiveBuzzerWinner => LiveShow.ActiveBuzzerWinner;
        public string BuzzerDockHeadline => LiveShow.BuzzerDockHeadline;
        public string BuzzerWinnerSummary => LiveShow.BuzzerWinnerSummary;
        public string BuzzerArmToggleLabel => LiveShow.BuzzerArmToggleLabel;

        public bool ShowStealOrBuzzerPanel =>
            IsQuestionPhase && (IsBuzzerActiveForCurrentQuestion || IsStealRoundActive);

        // ===== MULTIPLE CHOICE & BEWERTUNG =====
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

        // ===== COMMANDS =====
        public ICommand OpenStreamWindowCommand { get; }
        public ICommand ToggleStreamBorderlessCommand { get; }
        public ICommand ToggleIntermissionCommand { get; }
        public ICommand RollStartingTeamCommand { get; }
        public ICommand ToggleAudioTestCommand { get; }
        public ICommand StartGameCommand { get; }
        public ICommand StartGameIgnoringIssuesCommand { get; }
        public ICommand BackToSetupCommand { get; }
        public ICommand ToggleTilePlayedStateCommand { get; }
        public ICommand AnswerCorrectCommand { get; }
        public ICommand AnswerWrongCommand { get; }
        public ICommand SelectMultipleChoiceOptionCommand { get; }
        public ICommand AwardTeamDirectlyCommand { get; }
        public ICommand RevealWithoutWinnerCommand { get; }
        public ICommand ToggleBuzzerArmCommand { get; }
        public ICommand ResetBuzzerCommand { get; }
        public ICommand CancelQuestionCommand { get; }
        public ICommand ReturnToBoardCommand { get; }
        public ICommand ActivateTeamCommand { get; }
        public ICommand AddStepPointsCommand { get; }
        public ICommand SubtractStepPointsCommand { get; }
        public ICommand PlayPauseAudioCommand { get; }
        public ICommand ReplayAudioCommand { get; }
        public ICommand StopAudioCommand { get; }
        public ICommand ForceUnlockOneShotCommand { get; }
        public ICommand ToggleAnswerTimerCommand { get; }
        public ICommand ResetAnswerTimerCommand { get; }
        public ICommand LiveReduceImageBlurCommand { get; }
        public ICommand LiveZoomOutImageCommand { get; }

        public event Action<BuzzerPublicState>? BuzzerStatePublished;

        public LiveShowViewModel(
            QuizSessionStore store,
            IQuizStorageService storage,
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            IDialogService dialogService,
            IWindowService windowService,
            IUiDispatcher dispatcher,
            IMessenger messenger,
            Func<bool> isStageBoard,
            Func<QuestionTile?> getSelectedTile,
            Func<WindowPlacementSettings?> getStreamPlacement,
            Action<WindowPlacementSettings?> saveStreamPlacement)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _userSettings = userSettings ?? throw new ArgumentNullException(nameof(userSettings));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _windowService = windowService ?? throw new ArgumentNullException(nameof(windowService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
            _isStageBoard = isStageBoard ?? throw new ArgumentNullException(nameof(isStageBoard));
            _getSelectedTile = getSelectedTile ?? throw new ArgumentNullException(nameof(getSelectedTile));
            _getStreamPlacement = getStreamPlacement ?? throw new ArgumentNullException(nameof(getStreamPlacement));
            _saveStreamPlacement = saveStreamPlacement ?? throw new ArgumentNullException(nameof(saveStreamPlacement));

            _useAudioCountdown = _userSettings.UseAudioCountdown;
            _defaultQuestionTimerSeconds = _userSettings.DefaultQuestionTimerSeconds;
            _sfx.IsEnabled = _userSettings.EnableSoundEffects;
            _sfx.Volume = _userSettings.SoundEffectsVolume;
            StreamVM.IsAlwaysOnTop = _userSettings.StreamWindowTopmost;

            foreach (var dev in AudioEngine.GetOutputDevices())
                AvailableOutputDevices.Add(dev);

            _selectedStreamOutputDevice = AvailableOutputDevices.FirstOrDefault(d => d.DeviceNumber == _userSettings.StreamOutputDeviceNumber)
                                          ?? AvailableOutputDevices.FirstOrDefault();
            _selectedHostMonitorDevice = AvailableOutputDevices.FirstOrDefault(d => d.DeviceNumber == _userSettings.HostMonitorDeviceNumber)
                                         ?? AvailableOutputDevices.FirstOrDefault();
            _audio.OutputDeviceNumber = _selectedStreamOutputDevice?.DeviceNumber ?? -1;
            _sfx.OutputDeviceNumber = _audio.OutputDeviceNumber;
            StreamVM.StreamAudioOutputDeviceNumber = _audio.OutputDeviceNumber;

            LiveShow = new LiveShowController(
                _engine,
                _audio,
                _sfx,
                StreamVM,
                Teams,
                () => Package,
                NotifyStatus,
                SyncLiveAll,
                () => OnPropertyChanged(nameof(CurrentTeam)),
                _dispatcher);

            LiveShow.PropertyChanged += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.PropertyName))
                    OnPropertyChanged(e.PropertyName);
                if (e.PropertyName is nameof(LiveShowController.ActiveBuzzerWinner)
                    or nameof(LiveShowController.IsStealRoundActive)
                    or nameof(LiveShowController.IsBuzzerArmed))
                {
                    OnPropertyChanged(nameof(ShowStealOrBuzzerPanel));
                    OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
                    OnPropertyChanged(nameof(CanEvaluatePrimaryAnswer));
                    OnPropertyChanged(nameof(CanEvaluateWrongAnswer));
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
            _windowService.StreamWindowStateChanged += OnStreamWindowStateChanged;

            _audio.PlaybackStateChanged += () =>
            {
                OnPropertyChanged(nameof(IsAudioPlaying));
                OnPropertyChanged(nameof(PlayPauseLabel));
                OnPropertyChanged(nameof(IsAudioTestRunning));
                OnPropertyChanged(nameof(AudioTestButtonLabel));
                StreamVM.IsAudioPlaying = _audio.IsPlaying;
                StreamVM.IsAudioTestRunning = _audio.IsAudioTestRunning;
                _messenger.Send(new AudioPlaybackStateChangedMessage(_audio.IsPlaying, _audio.IsAudioTestRunning));
                _dispatcher.InvalidateCommands();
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
                _dispatcher.InvalidateCommands();
            };

            StreamVM.QuestionVideoPlaybackCompleted += () => LiveShow.NotifyAudioPlaybackFinishedInQuestion();

            StreamVM.RevealVideoProgressReported += (pos, dur) =>
            {
                if (!IsRevealPhase || !StreamVM.HasRevealVideoVisual) return;
                _audioPositionSeconds = pos;
                AudioDurationSeconds = dur;
                OnPropertyChanged(nameof(AudioPositionSeconds));
                OnPropertyChanged(nameof(AudioTimeFormatted));
            };

            StreamVM.PhaseChanged += phase => _messenger.Send(new GamePhaseChangedMessage(phase, IsIntermissionActive));

            // Commands
            OpenStreamWindowCommand = new RelayCommand(_ => OpenStreamWindow());
            ToggleStreamBorderlessCommand = new RelayCommand(_ =>
            {
                StreamVM.IsBorderlessFullscreen = !StreamVM.IsBorderlessFullscreen;
                NotifyStatus(StreamVM.IsBorderlessFullscreen
                    ? "Stream-Fenster auf randloses 16:9-Vollbild umgestellt (F11 zum Beenden)."
                    : "Stream-Fenster im normalen Fenstermodus.");
            });
            ToggleIntermissionCommand = new RelayCommand(_ => IsIntermissionActive = !IsIntermissionActive);
            RollStartingTeamCommand = new RelayCommand(_ => LiveShow.StartTeamRoll(), _ => Teams.Count >= 2 && !IsRollingStartingTeam && IsSetupPhase);
            ToggleAudioTestCommand = new RelayCommand(_ => ToggleAudioTest(), _ => !IsQuestionPhase && !IsRevealPhase);
            StartGameCommand = new RelayCommand(_ => StartGame(skipPreStartCheck: false));
            StartGameIgnoringIssuesCommand = new RelayCommand(_ => StartGame(skipPreStartCheck: true));
            BackToSetupCommand = new RelayCommand(_ => BackToSetup());
            ToggleTilePlayedStateCommand = new RelayCommand(p =>
            {
                if (p is QuestionTile tile && _engine.ToggleTilePlayedState(tile))
                {
                    NotifyStatus(tile.State == TileState.Played
                        ? $"Kachel ({tile.Points} Pkt) manuell als gespielt markiert."
                        : $"Kachel ({tile.Points} Pkt) wieder als offen freigegeben.");
                    SyncLiveAll();
                    PersistLiveSessionIfPlaying();
                }
            }, p => p is QuestionTile && IsBoardPhase);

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
            CancelQuestionCommand = new RelayCommand(_ => CancelQuestion(), _ => IsQuestionPhase);
            ReturnToBoardCommand = new RelayCommand(_ => ReturnToBoard(), _ => IsRevealPhase);
            ActivateTeamCommand = new RelayCommand(p => ActivateTeam(p as Team));
            AddStepPointsCommand = new RelayCommand(p => AdjustScore(p as Team, Package.PointStep));
            SubtractStepPointsCommand = new RelayCommand(p => AdjustScore(p as Team, -Package.PointStep));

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
            LiveReduceImageBlurCommand = new RelayCommand(_ => { StreamVM.ReduceLiveImageBlur(); NotifyStatus($"Tipp: Bildschärfe erhöht ({StreamVM.LiveImageStatusText})."); }, _ => ShowLiveImageHintControls && StreamVM.ActiveImageBlurRadius > 0.5);
            LiveZoomOutImageCommand = new RelayCommand(_ => { StreamVM.ReduceLiveImageZoom(); NotifyStatus($"Tipp: Bild weiter rausgezoomt ({StreamVM.LiveImageStatusText})."); }, _ => ShowLiveImageHintControls && StreamVM.ActiveImageZoom > 1.05);

            _store.PropertyChanged += OnStorePropertyChanged;

            _messenger.Register<LiveShowViewModel, StopTransientLiveActivityMessage>(this, static (r, _) => r.StopAllTransientActivity());
            _messenger.Register<LiveShowViewModel, CancelCountdownRequestMessage>(this, static (r, _) => r.LiveShow.CancelAudioCountdown());
            _messenger.Register<LiveShowViewModel, PackageLoadedMessage>(this, static (r, m) => r.OnPackageLoaded(m));
            _messenger.Register<LiveShowViewModel, BoardStructureChangedMessage>(this, static (r, m) => r.OnBoardStructureChanged(m));
            _messenger.Register<LiveShowViewModel, DesignChangedMessage>(this, static (r, m) => { if (m.RefreshStreamExtras) r.StreamVM.RefreshStreamExtras(); });
            _messenger.Register<LiveShowViewModel, PackageTitleChangedMessage>(this, static (r, _) => r.StreamVM.SyncFromEngine(r._engine));
            _messenger.Register<LiveShowViewModel, BuzzerStateDirtyMessage>(this, static (r, _) => r.PushBuzzerWebState());
            _messenger.Register<LiveShowViewModel, TileVolumeChangedMessage>(this, static (r, m) => r.OnTileVolumeChanged(m));
            _messenger.Register<LiveShowViewModel, LanguageChangedMessage>(this, static (r, _) => r.RefreshLocalizedLabels());
        }

        public void InitializePreviewEngine()
        {
            _engine.InitializePreview(Package, Teams.ToList());
        }

        private void OnStorePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(QuizSessionStore.IsEditorMode))
            {
                OnPropertyChanged(nameof(IsLiveActionDockVisible));
            }
            else if (e.PropertyName == nameof(QuizSessionStore.Package))
            {
                OnPropertyChanged(nameof(EnableAnswerSteal));
                OnPropertyChanged(nameof(StealHalfPoints));
                OnPropertyChanged(nameof(EnableGlobalBuzzer));
                OnPropertyChanged(nameof(PauseAudioOnBuzz));
                OnPropertyChanged(nameof(EnableKeyboardBuzzer));
            }
        }

        private void OnStreamWindowStateChanged()
        {
            OnPropertyChanged(nameof(IsStreamWindowOpen));
            OnPropertyChanged(nameof(StreamButtonLabel));
        }

        private void OnPackageLoaded(PackageLoadedMessage msg)
        {
            if (msg.LiveRestore != null)
            {
                var snap = msg.LiveRestore;
                _engine.RestoreSession(Package, Teams.ToList(), snap.Phase, snap.CurrentTeamIndex, snap.ActiveQuestionId);
                SyncLiveAll();
                ReloadActiveQuestionAudioIfNeeded();
                return;
            }

            _engine.InitializePreview(Package, Teams.ToList());
            OnPropertyChanged(nameof(EnableAnswerSteal));
            OnPropertyChanged(nameof(StealHalfPoints));
            OnPropertyChanged(nameof(EnableGlobalBuzzer));
            OnPropertyChanged(nameof(PauseAudioOnBuzz));
            OnPropertyChanged(nameof(EnableKeyboardBuzzer));
            SyncLiveAll();
        }

        private void OnBoardStructureChanged(BoardStructureChangedMessage msg)
        {
            if (msg.ResetPreviewEngine)
            {
                if (LiveShow.StartingTeamIndex >= Teams.Count) LiveShow.StartingTeamIndex = 0;
                LiveShow.ResetStartingTeamRoll();
                _engine.InitializePreview(Package, Teams.ToList());
            }

            if (msg.RefreshStreamPreview)
                SyncLiveAll();
            else if (msg.PushBuzzerState)
                PushBuzzerWebState();
        }

        private void OnTileVolumeChanged(TileVolumeChangedMessage msg)
        {
            if (msg.IsRevealVolume)
            {
                if (IsRevealPhase && ReferenceEquals(ActiveQuestion, msg.Tile))
                {
                    StreamVM.SetRevealVideoVolume(msg.Volume);
                    SyncHostAudioVolume(msg.Volume);
                }
            }
            else if (_store.IsEditorMode || IsSetupPhase || ReferenceEquals(ActiveQuestion, msg.Tile))
            {
                SyncHostAudioVolume(msg.Volume);
            }
        }

        private void StopAllTransientActivity()
        {
            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            LiveShow.ResetStartingTeamRoll();
            _audio.Stop();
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

        public void OpenStreamWindow()
        {
            bool openedNew = _windowService.OpenOrActivateStreamWindow(StreamVM, _getStreamPlacement, _saveStreamPlacement);
            if (openedNew)
            {
                NotifyStatus("Stream-Fenster geöffnet (16:9 Broadcast-Bühne bereit für Discord/OBS · F11 = Vollbild).");
            }
        }

        // ===== AUDIO & VIDEO STEUERUNG =====
        public void ExecutePlayPauseAudio()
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
                    NotifyStatus($"🎬 Frage-Video sofort gestartet ({ActiveQuestion?.AudioFileName}).");
                    return;
                }

                if (!StreamVM.IsQuestionVideoPlaying && IsOneShotReplayBlocked)
                {
                    NotifyStatus("🎧 Nur 1× Hören/Sehen aktiv: Clip lief bereits (nutze „🔓 Entsperren“ bei Bedarf).");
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
                    NotifyStatus($"Audio sofort gestartet ({ActiveQuestion?.AudioFileName}).");
                }
                return;
            }

            if (!_audio.IsPlaying && IsOneShotReplayBlocked)
            {
                NotifyStatus("🎧 Nur 1× Hören aktiv: Clip lief bereits (nutze „🔓 Entsperren“ bei Bedarf).");
                return;
            }

            _audio.TogglePlayPause();
        }

        public void ExecuteReplayAudio()
        {
            if (IsOneShotReplayBlocked)
            {
                NotifyStatus("🎧 Nur 1× Hören aktiv: Replay ist gesperrt.");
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
                NotifyStatus($"Auflösungs-Audio konnte nicht abgespielt werden: {ActiveQuestion.RevealVideoFilePath}");
            }
        }

        public void SyncHostAudioVolume(float vol)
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

        public void ToggleAudioTest()
        {
            if (_audio.IsAudioTestRunning)
            {
                _audio.Stop();
                NotifyStatus("Stream Audio-Test gestoppt.");
            }
            else
            {
                LiveShow.CancelAudioCountdown();
                bool ok = _audio.StartAudioTest(_selectedStreamOutputDevice?.DeviceNumber ?? -1);
                NotifyStatus(ok
                    ? $"🔊 Stream Audio-Test läuft ({AudioVolumePercent}% Pegel über {_selectedStreamOutputDevice?.Name})."
                    : "Audio-Test konnte nicht gestartet werden.");
            }
            OnPropertyChanged(nameof(IsAudioTestRunning));
            OnPropertyChanged(nameof(AudioTestButtonLabel));
        }

        // ===== SPIELABLAUF =====
        public void StartGame(bool skipPreStartCheck = false)
        {
            if (HasLiveShowProgress && _dialogService.HasInteractiveWindow)
            {
                var confirmRestart = _dialogService.ShowMessage(
                    $"Die laufende Show hat bereits Fortschritt ({LiveProgressSummary}).\nMöchtest du wirklich ein komplett neues Spiel starten und alle Punkte zurücksetzen?",
                    "Show neu starten?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirmRestart != MessageBoxResult.Yes) return;
            }

            if (!skipPreStartCheck && _dialogService.HasInteractiveWindow)
            {
                var issues = _storage.RunStructuredQuizCheck(Package);
                if (issues.Count > 0)
                {
                    _messenger.Send(new PreStartQuizCheckRequestedMessage(issues));
                    NotifyToast(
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
            _messenger.Send(new NavigationRequestMessage(Drawer: StudioOverlayDrawer.None));
            _store.IsEditorMode = false;
            StreamVM.ClearLastAnswerResult();
            _engine.StartNewGame(Package, Teams.ToList(), startIdx);
            NotifyStatus($"🎲 Quiz gestartet! {CurrentTeam?.Name} beginnt (danach reihum weiter).");
            SyncLiveAll();
            PersistLiveSessionIfPlaying();
        }

        public void BackToSetup()
        {
            if (HasLiveShowProgress && _dialogService.HasInteractiveWindow)
            {
                var confirmSetup = _dialogService.ShowMessage(
                    $"Die laufende Show hat bereits Fortschritt ({LiveProgressSummary}).\nMöchtest du wirklich ins Setup zurückkehren? (Punktestände werden beim nächsten Start zurückgesetzt.)",
                    "Zurück ins Setup?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirmSetup != MessageBoxResult.Yes) return;
            }

            StopAllTransientActivity();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _store.IsEditorMode = true;
            _engine.ReturnToSetup();
            _storage.ClearLiveSession();
            NotifyStatus("Zurück im Setup- & Editor-Modus.");
            SyncLiveAll();
        }

        public void OpenQuestionTile(QuestionTile tile)
        {
            if (Phase != GamePhase.Board) return;

            bool reopenedPlayedTile = tile.State == TileState.Played;

            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.OpenQuestion(tile);
            LiveShow.ConfigureBuzzerForOpenedQuestion(tile);
            LiveShow.SetupAnswerTimerForTile(tile, DefaultQuestionTimerSeconds);
            SyncLiveAll();
            PersistLiveSessionIfPlaying();

            if (reopenedPlayedTile)
            {
                NotifyToast(
                    $"Bereits gespielte Kachel ({tile.Points} Pkt) erneut geöffnet.",
                    ToastKind.Info,
                    "↩ Abbrechen",
                    CancelQuestion);
            }

            if (tile.IsQuestionVideoActive)
            {
                SyncHostAudioVolume(tile.AudioVolume);
                if (!File.Exists(tile.AudioFilePath))
                    NotifyStatus($"Video-Datei konnte nicht geladen werden: {tile.AudioFilePath}");
                else if (UseAudioCountdown)
                {
                    LiveShow.StartAudioCountdown(5);
                    NotifyStatus($"🎬 Video-Frage geöffnet ({tile.EffectivePoints} Pkt) – Video startet nach 5s Vorlauf (Leertaste = sofort).");
                }
                else
                    NotifyStatus($"🎬 Video-Frage geöffnet ({tile.EffectivePoints} Pkt) – bereit ({(tile.MuteQuestionVideo ? "Stumm" : $"{tile.AudioVolumePercent}%")} · Leertaste / ▶ Play zum Starten).");
            }
            else if (tile.HasAudio)
            {
                SyncHostAudioVolume(tile.AudioVolume);
                bool ok = _audio.LoadPaused(tile.AudioFilePath, tile.CueStartSeconds, tile.EffectiveCueDurationSeconds, _selectedStreamOutputDevice?.DeviceNumber ?? -1);
                if (!ok)
                    NotifyStatus($"Audio-Datei konnte nicht geladen werden: {tile.AudioFilePath}");
                else if (UseAudioCountdown)
                {
                    LiveShow.StartAudioCountdown(5);
                    NotifyStatus($"Frage geöffnet ({tile.EffectivePoints} Pkt) – Audio startet nach 5s Vorlauf (Leertaste = sofort).");
                }
                else
                    NotifyStatus($"Frage geöffnet ({tile.EffectivePoints} Pkt) – Audio bereit ({tile.AudioVolumePercent}% · Leertaste / ▶ Play zum Starten).");
            }
            else if (tile.HasQuestionImage)
            {
                NotifyStatus($"Bilder-Frage geöffnet ({tile.EffectivePoints} Punkte) – {tile.QuestionImageFileName}");
                if (StreamVM.AnswerTimerTotalSeconds > 0) LiveShow.StartAnswerTimer();
            }
            else if (tile.HasQuestionPrompt || tile.HasMultipleChoiceOptions)
            {
                NotifyStatus($"Frage geöffnet ({tile.EffectivePoints} Punkte).");
                if (StreamVM.AnswerTimerTotalSeconds > 0) LiveShow.StartAnswerTimer();
            }
            else
            {
                NotifyStatus($"Frage geöffnet ({tile.EffectivePoints} Punkte) – noch kein Frage-Inhalt hinterlegt.");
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
                NotifyStatus($"🔒 Antwort {letter} eingeloggt – jetzt per ✔ Richtig (1) oder ✖ Falsch (2) auflösen!");
            }
            else
            {
                NotifyStatus("Antwort-Auswahl zurückgesetzt.");
            }

            NotifyMultipleChoiceSelectionChanged();
            _dispatcher.InvalidateCommands();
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

        public void EvaluateAnswer(bool isCorrect)
        {
            if (ActiveQuestion == null) return;
            if (isCorrect && !CanEvaluatePrimaryAnswer) return;
            if (!isCorrect && !CanEvaluateWrongAnswer) return;

            LiveShow.CancelAudioCountdown();

            if (!isCorrect && IsStealRoundActive && !HasBuzzerWinner && HasSelectedMultipleChoice)
            {
                int wrongOpt = StreamVM.SelectedMultipleChoiceIndex;
                string wrongLetter = wrongOpt switch { 0 => "A", 1 => "B", 2 => "C", 3 => "D", _ => "?" };
                StreamVM.EliminateMultipleChoiceOption(wrongOpt);
                _sfx.Play(SoundEffectType.Wrong);
                NotifyStatus($"✖ Option {wrongLetter} war falsch und wurde ausgegraut – nächstes Team darf raten!");
                SyncLiveAll();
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

                NotifyStatus(isStealAttempt
                    ? $"⚡ Steal! +{gain} Punkte für {teamName}."
                    : $"✔ Richtig! +{gain} Punkte für {teamName}.");
                SyncLiveAll();
                StartRevealAudioIfNeeded();
                PersistLiveSessionIfPlaying();
                return;
            }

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
                _engine.RecordWrongAttemptKeepQuestionOpen(targetTeam.Id);
                if (penalty > 0) StreamVM.NotifyScoreDelta(teamName, -penalty);

                LiveShow.EnterSpoilerFreeStealRound(targetTeam.Id, StealHalfPoints);
                _sfx.Play(SoundEffectType.Wrong);
                _sfx.Play(SoundEffectType.StealOpen);

                string penText = penalty > 0 ? $" (-{penalty} Pkt)" : "";
                NotifyStatus($"✖ {teamName} lag falsch{penText}{eliminatedHint} – ⚡ ABSTAUBER-RUNDE OFFEN (spoilerfrei!).");
                SyncLiveAll();
                PersistLiveSessionIfPlaying();
                return;
            }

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

            NotifyStatus(penalty > 0
                ? $"✖ Falsch! -{penalty} Punkte für {teamName}{eliminatedHint} – Auflösung wird gezeigt."
                : $"✖ Falsch ({teamName}){eliminatedHint} – Auflösung wird gezeigt.");
            SyncLiveAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        public void AwardPointsDirectly(Team? team)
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
            NotifyStatus(isSteal
                ? $"⚡ Steal! +{gain} Punkte für {team.Name}."
                : $"🔔 Buzzer-Treffer! +{gain} Punkte für {team.Name}.");
            SyncLiveAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        public void RevealWithoutWinner()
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
            NotifyStatus("👁 Niemand hat geklaut – Auflösung wird gezeigt.");
            SyncLiveAll();
            StartRevealAudioIfNeeded();
            PersistLiveSessionIfPlaying();
        }

        public bool HandleKeyboardBuzzer(Key key)
        {
            if (!_isStageBoard() || !_store.IsLiveShowMode || !IsQuestionPhase || !EnableKeyboardBuzzer || !IsBuzzerArmed)
                return false;

            string keyName = key.ToString();
            var match = Teams.FirstOrDefault(t =>
                !string.IsNullOrWhiteSpace(t.BuzzerKey) &&
                t.BuzzerKey.Equals(keyName, StringComparison.OrdinalIgnoreCase));

            return match != null && LiveShow.TryRegisterBuzz(match.Id, string.Empty, $"Taste {match.BuzzerKey}");
        }

        public void PushBuzzerWebState()
        {
            var winner = LiveShow.ActiveBuzzerWinner;
            var lockedOut = LiveShow.LockedOutTeamIds;

            var snapshot = new BuzzerPublicState
            {
                Language = LocalizationService.Instance.IsEnglish ? "en" : "de",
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

            BuzzerStatePublished?.Invoke(snapshot);
        }

        public void CancelQuestion()
        {
            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.CancelActiveQuestion();
            NotifyStatus($"Frage abgebrochen – Kachel wieder offen, {CurrentTeam?.Name} bleibt dran.");
            SyncLiveAll();
            PersistLiveSessionIfPlaying();
        }

        public void ReturnToBoard()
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
                NotifyStatus("🏆 Alle Fragen gespielt – Siegertreppchen wird angezeigt!");
            }
            else
            {
                NotifyStatus($"Nächste Auswahl: {CurrentTeam?.Name}");
            }
            SyncLiveAll();
            PersistLiveSessionIfPlaying();
        }

        public void LiveUndo()
        {
            LiveShow.CancelAudioCountdown();
            LiveShow.StopAnswerTimer();
            LiveShow.ResetQuestionTransientState();
            _audio.Stop();
            StreamVM.ClearLastAnswerResult();
            StreamVM.ResetMultipleChoiceLiveState();
            _engine.Undo();
            SyncLiveAll();
            ReloadActiveQuestionAudioIfNeeded();
            NotifyStatus("Letzter Schritt rückgängig gemacht.");
            PersistLiveSessionIfPlaying();
        }

        public void ActivateTeam(Team? team)
        {
            if (team == null) return;
            int idx = Teams.IndexOf(team);
            if (idx >= 0)
            {
                _engine.SetCurrentTeam(idx);
                NotifyStatus($"Aktives Team gewechselt auf: {team.Name}");
                SyncLiveAll();
                PersistLiveSessionIfPlaying();
            }
        }

        public void AdjustScore(Team? team, int delta)
        {
            if (team == null) return;
            _engine.AdjustTeamScore(team.Id, delta);
            StreamVM.NotifyScoreDelta(team.Name, delta);
            NotifyStatus($"{team.Name}: {(delta >= 0 ? "+" : "")}{delta} Punkte.");
            SyncLiveAll();
            PersistLiveSessionIfPlaying();
        }

        public void PersistLiveSessionIfPlaying()
        {
            if (Phase is GamePhase.Board or GamePhase.Question or GamePhase.Reveal)
                _storage.SaveLiveSession(_engine, _store.CurrentQuizFilePath);
            else
                _storage.ClearLiveSession();
        }

        // ===== E4: REMOTE-API (STREAM DECK / BITFOCUS COMPANION) =====
        public object BuildRemoteApiStatusSnapshot() => _dispatcher.Invoke(() => (object)new
        {
            ok = true,
            title = Package.Title,
            phase = Phase.ToString(),
            isIntermission = IsIntermissionActive,
            useChromaKey = Package.Design.UseChromaKeyBackground,
            showSafeArea = Package.Design.ShowSafeAreaGuides,
            currentTeam = CurrentTeam?.Name ?? string.Empty,
            activeCategory = StreamVM.ActiveCategoryTitle,
            activePoints = StreamVM.ActiveQuestionPoints,
            buzzerArmed = IsBuzzerArmed,
            buzzerWinner = ActiveBuzzerWinner?.TeamName ?? string.Empty,
            teams = Teams.Select(t => new { id = t.Id, name = t.Name, score = t.Score, color = t.ColorHex }).ToList()
        });

        public (bool Ok, string Message) HandleRemoteApiAction(string actionName, Action? shellUndoCallback = null) => _dispatcher.Invoke(() =>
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
                    if (shellUndoCallback != null) { shellUndoCallback(); return (true, "Rückgängig ausgeführt."); }
                    if (!CanLiveUndo) return (false, "Kein Schritt zum Rückgängigmachen.");
                    LiveUndo();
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
                    Package.Design.UseChromaKeyBackground = !Package.Design.UseChromaKeyBackground;
                    return (true, Package.Design.UseChromaKeyBackground ? "Chroma-Key aktiviert." : "Chroma-Key deaktiviert.");
                case "safearea-toggle":
                    Package.Design.ShowSafeAreaGuides = !Package.Design.ShowSafeAreaGuides;
                    return (true, Package.Design.ShowSafeAreaGuides ? "Safe-Area aktiv." : "Safe-Area aus.");
                default:
                    return (false, $"Unbekannte Aktion: {actionName}");
            }
        });

        // ===== L2 / W1: GEZIELTE LIVE-SYNC-METHODEN =====
        public void RequestSyncAll()
        {
            if (_syncPending) return;
            _syncPending = true;
            _dispatcher.BeginInvoke(() =>
            {
                _syncPending = false;
                SyncLiveAll();
            }, UiDispatchPriority.DataBind);
        }

        public void SyncGamePhaseUi()
        {
            OnPropertyChanged(nameof(Phase));
            OnPropertyChanged(nameof(IsSetupPhase));
            OnPropertyChanged(nameof(IsBoardPhase));
            OnPropertyChanged(nameof(IsQuestionPhase));
            OnPropertyChanged(nameof(IsRevealPhase));
            OnPropertyChanged(nameof(IsFinishedPhase));
            OnPropertyChanged(nameof(CurrentTeam));
            OnPropertyChanged(nameof(ActiveQuestion));
            OnPropertyChanged(nameof(CanLiveUndo));
            OnPropertyChanged(nameof(LiveProgressSummary));
            OnPropertyChanged(nameof(HasLiveShowProgress));
            OnPropertyChanged(nameof(IsLiveActionDockVisible));
            OnPropertyChanged(nameof(ShowLiveImageHintControls));
            OnPropertyChanged(nameof(ShowLiveMediaPlayer));
            OnPropertyChanged(nameof(IsOneShotReplayBlocked));
            OnPropertyChanged(nameof(ShowTeamBuzzerKeyBadges));
        }

        public void SyncBuzzerAndAnswerUi(bool invalidateCommands = true)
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
            if (invalidateCommands) _dispatcher.InvalidateCommands();
        }

        public void SyncLiveAll()
        {
            long startTicks = Stopwatch.GetTimestamp();
            StreamVM.SyncFromEngine(_engine);
            SyncGamePhaseUi();
            SyncBuzzerAndAnswerUi(invalidateCommands: false);
            _dispatcher.InvalidateCommands();
            _lastSyncAllDurationMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
        }

        public void RefreshLocalizedLabels()
        {
            LiveShow.RefreshLocalizedLabels();
            StreamVM.RefreshLocalizedLabels();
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
            OnPropertyChanged(nameof(LiveProgressSummary));
            OnPropertyChanged(nameof(AudioTestButtonLabel));
            OnPropertyChanged(nameof(SelectedMcHostHint));
            OnPropertyChanged(nameof(AnswerCorrectButtonLabel));
            OnPropertyChanged(nameof(AnswerWrongButtonLabel));
            StreamVM.SyncFromEngine(_engine);
            PushBuzzerWebState();
        }

        public void Dispose()
        {
            _messenger.UnregisterAll(this);
            _store.PropertyChanged -= OnStorePropertyChanged;
            _windowService.StreamWindowStateChanged -= OnStreamWindowStateChanged;
            LiveShow.Dispose();
            _audio.Dispose();
            _sfx.Dispose();
        }
    }
}
