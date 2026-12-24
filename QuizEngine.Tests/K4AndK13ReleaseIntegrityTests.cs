// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;
using QuizEngine.ViewModels;
using Xunit;

namespace QuizEngine.Tests
{
    // Tests für K4/S4 (Authenticode-Signatur & Anti-Downgrade), K13/L9 (Velopack Delta-Updates) & L8 (BlurEffect-Optimierung)
    public sealed class K4AndK13ReleaseIntegrityTests
    {
        private sealed class FakeVelopackClient : IVelopackUpdateClient
        {
            public bool IsInstalled { get; init; } = true;
            public Version? CurrentVersion { get; init; } = new(3, 1, 0, 0);
            public VelopackUpdateSnapshot? SnapshotToReturn { get; init; }
            public bool DownloadCalled { get; private set; }
            public bool ApplyCalled { get; private set; }

            public Task<VelopackUpdateSnapshot?> CheckForUpdatesAsync(CancellationToken ct = default) =>
                Task.FromResult(SnapshotToReturn);

            public Task DownloadUpdatesAsync(VelopackUpdateSnapshot snapshot, IProgress<double>? progress = null, CancellationToken ct = default)
            {
                DownloadCalled = true;
                progress?.Report(0.5);
                progress?.Report(1.0);
                return Task.CompletedTask;
            }

            public void ApplyUpdatesAndRestart(VelopackUpdateSnapshot snapshot)
            {
                ApplyCalled = true;
            }
        }

        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

            public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
            {
                _handler = handler;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(_handler(request));
        }

        private sealed class SilentDialogService : IDialogService
        {
            public bool HasInteractiveWindow => false;
            public System.Windows.MessageBoxResult ShowMessage(string message, string title, System.Windows.MessageBoxButton buttons = System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage icon = System.Windows.MessageBoxImage.Information) => System.Windows.MessageBoxResult.Yes;
            public string? ShowOpenFileDialog(FileDialogOptions options) => null;
            public string? ShowSaveFileDialog(FileDialogOptions options) => null;
            public bool TryOpenFolder(string folderPath, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryOpenUrl(string url, out string errorMessage) { errorMessage = string.Empty; return true; }
            public bool TryCopyToClipboard(string text, out string errorMessage) { errorMessage = string.Empty; return true; }
            public void ShutdownApplication() { }
        }

        [Fact]
        public void AuthenticodeVerifier_VerifyFile_DetectsMissingUnsignedAndSignedSystemBinary()
        {
            var missing = AuthenticodeVerifier.VerifyFile(Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.exe"));
            Assert.Equal(AuthenticodeStatus.Error, missing.Status);

            string tempExe = Path.Combine(Path.GetTempPath(), $"qe-unsigned-{Guid.NewGuid():N}.exe");
            try
            {
                byte[] peStub = new byte[4096];
                peStub[0] = (byte)'M';
                peStub[1] = (byte)'Z';
                File.WriteAllBytes(tempExe, peStub);

                var unsigned = AuthenticodeVerifier.VerifyFile(tempExe);
                Assert.Equal(AuthenticodeStatus.NotSigned, unsigned.Status);
            }
            finally
            {
                if (File.Exists(tempExe)) File.Delete(tempExe);
            }

            // Echtes, unsigniertes PE-Binary (kompilierte QuizEngine.exe) muss TRUST_E_NOSIGNATURE -> NotSigned liefern
            string builtExe = Path.Combine(AppContext.BaseDirectory, "QuizEngine.exe");
            if (OperatingSystem.IsWindows() && File.Exists(builtExe))
            {
                var builtResult = AuthenticodeVerifier.VerifyFile(builtExe);
                Assert.Equal(AuthenticodeStatus.NotSigned, builtResult.Status);
                Assert.Equal(0x800B0100u, builtResult.NativeErrorCode);
            }

            string cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            if (OperatingSystem.IsWindows() && File.Exists(cmdExe))
            {
                var sysResult = AuthenticodeVerifier.VerifyFile(cmdExe);
                Assert.True(
                    sysResult.Status is AuthenticodeStatus.TrustedSigned or AuthenticodeStatus.NotSigned,
                    $"Unerwarteter Authenticode-Status für Windows-Systemdatei: {sysResult.Status} ({sysResult.Summary})");
                if (sysResult.Status == AuthenticodeStatus.TrustedSigned)
                {
                    Assert.False(string.IsNullOrWhiteSpace(sysResult.Subject));
                    Assert.False(string.IsNullOrWhiteSpace(sysResult.Thumbprint));
                }
            }
        }

        [Fact]
        public void AuthenticodeVerifier_EvaluateUpdatePolicy_EnforcesAntiTamperAndAntiDowngrade()
        {
            var unsigned = new AuthenticodeVerificationResult(AuthenticodeStatus.NotSigned, string.Empty, string.Empty, 0x800B0100, "Unsigned");
            var signedPanZu = new AuthenticodeVerificationResult(AuthenticodeStatus.TrustedSigned, "CN=PanZuSama", "AAA111", 0, "Signed");
            var signedPanZuRenewed = new AuthenticodeVerificationResult(AuthenticodeStatus.TrustedSigned, "CN=PanZuSama", "BBB222", 0, "Signed Renewed");
            var signedOther = new AuthenticodeVerificationResult(AuthenticodeStatus.TrustedSigned, "CN=EvilCorp", "CCC333", 0, "Other");
            var tampered = new AuthenticodeVerificationResult(AuthenticodeStatus.InvalidOrTampered, "CN=PanZuSama", "AAA111", 0x80096010, "Bad digest");
            var untrusted = new AuthenticodeVerificationResult(AuthenticodeStatus.UntrustedPublisher, "CN=SelfSigned", "DDD444", 0x800B0109, "Untrusted root");

            Assert.True(AuthenticodeVerifier.EvaluateUpdatePolicy(unsigned, unsigned).IsAllowed);
            Assert.True(AuthenticodeVerifier.EvaluateUpdatePolicy(unsigned, signedPanZu).IsAllowed);
            Assert.True(AuthenticodeVerifier.EvaluateUpdatePolicy(signedPanZu, signedPanZu).IsAllowed);
            Assert.True(AuthenticodeVerifier.EvaluateUpdatePolicy(signedPanZu, signedPanZuRenewed).IsAllowed);

            // Anti-Downgrade: Signierte Installation lehnt unsigniertes oder fremd-signiertes Update ab
            Assert.False(AuthenticodeVerifier.EvaluateUpdatePolicy(signedPanZu, unsigned).IsAllowed);
            Assert.False(AuthenticodeVerifier.EvaluateUpdatePolicy(signedPanZu, signedOther).IsAllowed);

            // Manipulierte oder nicht vertrauenswürdige Signaturen werden immer blockiert
            Assert.False(AuthenticodeVerifier.EvaluateUpdatePolicy(unsigned, tampered).IsAllowed);
            Assert.False(AuthenticodeVerifier.EvaluateUpdatePolicy(signedPanZu, tampered).IsAllowed);
            Assert.False(AuthenticodeVerifier.EvaluateUpdatePolicy(unsigned, untrusted).IsAllowed);
        }

        [Fact]
        public async Task UpdateService_DownloadUpdateAsync_BlocksTamperedAuthenticodeEvenWhenSha256Matches()
        {
            byte[] payload = new byte[2048];
            payload[0] = (byte)'M';
            payload[1] = (byte)'Z';
            string sha256 = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

            using var handler = new StubHttpMessageHandler(req =>
            {
                string url = req.RequestUri?.ToString() ?? string.Empty;
                if (url.EndsWith("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent($"{sha256}  QuizEngine-Setup.exe", Encoding.UTF8, "text/plain")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                };
            });

            var svc = new UpdateService(
                customHandler: handler,
                velopackClient: null,
                authenticodeVerifier: _ => new AuthenticodeVerificationResult(
                    AuthenticodeStatus.InvalidOrTampered,
                    "CN=Tampered",
                    "BAD",
                    0x80096010,
                    "Manipulierte Signatur"))
            {
                MinimumDownloadBytes = 1024
            };

            var release = new UpdateReleaseInfo
            {
                Version = new Version(3, 2, 0, 0),
                TagName = "v3.2.0",
                InstallerFileName = "QuizEngine-Setup.exe",
                InstallerDownloadUrl = "https://example.invalid/QuizEngine-Setup.exe",
                InstallerSizeBytes = payload.Length,
                ChecksumsDownloadUrl = "https://example.invalid/SHA256SUMS.txt"
            };

            var (ok, prepared, err) = await svc.DownloadUpdateAsync(release);
            Assert.False(ok);
            Assert.Null(prepared);
            Assert.Contains("Authenticode", err, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task UpdateService_VelopackDeltaMode_ChecksDownloadsAndAppliesDeltaUpdateEndToEnd()
        {
            var fakeClient = new FakeVelopackClient
            {
                IsInstalled = true,
                CurrentVersion = new Version(3, 1, 0, 0),
                SnapshotToReturn = new VelopackUpdateSnapshot
                {
                    TargetVersion = new Version(3, 2, 0, 0),
                    IsDeltaUpdate = true,
                    DeltaPackageCount = 1,
                    DownloadSizeBytes = 3_670_016, // ~3.5 MB Delta statt ~65 MB Full
                    FullSizeBytes = 68_000_000,
                    ReleaseNotesMarkdown = "Delta-Test-Notes",
                    NativeUpdateInfo = new object()
                }
            };

            IUpdateService svc = new UpdateService(customHandler: null, velopackClient: fakeClient);
            Assert.True(svc.IsDeltaUpdateSupported);
            Assert.True(svc.IsInstalledViaSetup);

            var check = await svc.CheckForUpdatesAsync();
            Assert.Equal(UpdateCheckStatus.UpdateAvailable, check.Status);
            Assert.NotNull(check.LatestRelease);
            Assert.True(check.LatestRelease!.IsVelopackDelta);
            Assert.Equal(1, check.LatestRelease.VelopackDeltaCount);
            Assert.Contains("Delta-Patch", check.Message, StringComparison.OrdinalIgnoreCase);

            // UI-Badge im UpdateViewModel prüfen
            var vm = new UpdateViewModel(
                svc,
                new SilentDialogService(),
                new UserSettingsService(),
                new UserAppSettings(),
                _ => { },
                (_, _, _) => { },
                () => true,
                () => { },
                () => { },
                CancellationToken.None,
                ImmediateUiDispatcher.Instance);
            vm.ApplySimulatedAvailableUpdateForTesting(check.LatestRelease);
            Assert.Contains("Delta", vm.AvailableUpdateVersionLabel, StringComparison.OrdinalIgnoreCase);

            List<double> reported = [];
            var progress = new Progress<double>(p => reported.Add(p));
            var (dlOk, prepared, dlErr) = await svc.DownloadUpdateAsync(check.LatestRelease, progress);
            Assert.True(dlOk, dlErr);
            Assert.NotNull(prepared);
            Assert.True(prepared!.IsVelopackUpdate);
            Assert.True(fakeClient.DownloadCalled);

            Assert.True(svc.LaunchPreparedUpdate(prepared, out string launchErr), launchErr);
            Assert.True(fakeClient.ApplyCalled);
        }

        [Fact]
        public void UpdateService_ParseLatestReleaseJson_PrefersClassicInnoSetupOverVelopackWinSetup()
        {
            const string json = """
            {
              "tag_name": "v3.2.0",
              "name": "QuizEngine v3.2.0",
              "body": "Mit Velopack & Code-Signing",
              "html_url": "https://github.com/PanZuSama/QuizEngine/releases/tag/v3.2.0",
              "assets": [
                { "name": "QuizEngine-win-Setup.exe", "browser_download_url": "https://dl/QuizEngine-win-Setup.exe", "size": 65000000 },
                { "name": "QuizEngine-Setup.exe", "browser_download_url": "https://dl/QuizEngine-Setup.exe", "size": 72000000 },
                { "name": "QuizEngine.exe", "browser_download_url": "https://dl/QuizEngine.exe", "size": 68000000 },
                { "name": "QuizEngine-3.2.0-delta.nupkg", "browser_download_url": "https://dl/delta.nupkg", "size": 3200000 },
                { "name": "releases.win.json", "browser_download_url": "https://dl/releases.win.json", "size": 1200 },
                { "name": "SHA256SUMS.txt", "browser_download_url": "https://dl/SHA256SUMS.txt", "size": 450 }
              ]
            }
            """;

            var info = UpdateService.ParseLatestReleaseJson(json);
            Assert.NotNull(info);
            Assert.Equal("QuizEngine-Setup.exe", info!.InstallerFileName);
            Assert.Equal("QuizEngine.exe", info.PortableFileName);
            Assert.Equal("https://dl/SHA256SUMS.txt", info.ChecksumsDownloadUrl);
        }

        [Fact]
        public void BlurEffect_AllXamlUsages_UsePerformanceBoxKernel()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            string appDir = Path.Combine(repoRoot, "QuizEngine");
            Assert.True(Directory.Exists(appDir), $"App-Verzeichnis nicht gefunden: {appDir}");

            var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                .ToList();

            int blurCount = 0;
            foreach (string file in xamlFiles)
            {
                foreach (string line in File.ReadLines(file))
                {
                    if (line.Contains("<BlurEffect", StringComparison.Ordinal) && !line.Contains("<BlurEffect.", StringComparison.Ordinal))
                    {
                        blurCount++;
                        Assert.Contains("KernelType=\"Box\"", line, StringComparison.Ordinal);
                        Assert.Contains("RenderingBias=\"Performance\"", line, StringComparison.Ordinal);
                    }
                }
            }

            Assert.True(blurCount >= 3, $"Erwartet mindestens 3 optimierte BlurEffect-Stellen, gefunden: {blurCount}");
        }
    }
}
