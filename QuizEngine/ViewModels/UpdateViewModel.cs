// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2 / W3: Ausgelagertes, vollständig UI-freies Update-ViewModel (CommunityToolkit.Mvvm + DI-Interfaces)
    public sealed partial class UpdateViewModel : ToolkitObservableObject
    {
        private readonly IUpdateService _updateService;
        private readonly IDialogService _dialogService;
        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly Action<string> _setStatus;
        private readonly Action<string, ToastKind, double> _showToast;
        private readonly Func<bool> _confirmCanDiscardChanges;
        private readonly Action _clearDirtyBeforeShutdown;
        private readonly Action _closeOverlayDrawers;
        private readonly IUiDispatcher _dispatcher;
        private readonly CancellationToken _lifecycleToken;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasAvailableUpdate))]
        [NotifyPropertyChangedFor(nameof(ShowUpdateBanner))]
        [NotifyPropertyChangedFor(nameof(AvailableUpdateVersionLabel))]
        [NotifyPropertyChangedFor(nameof(AvailableUpdateTooltip))]
        [NotifyPropertyChangedFor(nameof(CheckUpdatesMenuLabel))]
        private UpdateReleaseInfo? _availableUpdate;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CheckUpdatesMenuLabel))]
        private bool _isCheckingForUpdates;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(UpdateDownloadButtonLabel))]
        private bool _isDownloadingUpdate;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(UpdateDownloadButtonLabel))]
        private double _updateDownloadProgress;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowUpdateBanner))]
        private bool _isBannerDismissed;

        public ICommand CheckForUpdatesCommand { get; }
        public ICommand InstallAvailableUpdateCommand { get; }
        public ICommand DismissBannerCommand { get; }
        public ICommand SkipAvailableUpdateCommand { get; }
        public ICommand OpenReleasesPageCommand { get; }

        public UpdateViewModel(
            IUpdateService updateService,
            IDialogService dialogService,
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            Action<string> setStatus,
            Action<string, ToastKind, double> showToast,
            Func<bool> confirmCanDiscardChanges,
            Action clearDirtyBeforeShutdown,
            Action closeOverlayDrawers,
            CancellationToken lifecycleToken,
            IUiDispatcher? dispatcher = null)
        {
            _updateService = updateService;
            _dialogService = dialogService;
            _settingsService = settingsService;
            _userSettings = userSettings;
            _setStatus = setStatus;
            _showToast = showToast;
            _confirmCanDiscardChanges = confirmCanDiscardChanges;
            _clearDirtyBeforeShutdown = clearDirtyBeforeShutdown;
            _closeOverlayDrawers = closeOverlayDrawers;
            _dispatcher = dispatcher ?? ImmediateUiDispatcher.Instance;
            _lifecycleToken = lifecycleToken;

            CheckForUpdatesCommand = new RelayCommand(_ => _ = CheckForUpdatesAsync(userInitiated: true), _ => !IsCheckingForUpdates && !IsDownloadingUpdate);
            InstallAvailableUpdateCommand = new RelayCommand(_ => _ = InstallAvailableUpdateAsync(), _ => HasAvailableUpdate && !IsDownloadingUpdate);
            DismissBannerCommand = new RelayCommand(_ => DismissBanner());
            SkipAvailableUpdateCommand = new RelayCommand(_ => SkipAvailableUpdate());
            OpenReleasesPageCommand = new RelayCommand(_ => OpenReleasesPage());
        }

        public string AppVersionText => UpdateService.FormatVersion(_updateService.CurrentAppVersion);

        public bool CheckUpdatesOnStartup
        {
            get => _userSettings.CheckUpdatesOnStartup;
            set
            {
                if (_userSettings.CheckUpdatesOnStartup == value) return;
                _userSettings.CheckUpdatesOnStartup = value;
                _settingsService.Save(_userSettings);
                OnPropertyChanged();
            }
        }

        public bool HasAvailableUpdate => AvailableUpdate != null;
        public bool ShowUpdateBanner => AvailableUpdate != null && !IsBannerDismissed;

        public string AvailableUpdateVersionLabel
        {
            get
            {
                if (AvailableUpdate == null) return string.Empty;
                string deltaBadge = AvailableUpdate.IsVelopackDelta
                    ? (AvailableUpdate.VelopackDownloadBytes > 0
                        ? string.Create(CultureInfo.InvariantCulture, $" · ⚡ Delta (~{AvailableUpdate.VelopackDownloadBytes / (1024.0 * 1024.0):0.0} MB)")
                        : " · ⚡ Delta")
                    : string.Empty;
                return LocalizationService.T(
                    $"✨ QuizEngine {AvailableUpdate.TagName} ist verfügbar (aktuell: {AppVersionText}{deltaBadge})",
                    $"✨ QuizEngine {AvailableUpdate.TagName} is available (current: {AppVersionText}{deltaBadge})");
            }
        }

        public string AvailableUpdateTooltip
        {
            get
            {
                if (AvailableUpdate == null) return string.Empty;
                string notes = string.IsNullOrWhiteSpace(AvailableUpdate.ReleaseNotes)
                    ? LocalizationService.T("Neue Verbesserungen und Fehlerbehebungen verfügbar.", "New improvements and bug fixes available.")
                    : (AvailableUpdate.ReleaseNotes.Length > 260
                        ? AvailableUpdate.ReleaseNotes[..260].TrimEnd() + "…"
                        : AvailableUpdate.ReleaseNotes);
                string optNote = LocalizationService.T(
                    "Hinweis: Das Update ist komplett optional – deine aktuelle Version läuft auch ohne Update normal weiter.",
                    "Note: Updating is completely optional – your current version keeps running normally.");
                return $"{AvailableUpdate.ReleaseTitle}\n\n{notes}\n\n{optNote}";
            }
        }

        public string UpdateDownloadButtonLabel => IsDownloadingUpdate
            ? LocalizationService.T($"⬇ Lädt… {(int)Math.Round(UpdateDownloadProgress)}%", $"⬇ Downloading… {(int)Math.Round(UpdateDownloadProgress)}%")
            : LocalizationService.T("⬇ Jetzt aktualisieren", "⬇ Update Now");

        public string CheckUpdatesMenuLabel
        {
            get
            {
                if (IsCheckingForUpdates) return LocalizationService.T("🔄  Prüfe auf Updates…", "🔄  Checking for updates…");
                if (AvailableUpdate != null) return LocalizationService.T($"✨  Update {AvailableUpdate.TagName} verfügbar!", $"✨  Update {AvailableUpdate.TagName} available!");
                return LocalizationService.T("🔄  Nach Updates suchen", "🔄  Check for Updates");
            }
        }

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(AvailableUpdateVersionLabel));
            OnPropertyChanged(nameof(AvailableUpdateTooltip));
            OnPropertyChanged(nameof(UpdateDownloadButtonLabel));
            OnPropertyChanged(nameof(CheckUpdatesMenuLabel));
        }

        partial void OnAvailableUpdateChanged(UpdateReleaseInfo? value) => _dispatcher.InvalidateCommands();
        partial void OnIsCheckingForUpdatesChanged(bool value) => _dispatcher.InvalidateCommands();
        partial void OnIsDownloadingUpdateChanged(bool value) => _dispatcher.InvalidateCommands();

        public void StartBackgroundCheckIfEnabled()
        {
            if (!CheckUpdatesOnStartup) return;
            _ = RunDelayedBackgroundCheckAsync();
        }

        private async Task RunDelayedBackgroundCheckAsync()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2.5), _lifecycleToken);
                await CheckForUpdatesAsync(userInitiated: false);
            }
            catch (OperationCanceledException)
            {
                // App wird beendet
            }
            catch (Exception ex)
            {
                AppLog.Warn("UpdateVM", "Hintergrund-Update-Check fehlgeschlagen.", ex);
            }
        }

        public async Task CheckForUpdatesAsync(bool userInitiated)
        {
            if (IsCheckingForUpdates || IsDownloadingUpdate) return;
            IsCheckingForUpdates = true;
            if (userInitiated) _setStatus("🔄 Prüfe auf neue QuizEngine-Version auf GitHub…");

            try
            {
                var result = await _updateService.CheckForUpdatesAsync(_lifecycleToken);

                if (result.Status == UpdateCheckStatus.UpdateAvailable && result.LatestRelease != null)
                {
                    bool wasSkipped = !userInitiated &&
                                      string.Equals(_userSettings.SkippedUpdateVersion, result.LatestRelease.TagName, StringComparison.OrdinalIgnoreCase);

                    IsBannerDismissed = wasSkipped;
                    AvailableUpdate = result.LatestRelease;

                    if (userInitiated)
                    {
                        _closeOverlayDrawers();
                        _setStatus($"✨ {result.Message} (Update ist optional!)");
                    }
                    else if (!wasSkipped)
                    {
                        _setStatus($"✨ Neue Version {result.LatestRelease.TagName} verfügbar – optional oben im Banner installierbar.");
                    }
                    return;
                }

                if (result.Status == UpdateCheckStatus.UpToDate)
                {
                    AvailableUpdate = null;
                }

                if (userInitiated)
                {
                    _setStatus(result.Message);
                    _showToast(
                        result.Message,
                        result.Status == UpdateCheckStatus.UpToDate ? ToastKind.Success : ToastKind.Warning,
                        4.5);
                }
            }
            finally
            {
                IsCheckingForUpdates = false;
            }
        }

        internal void ApplySimulatedAvailableUpdateForTesting(UpdateReleaseInfo release)
        {
            IsBannerDismissed = false;
            AvailableUpdate = release;
        }

        public void DismissBanner()
        {
            IsBannerDismissed = true;
            _setStatus("Update-Hinweis ausgeblendet – du kannst einfach mit deiner aktuellen Version weiterarbeiten.");
        }

        public void SkipAvailableUpdate()
        {
            if (AvailableUpdate == null) return;
            _userSettings.SkippedUpdateVersion = AvailableUpdate.TagName;
            _settingsService.Save(_userSettings);
            IsBannerDismissed = true;
            _setStatus($"Version {AvailableUpdate.TagName} wird beim Start übersprungen (jederzeit manuell unter „Datei & Tools“ prüfbar).");
        }

        public void OpenReleasesPage()
        {
            string url = AvailableUpdate?.HtmlUrl ?? UpdateService.ReleasesPageUrl;
            if (!_dialogService.TryOpenUrl(url, out _))
            {
                _setStatus($"Release-Seite: {url}");
            }
        }

        public async Task InstallAvailableUpdateAsync()
        {
            var release = AvailableUpdate;
            if (release == null || IsDownloadingUpdate) return;

            if (!release.HasDirectDownload)
            {
                OpenReleasesPage();
                return;
            }

            if (_dialogService.HasInteractiveWindow)
            {
                string modeHint = release.IsVelopackDelta || _updateService.IsDeltaUpdateSupported
                    ? "Das kompakte Velopack-Delta-Update wird heruntergeladen, übernimmt nur die geänderten Daten (deine Quizze & Einstellungen bleiben erhalten) und startet QuizEngine danach direkt neu."
                    : (_updateService.IsInstalledViaSetup || !string.IsNullOrWhiteSpace(release.InstallerDownloadUrl)
                        ? "Das Update wird heruntergeladen, installiert sich automatisch über deine bestehende Version (deine Quizze & Einstellungen bleiben erhalten) und startet QuizEngine danach neu."
                        : "Die neue QuizEngine.exe wird heruntergeladen, ersetzt deine aktuelle Datei und startet danach automatisch neu.");

                var confirm = _dialogService.ShowMessage(
                    $"QuizEngine {release.TagName} jetzt herunterladen & installieren?\n\n{modeHint}\n\n(Hinweis: Du kannst auch abbrechen und einfach weiter mit {AppVersionText} arbeiten.)",
                    $"Update auf {release.TagName}",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
            }

            if (!_confirmCanDiscardChanges()) return;

            IsDownloadingUpdate = true;
            UpdateDownloadProgress = 0;
            _setStatus($"⬇ Lade QuizEngine {release.TagName} herunter…");

            try
            {
                var progress = new Progress<double>(p =>
                {
                    UpdateDownloadProgress = Math.Clamp(p * 100.0, 0.0, 100.0);
                    _setStatus($"⬇ Lade QuizEngine {release.TagName} herunter… {(int)Math.Round(UpdateDownloadProgress)}%");
                });

                var (ok, prepared, err) = await _updateService.DownloadUpdateAsync(release, progress, _lifecycleToken);
                if (!ok || prepared == null)
                {
                    _setStatus($"Update abgebrochen: {err}");
                    _showToast($"Update nicht durchgeführt: {err}", ToastKind.Warning, 6.5);
                    return;
                }

                if (!_updateService.LaunchPreparedUpdate(prepared, out string launchErr))
                {
                    _setStatus($"Update konnte nicht gestartet werden: {launchErr}");
                    _showToast($"Update-Start fehlgeschlagen: {launchErr}", ToastKind.Error, 6.0);
                    return;
                }

                _clearDirtyBeforeShutdown();
                _setStatus($"🚀 Starte Update auf {release.TagName}…");
                _dialogService.ShutdownApplication();
            }
            finally
            {
                IsDownloadingUpdate = false;
            }
        }
    }
}
