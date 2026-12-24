// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Buzzer;
using QuizEngine.Services.Video;

namespace QuizEngine.ViewModels
{
    // Bündelt v3.0 Plattform-Integrationen: Hardware/Gamepad-Buzzer (E3), Stream-Deck Remote-API (E4), OBS WebSocket v5 (E5) & Video-Backend (E8)
    public sealed class PlatformIntegrationsViewModel : ObservableObject, IDisposable
    {
        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly Action<string> _setStatus;
        private readonly Action<string, ToastKind> _showToast;
        private readonly Action<Action> _dispatchToUi;

        private readonly BuzzerSourceManager _buzzerSources = new();
        private readonly XInputGamepadBuzzerSource _gamepadSource;
        private readonly RemoteControlApiServer _remoteApi = new();
        private readonly ObsWebSocketService _obs = new();

        private bool _enableGamepadBuzzer;
        private bool _isObsConnecting;

        public BuzzerSourceManager BuzzerSources => _buzzerSources;
        public RemoteControlApiServer RemoteApi => _remoteApi;
        public ObsWebSocketService ObsService => _obs;

        // ===== E3: GAMEPAD / HARDWARE-BUZZER =====
        public bool EnableGamepadBuzzer
        {
            get => _enableGamepadBuzzer;
            set
            {
                if (_enableGamepadBuzzer == value) return;
                if (value)
                {
                    if (!_gamepadSource.Start(out string err))
                    {
                        _showToast($"Gamepad-Buzzer nicht verfügbar: {err}", ToastKind.Warning);
                        OnPropertyChanged();
                        return;
                    }
                    _enableGamepadBuzzer = true;
                    _showToast("🎮 Gamepad-Buzzer aktiv (Controller 1–4 → Team 1–4).", ToastKind.Success);
                }
                else
                {
                    _gamepadSource.Stop();
                    _enableGamepadBuzzer = false;
                    _setStatus("Gamepad-Buzzer gestoppt.");
                }

                _userSettings.EnableGamepadBuzzer = _enableGamepadBuzzer;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(GamepadStatusLabel));
            }
        }

        public string GamepadStatusLabel => EnableGamepadBuzzer
            ? LocalizationService.T("🟢 XInput aktiv (Controller 1–4 → Team 1–4)", "🟢 XInput active (Controllers 1–4 → Teams 1–4)")
            : LocalizationService.T("Aus – Xbox/XInput-Controller für lokales Buzzern aktivierbar", "Off – Enable Xbox/XInput controllers for local buzzing");

        // ===== E4: STREAM DECK / COMPANION REMOTE-API =====
        public bool IsRemoteApiRunning => _remoteApi.IsRunning;
        public string RemoteApiUrl => _remoteApi.BaseUrl;
        public string RemoteApiToken => _remoteApi.ApiToken;
        public string RemoteApiButtonLabel => IsRemoteApiRunning
            ? LocalizationService.T("⏹ Remote-API stoppen", "⏹ Stop Remote API")
            : LocalizationService.T("🎛 Remote-API starten", "🎛 Start Remote API");
        public string RemoteApiStatusLabel => IsRemoteApiRunning
            ? LocalizationService.T(
                $"🟢 Aktiv auf {_remoteApi.BaseUrl} (Header: X-QuizEngine-Token)",
                $"🟢 Running at {_remoteApi.BaseUrl} (Header: X-QuizEngine-Token)")
            : LocalizationService.T(
                $"Gestoppt (Standard-Port {AppDefaults.DefaultRemoteApiPort}, nur localhost 127.0.0.1)",
                $"Stopped (default port {AppDefaults.DefaultRemoteApiPort}, localhost 127.0.0.1 only)");

        // ===== E5: OBS STUDIO WEBSOCKET v5 =====
        public string ObsWebSocketUrl
        {
            get => _userSettings.Obs.WebSocketUrl;
            set
            {
                string val = value?.Trim() ?? string.Empty;
                if (_userSettings.Obs.WebSocketUrl == val) return;
                _userSettings.Obs.WebSocketUrl = val;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public string ObsPassword
        {
            get => _userSettings.Obs.Password;
            set
            {
                string val = value ?? string.Empty;
                if (_userSettings.Obs.Password == val) return;
                _userSettings.Obs.Password = val;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public string ObsSetupScene
        {
            get => _userSettings.Obs.SetupScene;
            set { _userSettings.Obs.SetupScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public string ObsBoardScene
        {
            get => _userSettings.Obs.BoardScene;
            set { _userSettings.Obs.BoardScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public string ObsQuestionScene
        {
            get => _userSettings.Obs.QuestionScene;
            set { _userSettings.Obs.QuestionScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public string ObsRevealScene
        {
            get => _userSettings.Obs.RevealScene;
            set { _userSettings.Obs.RevealScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public string ObsFinishedScene
        {
            get => _userSettings.Obs.FinishedScene;
            set { _userSettings.Obs.FinishedScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public string ObsIntermissionScene
        {
            get => _userSettings.Obs.IntermissionScene;
            set { _userSettings.Obs.IntermissionScene = value ?? string.Empty; _settingsService.Save(_userSettings); OnPropertyChanged(); }
        }

        public bool IsObsConnected => _obs.IsConnected;
        public string ObsStatusText => string.Equals(_obs.StatusText, "Nicht verbunden", StringComparison.Ordinal)
            ? LocalizationService.T("Nicht verbunden", "Not connected")
            : _obs.StatusText;
        public string ObsConnectButtonLabel => _isObsConnecting
            ? LocalizationService.T("⏳ Verbinde…", "⏳ Connecting…")
            : (IsObsConnected
                ? LocalizationService.T("⏹ OBS trennen", "⏹ Disconnect OBS")
                : LocalizationService.T("🎥 Mit OBS verbinden", "🎥 Connect to OBS"));

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(GamepadStatusLabel));
            OnPropertyChanged(nameof(RemoteApiButtonLabel));
            OnPropertyChanged(nameof(RemoteApiStatusLabel));
            OnPropertyChanged(nameof(ObsStatusText));
            OnPropertyChanged(nameof(ObsConnectButtonLabel));
        }

        // ===== E8: VIDEO-BACKEND =====
        public string ActiveVideoBackendLabel => VideoBackendRegistry.ActiveBackend.DisplayName;
        public string ActiveVideoBackendNotes => VideoBackendRegistry.ActiveBackend.Notes;

        public ICommand ToggleRemoteApiCommand { get; }
        public ICommand CopyRemoteApiInfoCommand { get; }
        public ICommand ToggleObsConnectionCommand { get; }

        public PlatformIntegrationsViewModel(
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            Func<int, int?> mapGamepadIndexToTeamId,
            Action<int, string, string, long> onHardwareBuzz,
            Func<object> remoteStatusProvider,
            Func<string, (bool Ok, string Message)> remoteActionHandler,
            Action<string> setStatus,
            Action<string, ToastKind> showToast,
            Action<Action> dispatchToUi)
        {
            _settingsService = settingsService;
            _userSettings = userSettings;
            _setStatus = setStatus;
            _showToast = showToast;
            _dispatchToUi = dispatchToUi;

            _userSettings.Obs ??= new ObsSettings();

            _gamepadSource = new XInputGamepadBuzzerSource(mapGamepadIndexToTeamId);
            _buzzerSources.RegisterSource(_gamepadSource);
            _buzzerSources.BuzzReceived += (teamId, label, srcName, ticks) =>
                _dispatchToUi(() => onHardwareBuzz(teamId, label, srcName, ticks));

            if (string.IsNullOrWhiteSpace(_userSettings.RemoteApiToken))
            {
                _userSettings.RemoteApiToken = RemoteControlApiServer.GenerateSecureToken();
                _settingsService.Save(_userSettings);
            }
            _remoteApi.Configure(remoteStatusProvider, remoteActionHandler, _userSettings.RemoteApiToken);

            _obs.StatusChanged += _ => _dispatchToUi(() =>
            {
                OnPropertyChanged(nameof(IsObsConnected));
                OnPropertyChanged(nameof(ObsStatusText));
                OnPropertyChanged(nameof(ObsConnectButtonLabel));
                CommandManager.InvalidateRequerySuggested();
            });

            ToggleRemoteApiCommand = new RelayCommand(_ => ToggleRemoteApi());
            CopyRemoteApiInfoCommand = new RelayCommand(_ => CopyRemoteApiInfo(), _ => IsRemoteApiRunning);
            ToggleObsConnectionCommand = new RelayCommand(_ => _ = ToggleObsConnectionAsync(), _ => !_isObsConnecting);

            // Persistierte Einstellungen wiederherstellen (nur bei interaktivem Start; im Test sicher und non-blocking)
            if (_userSettings.EnableGamepadBuzzer && _gamepadSource.Start(out _))
            {
                _enableGamepadBuzzer = true;
            }
            if (_userSettings.EnableRemoteApi)
            {
                int port = _userSettings.RemoteApiPort > 0 ? _userSettings.RemoteApiPort : AppDefaults.DefaultRemoteApiPort;
                _remoteApi.Start(port, out _);
            }
        }

        public void ToggleRemoteApi()
        {
            if (IsRemoteApiRunning)
            {
                _remoteApi.Stop();
                _userSettings.EnableRemoteApi = false;
                _settingsService.Save(_userSettings);
                _setStatus("Lokale Remote-Steuer-API gestoppt.");
            }
            else
            {
                int port = _userSettings.RemoteApiPort > 0 ? _userSettings.RemoteApiPort : AppDefaults.DefaultRemoteApiPort;
                if (_remoteApi.Start(port, out string err))
                {
                    _userSettings.EnableRemoteApi = true;
                    _userSettings.RemoteApiToken = _remoteApi.ApiToken;
                    _settingsService.Save(_userSettings);
                    _showToast($"🎛 Remote-API läuft auf {_remoteApi.BaseUrl}", ToastKind.Success);
                }
                else
                {
                    _showToast($"Remote-API Start fehlgeschlagen: {err}", ToastKind.Error);
                }
            }

            OnPropertyChanged(nameof(IsRemoteApiRunning));
            OnPropertyChanged(nameof(RemoteApiUrl));
            OnPropertyChanged(nameof(RemoteApiToken));
            OnPropertyChanged(nameof(RemoteApiButtonLabel));
            OnPropertyChanged(nameof(RemoteApiStatusLabel));
            CommandManager.InvalidateRequerySuggested();
        }

        public void CopyRemoteApiInfo()
        {
            if (!IsRemoteApiRunning) return;
            try
            {
                string snippet = string.Format(
                    CultureInfo.InvariantCulture,
                    "URL: {0}\nToken-Header: X-QuizEngine-Token: {1}\nBeispiel: POST {0}/api/action/correct",
                    _remoteApi.BaseUrl,
                    _remoteApi.ApiToken);
                Clipboard.SetText(snippet);
                _showToast("📋 Remote-API URL & Token kopiert (bereit für Stream Deck / Companion).", ToastKind.Info);
            }
            catch (Exception ex)
            {
                AppLog.Warn("PlatformVM", "Zwischenablage nicht erreichbar.", ex);
            }
        }

        public async Task ToggleObsConnectionAsync()
        {
            if (_isObsConnecting) return;

            if (IsObsConnected)
            {
                await _obs.DisconnectAsync().ConfigureAwait(true);
                _setStatus("OBS Studio getrennt.");
                return;
            }

            _isObsConnecting = true;
            OnPropertyChanged(nameof(ObsConnectButtonLabel));
            CommandManager.InvalidateRequerySuggested();

            try
            {
                var (ok, msg) = await _obs.ConnectAsync(ObsWebSocketUrl, ObsPassword).ConfigureAwait(true);
                _showToast(ok ? $"🎥 {msg}" : $"OBS-Verbindung fehlgeschlagen: {msg}", ok ? ToastKind.Success : ToastKind.Warning);
            }
            finally
            {
                _isObsConnecting = false;
                OnPropertyChanged(nameof(IsObsConnected));
                OnPropertyChanged(nameof(ObsStatusText));
                OnPropertyChanged(nameof(ObsConnectButtonLabel));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        public void NotifyShowStateForObs(GamePhase phase, bool isIntermission)
        {
            if (!IsObsConnected) return;
            string targetScene = _userSettings.Obs.GetSceneForPhase(phase, isIntermission);
            if (string.IsNullOrWhiteSpace(targetScene)) return;
            _ = _obs.SwitchSceneAsync(targetScene);
        }

        public void Dispose()
        {
            _buzzerSources.Dispose();
            _remoteApi.Dispose();
            _obs.Dispose();
        }
    }
}
