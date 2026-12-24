// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.ViewModels;
using QuizEngine.Views;
using Velopack;

namespace QuizEngine
{
    public partial class App : Application
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // K13 / L9: Velopack-Hooks so früh wie möglich ausführen (Install/Update/Uninstall, Shortcuts & Dateiverknüpfungen).
            // SetAutoApplyOnStartup(false): Updates bleiben jederzeit 100 % optional und werden nie ungefragt erzwungen.
            VelopackApp.Build()
                .SetArgs(args)
                .SetAutoApplyOnStartup(false)
                .OnAfterInstallFastCallback(_ver => FileAssociationService.RegisterForCurrentUser(out _))
                .OnAfterUpdateFastCallback(_ver => FileAssociationService.RegisterForCurrentUser(out _))
                .OnBeforeUninstallFastCallback(_ver => FileAssociationService.UnregisterForCurrentUser(out _))
                .Run();

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            // Globaler Absturz-Schutz für Live-Shows (protokolliert Fehler und verhindert stillen Datenverlust)
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            base.OnStartup(e);

            AppLog.Info("App", $"QuizEngine {UpdateService.FormatVersion(UpdateService.GetCurrentAppVersion())} gestartet.");

            // Standard-Savegames-Ordner & gespeicherte UI-Sprache direkt vor Fenster-Aufbau initialisieren
            UserSettingsService.EnsureSavegamesDirectory();
            LocalizationService.Instance.SetLanguageCode(new UserSettingsService().Load().UiLanguage);

            var hostVm = new MainHostViewModel(
                updateService: null,
                dialogService: new WpfDialogService(),
                buzzerServer: null,
                buzzerTunnel: null,
                storageService: new QuizStorageService(),
                uiDispatcher: new WpfUiDispatcher(Dispatcher),
                windowService: new WpfWindowService());
            var hostWindow = new HostWindow
            {
                DataContext = hostVm
            };
            hostWindow.Closed += (_, _) => hostVm.Dispose();
            hostWindow.Show();

            // Falls eine .quiz / .qez / .json / .zip / .csv Datei per Doppelklick übergeben wurde -> direkt öffnen!
            bool openedFromArgs = false;
            if (e.Args != null && e.Args.Length > 0)
            {
                string? candidate = null;
                foreach (var arg in e.Args)
                {
                    if (!string.IsNullOrWhiteSpace(arg) && System.IO.File.Exists(arg) && FileAssociationService.IsSupportedOpenExtension(arg))
                    {
                        candidate = arg;
                        break;
                    }
                }

                if (candidate != null)
                {
                    openedFromArgs = hostVm.OpenFileFromCommandLine(candidate);
                }
            }

            // Sonst prüfen, ob eine unterbrochene Live-Show oder ein Autosave-Entwurf wiederhergestellt werden kann
            if (!openedFromArgs)
            {
                hostVm.CheckAndOfferStartupRecovery();
            }

            // K2 + W6: Veraltete Importe (> 30 Tage) & alte Logs (> 7 Tage) leise im Hintergrund aufräumen
            hostVm.StartBackgroundMaintenance();

            // Optionaler, leiser Hintergrund-Update-Check (blockiert nie, erzwingt nichts)
            hostVm.StartBackgroundUpdateCheckIfEnabled();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            UserSettingsService.LogException("DispatcherUnhandledException", e.Exception);
            StudioDialogWindow.Show(
                $"Es ist ein unerwarteter Fehler aufgetreten:\n\n{e.Exception.Message}\n\n" +
                $"Details wurden im Fehlerprotokoll gespeichert:\n{UserSettingsService.CrashLogFilePath}\n\n" +
                "Die Anwendung versucht weiterzulaufen, damit dein Spielstand erhalten bleibt.",
                "Fehler abgefangen",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            UserSettingsService.LogException("AppDomainUnhandledException", e.ExceptionObject as Exception);
        }

        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            UserSettingsService.LogException("UnobservedTaskException", e.Exception);
            e.SetObserved();
        }
    }
}
