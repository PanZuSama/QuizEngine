// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für Meilenstein v2.4.0 – Architektur (E1 Format-Registry, E7 Schema-Migration, W1/W2/W3/W9 isolierte DI-ViewModels)
    public class V24ArchitectureAndMigrationTests
    {
        // ===== E1: IQuizFormatDefinition & QuizFormatRegistry =====

        [Fact]
        public void QuizFormatRegistry_ProvidesAllFourFormatsWithDistinctEditorCapabilitiesAndDefaults()
        {
            Assert.Equal(4, QuizFormatRegistry.All.Count);

            var av = QuizFormatRegistry.Get(QuizFormat.AudioVideo);
            Assert.True(av.ShowAudioVideoEditor);
            Assert.False(av.ShowImageEditor);
            Assert.False(av.ShowTextPromptEditor);
            Assert.Contains("Film-Themes", av.DefaultCategoryTitles);

            var img = QuizFormatRegistry.Get(QuizFormat.ImageQuiz);
            Assert.False(img.ShowAudioVideoEditor);
            Assert.True(img.ShowImageEditor);
            Assert.True(img.ShowRevealImageEditor);
            Assert.True(img.SupportsLiveImageHints);
            Assert.Contains("Orte & Länder", img.DefaultCategoryTitles);

            var txt = QuizFormatRegistry.Get(QuizFormat.TextClassic);
            Assert.False(txt.ShowAudioVideoEditor);
            Assert.True(txt.ShowTextPromptEditor);
            Assert.True(txt.ShowRevealImageEditor);
            Assert.Contains("Allgemeinwissen", txt.DefaultCategoryTitles);

            var mix = QuizFormatRegistry.Get(QuizFormat.MixedShow);
            Assert.True(mix.ShowAudioVideoEditor);
            Assert.True(mix.ShowImageEditor);
            Assert.True(mix.ShowTextPromptEditor);
            Assert.True(mix.ShowRevealImageEditor);
            Assert.True(mix.SupportsLiveImageHints);

            // Alle Standard-Kategorienamen sind zentral in der Registry bekannt
            var allDefaults = QuizFormatRegistry.GetAllKnownDefaultCategoryTitles();
            Assert.Contains("Bonus-Runde", allDefaults);
            Assert.Contains("Film-Themes", allDefaults);
            Assert.Contains("Allgemeinwissen", allDefaults);
            Assert.Contains("Orte & Länder", allDefaults);
            Assert.Contains("Kreativ-Mix", allDefaults);
        }

        // ===== E7: SchemaVersion & QuizPackageMigrator =====

        [Fact]
        public void QuizPackageMigrator_MigratesLegacyV1FilesToV2_AndHandlesFutureSchemaForwardCompatibly()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "QuizEngineSchema_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1. Legacy v1 JSON (OHNE SchemaVersion, MIT Legacy-Video-in-AudioFilePath & Team ohne BuzzerKey)
                string legacyV1Json = """
                {
                  "Title": "Alte v1 Show",
                  "Format": 0,
                  "PointStep": 100,
                  "MinusValue": 400,
                  "HasBonusCategory": true,
                  "SavedTeams": [
                    { "Id": 1, "Name": "Team Rot", "ColorHex": "#F43F5E", "BuzzerKey": "" },
                    { "Id": 2, "Name": "Team Blau", "ColorHex": "#38BDF8", "BuzzerKey": "" }
                  ],
                  "Categories": [
                    {
                      "Title": "Filme",
                      "AccentColorHex": "",
                      "Questions": [
                        {
                          "Points": 100,
                          "AudioFilePath": "clip.mp4",
                          "CueStartSeconds": 5.5,
                          "CueEndSeconds": 12.0,
                          "ShowQuestionVideoVisual": false,
                          "RevealVideoFilePath": "",
                          "AnswerTitle": "Matrix"
                        }
                      ]
                    }
                  ]
                }
                """;

                string v1File = Path.Combine(tempDir, "legacy_v1.quiz");
                File.WriteAllText(v1File, legacyV1Json);

                var storage = new QuizStorageService();
                var (migratedPkg, migration) = storage.LoadPackageWithMigrationInfo(v1File);

                Assert.Equal(1, migration.SourceVersion);
                Assert.Equal(QuizPackageMigrator.CurrentSchemaVersion, migration.TargetVersion);
                Assert.True(migration.WasMigrated);
                Assert.False(migration.IsNewerThanSupported);
                Assert.Equal(QuizPackage.CurrentSchemaVersion, migratedPkg.SchemaVersion);

                // Legacy-Video-Kachel wurde sauber migriert
                var tile = migratedPkg.Categories[0].Questions[0];
                Assert.EndsWith("clip.mp4", tile.RevealVideoFilePath, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(5.5, tile.RevealStartSeconds);
                Assert.Equal(12.0, tile.RevealEndSeconds);

                // Teams erhielten Standard-Buzzer-Tasten
                Assert.Equal(2, migratedPkg.SavedTeams.Count);
                Assert.False(string.IsNullOrWhiteSpace(migratedPkg.SavedTeams[0].BuzzerKey));
                Assert.False(string.IsNullOrWhiteSpace(migratedPkg.SavedTeams[1].BuzzerKey));

                // 2. Neu speichern schreibt SchemaVersion = 2; erneutes Laden migriert NICHT erneut
                string v2File = Path.Combine(tempDir, "saved_v2.quiz");
                storage.SavePackage(migratedPkg, v2File);
                string savedRaw = File.ReadAllText(v2File);
                Assert.Contains($"\"SchemaVersion\": {QuizPackage.CurrentSchemaVersion}", savedRaw);

                var (_, secondLoadMigration) = storage.LoadPackageWithMigrationInfo(v2File);
                Assert.Equal(QuizPackage.CurrentSchemaVersion, secondLoadMigration.SourceVersion);
                Assert.False(secondLoadMigration.WasMigrated);

                // 3. Zukünftige SchemaVersion (v99) wird vorwärtskompatibel & absturzfrei geladen
                string futureFile = Path.Combine(tempDir, "future_v99.quiz");
                File.WriteAllText(futureFile, """{ "SchemaVersion": 99, "Title": "Zukunfts-Show", "Categories": [] }""");
                var (futurePkg, futureMig) = storage.LoadPackageWithMigrationInfo(futureFile);
                Assert.Equal("Zukunfts-Show", futurePkg.Title);
                Assert.True(futureMig.IsNewerThanSupported);
                Assert.Equal(99, futureMig.SourceVersion);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        // ===== W1 / W2 / W3 / W9: ISOLIERTES UPDATE-VIEWMODEL (OHNE UI & OHNE NETZWERK) =====

        [Fact]
        public async Task UpdateViewModel_CheckDismissSkipAndInstall_WorkIsolatedWithMockServices()
        {
            var fakeRelease = new UpdateReleaseInfo
            {
                Version = new Version(9, 5, 0, 0),
                TagName = "v9.5.0",
                ReleaseTitle = "QuizEngine v9.5.0",
                ReleaseNotes = "Großes Architektur-Release",
                HtmlUrl = "https://github.com/PanZuSama/QuizEngine/releases/tag/v9.5.0",
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://example.invalid/QuizEngine-Setup.exe",
                ChecksumsDownloadUrl = "https://example.invalid/SHA256SUMS.txt"
            };

            var mockUpdater = new FakeUpdateService
            {
                CheckResultToReturn = new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.UpdateAvailable,
                    CurrentVersion = new Version(2, 4, 0, 0),
                    LatestRelease = fakeRelease,
                    Message = "Neue Version v9.5.0 verfügbar"
                }
            };

            var mockDialog = new FakeDialogService { HasInteractiveWindow = true, NextDialogResult = MessageBoxResult.No };
            var settingsService = new UserSettingsService();
            var userSettings = new UserAppSettings();
            var toasts = new List<(string Msg, ToastKind Kind)>();
            bool dirtyCleared = false;
            bool drawersClosed = false;

            var vm = new UpdateViewModel(
                mockUpdater,
                mockDialog,
                settingsService,
                userSettings,
                _ => { },
                (msg, kind, _) => toasts.Add((msg, kind)),
                () => true,
                () => dirtyCleared = true,
                () => drawersClosed = true,
                CancellationToken.None);

            // 1. Update-Check findet neue Version -> Banner sichtbar
            await vm.CheckForUpdatesAsync(userInitiated: true);
            Assert.True(vm.HasAvailableUpdate);
            Assert.True(vm.ShowUpdateBanner);
            Assert.True(drawersClosed);
            Assert.Contains("v9.5.0", vm.AvailableUpdateVersionLabel);

            // 2. Nutzer klickt im Bestätigungsdialog "Nein" -> kein Download, kein Shutdown
            await vm.InstallAvailableUpdateAsync();
            Assert.Equal(0, mockUpdater.DownloadCalls);
            Assert.False(mockDialog.ShutdownCalled);

            // 3. Nutzer bestätigt "Ja" -> Download + Launch + Shutdown!
            mockDialog.NextDialogResult = MessageBoxResult.Yes;
            await vm.InstallAvailableUpdateAsync();
            Assert.Equal(1, mockUpdater.DownloadCalls);
            Assert.Equal(1, mockUpdater.LaunchCalls);
            Assert.True(dirtyCleared);
            Assert.True(mockDialog.ShutdownCalled);

            // 4. Download-Fehler (z. B. SHA-256-Abweichung) -> Warn-Toast & kein Shutdown
            mockDialog.ShutdownCalled = false;
            mockUpdater.DownloadShouldFail = true;
            await vm.InstallAvailableUpdateAsync();
            Assert.False(mockDialog.ShutdownCalled);
            Assert.Contains(toasts, t => t.Kind == ToastKind.Warning && t.Msg.Contains("SHA-256"));

            // 5. Banner ausblenden funktioniert
            vm.DismissBanner();
            Assert.False(vm.ShowUpdateBanner);
        }

        // ===== W1 / W2 / W3 / W9: ISOLIERTES BUZZER-HUB-VIEWMODEL (OHNE NETZWERK & OHNE CLIPBOARD) =====

        [Fact]
        public async Task BuzzerHubViewModel_ServerTunnelCopyAndEvents_WorkIsolatedWithMocks()
        {
            var fakeServer = new FakeBuzzerServer();
            var fakeTunnel = new FakeBuzzerTunnelService { IsCloudflaredInstalled = true };
            var fakeDialog = new FakeDialogService();
            var streamVm = new StreamViewModel();

            var receivedBuzzes = new List<(int TeamId, string Player)>();
            int statePushCount = 0;

            using var hub = new BuzzerHubViewModel(
                fakeServer,
                fakeTunnel,
                fakeDialog,
                streamVm,
                _ => { },
                (_, _) => { },
                (tid, player, _) => receivedBuzzes.Add((tid, player)),
                action => action(),
                () => statePushCount++,
                CancellationToken.None);

            Assert.False(hub.IsServerRunning);
            Assert.Equal("⚪ Server gestoppt", hub.ConnectedPlayersBadge);

            // 1. Server starten -> LAN-URL & QR-Code gesetzt, State-Push angefordert
            hub.ToggleServer();
            Assert.True(hub.IsServerRunning);
            Assert.Equal("http://192.168.1.42:5842", hub.ActiveJoinUrl);
            Assert.NotNull(hub.QrBitmap);
            Assert.Equal(1, statePushCount);

            // 2. Discord-Tunnel starten -> ActiveJoinUrl wechselt auf HTTPS-Link
            await hub.ToggleTunnelAsync();
            Assert.True(hub.IsTunnelRunning);
            Assert.True(hub.HasPublicUrl);
            Assert.Equal("https://quiz-live.trycloudflare.com", hub.ActiveJoinUrl);

            // 3. Link kopieren delegiert an IDialogService (kein echtes Clipboard nötig!)
            hub.CopyUrl();
            Assert.Equal("https://quiz-live.trycloudflare.com", fakeDialog.LastCopiedText);

            // 4. Server-Events werden sauber weitergeleitet
            fakeServer.SimulateConnectedCount(3);
            Assert.Equal(3, hub.ConnectedPlayersCount);
            Assert.Equal(3, streamVm.ConnectedBuzzerPlayersCount);
            Assert.Equal("🟢 3 Buzzer verbunden", hub.ConnectedPlayersBadge);

            fakeServer.SimulateBuzz(2, "Lisa", 9999);
            Assert.Single(receivedBuzzes);
            Assert.Equal((2, "Lisa"), receivedBuzzes[0]);

            // 5. Server stoppen beendet Tunnel & Server sauber
            hub.ShowQrOnStream = true;
            hub.ToggleServer();
            Assert.False(hub.IsServerRunning);
            Assert.False(hub.IsTunnelRunning);
            Assert.False(hub.ShowQrOnStream);
        }

        [Fact]
        public void ToastManager_ShowInvokeAndDismiss_WorkCleanly()
        {
            using var toasts = new ToastManager(ImmediateUiDispatcher.Instance);
            Assert.False(toasts.HasActiveToast);

            bool invoked = false;
            toasts.Show("Geleert", ToastKind.Warning, "Rückgängig", () => invoked = true);
            Assert.True(toasts.HasActiveToast);
            Assert.Equal("Geleert", toasts.ActiveToast!.Message);

            toasts.InvokeAction();
            Assert.True(invoked);
            Assert.False(toasts.HasActiveToast);
        }

        // ===== TEST-DOUBLES FÜR W3-INTERFACES =====

        private sealed class FakeUpdateService : IUpdateService
        {
            public Version CurrentAppVersion { get; set; } = new(2, 4, 0, 0);
            public bool IsInstalledViaSetup { get; set; } = true;
            public UpdateCheckResult CheckResultToReturn { get; set; } = new() { Status = UpdateCheckStatus.UpToDate };
            public bool DownloadShouldFail { get; set; }
            public int DownloadCalls { get; private set; }
            public int LaunchCalls { get; private set; }

            public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default) =>
                Task.FromResult(CheckResultToReturn);

            public Task<(bool Success, PreparedUpdate? Prepared, string ErrorMessage)> DownloadUpdateAsync(
                UpdateReleaseInfo release,
                IProgress<double>? progress = null,
                CancellationToken ct = default)
            {
                DownloadCalls++;
                if (DownloadShouldFail)
                    return Task.FromResult<(bool, PreparedUpdate?, string)>((false, null, "SHA-256 stimmt nicht überein"));

                progress?.Report(1.0);
                return Task.FromResult<(bool, PreparedUpdate?, string)>((
                    true,
                    new PreparedUpdate { IsInstaller = true, DownloadedFilePath = @"C:\Temp\setup.exe", Release = release },
                    string.Empty));
            }

            public bool LaunchPreparedUpdate(PreparedUpdate prepared, out string errorMessage)
            {
                LaunchCalls++;
                errorMessage = string.Empty;
                return true;
            }
        }

        private sealed class FakeDialogService : IDialogService
        {
            public bool HasInteractiveWindow { get; set; }
            public MessageBoxResult NextDialogResult { get; set; } = MessageBoxResult.OK;
            public string? LastCopiedText { get; private set; }
            public string? LastOpenedUrl { get; private set; }
            public bool ShutdownCalled { get; set; }
            public string? NextOpenFilePath { get; set; }
            public string? NextSaveFilePath { get; set; }

            public MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information) =>
                NextDialogResult;

            public string? ShowOpenFileDialog(FileDialogOptions options) => NextOpenFilePath;

            public string? ShowSaveFileDialog(FileDialogOptions options) => NextSaveFilePath;

            public bool TryOpenFolder(string folderPath, out string errorMessage)
            {
                errorMessage = string.Empty;
                return true;
            }

            public bool TryOpenUrl(string url, out string errorMessage)
            {
                LastOpenedUrl = url;
                errorMessage = string.Empty;
                return true;
            }

            public bool TryCopyToClipboard(string text, out string errorMessage)
            {
                LastCopiedText = text;
                errorMessage = string.Empty;
                return true;
            }

            public void ShutdownApplication() => ShutdownCalled = true;
        }

        private sealed class FakeBuzzerServer : IBuzzerServer
        {
            public bool IsRunning { get; private set; }
            public int Port { get; private set; }
            public string LocalhostUrl => IsRunning ? $"http://127.0.0.1:{Port}" : string.Empty;
            public string LocalLanUrl => IsRunning ? $"http://192.168.1.42:{Port}" : string.Empty;
            public int ConnectedPlayersCount { get; private set; }

            public event Action<int, string, long>? BuzzReceived;
            public event Action<int>? ConnectedPlayersChanged;

            public bool Start(int preferredPort, out string errorMessage)
            {
                errorMessage = string.Empty;
                IsRunning = true;
                Port = preferredPort > 0 ? preferredPort : 5842;
                return true;
            }

            public void Stop()
            {
                IsRunning = false;
                Port = 0;
                ConnectedPlayersCount = 0;
            }

            public void UpdateState(BuzzerPublicState state) { }
            public void SimulateConnectedCount(int count) { ConnectedPlayersCount = count; ConnectedPlayersChanged?.Invoke(count); }
            public void SimulateBuzz(int teamId, string player, long ticks) => BuzzReceived?.Invoke(teamId, player, ticks);
            public void Dispose() => Stop();
        }

        private sealed class FakeBuzzerTunnelService : IBuzzerTunnelService
        {
            public bool IsRunning { get; private set; }
            public bool IsCloudflaredInstalled { get; set; }
            public string PublicUrl { get; private set; } = string.Empty;
            public string ProviderName { get; private set; } = string.Empty;
            public string StatusText { get; private set; } = "Inaktiv";

            public event Action<string>? PublicUrlReady;
            public event Action<string>? StatusChanged;
            public event Action? TunnelStopped;

            public Task<(bool Success, string UrlOrError)> StartAsync(int localPort, CancellationToken externalCt = default)
            {
                IsRunning = true;
                PublicUrl = "https://quiz-live.trycloudflare.com";
                ProviderName = "Mock Cloudflare";
                StatusText = "🟢 Online";
                PublicUrlReady?.Invoke(PublicUrl);
                StatusChanged?.Invoke(StatusText);
                return Task.FromResult((true, PublicUrl));
            }

            public void Stop()
            {
                bool was = IsRunning;
                IsRunning = false;
                PublicUrl = string.Empty;
                StatusText = "Inaktiv";
                StatusChanged?.Invoke(StatusText);
                if (was) TunnelStopped?.Invoke();
            }

            public Task<(bool Success, string Message)> DownloadCloudflaredToolAsync(IProgress<double>? progress = null, CancellationToken ct = default)
            {
                IsCloudflaredInstalled = true;
                progress?.Report(1.0);
                return Task.FromResult((true, "ok"));
            }

            public void Dispose() => Stop();
        }
    }
}
