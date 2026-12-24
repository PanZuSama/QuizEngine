// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using QuizEngine.Helpers;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2 / W3: Ausgelagertes Web-Buzzer- & Discord-Tunnel-Hub-ViewModel (CommunityToolkit.Mvvm + DI-Interfaces)
    public sealed partial class BuzzerHubViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly IBuzzerServer _server;
        private readonly IBuzzerTunnelService _tunnel;
        private readonly IDialogService _dialogService;
        private readonly StreamViewModel _streamVm;
        private readonly Action<string> _setStatus;
        private readonly Action<string, ToastKind> _showToast;
        private readonly Action<int, string, long> _onBuzzReceived;
        private readonly Action<Action> _dispatchToUi;
        private readonly Action _requestStatePush;
        private readonly IUiDispatcher _dispatcher;
        private readonly CancellationToken _lifecycleToken;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TunnelButtonLabel))]
        private bool _isTunnelStarting;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CloudflaredInstallButtonLabel))]
        private bool _isDownloadingCloudflared;

        [ObservableProperty]
        private BitmapImage? _qrBitmap;

        public ICommand ToggleServerCommand { get; }
        public ICommand ToggleTunnelCommand { get; }
        public ICommand CopyUrlCommand { get; }
        public ICommand DownloadCloudflaredCommand { get; }

        public BuzzerHubViewModel(
            IBuzzerServer server,
            IBuzzerTunnelService tunnel,
            IDialogService dialogService,
            StreamViewModel streamVm,
            Action<string> setStatus,
            Action<string, ToastKind> showToast,
            Action<int, string, long> onBuzzReceived,
            Action<Action> dispatchToUi,
            Action requestStatePush,
            CancellationToken lifecycleToken,
            IUiDispatcher? dispatcher = null)
        {
            _server = server;
            _tunnel = tunnel;
            _dialogService = dialogService;
            _streamVm = streamVm;
            _setStatus = setStatus;
            _showToast = showToast;
            _onBuzzReceived = onBuzzReceived;
            _dispatchToUi = dispatchToUi;
            _requestStatePush = requestStatePush;
            _dispatcher = dispatcher ?? ImmediateUiDispatcher.Instance;
            _lifecycleToken = lifecycleToken;

            ToggleServerCommand = new RelayCommand(_ => ToggleServer());
            ToggleTunnelCommand = new RelayCommand(_ => _ = ToggleTunnelAsync(), _ => IsServerRunning && !IsTunnelStarting);
            CopyUrlCommand = new RelayCommand(_ => CopyUrl(), _ => HasJoinUrl);
            DownloadCloudflaredCommand = new RelayCommand(_ => _ = DownloadCloudflaredAsync(), _ => !IsDownloadingCloudflared && ShowCloudflaredInstallHint);

            _server.BuzzReceived += HandleServerBuzzReceived;
            _server.ConnectedPlayersChanged += HandleConnectedPlayersChanged;
            _tunnel.StatusChanged += HandleTunnelStatusChanged;
            _tunnel.TunnelStopped += HandleTunnelStopped;
        }

        public bool IsServerRunning => _server.IsRunning;
        public string ServerButtonLabel => IsServerRunning
            ? LocalizationService.T("⏹ Web-Buzzer stoppen", "⏹ Stop Web Buzzer")
            : LocalizationService.T("▶ Web-Buzzer starten", "▶ Start Web Buzzer");

        public string LanUrl => _server.LocalLanUrl;
        public string PublicUrl => _tunnel.PublicUrl;
        public bool HasPublicUrl => !string.IsNullOrWhiteSpace(PublicUrl);
        public string ActiveJoinUrl => HasPublicUrl ? PublicUrl : LanUrl;
        public bool HasJoinUrl => !string.IsNullOrWhiteSpace(ActiveJoinUrl);
        public string TunnelStatus => _tunnel.StatusText;
        public bool IsTunnelRunning => _tunnel.IsRunning;

        public string TunnelButtonLabel => IsTunnelStarting
            ? LocalizationService.T("⏳ Verbinde Tunnel…", "⏳ Connecting Tunnel…")
            : (IsTunnelRunning
                ? LocalizationService.T("⏹ Discord-Link stoppen", "⏹ Stop Discord Link")
                : LocalizationService.T("🌐 Discord-Internet-Link", "🌐 Discord Public Link"));

        public bool ShowCloudflaredInstallHint => !_tunnel.IsCloudflaredInstalled;
        public string CloudflaredInstallButtonLabel => IsDownloadingCloudflared
            ? LocalizationService.T("⏳ Lädt Cloudflare-Tool…", "⏳ Downloading Cloudflare tool…")
            : LocalizationService.T("☁ Cloudflare-Tool einmalig laden (stabiler Discord-Link)", "☁ Download Cloudflare tool once (stable Discord link)");

        public int ConnectedPlayersCount => _server.ConnectedPlayersCount;
        public string ConnectedPlayersBadge => IsServerRunning
            ? (ConnectedPlayersCount == 1
                ? LocalizationService.T("🟢 1 Buzzer verbunden", "🟢 1 buzzer connected")
                : LocalizationService.T($"🟢 {ConnectedPlayersCount} Buzzer verbunden", $"🟢 {ConnectedPlayersCount} buzzers connected"))
            : LocalizationService.T("⚪ Server gestoppt", "⚪ Server stopped");

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(ServerButtonLabel));
            OnPropertyChanged(nameof(TunnelButtonLabel));
            OnPropertyChanged(nameof(CloudflaredInstallButtonLabel));
            OnPropertyChanged(nameof(ConnectedPlayersBadge));
        }

        public bool ShowQrOnStream
        {
            get => _streamVm.ShowBuzzerQrOverlay;
            set
            {
                if (_streamVm.ShowBuzzerQrOverlay == value) return;
                _streamVm.ShowBuzzerQrOverlay = value;
                OnPropertyChanged();
            }
        }

        partial void OnIsTunnelStartingChanged(bool value) => _dispatcher.InvalidateCommands();
        partial void OnIsDownloadingCloudflaredChanged(bool value) => _dispatcher.InvalidateCommands();

        public void ToggleServer()
        {
            if (_server.IsRunning)
            {
                _tunnel.Stop();
                _server.Stop();
                _streamVm.ShowBuzzerQrOverlay = false;
                OnPropertyChanged(nameof(ShowQrOnStream));
                RefreshJoinLinksAndQr();
                _setStatus("Web-Buzzer-Server gestoppt.");
                return;
            }

            if (_server.Start(5842, out string err))
            {
                _requestStatePush();
                RefreshJoinLinksAndQr();
                _setStatus($"🔔 Web-Buzzer gestartet! LAN-Adresse: {LanUrl}");
            }
            else
            {
                _setStatus($"Web-Buzzer konnte nicht gestartet werden: {err}");
                _showToast($"Web-Buzzer Start fehlgeschlagen: {err}", ToastKind.Error);
            }
        }

        public async Task ToggleTunnelAsync()
        {
            if (!_server.IsRunning || IsTunnelStarting) return;

            if (_tunnel.IsRunning)
            {
                _tunnel.Stop();
                RefreshJoinLinksAndQr();
                _setStatus("Discord-Internet-Link beendet (LAN-Buzzer bleibt aktiv).");
                return;
            }

            IsTunnelStarting = true;
            _setStatus("🌐 Starte öffentlichen Discord-Buzzer-Link…");
            try
            {
                var (ok, urlOrErr) = await _tunnel.StartAsync(_server.Port, _lifecycleToken);
                RefreshJoinLinksAndQr();
                if (ok)
                {
                    _setStatus($"🌐 Discord-Buzzer-Link bereit: {urlOrErr} (per Klick kopierbar!)");
                    _showToast("🌐 Discord-Buzzer-Link ist online!", ToastKind.Success);
                }
                else
                {
                    _setStatus($"Internet-Link nicht verfügbar: {urlOrErr}");
                    _showToast($"Internet-Link nicht verfügbar: {urlOrErr}", ToastKind.Warning);
                }
            }
            finally
            {
                IsTunnelStarting = false;
            }
        }

        public async Task DownloadCloudflaredAsync()
        {
            if (IsDownloadingCloudflared) return;
            IsDownloadingCloudflared = true;
            _setStatus("☁ Lade offizielles Cloudflare-Tunnel-Tool (cloudflared.exe)…");
            try
            {
                var progress = new Progress<double>(p =>
                    _setStatus($"☁ Lade cloudflared.exe… {(int)Math.Round(p * 100)}%"));
                var (ok, msg) = await _tunnel.DownloadCloudflaredToolAsync(progress, _lifecycleToken);
                OnPropertyChanged(nameof(ShowCloudflaredInstallHint));
                if (ok)
                {
                    _setStatus("✔ Cloudflare-Tool geladen! Klicke jetzt auf „🌐 Discord-Link erstellen (HTTPS)“.");
                    _showToast("✔ cloudflared erfolgreich eingerichtet!", ToastKind.Success);
                }
                else
                {
                    _setStatus($"Cloudflare-Download fehlgeschlagen: {msg}");
                    _showToast($"Cloudflare-Download fehlgeschlagen: {msg}", ToastKind.Warning);
                }
            }
            finally
            {
                IsDownloadingCloudflared = false;
            }
        }

        public void CopyUrl()
        {
            if (!HasJoinUrl) return;
            if (_dialogService.TryCopyToClipboard(ActiveJoinUrl, out _))
            {
                _setStatus($"📋 Buzzer-Link in Zwischenablage kopiert: {ActiveJoinUrl}");
                _showToast("📋 Buzzer-Link kopiert!", ToastKind.Success);
            }
        }

        public void PushState(BuzzerPublicState state)
        {
            if (!_server.IsRunning) return;
            _server.UpdateState(state);
        }

        public void RefreshJoinLinksAndQr()
        {
            string activeUrl = ActiveJoinUrl;
            QrBitmap = string.IsNullOrWhiteSpace(activeUrl) ? null : QrCodeHelper.GenerateQrBitmap(activeUrl, pixelsPerModule: 8);
            _streamVm.BuzzerJoinUrl = activeUrl;
            _streamVm.BuzzerQrBitmap = QrBitmap;
            _streamVm.ConnectedBuzzerPlayersCount = _server.ConnectedPlayersCount;

            OnPropertyChanged(nameof(IsServerRunning));
            OnPropertyChanged(nameof(ServerButtonLabel));
            OnPropertyChanged(nameof(LanUrl));
            OnPropertyChanged(nameof(PublicUrl));
            OnPropertyChanged(nameof(HasPublicUrl));
            OnPropertyChanged(nameof(ActiveJoinUrl));
            OnPropertyChanged(nameof(HasJoinUrl));
            OnPropertyChanged(nameof(TunnelStatus));
            OnPropertyChanged(nameof(IsTunnelRunning));
            OnPropertyChanged(nameof(TunnelButtonLabel));
            OnPropertyChanged(nameof(ConnectedPlayersCount));
            OnPropertyChanged(nameof(ConnectedPlayersBadge));
            _dispatcher.InvalidateCommands();
        }

        private void HandleServerBuzzReceived(int teamId, string playerName, long ticks) =>
            _dispatchToUi(() => _onBuzzReceived(teamId, playerName, ticks));

        private void HandleConnectedPlayersChanged(int count) =>
            _dispatchToUi(() =>
            {
                _streamVm.ConnectedBuzzerPlayersCount = count;
                OnPropertyChanged(nameof(ConnectedPlayersCount));
                OnPropertyChanged(nameof(ConnectedPlayersBadge));
                _requestStatePush();
            });

        private void HandleTunnelStatusChanged(string _) =>
            _dispatchToUi(() =>
            {
                OnPropertyChanged(nameof(TunnelStatus));
                OnPropertyChanged(nameof(IsTunnelRunning));
                OnPropertyChanged(nameof(TunnelButtonLabel));
            });

        private void HandleTunnelStopped() => _dispatchToUi(RefreshJoinLinksAndQr);

        public void Dispose()
        {
            _server.BuzzReceived -= HandleServerBuzzReceived;
            _server.ConnectedPlayersChanged -= HandleConnectedPlayersChanged;
            _tunnel.StatusChanged -= HandleTunnelStatusChanged;
            _tunnel.TunnelStopped -= HandleTunnelStopped;
            _tunnel.Dispose();
            _server.Dispose();
        }
    }
}
