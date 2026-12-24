// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.Services.Buzzer;
using QuizEngine.Services.Video;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // Bündelt v3.0/v3.1 Plattform-Integrationen: Hardware/Gamepad/Serial-Buzzer (E3), Remote-API (E4), OBS WebSocket v5 (E5) & Video-Backend (E8)
    public sealed partial class PlatformIntegrationsViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly Action<string> _setStatus;
        private readonly Action<string, ToastKind> _showToast;
        private readonly Action<Action> _dispatchToUi;
        private readonly IDialogService _dialogService;
        private readonly IUiDispatcher _dispatcher;

        private readonly BuzzerSourceManager _buzzerSources = new();
        private readonly XInputGamepadBuzzerSource _gamepadSource;
        private readonly SerialBuzzerSource _serialSource;
        private readonly RemoteControlApiServer _remoteApi = new();
        private readonly ObsWebSocketService _obs = new();
        private readonly Action? _onVideoBackendChanged;

        private bool _enableGamepadBuzzer;
        private bool _enableSerialBuzzer;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ObsConnectButtonLabel))]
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

        // ===== E3: SERIELLER HARDWARE-BUZZER (ARDUINO / ESP32 / COM-PORT) =====
        public ObservableCollection<string> AvailableSerialPorts { get; } = [];
        public SerialBuzzerSource SerialBuzzer => _serialSource;

        public string SerialBuzzerPort
        {
            get => _userSettings.SerialBuzzerPort;
            set
            {
                string port = string.IsNullOrWhiteSpace(value) ? "COM3" : value.Trim().ToUpperInvariant();
                if (_userSettings.SerialBuzzerPort == port) return;
                bool wasActive = EnableSerialBuzzer;
                if (wasActive) _serialSource.Stop();
                _userSettings.SerialBuzzerPort = port;
                _serialSource.PortName = port;
                _settingsService.Save(_userSettings);
                if (wasActive && !_serialSource.Start(out string err))
                {
                    _enableSerialBuzzer = false;
                    _userSettings.EnableSerialBuzzer = false;
                    _settingsService.Save(_userSettings);
                    _showToast($"Serial-Buzzer auf {port} fehlgeschlagen: {err}", ToastKind.Warning);
                    OnPropertyChanged(nameof(EnableSerialBuzzer));
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(SerialStatusLabel));
            }
        }

        public int SerialBuzzerBaudRate
        {
            get => _userSettings.SerialBuzzerBaudRate > 0 ? _userSettings.SerialBuzzerBaudRate : 9600;
            set
            {
                int baud = Math.Clamp(value, 1200, 115200);
                if (_userSettings.SerialBuzzerBaudRate == baud) return;
                _userSettings.SerialBuzzerBaudRate = baud;
                _serialSource.BaudRate = baud;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(SerialStatusLabel));
            }
        }

        public bool EnableSerialBuzzer
        {
            get => _enableSerialBuzzer;
            set
            {
                if (_enableSerialBuzzer == value) return;
                if (value)
                {
                    _serialSource.PortName = SerialBuzzerPort;
                    _serialSource.BaudRate = SerialBuzzerBaudRate;
                    if (!_serialSource.Start(out string err))
                    {
                        _showToast(err, ToastKind.Warning);
                        OnPropertyChanged();
                        return;
                    }
                    _enableSerialBuzzer = true;
                    _showToast($"🔌 Serial-Buzzer aktiv auf {SerialBuzzerPort} ({SerialBuzzerBaudRate} Baud).", ToastKind.Success);
                }
                else
                {
                    _serialSource.Stop();
                    _enableSerialBuzzer = false;
                    _setStatus("Serieller Hardware-Buzzer gestoppt.");
                }

                _userSettings.EnableSerialBuzzer = _enableSerialBuzzer;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
                OnPropertyChanged(nameof(SerialStatusLabel));
            }
        }

        public string SerialStatusLabel => EnableSerialBuzzer
            ? LocalizationService.T(
                $"🟢 Aktiv auf {SerialBuzzerPort} ({SerialBuzzerBaudRate} Baud · Protokoll: BUZZ:1..12)",
                $"🟢 Active on {SerialBuzzerPort} ({SerialBuzzerBaudRate} baud · Protocol: BUZZ:1..12)")
            : LocalizationService.T(
                "Aus – Arduino/ESP32 über COM-Port (Zeilen wie BUZZ:1 oder TEAM:2:Name)",
                "Off – Arduino/ESP32 over COM port (lines like BUZZ:1 or TEAM:2:Name)");

        public void RefreshSerialPorts()
        {
            AvailableSerialPorts.Clear();
            foreach (string port in SerialBuzzerSource.GetAvailablePortNames())
                AvailableSerialPorts.Add(port);
            if (!string.IsNullOrWhiteSpace(SerialBuzzerPort) && !AvailableSerialPorts.Contains(SerialBuzzerPort))
                AvailableSerialPorts.Add(SerialBuzzerPort);
        }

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
        public string ObsConnectButtonLabel => IsObsConnecting
            ? LocalizationService.T("⏳ Verbinde…", "⏳ Connecting…")
            : (IsObsConnected
                ? LocalizationService.T("⏹ OBS trennen", "⏹ Disconnect OBS")
                : LocalizationService.T("🎥 Mit OBS verbinden", "🎥 Connect to OBS"));

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(GamepadStatusLabel));
            OnPropertyChanged(nameof(SerialStatusLabel));
            OnPropertyChanged(nameof(RemoteApiButtonLabel));
            OnPropertyChanged(nameof(RemoteApiStatusLabel));
            OnPropertyChanged(nameof(ObsStatusText));
            OnPropertyChanged(nameof(ObsConnectButtonLabel));
            OnPropertyChanged(nameof(ActiveVideoBackendLabel));
            OnPropertyChanged(nameof(ActiveVideoBackendNotes));
        }

        // ===== B4 / E8: VIDEO-BACKEND & MULTI-DEVICE AUDIO-ROUTING =====
        public IReadOnlyList<VideoBackendCapabilities> AvailableVideoBackends => VideoBackendRegistry.AvailableBackends;

        public string SelectedVideoBackendId
        {
            get => VideoBackendRegistry.ActiveBackendId;
            set
            {
                if (string.IsNullOrWhiteSpace(value) || string.Equals(VideoBackendRegistry.ActiveBackendId, value, StringComparison.OrdinalIgnoreCase))
                    return;
                if (!VideoBackendRegistry.SelectBackend(value)) return;

                _userSettings.ActiveVideoBackendId = VideoBackendRegistry.ActiveBackendId;
                _settingsService.Save(_userSettings);
                _onVideoBackendChanged?.Invoke();
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveVideoBackendLabel));
                OnPropertyChanged(nameof(ActiveVideoBackendNotes));
                _setStatus($"🎬 Video-Backend umgestellt auf: {VideoBackendRegistry.ActiveBackend.DisplayName}");
            }
        }

        public string ActiveVideoBackendLabel => VideoBackendRegistry.ActiveBackend.DisplayName;
        public string ActiveVideoBackendNotes => VideoBackendRegistry.ActiveBackend.Notes;

        public ICommand ToggleRemoteApiCommand { get; }
        public ICommand CopyRemoteApiInfoCommand { get; }
        public ICommand ToggleObsConnectionCommand { get; }
        public ICommand RefreshSerialPortsCommand { get; }

        public PlatformIntegrationsViewModel(
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            Func<int, int?> mapGamepadIndexToTeamId,
            Action<int, string, string, long> onHardwareBuzz,
            Func<object> remoteStatusProvider,
            Func<string, (bool Ok, string Message)> remoteActionHandler,
            Action<string> setStatus,
            Action<string, ToastKind> showToast,
            Action<Action> dispatchToUi,
            IDialogService? dialogService = null,
            IUiDispatcher? dispatcher = null,
            Action? onVideoBackendChanged = null)
        {
            _settingsService = settingsService;
            _userSettings = userSettings;
            _setStatus = setStatus;
            _showToast = showToast;
            _dispatchToUi = dispatchToUi;
            _dialogService = dialogService ?? new WpfDialogService();
            _dispatcher = dispatcher ?? ImmediateUiDispatcher.Instance;
            _onVideoBackendChanged = onVideoBackendChanged;

            _userSettings.Obs ??= new ObsSettings();

            if (!string.IsNullOrWhiteSpace(_userSettings.ActiveVideoBackendId))
                VideoBackendRegistry.SelectBackend(_userSettings.ActiveVideoBackendId);

            _gamepadSource = new XInputGamepadBuzzerSource(mapGamepadIndexToTeamId);
            _serialSource = new SerialBuzzerSource(
                mapGamepadIndexToTeamId,
                _userSettings.SerialBuzzerPort,
                _userSettings.SerialBuzzerBaudRate);
            _buzzerSources.RegisterSource(_gamepadSource);
            _buzzerSources.RegisterSource(_serialSource);
            _buzzerSources.BuzzReceived += (teamId, label, srcName, ticks) =>
                _dispatchToUi(() => onHardwareBuzz(teamId, label, srcName, ticks));

            RefreshSerialPorts();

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
                _dispatcher.InvalidateCommands();
            });

            ToggleRemoteApiCommand = new RelayCommand(_ => ToggleRemoteApi());
            CopyRemoteApiInfoCommand = new RelayCommand(_ => CopyRemoteApiInfo(), _ => IsRemoteApiRunning);
            ToggleObsConnectionCommand = new RelayCommand(_ => _ = ToggleObsConnectionAsync(), _ => !IsObsConnecting);
            RefreshSerialPortsCommand = new RelayCommand(_ => RefreshSerialPorts());

            // Persistierte Einstellungen wiederherstellen (nur bei interaktivem Start; im Test sicher und non-blocking)
            if (_userSettings.EnableGamepadBuzzer && _gamepadSource.Start(out _))
            {
                _enableGamepadBuzzer = true;
            }
            if (_userSettings.EnableSerialBuzzer && _serialSource.Start(out _))
            {
                _enableSerialBuzzer = true;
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
            _dispatcher.InvalidateCommands();
        }

        public void CopyRemoteApiInfo()
        {
            if (!IsRemoteApiRunning) return;
            string snippet = string.Format(
                CultureInfo.InvariantCulture,
                "URL: {0}\nToken-Header: X-QuizEngine-Token: {1}\nBeispiel: POST {0}/api/action/correct",
                _remoteApi.BaseUrl,
                _remoteApi.ApiToken);
            if (_dialogService.TryCopyToClipboard(snippet, out string err))
                _showToast("📋 Remote-API URL & Token kopiert (bereit für Stream Deck / Companion).", ToastKind.Info);
            else
                _showToast($"Zwischenablage nicht erreichbar: {err}", ToastKind.Warning);
        }

        public async Task ToggleObsConnectionAsync()
        {
            if (IsObsConnecting) return;

            if (IsObsConnected)
            {
                await _obs.DisconnectAsync().ConfigureAwait(true);
                _setStatus("OBS Studio getrennt.");
                return;
            }

            IsObsConnecting = true;
            _dispatcher.InvalidateCommands();

            try
            {
                var (ok, msg) = await _obs.ConnectAsync(ObsWebSocketUrl, ObsPassword).ConfigureAwait(true);
                _showToast(ok ? $"🎥 {msg}" : $"OBS-Verbindung fehlgeschlagen: {msg}", ok ? ToastKind.Success : ToastKind.Warning);
            }
            finally
            {
                IsObsConnecting = false;
                OnPropertyChanged(nameof(IsObsConnected));
                OnPropertyChanged(nameof(ObsStatusText));
                _dispatcher.InvalidateCommands();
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
