// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // U6 (Erststart-Assistent) & U9 (Globale UI-Skalierung 90–125 %)
    public sealed partial class ShellExperienceViewModel : ToolkitObservableObject
    {
        public static readonly IReadOnlyList<int> AllowedScalePresets = [90, 100, 110, 125];

        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly IUiDispatcher _dispatcher;
        private readonly Action<string> _setStatus;
        private readonly Action _loadDemoAction;
        private readonly Action _openAudioDrawerAction;
        private readonly Action _startBuzzerAction;

        private int _uiScalePercent;

        [ObservableProperty]
        private bool _isOnboardingVisible;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOnboardingStep0))]
        [NotifyPropertyChangedFor(nameof(IsOnboardingStep1))]
        [NotifyPropertyChangedFor(nameof(IsOnboardingStep2))]
        [NotifyPropertyChangedFor(nameof(CanGoOnboardingPrev))]
        [NotifyPropertyChangedFor(nameof(IsOnboardingLastStep))]
        private int _onboardingStep;

        public IReadOnlyList<int> ScalePresets => AllowedScalePresets;

        public int UiScalePercent
        {
            get => _uiScalePercent;
            set
            {
                int clamped = ClampUiScale(value);
                if (_uiScalePercent == clamped) return;
                _uiScalePercent = clamped;
                _userSettings.UiScalePercent = clamped;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(UiScaleFactor));
                OnPropertyChanged(nameof(UiScaleLabel));
                _setStatus(LocalizationService.T(
                    $"🔎 UI-Skalierung auf {clamped} % gesetzt.",
                    $"🔎 UI scale set to {clamped}%."));
            }
        }

        public double UiScaleFactor => UiScalePercent / 100.0;
        public string UiScaleLabel => $"{UiScalePercent} %";

        public bool IsOnboardingStep0 => OnboardingStep == 0;
        public bool IsOnboardingStep1 => OnboardingStep == 1;
        public bool IsOnboardingStep2 => OnboardingStep == 2;
        public bool CanGoOnboardingPrev => OnboardingStep > 0;
        public bool IsOnboardingLastStep => OnboardingStep >= 2;

        public ICommand SetUiScaleCommand { get; }
        public ICommand NextOnboardingStepCommand { get; }
        public ICommand PrevOnboardingStepCommand { get; }
        public ICommand FinishOnboardingCommand { get; }
        public ICommand ReopenOnboardingCommand { get; }
        public ICommand OnboardingLoadDemoCommand { get; }
        public ICommand OnboardingOpenAudioCommand { get; }
        public ICommand OnboardingStartBuzzerCommand { get; }

        public ShellExperienceViewModel(
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            IDialogService dialogService,
            IUiDispatcher dispatcher,
            Action<string> setStatus,
            Action loadDemoAction,
            Action openAudioDrawerAction,
            Action startBuzzerAction)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _userSettings = userSettings ?? throw new ArgumentNullException(nameof(userSettings));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
            _loadDemoAction = loadDemoAction ?? throw new ArgumentNullException(nameof(loadDemoAction));
            _openAudioDrawerAction = openAudioDrawerAction ?? throw new ArgumentNullException(nameof(openAudioDrawerAction));
            _startBuzzerAction = startBuzzerAction ?? throw new ArgumentNullException(nameof(startBuzzerAction));

            _uiScalePercent = ClampUiScale(_userSettings.UiScalePercent);
            // U6: Nur beim allerersten interaktiven Start automatisch öffnen (stört niemals Headless-Unit-Tests)
            _isOnboardingVisible = !_userSettings.HasCompletedOnboarding && (dialogService?.HasInteractiveWindow ?? false);

            SetUiScaleCommand = new RelayCommand(p =>
            {
                if (p != null && int.TryParse(p.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct))
                    UiScalePercent = pct;
            });

            NextOnboardingStepCommand = new RelayCommand(_ =>
            {
                if (OnboardingStep < 2) OnboardingStep++;
                else CompleteOnboarding();
            });

            PrevOnboardingStepCommand = new RelayCommand(_ =>
            {
                if (OnboardingStep > 0) OnboardingStep--;
            }, _ => CanGoOnboardingPrev);

            FinishOnboardingCommand = new RelayCommand(_ => CompleteOnboarding());
            ReopenOnboardingCommand = new RelayCommand(_ => ReopenOnboarding());

            OnboardingLoadDemoCommand = new RelayCommand(_ =>
            {
                CompleteOnboarding();
                _loadDemoAction();
            });
            OnboardingOpenAudioCommand = new RelayCommand(_ =>
            {
                CompleteOnboarding();
                _openAudioDrawerAction();
            });
            OnboardingStartBuzzerCommand = new RelayCommand(_ =>
            {
                CompleteOnboarding();
                _startBuzzerAction();
            });
        }

        partial void OnOnboardingStepChanged(int value) => _dispatcher.InvalidateCommands();

        public static int ClampUiScale(int percent) => percent switch
        {
            <= 94 => 90,
            <= 104 => 100,
            <= 117 => 110,
            _ => 125
        };

        public void StepUiScale(int direction)
        {
            int idx = 1;
            for (int i = 0; i < AllowedScalePresets.Count; i++)
            {
                if (AllowedScalePresets[i] == UiScalePercent) { idx = i; break; }
            }
            int nextIdx = Math.Clamp(idx + Math.Sign(direction), 0, AllowedScalePresets.Count - 1);
            UiScalePercent = AllowedScalePresets[nextIdx];
        }

        public void ResetUiScale() => UiScalePercent = 100;

        public void CompleteOnboarding()
        {
            IsOnboardingVisible = false;
            if (!_userSettings.HasCompletedOnboarding)
            {
                _userSettings.HasCompletedOnboarding = true;
                _settingsService.Save(_userSettings);
            }
        }

        public void ReopenOnboarding()
        {
            OnboardingStep = 0;
            IsOnboardingVisible = true;
        }
    }
}
