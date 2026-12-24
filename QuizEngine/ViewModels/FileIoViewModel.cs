// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    // W1 / W2 / W3: Vollständig entkoppeltes Datei-, Archiv-, CSV-, Theme-, Demo-, Recovery- & Autosave-ViewModel
    public sealed partial class FileIoViewModel : ToolkitObservableObject, IDisposable
    {
        private readonly QuizSessionStore _store;
        private readonly IQuizStorageService _storage;
        private readonly UserSettingsService _settingsService;
        private readonly UserAppSettings _userSettings;
        private readonly IDialogService _dialogService;
        private readonly IUiDispatcher _dispatcher;
        private readonly IMessenger _messenger;
        private readonly CancellationToken _lifecycleToken;
        private readonly IUiTimer _autosaveTimer;

        private CancellationTokenSource? _exportArchiveCts;
        private string _exportArchiveTargetName = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ExportArchiveStatusLabel))]
        private bool _isExportingArchive;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ExportArchiveStatusLabel))]
        private double _exportArchiveProgress;

        public ObservableCollection<string> RecentQuizFiles { get; } = [];

        public bool HasRecentQuizzes => RecentQuizFiles.Count > 0;
        public string SavegamesFolderPath => UserSettingsService.SavegamesDirectory;
        public bool AreFileAssociationsRegistered => FileAssociationService.AreFileAssociationsRegistered();

        public string FileAssociationButtonLabel => AreFileAssociationsRegistered
            ? LocalizationService.T("✔  .quiz / .qez verknüpft (Entfernen)", "✔  .quiz / .qez associated (Remove)")
            : LocalizationService.T("🔗  .quiz / .qez mit QuizEngine verknüpfen", "🔗  Associate .quiz / .qez with QuizEngine");

        public string ExportArchiveStatusLabel => IsExportingArchive
            ? LocalizationService.T(
                $"📦 Packe „{_exportArchiveTargetName}“… {(int)Math.Round(ExportArchiveProgress)} %",
                $"📦 Packing \"{_exportArchiveTargetName}\"… {(int)Math.Round(ExportArchiveProgress)} %")
            : string.Empty;

        public ICommand SaveQuizCommand { get; }
        public ICommand SaveQuizAsCommand { get; }
        public ICommand LoadQuizCommand { get; }
        public ICommand OpenRecentQuizCommand { get; }
        public ICommand ExportZipCommand { get; }
        public ICommand CancelExportArchiveCommand { get; }
        public ICommand ImportZipCommand { get; }
        public ICommand ExportCsvCommand { get; }
        public ICommand ImportCsvCommand { get; }
        public ICommand ExportXlsxCommand { get; }
        public ICommand ImportXlsxCommand { get; }
        public ICommand ExportJsonSchemaCommand { get; }
        public ICommand NewQuizCommand { get; }
        public ICommand LoadDemoQuizCommand { get; }
        public ICommand ExportThemePackageCommand { get; }
        public ICommand ImportThemePackageCommand { get; }
        public ICommand OpenSavegamesFolderCommand { get; }
        public ICommand ExportDiagnosticBundleCommand { get; }
        public ICommand ToggleFileAssociationsCommand { get; }

        public FileIoViewModel(
            QuizSessionStore store,
            IQuizStorageService storage,
            UserSettingsService settingsService,
            UserAppSettings userSettings,
            IDialogService dialogService,
            IUiDispatcher dispatcher,
            IMessenger messenger,
            CancellationToken lifecycleToken = default)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _userSettings = userSettings ?? throw new ArgumentNullException(nameof(userSettings));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
            _lifecycleToken = lifecycleToken;

            foreach (var recent in _userSettings.RecentQuizFiles)
                RecentQuizFiles.Add(recent);

            _autosaveTimer = _dispatcher.CreateTimer(TimeSpan.FromMinutes(2), SaveDraftAutosaveIfDirty);
            _autosaveTimer.Start();

            SaveQuizCommand = new RelayCommand(_ => { CloseDrawers(); SaveQuiz(forceSaveAs: false); });
            SaveQuizAsCommand = new RelayCommand(_ => { CloseDrawers(); SaveQuiz(forceSaveAs: true); });
            LoadQuizCommand = new RelayCommand(_ => { CloseDrawers(); LoadQuiz(); });
            OpenRecentQuizCommand = new RelayCommand(p =>
            {
                CloseDrawers();
                if (p is string path && ConfirmCanDiscardChanges())
                    OpenQuizAnyFormat(path);
            });
            ExportZipCommand = new RelayCommand(_ => { CloseDrawers(); _ = ExportQuizZipAsync(); }, _ => !IsExportingArchive);
            CancelExportArchiveCommand = new RelayCommand(_ => CancelExportArchive(), _ => IsExportingArchive);
            ImportZipCommand = new RelayCommand(_ => { CloseDrawers(); ImportQuizZip(); });
            ExportCsvCommand = new RelayCommand(_ => { CloseDrawers(); ExportQuizCsv(); });
            ImportCsvCommand = new RelayCommand(_ => { CloseDrawers(); ImportQuizCsv(); });
            ExportXlsxCommand = new RelayCommand(_ => { CloseDrawers(); ExportQuizXlsx(); });
            ImportXlsxCommand = new RelayCommand(_ => { CloseDrawers(); ImportQuizXlsx(); });
            ExportJsonSchemaCommand = new RelayCommand(_ => { CloseDrawers(); ExportJsonSchema(); });
            NewQuizCommand = new RelayCommand(_ => { CloseDrawers(); NewQuiz(); });
            LoadDemoQuizCommand = new RelayCommand(p =>
            {
                CloseDrawers();
                if (p != null && Enum.TryParse<DemoQuizPreset>(p.ToString(), true, out var preset))
                    LoadDemoQuiz(preset);
                else
                    LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow);
            });
            ExportThemePackageCommand = new RelayCommand(_ => { CloseDrawers(); ExportThemePackage(); });
            ImportThemePackageCommand = new RelayCommand(_ => { CloseDrawers(); ImportThemePackage(); });
            OpenSavegamesFolderCommand = new RelayCommand(_ => { CloseDrawers(); OpenSavegamesFolder(); });
            ExportDiagnosticBundleCommand = new RelayCommand(_ => { CloseDrawers(); ExportDiagnosticBundle(); });
            ToggleFileAssociationsCommand = new RelayCommand(_ => ToggleFileAssociations());

            _messenger.Register<FileIoViewModel, LanguageChangedMessage>(this, static (r, _) => r.RefreshLocalizedLabels());
        }

        partial void OnIsExportingArchiveChanged(bool value) => _dispatcher.InvalidateCommands();

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(FileAssociationButtonLabel));
            OnPropertyChanged(nameof(ExportArchiveStatusLabel));
        }

        private void CloseDrawers() => _messenger.Send(new NavigationRequestMessage(Drawer: StudioOverlayDrawer.None));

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

        public void CheckAndOfferStartupRecovery()
        {
            // 1. Unterbrochene Live-Show hat Vorrang
            var snap = _storage.TryLoadLiveSession();
            if (snap != null && snap.Teams.Count > 0)
            {
                var res = _dialogService.ShowMessage(
                    $"Es wurde eine unterbrochene Live-Show gefunden:\n\n" +
                    $"• Show: {snap.Package.Title}\n" +
                    $"• Gespeichert: {snap.SavedAtUtc.ToLocalTime():dd.MM.yyyy HH:mm}\n" +
                    $"• Gespielt: {snap.Package.AllTiles.Count(t => t.State == TileState.Played)} / {snap.Package.AllTiles.Count()} Kacheln\n\n" +
                    "Möchtest du diese Show genau an der letzten Stelle fortsetzen?",
                    "Unterbrochene Live-Show fortsetzen?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    _messenger.Send(new StopTransientLiveActivityMessage());
                    _store.ReplaceDocument(snap.Package, snap.Teams, snap.SourcePackagePath, markDirty: false, enterEditorMode: false);
                    _messenger.Send(new PackageLoadedMessage("Recovery", TargetStage: 2, EnterEditorMode: false, LiveRestore: snap));
                    NotifyStatus($"Live-Show „{_store.Package.Title}“ erfolgreich wiederhergestellt!");
                    return;
                }

                _storage.ClearLiveSession();
            }

            // 2. Ungespeicherten Autosave-Entwurf prüfen (falls Editor abgestürzt war)
            if (UserSettingsService.HasAutosaveDraft())
            {
                DateTime draftTime = File.GetLastWriteTime(UserSettingsService.AutosaveDraftFilePath);
                var res = _dialogService.ShowMessage(
                    $"Es wurde ein automatisch gesicherter Entwurf vom {draftTime:dd.MM.yyyy HH:mm} gefunden.\n\n" +
                    "Möchtest du diesen Entwurf wiederherstellen?",
                    "Autosave-Entwurf wiederherstellen?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    LoadQuizFromPath(UserSettingsService.AutosaveDraftFilePath, markAsDraft: true);
                    NotifyStatus("Autosave-Entwurf wiederhergestellt (bitte regulär speichern!).");
                }
                else
                {
                    UserSettingsService.ClearAutosaveDraft();
                }
            }
        }

        public bool ConfirmCanDiscardChanges()
        {
            if (!_store.IsDirty)
            {
                UserSettingsService.ClearAutosaveDraft();
                return true;
            }

            var res = _dialogService.ShowMessage(
                "Du hast ungespeicherte Änderungen am aktuellen Quiz.\nMöchtest du sie vorher speichern?",
                "Ungespeicherte Änderungen",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Cancel) return false;
            if (res == MessageBoxResult.Yes) return SaveQuiz(forceSaveAs: false);

            UserSettingsService.ClearAutosaveDraft();
            return true;
        }

        internal void SaveDraftAutosaveIfDirty()
        {
            if (!_store.IsDirty) return;
            try
            {
                _storage.SavePackage(_store.Package, UserSettingsService.AutosaveDraftFilePath, _store.Teams);
            }
            catch (Exception ex)
            {
                AppLog.Warn("FileIoVM", "Autosave-Entwurf konnte nicht geschrieben werden.", ex);
            }
        }

        private string ResolveInitialSaveDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_store.CurrentQuizFilePath))
            {
                string? currentDir = Path.GetDirectoryName(_store.CurrentQuizFilePath);
                if (!string.IsNullOrWhiteSpace(currentDir) && Directory.Exists(currentDir))
                    return currentDir;
            }
            return UserSettingsService.EnsureSavegamesDirectory();
        }

        public void OpenSavegamesFolder()
        {
            string dir = UserSettingsService.EnsureSavegamesDirectory();
            if (_dialogService.TryOpenFolder(dir, out string err))
                NotifyStatus($"📁 Savegames-Ordner geöffnet: {dir}");
            else
                NotifyStatus($"Savegames-Ordner ({dir}) konnte nicht geöffnet werden: {err}");
        }

        public bool SaveQuizToPath(string targetPath)
        {
            try
            {
                if (FileAssociationService.IsArchiveExtension(targetPath))
                {
                    int mediaCount = _storage.ExportPackageAsZip(_store.Package, _store.Teams, targetPath);
                    _store.CurrentQuizFilePath = targetPath;
                    AddToRecentQuizzes(targetPath);
                    UserSettingsService.ClearAutosaveDraft();
                    _store.IsDirty = false;
                    NotifyStatus($"📦 Teilbares Quiz-Paket gespeichert ({mediaCount} Medien eingebettet): {Path.GetFileName(targetPath)}");
                    return true;
                }

                _storage.SavePackage(_store.Package, targetPath, _store.Teams);
                _store.CurrentQuizFilePath = targetPath;
                AddToRecentQuizzes(targetPath);
                UserSettingsService.ClearAutosaveDraft();
                _store.IsDirty = false;
                NotifyStatus($"💾 Quiz-Projekt gespeichert (atomar + Backup): {Path.GetFileName(targetPath)}");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "Speichern fehlgeschlagen.", ex);
                NotifyToast($"Speichern fehlgeschlagen: {ex.Message}", ToastKind.Error, statusText: $"Speichern fehlgeschlagen: {ex.Message}");
                return false;
            }
        }

        public bool SaveQuiz(bool forceSaveAs)
        {
            string? targetPath = forceSaveAs ? null : _store.CurrentQuizFilePath;
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                targetPath = _dialogService.ShowSaveFileDialog(new FileDialogOptions
                {
                    Title = forceSaveAs ? "Quiz speichern unter… (Savegames)" : "Quiz schnell speichern (.quiz)",
                    InitialDirectory = ResolveInitialSaveDirectory(),
                    Filter = "QuizEngine Projekt – schnell (*.quiz)|*.quiz|Quiz-JSON (*.json)|*.json|Teilbares Quiz-Paket inkl. Medien (*.qez)|*.qez",
                    DefaultExt = ".quiz",
                    FileName = $"{SanitizeFileName(_store.Package.Title)}.quiz"
                });
                if (string.IsNullOrWhiteSpace(targetPath)) return false;
            }

            if (FileAssociationService.IsArchiveExtension(targetPath))
            {
                _ = ExportQuizZipToPathAsync(targetPath, showCompletionDialog: false);
                return true;
            }

            return SaveQuizToPath(targetPath);
        }

        public void LoadQuiz()
        {
            if (!ConfirmCanDiscardChanges()) return;

            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = "Quiz öffnen (.qez / .quiz / .json)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Alle QuizEngine Dateien (*.qez;*.quiz;*.json;*.zip)|*.qez;*.quiz;*.json;*.zip|Teilbares Quiz-Paket (*.qez)|*.qez|QuizEngine Projekt (*.quiz)|*.quiz|Quiz-JSON (*.json)|*.json"
            });
            if (!string.IsNullOrWhiteSpace(selected))
            {
                OpenQuizAnyFormat(selected);
            }
        }

        public void OpenQuizAnyFormat(string filePath)
        {
            if (FileAssociationService.IsArchiveExtension(filePath))
                ImportArchiveFromPath(filePath);
            else
                LoadQuizFromPath(filePath);
        }

        public void LoadQuizFromPath(string filePath, bool markAsDraft = false)
        {
            if (!File.Exists(filePath))
            {
                NotifyToast($"Datei nicht gefunden: {Path.GetFileName(filePath)}", ToastKind.Warning);
                RecentQuizFiles.Remove(filePath);
                OnPropertyChanged(nameof(HasRecentQuizzes));
                return;
            }

            try
            {
                _messenger.Send(new StopTransientLiveActivityMessage());
                var loaded = _storage.LoadPackage(filePath);

                List<Team>? restoredTeams = null;
                if (loaded.SavedTeams.Count >= 2)
                {
                    restoredTeams = [];
                    int idx = 0;
                    foreach (var t in loaded.SavedTeams)
                    {
                        string key = string.IsNullOrWhiteSpace(t.BuzzerKey) ? Team.GetDefaultBuzzerKey(idx) : t.BuzzerKey;
                        restoredTeams.Add(new Team { Id = t.Id, Name = t.Name, ColorHex = t.ColorHex, BuzzerKey = key, Score = 0 });
                        idx++;
                    }
                }

                _store.ReplaceDocument(
                    loaded,
                    restoredTeams,
                    filePath: markAsDraft ? null : filePath,
                    markDirty: markAsDraft,
                    enterEditorMode: true);

                if (!markAsDraft)
                    AddToRecentQuizzes(filePath);

                _messenger.Send(new PackageLoadedMessage("Load", TargetStage: 2, EnterEditorMode: true));
                NotifyStatus($"Quiz geladen: {(string.IsNullOrWhiteSpace(_store.Package.Title) ? Path.GetFileName(filePath) : _store.Package.Title)}");
            }
            catch (Exception ex)
            {
                _store.SuppressDirtyTracking = false;
                AppLog.Error("FileIoVM", $"Quiz-Datei '{filePath}' konnte nicht geladen werden.", ex);
                NotifyToast($"Quiz konnte nicht geladen werden: {ex.Message}", ToastKind.Error);
            }
        }

        public async Task ExportQuizZipAsync()
        {
            if (IsExportingArchive) return;

            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = "Teilbares Quiz-Paket mit allen Medien exportieren (.qez / .zip)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Teilbares QuizEngine Paket (*.qez)|*.qez|ZIP-Archiv (*.zip)|*.zip",
                DefaultExt = ".qez",
                FileName = $"{SanitizeFileName(_store.Package.Title)}.qez"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            await ExportQuizZipToPathAsync(target, showCompletionDialog: true);
        }

        public async Task<(bool Success, int MediaCount, string ErrorMessage)> ExportQuizZipToPathAsync(
            string targetPath,
            bool showCompletionDialog = false)
        {
            if (IsExportingArchive)
                return (false, 0, "Es läuft bereits ein Paket-Export.");

            _exportArchiveCts?.Dispose();
            _exportArchiveCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycleToken);
            var ct = _exportArchiveCts.Token;

            _exportArchiveTargetName = Path.GetFileName(targetPath);
            ExportArchiveProgress = 0;
            IsExportingArchive = true;
            NotifyStatus($"📦 Packe teilbares Quiz-Paket „{_exportArchiveTargetName}“…");

            try
            {
                var progress = new Progress<double>(p =>
                {
                    ExportArchiveProgress = Math.Clamp(p * 100.0, 0.0, 100.0);
                    NotifyStatus(ExportArchiveStatusLabel);
                });

                int mediaCount = await _storage.ExportPackageAsZipAsync(_store.Package, _store.Teams, targetPath, progress, ct);
                ExportArchiveProgress = 100;
                AddToRecentQuizzes(targetPath);
                AppLog.Info("FileIoVM", $"Teilbares Paket exportiert ({mediaCount} Medien): {Path.GetFileName(targetPath)}");
                string doneStatus = $"📦 Teilbares Paket exportiert ({mediaCount} Mediendateien eingebettet): {Path.GetFileName(targetPath)}";
                NotifyStatus(doneStatus);

                if (showCompletionDialog)
                {
                    string? outDir = Path.GetDirectoryName(targetPath);
                    NotifyToast(
                        $"📦 Teilbares Paket exportiert ({mediaCount} Medien): {Path.GetFileName(targetPath)}",
                        ToastKind.Success,
                        !string.IsNullOrEmpty(outDir) ? "📁 Ordner öffnen" : null,
                        !string.IsNullOrEmpty(outDir) ? () => _dialogService.TryOpenFolder(outDir, out _) : null);
                }
                return (true, mediaCount, string.Empty);
            }
            catch (OperationCanceledException)
            {
                AppLog.Info("FileIoVM", $"Paket-Export abgebrochen: {Path.GetFileName(targetPath)}");
                NotifyToast("Paket-Export abgebrochen.", ToastKind.Info, statusText: "Paket-Export abgebrochen.");
                return (false, 0, "Export abgebrochen.");
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "Paket-Export fehlgeschlagen.", ex);
                NotifyToast($"Paket-Export fehlgeschlagen: {ex.Message}", ToastKind.Error, statusText: $"Paket-Export fehlgeschlagen: {ex.Message}");
                return (false, 0, ex.Message);
            }
            finally
            {
                IsExportingArchive = false;
                _exportArchiveCts?.Dispose();
                _exportArchiveCts = null;
            }
        }

        public void CancelExportArchive()
        {
            try { _exportArchiveCts?.Cancel(); }
            catch (ObjectDisposedException) { /* already disposed */ }
        }

        public void ImportQuizZip()
        {
            if (!ConfirmCanDiscardChanges()) return;

            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = "Portables Quiz-Paket (.qez / .zip) importieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Pakete (*.qez;*.zip)|*.qez;*.zip|QuizEngine Paket (*.qez)|*.qez|ZIP-Archiv (*.zip)|*.zip"
            });
            if (string.IsNullOrWhiteSpace(selected)) return;

            ImportArchiveFromPath(selected);
        }

        public bool ImportArchiveFromPath(string archivePath)
        {
            try
            {
                string? sourceDir = Path.GetDirectoryName(archivePath);
                string tempRoot = Path.GetFullPath(Path.GetTempPath());
                bool isTempArchive = !string.IsNullOrWhiteSpace(sourceDir) &&
                                     Path.GetFullPath(sourceDir).StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase);

                string baseTarget = isTempArchive
                    ? Path.Combine(sourceDir!, "_imported")
                    : Path.Combine(UserSettingsService.EnsureSavegamesDirectory(), "Imported");
                if (!CanWriteToDirectory(baseTarget))
                {
                    try { Directory.CreateDirectory(baseTarget); }
                    catch (Exception ex) { AppLog.Warn("FileIoVM", $"Import-Ordner '{baseTarget}' konnte nicht angelegt werden.", ex); }
                }
                if (!CanWriteToDirectory(baseTarget))
                {
                    baseTarget = Path.Combine(UserSettingsService.AppDataDirectory, "Imported");
                }

                var (_, jsonPath, reusedExisting) = _storage.ImportPackageFromZipCached(archivePath, baseTarget);
                string? activeExtractDir = Path.GetDirectoryName(jsonPath);

                LoadQuizFromPath(jsonPath);
                _store.CurrentQuizFilePath = jsonPath;
                AddToRecentQuizzes(archivePath);

                if (!isTempArchive)
                {
                    _ = Task.Run(() => _storage.CleanupImportedArchives(baseTarget, TimeSpan.FromDays(30), activeExtractDir));
                }

                NotifyStatus(reusedExisting
                    ? $"📦 Quiz-Paket sofort aus Import-Cache geladen ({Path.GetFileName(archivePath)} · Strg+S speichert schnell lokal)"
                    : $"📦 Quiz-Paket entpackt & geladen ({Path.GetFileName(archivePath)} · Strg+S speichert schnell lokal)");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", $"Paket-Import fehlgeschlagen für '{archivePath}'.", ex);
                NotifyToast($"Paket-Import fehlgeschlagen: {ex.Message}", ToastKind.Error, statusText: $"Paket-Import fehlgeschlagen: {ex.Message}");
                return false;
            }
        }

        public void StartBackgroundMaintenance()
        {
            _ = Task.Run(() =>
            {
                try
                {
                    AppLog.PruneOldLogs(keepDays: 7);
                    string importedDir = Path.Combine(UserSettingsService.EnsureSavegamesDirectory(), "Imported");
                    _storage.CleanupImportedArchives(importedDir, TimeSpan.FromDays(30));

                    string fallbackImported = Path.Combine(UserSettingsService.AppDataDirectory, "Imported");
                    if (!string.Equals(importedDir, fallbackImported, StringComparison.OrdinalIgnoreCase))
                    {
                        _storage.CleanupImportedArchives(fallbackImported, TimeSpan.FromDays(30));
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn("FileIoVM", "Hintergrund-Wartung fehlgeschlagen.", ex);
                }
            });
        }

        public void ExportDiagnosticBundle()
        {
            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = "Diagnose-Paket (Logs & Systeminfo) exportieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Diagnose-Archiv (*.zip)|*.zip",
                DefaultExt = ".zip",
                FileName = $"QuizEngine-Diagnose-{DateTime.Now:yyyyMMdd-HHmm}.zip"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                AppLog.ExportDiagnosticBundle(target);
                string? diagDir = Path.GetDirectoryName(target);
                NotifyToast(
                    $"🩺 Diagnose-Paket erstellt: {Path.GetFileName(target)}",
                    ToastKind.Success,
                    !string.IsNullOrEmpty(diagDir) ? "📁 Ordner öffnen" : null,
                    !string.IsNullOrEmpty(diagDir) ? () => _dialogService.TryOpenFolder(diagDir, out _) : null,
                    statusText: $"🩺 Diagnose-Paket gespeichert: {Path.GetFileName(target)}");
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "Diagnose-Paket konnte nicht erstellt werden.", ex);
                NotifyToast($"Diagnose-Paket fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        public bool OpenFileFromCommandLine(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;

            if (FileAssociationService.IsArchiveExtension(filePath))
                return ImportArchiveFromPath(filePath);

            if (FileAssociationService.IsXlsxExtension(filePath))
            {
                try
                {
                    var imported = XlsxQuizService.ImportPackageFromXlsx(filePath, _store.Design);
                    _store.ReplaceDocument(imported, teams: null, filePath: null, markDirty: true, enterEditorMode: true);
                    _messenger.Send(new PackageLoadedMessage("XlsxCli", TargetStage: 2, EnterEditorMode: true));
                    NotifyStatus($"📗 Excel (.xlsx) direkt geöffnet: {Path.GetFileName(filePath)}");
                    return true;
                }
                catch (Exception ex)
                {
                    _store.SuppressDirtyTracking = false;
                    AppLog.Warn("FileIoVM", $"XLSX-Startdatei '{filePath}' konnte nicht geöffnet werden.", ex);
                    return false;
                }
            }

            if (FileAssociationService.IsCsvExtension(filePath))
            {
                try
                {
                    var imported = _storage.ImportPackageFromCsv(filePath, _store.Design);
                    _store.ReplaceDocument(imported, teams: null, filePath: null, markDirty: true, enterEditorMode: true);
                    _messenger.Send(new PackageLoadedMessage("CsvCli", TargetStage: 2, EnterEditorMode: true));
                    NotifyStatus($"📊 CSV direkt geöffnet: {Path.GetFileName(filePath)}");
                    return true;
                }
                catch (Exception ex)
                {
                    _store.SuppressDirtyTracking = false;
                    AppLog.Warn("FileIoVM", $"CSV-Startdatei '{filePath}' konnte nicht geöffnet werden.", ex);
                    return false;
                }
            }

            if (FileAssociationService.IsSupportedOpenExtension(filePath))
            {
                LoadQuizFromPath(filePath);
                return true;
            }

            return false;
        }

        public void ToggleFileAssociations()
        {
            if (FileAssociationService.AreFileAssociationsRegistered())
            {
                if (FileAssociationService.UnregisterForCurrentUser(out string err))
                    NotifyStatus("Windows-Dateiverknüpfungen für .quiz und .qez wurden entfernt.");
                else
                    NotifyStatus($"Entfernen fehlgeschlagen: {err}");
            }
            else
            {
                if (FileAssociationService.RegisterForCurrentUser(out string err))
                    NotifyToast(
                        "✔ .quiz & .qez sind jetzt per Doppelklick mit QuizEngine verknüpft.",
                        ToastKind.Success,
                        statusText: "✔ .quiz & .qez wurden mit QuizEngine verknüpft (Doppelklick im Explorer aktiv!).");
                else
                    NotifyToast($"Dateiverknüpfung nicht möglich: {err}", ToastKind.Warning, statusText: $"Verknüpfung nicht möglich: {err}");
            }

            OnPropertyChanged(nameof(AreFileAssociationsRegistered));
            OnPropertyChanged(nameof(FileAssociationButtonLabel));
        }

        public void ExportQuizCsv()
        {
            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = "Fragen als CSV für Excel / Google Sheets exportieren",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "CSV-Tabelle (*.csv)|*.csv",
                FileName = $"{SanitizeFileName(_store.Package.Title)}.csv"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                _storage.ExportPackageToCsv(_store.Package, target);
                NotifyToast(
                    $"📊 CSV-Export gespeichert ({_store.Package.AllTiles.Count()} Kacheln): {Path.GetFileName(target)}",
                    ToastKind.Success,
                    statusText: $"📊 CSV-Export gespeichert: {Path.GetFileName(target)}");
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "CSV-Export fehlgeschlagen.", ex);
                NotifyToast($"CSV-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        public void ImportQuizCsv()
        {
            if (!ConfirmCanDiscardChanges()) return;

            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = "Fragen aus CSV/TSV-Tabelle importieren (Excel / Google Sheets)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "CSV / TSV Tabellen (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|Alle Dateien (*.*)|*.*"
            });
            if (string.IsNullOrWhiteSpace(selected)) return;

            try
            {
                _messenger.Send(new StopTransientLiveActivityMessage());
                var imported = _storage.ImportPackageFromCsv(selected, _store.Design);
                _store.ReplaceDocument(imported, teams: null, filePath: null, markDirty: true, enterEditorMode: true);
                _messenger.Send(new PackageLoadedMessage("CsvImport", TargetStage: 2, EnterEditorMode: true));
                NotifyStatus($"📊 CSV importiert: {_store.Package.Categories.Count} Kategorien, {_store.Package.AllTiles.Count()} Fragen geladen!");
            }
            catch (Exception ex)
            {
                _store.SuppressDirtyTracking = false;
                AppLog.Warn("FileIoVM", "CSV-Import fehlgeschlagen.", ex);
                NotifyToast($"CSV-Import fehlgeschlagen: {ex.Message}", ToastKind.Warning, durationSeconds: 6.0);
            }
        }

        public void ExportQuizXlsx()
        {
            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Fragen als native Excel-Datei (.xlsx) exportieren", "Export questions as native Excel workbook (.xlsx)"),
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Excel-Arbeitsmappe (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"{SanitizeFileName(_store.Package.Title)}.xlsx"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                XlsxQuizService.ExportPackageToXlsx(_store.Package, target);
                NotifyToast(
                    LocalizationService.T(
                        $"📗 Excel-Export gespeichert ({_store.Package.AllTiles.Count()} Kacheln): {Path.GetFileName(target)}",
                        $"📗 Excel workbook saved ({_store.Package.AllTiles.Count()} tiles): {Path.GetFileName(target)}"),
                    ToastKind.Success,
                    statusText: $"📗 XLSX-Export gespeichert: {Path.GetFileName(target)}");
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "XLSX-Export fehlgeschlagen.", ex);
                NotifyToast($"Excel-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        public void ImportQuizXlsx()
        {
            if (!ConfirmCanDiscardChanges()) return;

            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Fragen aus Excel-Arbeitsmappe (.xlsx) importieren", "Import questions from Excel workbook (.xlsx)"),
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "Excel-Arbeitsmappe (*.xlsx)|*.xlsx|Alle Dateien (*.*)|*.*"
            });
            if (string.IsNullOrWhiteSpace(selected)) return;

            try
            {
                _messenger.Send(new StopTransientLiveActivityMessage());
                var imported = XlsxQuizService.ImportPackageFromXlsx(selected, _store.Design);
                _store.ReplaceDocument(imported, teams: null, filePath: null, markDirty: true, enterEditorMode: true);
                _messenger.Send(new PackageLoadedMessage("XlsxImport", TargetStage: 2, EnterEditorMode: true));
                NotifyToast(
                    LocalizationService.T(
                        $"📗 Excel importiert: {_store.Package.Categories.Count} Kategorien, {_store.Package.AllTiles.Count()} Fragen!",
                        $"📗 Excel imported: {_store.Package.Categories.Count} categories, {_store.Package.AllTiles.Count()} questions!"),
                    ToastKind.Success);
            }
            catch (Exception ex)
            {
                _store.SuppressDirtyTracking = false;
                AppLog.Warn("FileIoVM", "XLSX-Import fehlgeschlagen.", ex);
                NotifyToast($"Excel-Import fehlgeschlagen: {ex.Message}", ToastKind.Warning, durationSeconds: 6.0);
            }
        }

        public void ExportJsonSchema()
        {
            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Offizielles JSON-Schema (v3) exportieren", "Export official JSON Schema (v3)"),
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "JSON Schema (*.json)|*.json",
                DefaultExt = ".json",
                FileName = "quiz.schema.json"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                QuizSchemaExporter.ExportSchema(target);
                NotifyToast(
                    LocalizationService.T($"📐 JSON-Schema gespeichert: {Path.GetFileName(target)}", $"📐 JSON Schema saved: {Path.GetFileName(target)}"),
                    ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "JSON-Schema-Export fehlgeschlagen.", ex);
                NotifyToast($"JSON-Schema-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        public void NewQuiz()
        {
            if (!ConfirmCanDiscardChanges()) return;

            _messenger.Send(new StopTransientLiveActivityMessage());
            _storage.ClearLiveSession();
            UserSettingsService.ClearAutosaveDraft();

            var keepFormat = _store.Package.Format;
            var keepDesign = new QuizDesignSettings();
            keepDesign.CopyFrom(_store.Design);

            var fresh = _storage.CreateDefaultPackage(5, 5);
            fresh.Format = keepFormat;
            fresh.Design.CopyFrom(keepDesign);
            ApplyDefaultCategoryTitlesIfUntouched(fresh, keepFormat);

            _store.ReplaceDocument(fresh, teams: null, filePath: null, markDirty: false, enterEditorMode: true);
            _messenger.Send(new PackageLoadedMessage("NewQuiz", TargetStage: null, EnterEditorMode: true));
            NotifyStatus("Neues leeres Quiz-Board erstellt.");
        }

        public bool LoadDemoQuiz(DemoQuizPreset preset)
        {
            if (_dialogService.HasInteractiveWindow && !ConfirmCanDiscardChanges()) return false;

            _messenger.Send(new StopTransientLiveActivityMessage());
            _storage.ClearLiveSession();
            UserSettingsService.ClearAutosaveDraft();

            var (demoPkg, demoTeams) = DemoQuizFactory.CreateDemo(preset);
            _store.ReplaceDocument(demoPkg, demoTeams, filePath: null, markDirty: false, enterEditorMode: true);
            _messenger.Send(new PackageLoadedMessage("Demo", TargetStage: 2, EnterEditorMode: true));
            NotifyToast($"🎯 Demo geladen: „{_store.Package.Title}“ – sofort spielbereit!", ToastKind.Success);
            return true;
        }

        public void ExportThemePackage()
        {
            string? target = _dialogService.ShowSaveFileDialog(new FileDialogOptions
            {
                Title = "Aktuelles Design als portables Theme exportieren (.qetheme)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Theme (*.qetheme)|*.qetheme",
                DefaultExt = ThemePackageService.ThemeExtension,
                FileName = $"{SanitizeFileName(_store.Design.PresetName)}{ThemePackageService.ThemeExtension}"
            });
            if (string.IsNullOrWhiteSpace(target)) return;

            try
            {
                ThemePackageService.ExportTheme(_store.Design, target, _store.Design.PresetName);
                NotifyToast($"🎨 Theme exportiert: {Path.GetFileName(target)}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Error("FileIoVM", "Theme-Export fehlgeschlagen.", ex);
                NotifyToast($"Theme-Export fehlgeschlagen: {ex.Message}", ToastKind.Error);
            }
        }

        public void ImportThemePackage()
        {
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = "Design-Theme importieren (.qetheme)",
                InitialDirectory = UserSettingsService.EnsureSavegamesDirectory(),
                Filter = "QuizEngine Theme (*.qetheme)|*.qetheme|Alle Dateien (*.*)|*.*"
            });
            if (string.IsNullOrWhiteSpace(selected)) return;

            try
            {
                var theme = ThemePackageService.ImportTheme(selected);
                _messenger.Send(new RecordEditorUndoRequestMessage($"Theme „{theme.Name}“ importieren"));
                _store.Design.CopyFrom(theme.Design);
                _store.Design.PresetName = theme.Name;
                _store.MarkDirty();
                _messenger.Send(new DesignChangedMessage(RefreshStreamExtras: true, RefreshDesignStudio: true));
                NotifyToast($"🖌 Theme „{theme.Name}“ angewendet!", ToastKind.Success);
            }
            catch (Exception ex)
            {
                AppLog.Warn("FileIoVM", "Theme-Import fehlgeschlagen.", ex);
                NotifyToast($"Theme-Import fehlgeschlagen: {ex.Message}", ToastKind.Warning);
            }
        }

        private void AddToRecentQuizzes(string filePath)
        {
            _settingsService.AddRecentQuiz(_userSettings, filePath);
            RecentQuizFiles.Clear();
            foreach (var p in _userSettings.RecentQuizFiles) RecentQuizFiles.Add(p);
            OnPropertyChanged(nameof(HasRecentQuizzes));
        }

        internal static void ApplyDefaultCategoryTitlesIfUntouched(QuizPackage package, QuizFormat newFormat)
        {
            var knownDefaults = QuizFormatRegistry.GetAllKnownDefaultCategoryTitles();
            if (!package.Categories.All(c => knownDefaults.Contains(c.Title))) return;

            var titles = QuizFormatRegistry.Get(newFormat).DefaultCategoryTitles;
            int last = package.Categories.Count - 1;
            for (int i = 0; i < package.Categories.Count; i++)
            {
                if (package.HasBonusCategory && i == last) package.Categories[i].Title = "Bonus-Runde";
                else if (i < titles.Count) package.Categories[i].Title = titles[i];
            }
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return false;
                string probe = Path.Combine(dir, $".qe_write_{Guid.NewGuid():N}.tmp");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Info("FileIoVM", $"Schreibtest für '{dir}' fehlgeschlagen: {ex.Message}");
                return false;
            }
        }

        private static string SanitizeFileName(string name)
        {
            string cleaned = string.IsNullOrWhiteSpace(name) ? "Quiz" : name.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) cleaned = cleaned.Replace(c, '_');
            return cleaned;
        }

        public void Dispose()
        {
            _messenger.UnregisterAll(this);
            _autosaveTimer.Dispose();
            try { _exportArchiveCts?.Cancel(); } catch (ObjectDisposedException) { /* shutdown */ }
            try { _exportArchiveCts?.Dispose(); } catch (ObjectDisposedException) { /* shutdown */ }
        }
    }
}
