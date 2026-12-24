// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows.Input;
using System.Windows.Threading;
using QuizEngine.Models;
using QuizEngine.Services;

namespace QuizEngine.ViewModels
{
    public sealed class BuzzerEntry
    {
        public int Order { get; init; }
        public int TeamId { get; init; }
        public string TeamName { get; init; } = string.Empty;
        public string TeamColorHex { get; init; } = "#38BDF8";
        public string PlayerName { get; init; } = string.Empty;
        public string Source { get; init; } = "Web";
        public long TimestampTicks { get; init; }
        public double DeltaSeconds { get; init; }

        public string DisplayLabel => Order == 1
            ? (string.IsNullOrWhiteSpace(PlayerName) ? $"#1 {TeamName}" : $"#1 {TeamName} ({PlayerName})")
            : (string.IsNullOrWhiteSpace(PlayerName)
                ? $"#{Order} {TeamName} (+{DeltaSeconds:0.00}s)"
                : $"#{Order} {TeamName} ({PlayerName}, +{DeltaSeconds:0.00}s)");
    }

    // Steuert Live-Timer, Start-Team-Auslosung, Audio-Vorlauf, Nur-1×-Hören-Sperre, echten Buzzer & spoilerfreien Steal
    public sealed class LiveShowController : ObservableObject, IDisposable
    {
        private static readonly int[] RollIntervalsMs = { 55, 65, 75, 90, 110, 130, 155, 190, 235, 295, 360 };

        private readonly GameEngine _engine;
        private readonly AudioEngine _audio;
        private readonly SoundEffectEngine _sfx;
        private readonly StreamViewModel _streamVm;
        private readonly ObservableCollection<Team> _teams;
        private readonly Func<QuizPackage> _getPackage;
        private readonly Action<string> _setStatus;
        private readonly Action _syncAll;
        private readonly Action _onCurrentTeamChanged;

        private readonly DispatcherTimer _audioCountdownTimer;
        private readonly DispatcherTimer _teamRollTimer;
        private readonly DispatcherTimer _answerTimer;
        private readonly Random _rng = new();

        private int _countdownSecondsRemaining;
        private bool _isRollingStartingTeam;
        private bool _hasRolledStartingTeam;
        private int _rollStepIndex;
        private int _rollDisplayIndex;
        private int _pendingFinalTeamIndex;
        private int _startingTeamIndex;
        private bool _isAnswerTimerRunning;
        private bool _answerTimerStartedForCurrentQuestion;

        // Nur-1x-Hören, Buzzer & spoilerfreier Steal-Schutz
        private int _oneShotPlayCount;
        private bool _oneShotManuallyUnlocked;
        private readonly HashSet<int> _failedTeamIds = new();
        private int? _lastFailedTeamId;
        private bool _isStealRoundActive;
        private bool _isBuzzerArmed;
        private BuzzerEntry? _activeBuzzerWinner;

        public ObservableCollection<Team> EligibleStealTeams { get; } = new();
        public ObservableCollection<BuzzerEntry> BuzzerQueue { get; } = new();

        public event Action<BuzzerEntry>? BuzzerLocked;
        public event Action? BuzzerStateChanged;

        public int CountdownSecondsRemaining
        {
            get => _countdownSecondsRemaining;
            private set
            {
                if (_countdownSecondsRemaining == value) return;
                _countdownSecondsRemaining = Math.Max(0, value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsAudioCountdownActive));
                OnPropertyChanged(nameof(CountdownStatusText));
                _streamVm.CountdownSecondsRemaining = _countdownSecondsRemaining;
            }
        }

        public bool IsAudioCountdownActive => CountdownSecondsRemaining > 0;
        public string CountdownStatusText => CountdownSecondsRemaining > 0
            ? LocalizationService.T(
                $"⏳ {(_streamVm.HasActiveQuestionVideo ? "Video" : "Audio")} startet in {CountdownSecondsRemaining} Sek. (Leertaste = sofort)",
                $"⏳ {(_streamVm.HasActiveQuestionVideo ? "Video" : "Audio")} starts in {CountdownSecondsRemaining}s (Space = now)")
            : string.Empty;

        public bool IsRollingStartingTeam
        {
            get => _isRollingStartingTeam;
            private set { _isRollingStartingTeam = value; OnPropertyChanged(); OnPropertyChanged(nameof(StartingTeamStatusText)); }
        }

        public bool HasRolledStartingTeam
        {
            get => _hasRolledStartingTeam;
            private set { _hasRolledStartingTeam = value; OnPropertyChanged(); OnPropertyChanged(nameof(StartingTeamStatusText)); }
        }

        public int StartingTeamIndex
        {
            get => _startingTeamIndex;
            set { _startingTeamIndex = value; OnPropertyChanged(); OnPropertyChanged(nameof(StartingTeamStatusText)); }
        }

        public string StartingTeamStatusText
        {
            get
            {
                if (IsRollingStartingTeam && _teams.Count > 0)
                    return LocalizationService.T(
                        $"🎲 Würfelt aus: {_teams[Math.Clamp(_rollDisplayIndex, 0, _teams.Count - 1)].Name}...",
                        $"🎲 Rolling: {_teams[Math.Clamp(_rollDisplayIndex, 0, _teams.Count - 1)].Name}...");
                if (HasRolledStartingTeam && StartingTeamIndex >= 0 && StartingTeamIndex < _teams.Count)
                    return LocalizationService.T(
                        $"🎲 Ausgelost: {_teams[StartingTeamIndex].Name} beginnt (reihum)",
                        $"🎲 Selected: {_teams[StartingTeamIndex].Name} starts (rotates)");
                return LocalizationService.T("🎲 Start-Team: wird vor Start ausgewürfelt", "🎲 Starting team: rolled before start");
            }
        }

        public bool IsAnswerTimerRunning
        {
            get => _isAnswerTimerRunning;
            private set
            {
                if (_isAnswerTimerRunning == value) return;
                _isAnswerTimerRunning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AnswerTimerToggleLabel));
            }
        }

        public string AnswerTimerToggleLabel => IsAnswerTimerRunning
            ? LocalizationService.T("⏸ Timer Pause", "⏸ Pause Timer")
            : LocalizationService.T("▶ Timer Start", "▶ Start Timer");

        public bool IsOneShotReplayBlocked =>
            _engine.Phase == GamePhase.Question &&
            _engine.ActiveQuestion is { IsSpecialQuestion: true, IsOneShotAudio: true } &&
            _oneShotPlayCount >= 1 &&
            !_oneShotManuallyUnlocked;

        public int? FailedTeamId => _lastFailedTeamId;
        public IReadOnlyCollection<int> LockedOutTeamIds => _failedTeamIds;

        public bool IsStealRoundActive
        {
            get => _isStealRoundActive;
            private set
            {
                if (_isStealRoundActive == value) return;
                _isStealRoundActive = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BuzzerDockHeadline));
            }
        }

        public bool IsBuzzerArmed
        {
            get => _isBuzzerArmed;
            private set
            {
                if (_isBuzzerArmed == value) return;
                _isBuzzerArmed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BuzzerArmToggleLabel));
                OnPropertyChanged(nameof(BuzzerDockHeadline));
            }
        }

        public BuzzerEntry? ActiveBuzzerWinner
        {
            get => _activeBuzzerWinner;
            private set
            {
                if (ReferenceEquals(_activeBuzzerWinner, value)) return;
                _activeBuzzerWinner = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasBuzzerWinner));
                OnPropertyChanged(nameof(BuzzerWinnerSummary));
                OnPropertyChanged(nameof(BuzzerDockHeadline));
            }
        }

        public bool HasBuzzerWinner => ActiveBuzzerWinner != null;
        public string BuzzerArmToggleLabel => IsBuzzerArmed
            ? LocalizationService.T("🔒 Buzzer sperren", "🔒 Lock Buzzer")
            : LocalizationService.T("⚡ Buzzer freigeben", "⚡ Arm Buzzer");
        public string BuzzerWinnerSummary => ActiveBuzzerWinner == null
            ? string.Empty
            : (string.IsNullOrWhiteSpace(ActiveBuzzerWinner.PlayerName)
                ? $"🔔 {ActiveBuzzerWinner.TeamName} ({ActiveBuzzerWinner.Source})"
                : $"🔔 {ActiveBuzzerWinner.TeamName} · {ActiveBuzzerWinner.PlayerName}");

        public string BuzzerDockHeadline
        {
            get
            {
                if (ActiveBuzzerWinner != null)
                    return IsStealRoundActive
                        ? LocalizationService.T("⚡ ABSTAUBER GEBUZZERT", "⚡ STEAL BUZZED IN")
                        : LocalizationService.T("🔔 BUZZER AUSGELÖST", "🔔 BUZZER TRIGGERED");
                if (IsStealRoundActive)
                    return IsBuzzerArmed
                        ? LocalizationService.T("⚡ ABSTAUBER-RUNDE · BUZZER FREI", "⚡ STEAL ROUND · BUZZER ARMED")
                        : LocalizationService.T("⚡ ABSTAUBER-RUNDE (TEAM WÄHLEN)", "⚡ STEAL ROUND (PICK TEAM)");
                return IsBuzzerArmed
                    ? LocalizationService.T("🔔 ALLE TEAMS · BUZZER FREI", "🔔 ALL TEAMS · BUZZER ARMED")
                    : LocalizationService.T("🔔 BUZZER GESPERRT", "🔔 BUZZER LOCKED");
            }
        }

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(CountdownStatusText));
            OnPropertyChanged(nameof(StartingTeamStatusText));
            OnPropertyChanged(nameof(AnswerTimerToggleLabel));
            OnPropertyChanged(nameof(BuzzerArmToggleLabel));
            OnPropertyChanged(nameof(BuzzerDockHeadline));
        }

        public LiveShowController(
            GameEngine engine,
            AudioEngine audio,
            SoundEffectEngine sfx,
            StreamViewModel streamVm,
            ObservableCollection<Team> teams,
            Func<QuizPackage> getPackage,
            Action<string> setStatus,
            Action syncAll,
            Action onCurrentTeamChanged)
        {
            _engine = engine;
            _audio = audio;
            _sfx = sfx;
            _streamVm = streamVm;
            _teams = teams;
            _getPackage = getPackage;
            _setStatus = setStatus;
            _syncAll = syncAll;
            _onCurrentTeamChanged = onCurrentTeamChanged;

            _audioCountdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _audioCountdownTimer.Tick += OnAudioCountdownTick;

            _teamRollTimer = new DispatcherTimer();
            _teamRollTimer.Tick += OnTeamRollTick;

            _answerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _answerTimer.Tick += OnAnswerTimerTick;
        }

        public void ResetQuestionTransientState()
        {
            _oneShotPlayCount = 0;
            _oneShotManuallyUnlocked = false;
            _answerTimerStartedForCurrentQuestion = false;
            _failedTeamIds.Clear();
            _lastFailedTeamId = null;
            IsStealRoundActive = false;
            IsBuzzerArmed = false;
            ActiveBuzzerWinner = null;
            BuzzerQueue.Clear();
            _streamVm.ClearStealAndBuzzerOverlays();
            RebuildEligibleStealTeams();
            OnPropertyChanged(nameof(IsOneShotReplayBlocked));
            BuzzerStateChanged?.Invoke();
        }

        public bool IsBuzzerModeQuestion(QuestionTile? tile) =>
            tile != null && (_getPackage().EnableGlobalBuzzer || (tile.IsSpecialQuestion && tile.IsAllTeamsBuzzer));

        public void ConfigureBuzzerForOpenedQuestion(QuestionTile tile)
        {
            ResetQuestionTransientState();
            IsBuzzerArmed = IsBuzzerModeQuestion(tile);
            RebuildEligibleStealTeams();
            BuzzerStateChanged?.Invoke();
        }

        public void MarkTeamFailedForSteal(int teamId)
        {
            _failedTeamIds.Add(teamId);
            _lastFailedTeamId = teamId;
            RebuildEligibleStealTeams();
            BuzzerStateChanged?.Invoke();
        }

        public bool EnterSpoilerFreeStealRound(int failedTeamId, bool stealHalfPoints)
        {
            _failedTeamIds.Add(failedTeamId);
            _lastFailedTeamId = failedTeamId;
            ActiveBuzzerWinner = null;
            BuzzerQueue.Clear();
            _streamVm.ClearBuzzerWinner();
            IsStealRoundActive = true;
            RebuildEligibleStealTeams();

            if (EligibleStealTeams.Count == 0)
            {
                IsStealRoundActive = false;
                IsBuzzerArmed = false;
                _streamVm.ClearStealAndBuzzerOverlays();
                BuzzerStateChanged?.Invoke();
                return false;
            }

            IsBuzzerArmed = true;
            string teamNames = string.Join(" · ", EligibleStealTeams.Select(t => t.Name));
            string ptsHint = stealHalfPoints ? LocalizationService.T(" (50% Punkte)", " (50% points)") : "";
            _streamVm.SetStealRoundState(true, LocalizationService.T(
                $"Andere Teams können jetzt klauen{ptsHint}: {teamNames}",
                $"Other teams can steal now{ptsHint}: {teamNames}"));
            BuzzerStateChanged?.Invoke();
            return true;
        }

        public bool TryRegisterBuzz(int teamId, string playerName = "", string source = "Web", long? timestampTicks = null)
        {
            if (_engine.Phase != GamePhase.Question || _engine.ActiveQuestion == null) return false;
            if (!IsBuzzerArmed) return false;
            if (_failedTeamIds.Contains(teamId)) return false;

            var team = _teams.FirstOrDefault(t => t.Id == teamId);
            if (team == null) return false;

            // Doppeltes Buzzern desselben Teams in derselben Runde ignorieren
            if (BuzzerQueue.Any(b => b.TeamId == teamId)) return false;

            long nowTicks = timestampTicks ?? Stopwatch.GetTimestamp();
            double deltaSec = 0.0;
            if (BuzzerQueue.Count > 0)
            {
                deltaSec = Math.Max(0.0, (double)(nowTicks - BuzzerQueue[0].TimestampTicks) / Stopwatch.Frequency);
            }

            var entry = new BuzzerEntry
            {
                Order = BuzzerQueue.Count + 1,
                TeamId = team.Id,
                TeamName = team.Name,
                TeamColorHex = team.ColorHex,
                PlayerName = (playerName ?? string.Empty).Trim(),
                Source = string.IsNullOrWhiteSpace(source) ? "Web" : source,
                TimestampTicks = nowTicks,
                DeltaSeconds = deltaSec
            };

            BuzzerQueue.Add(entry);

            if (ActiveBuzzerWinner == null)
            {
                ActiveBuzzerWinner = entry;
                _sfx.Play(SoundEffectType.Buzzer);
                _streamVm.SetBuzzerWinner(entry.TeamName, entry.TeamColorHex, entry.PlayerName);
                _setStatus(string.IsNullOrWhiteSpace(entry.PlayerName)
                    ? $"🔔 {entry.TeamName} hat gebuzzert! ({entry.Source})"
                    : $"🔔 {entry.TeamName} ({entry.PlayerName}) hat gebuzzert!");
                BuzzerLocked?.Invoke(entry);
            }

            BuzzerStateChanged?.Invoke();
            CommandManager.InvalidateRequerySuggested();
            return true;
        }

        public void ResetBuzzerForRemainingTeams(bool arm = true)
        {
            ActiveBuzzerWinner = null;
            BuzzerQueue.Clear();
            _streamVm.ClearBuzzerWinner();
            RebuildEligibleStealTeams();
            IsBuzzerArmed = arm && _engine.Phase == GamePhase.Question && EligibleStealTeams.Count > 0;
            BuzzerStateChanged?.Invoke();
            CommandManager.InvalidateRequerySuggested();
        }

        public void ToggleManualBuzzerArm()
        {
            if (_engine.Phase != GamePhase.Question) return;
            if (IsBuzzerArmed)
            {
                IsBuzzerArmed = false;
                _setStatus("🔒 Buzzer vom Host gesperrt.");
            }
            else
            {
                ActiveBuzzerWinner = null;
                BuzzerQueue.Clear();
                _streamVm.ClearBuzzerWinner();
                RebuildEligibleStealTeams();
                IsBuzzerArmed = EligibleStealTeams.Count > 0;
                _setStatus(LocalizationService.T(
                    "⚡ Buzzer für alle berechtigten Teams freigegeben!",
                    "⚡ Buzzer armed for all eligible teams!"));
            }
            BuzzerStateChanged?.Invoke();
            CommandManager.InvalidateRequerySuggested();
        }

        public void RebuildEligibleStealTeams()
        {
            EligibleStealTeams.Clear();
            bool filterFailed = _failedTeamIds.Count > 0 &&
                                (IsStealRoundActive
                                 || _engine.Phase == GamePhase.Question
                                 || (_engine.Phase == GamePhase.Reveal && _streamVm.LastAnswerWasCorrect == false));

            foreach (var team in _teams)
            {
                if (filterFailed && _failedTeamIds.Contains(team.Id))
                    continue;
                EligibleStealTeams.Add(team);
            }
        }

        public void NotifyAudioPlaybackFinishedInQuestion()
        {
            if (_engine.Phase != GamePhase.Question || _engine.ActiveQuestion == null) return;

            if (_engine.ActiveQuestion.IsSpecialQuestion && _engine.ActiveQuestion.IsOneShotAudio)
            {
                _oneShotPlayCount++;
                OnPropertyChanged(nameof(IsOneShotReplayBlocked));
                CommandManager.InvalidateRequerySuggested();
                if (IsOneShotReplayBlocked)
                {
                    _setStatus(LocalizationService.T(
                        "🎧 Nur 1× Hören: Hörprobe abgeschlossen (Replay gesperrt – Host kann bei Bedarf entsperren).",
                        "🎧 Play Once Only: Clip finished (replay locked – host can unlock if needed)."));
                }
            }

            // Antwort-Timer bei Audio-Fragen automatisch starten, sobald der Ausschnitt durchgelaufen ist
            if (_streamVm.AnswerTimerTotalSeconds > 0 && !_answerTimerStartedForCurrentQuestion)
            {
                StartAnswerTimer();
            }
        }

        public void UnlockOneShotReplay()
        {
            _oneShotManuallyUnlocked = true;
            OnPropertyChanged(nameof(IsOneShotReplayBlocked));
            _setStatus(LocalizationService.T(
                "🔓 Nur-1×-Hören-Sperre für diese Kachel vom Host entsperrt.",
                "🔓 Play-once lock unlocked for this tile by host."));
            CommandManager.InvalidateRequerySuggested();
        }

        // ===== ANTWORT-TIMER =====
        public void SetupAnswerTimerForTile(QuestionTile tile, int defaultTimerSeconds)
        {
            int sec = tile.AnswerTimerSeconds > 0 ? tile.AnswerTimerSeconds : defaultTimerSeconds;
            _streamVm.AnswerTimerTotalSeconds = sec;
            _streamVm.AnswerTimerRemainingSeconds = sec;
            _answerTimer.Stop();
            IsAnswerTimerRunning = false;
            _answerTimerStartedForCurrentQuestion = false;
        }

        public void StartAnswerTimer()
        {
            if (_streamVm.AnswerTimerTotalSeconds <= 0) return;
            if (_streamVm.AnswerTimerRemainingSeconds <= 0)
                _streamVm.AnswerTimerRemainingSeconds = _streamVm.AnswerTimerTotalSeconds;
            _answerTimerStartedForCurrentQuestion = true;
            _answerTimer.Start();
            IsAnswerTimerRunning = true;
        }

        public void ToggleAnswerTimer()
        {
            if (IsAnswerTimerRunning)
            {
                _answerTimer.Stop();
                IsAnswerTimerRunning = false;
            }
            else
            {
                StartAnswerTimer();
            }
        }

        public void ResetAnswerTimer()
        {
            _answerTimer.Stop();
            IsAnswerTimerRunning = false;
            _streamVm.AnswerTimerRemainingSeconds = _streamVm.AnswerTimerTotalSeconds;
        }

        public void StopAnswerTimer()
        {
            _answerTimer.Stop();
            IsAnswerTimerRunning = false;
            _streamVm.AnswerTimerTotalSeconds = 0;
            _streamVm.AnswerTimerRemainingSeconds = 0;
        }

        private void OnAnswerTimerTick(object? sender, EventArgs e)
        {
            if (_engine.Phase != GamePhase.Question) { StopAnswerTimer(); return; }

            if (_streamVm.AnswerTimerRemainingSeconds > 1)
            {
                _streamVm.AnswerTimerRemainingSeconds--;
                if (_streamVm.AnswerTimerRemainingSeconds <= 5)
                    _sfx.Play(SoundEffectType.TimerTick);
            }
            else
            {
                _streamVm.AnswerTimerRemainingSeconds = 0;
                _answerTimer.Stop();
                IsAnswerTimerRunning = false;
                _sfx.Play(SoundEffectType.TimeUp);
                _setStatus("⏰ Zeit abgelaufen!");
            }
        }

        // ===== 5-SEKUNDEN AUDIO-VORLAUF =====
        public void StartAudioCountdown(int seconds)
        {
            _audioCountdownTimer.Stop();
            CountdownSecondsRemaining = Math.Max(1, seconds);
            _audioCountdownTimer.Start();
        }

        public void CancelAudioCountdown()
        {
            _audioCountdownTimer.Stop();
            CountdownSecondsRemaining = 0;
        }

        private void OnAudioCountdownTick(object? sender, EventArgs e)
        {
            if (_engine.Phase != GamePhase.Question) { CancelAudioCountdown(); return; }

            if (CountdownSecondsRemaining > 1)
            {
                CountdownSecondsRemaining--;
            }
            else
            {
                CancelAudioCountdown();
                if (_streamVm.HasActiveQuestionVideo)
                {
                    if (!_streamVm.IsQuestionVideoPlaying)
                    {
                        _streamVm.PlayQuestionVideo();
                        _setStatus($"🎬 Spielt Frage-Video: {_engine.ActiveQuestion?.AudioFileName} ({_engine.ActiveQuestion?.EffectivePoints} Punkte)");
                    }
                }
                else if (!_audio.IsPlaying)
                {
                    _audio.TogglePlayPause();
                    _setStatus($"Spielt: {_engine.ActiveQuestion?.AudioFileName} ({_engine.ActiveQuestion?.EffectivePoints} Punkte)");
                }
            }
        }

        // ===== START-TEAM AUSLOSUNG =====
        public void StartTeamRoll()
        {
            if (_teams.Count < 2) return;

            _teamRollTimer.Stop();
            _pendingFinalTeamIndex = _rng.Next(_teams.Count);
            _rollStepIndex = 0;
            _rollDisplayIndex = _rng.Next(_teams.Count);
            HasRolledStartingTeam = false;
            IsRollingStartingTeam = true;

            _engine.InitializePreview(_getPackage(), _teams.ToList());
            _engine.SetPreviewCurrentTeam(_rollDisplayIndex);
            _streamVm.SetTeamRollState(isRolling: true, isRolled: false, highlightedTeam: _teams[_rollDisplayIndex]);
            _sfx.Play(SoundEffectType.DiceTick);
            _onCurrentTeamChanged();
            OnPropertyChanged(nameof(StartingTeamStatusText));
            _setStatus("🎲 Start-Team wird ausgelost...");

            _teamRollTimer.Interval = TimeSpan.FromMilliseconds(RollIntervalsMs[0]);
            _teamRollTimer.Start();
            CommandManager.InvalidateRequerySuggested();
        }

        public int ResolveStartingTeamForGameStart(bool isSetupPhase)
        {
            if (IsRollingStartingTeam)
            {
                _teamRollTimer.Stop();
                IsRollingStartingTeam = false;
                StartingTeamIndex = Math.Clamp(_pendingFinalTeamIndex, 0, Math.Max(0, _teams.Count - 1));
                HasRolledStartingTeam = true;
            }
            else if (!isSetupPhase || !HasRolledStartingTeam)
            {
                StartingTeamIndex = _teams.Count > 0 ? _rng.Next(_teams.Count) : 0;
                HasRolledStartingTeam = true;
            }
            return StartingTeamIndex;
        }

        public void ResetStartingTeamRoll()
        {
            _teamRollTimer.Stop();
            IsRollingStartingTeam = false;
            HasRolledStartingTeam = false;
            _streamVm.ClearTeamRollState();
            OnPropertyChanged(nameof(StartingTeamStatusText));
        }

        private void OnTeamRollTick(object? sender, EventArgs e)
        {
            if (_teams.Count == 0) { ResetStartingTeamRoll(); return; }

            _rollStepIndex++;
            if (_rollStepIndex < RollIntervalsMs.Length)
            {
                int nextIdx;
                if (_teams.Count > 1)
                {
                    do { nextIdx = _rng.Next(_teams.Count); } while (nextIdx == _rollDisplayIndex);
                }
                else nextIdx = 0;

                _rollDisplayIndex = nextIdx;
                _engine.SetPreviewCurrentTeam(_rollDisplayIndex);
                _streamVm.SetTeamRollState(isRolling: true, isRolled: false, highlightedTeam: _teams[_rollDisplayIndex]);
                _sfx.Play(SoundEffectType.DiceTick);
                _onCurrentTeamChanged();
                OnPropertyChanged(nameof(StartingTeamStatusText));

                _teamRollTimer.Interval = TimeSpan.FromMilliseconds(RollIntervalsMs[_rollStepIndex]);
            }
            else
            {
                FinishTeamRoll();
            }
        }

        private void FinishTeamRoll()
        {
            _teamRollTimer.Stop();
            if (_teams.Count == 0) return;

            int winner = Math.Clamp(_pendingFinalTeamIndex, 0, _teams.Count - 1);
            StartingTeamIndex = winner;
            _rollDisplayIndex = winner;
            IsRollingStartingTeam = false;
            HasRolledStartingTeam = true;

            _engine.SetPreviewCurrentTeam(winner);
            _streamVm.SetTeamRollState(isRolling: false, isRolled: true, highlightedTeam: _teams[winner]);
            _sfx.Play(SoundEffectType.DiceWinner);
            _setStatus(LocalizationService.T(
                $"🎲 Ausgewürfelt: {_teams[winner].Name} beginnt das Quiz! (Danach geht es reihum weiter.)",
                $"🎲 Rolled: {_teams[winner].Name} starts the quiz! (Turns then rotate in order.)"));
            _syncAll();
        }

        public void Dispose()
        {
            _audioCountdownTimer.Stop();
            _teamRollTimer.Stop();
            _answerTimer.Stop();
        }
    }
}
