// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace QuizEngine.Services.Abstractions
{
    public sealed class VelopackUpdateSnapshot
    {
        public Version TargetVersion { get; init; } = new(0, 0, 0, 0);
        public bool IsDeltaUpdate { get; init; }
        public int DeltaPackageCount { get; init; }
        public long DownloadSizeBytes { get; init; }
        public long FullSizeBytes { get; init; }
        public string ReleaseNotesMarkdown { get; init; } = string.Empty;
        internal object? NativeUpdateInfo { get; init; }
    }

    // K13 / L9: Testbare Abstraktion für Velopack-Delta-Updates (GithubSource + binäre Zstd-Delta-Patches)
    public interface IVelopackUpdateClient
    {
        bool IsInstalled { get; }
        Version? CurrentVersion { get; }
        Task<VelopackUpdateSnapshot?> CheckForUpdatesAsync(CancellationToken ct = default);
        Task DownloadUpdatesAsync(VelopackUpdateSnapshot snapshot, IProgress<double>? progress = null, CancellationToken ct = default);
        void ApplyUpdatesAndRestart(VelopackUpdateSnapshot snapshot);
    }

    public sealed class VelopackUpdateClient : IVelopackUpdateClient
    {
        private readonly string _repositoryUrl;
        private readonly Lazy<UpdateManager?> _manager;

        public VelopackUpdateClient(string repositoryUrl = "https://github.com/PanZuSama/QuizEngine")
        {
            _repositoryUrl = repositoryUrl;
            _manager = new Lazy<UpdateManager?>(CreateManagerSafe);
        }

        private UpdateManager? CreateManagerSafe()
        {
            try
            {
                var source = new GithubSource(_repositoryUrl, accessToken: null, prerelease: false);
                return new UpdateManager(source);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Velopack", "UpdateManager konnte nicht initialisiert werden – Fallback auf GitHub-Updater.", ex);
                return null;
            }
        }

        public bool IsInstalled
        {
            get
            {
                try { return _manager.Value?.IsInstalled == true; }
                catch (Exception ex)
                {
                    AppLog.Warn("Velopack", "IsInstalled-Prüfung fehlgeschlagen.", ex);
                    return false;
                }
            }
        }

        public Version? CurrentVersion
        {
            get
            {
                try
                {
                    var semVer = _manager.Value?.CurrentVersion;
                    if (semVer == null) return null;
                    return UpdateService.TryParseVersionTag(semVer.ToString(), out var parsed) ? parsed : null;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Velopack", "CurrentVersion konnte nicht ermittelt werden.", ex);
                    return null;
                }
            }
        }

        public async Task<VelopackUpdateSnapshot?> CheckForUpdatesAsync(CancellationToken ct = default)
        {
            var mgr = _manager.Value;
            if (mgr == null || !mgr.IsInstalled) return null;

            ct.ThrowIfCancellationRequested();
            UpdateInfo? info = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info?.TargetFullRelease == null) return null;

            string verText = info.TargetFullRelease.Version?.ToString() ?? string.Empty;
            if (!UpdateService.TryParseVersionTag(verText, out var parsedVersion)) return null;

            var deltas = info.DeltasToTarget ?? [];
            bool isDelta = !info.IsDowngrade && deltas.Length > 0;
            long deltaBytes = isDelta ? deltas.Sum(d => Math.Max(0L, d.Size)) : 0L;
            long fullBytes = Math.Max(0L, info.TargetFullRelease.Size);
            long effectiveDownloadBytes = isDelta && deltaBytes > 0 && (fullBytes == 0 || deltaBytes < fullBytes)
                ? deltaBytes
                : fullBytes;

            return new VelopackUpdateSnapshot
            {
                TargetVersion = parsedVersion,
                IsDeltaUpdate = isDelta && deltaBytes > 0 && (fullBytes == 0 || deltaBytes < fullBytes),
                DeltaPackageCount = deltas.Length,
                DownloadSizeBytes = effectiveDownloadBytes,
                FullSizeBytes = fullBytes,
                ReleaseNotesMarkdown = info.TargetFullRelease.NotesMarkdown ?? string.Empty,
                NativeUpdateInfo = info
            };
        }

        public async Task DownloadUpdatesAsync(
            VelopackUpdateSnapshot snapshot,
            IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            var mgr = _manager.Value ?? throw new InvalidOperationException("Velopack UpdateManager ist nicht verfügbar.");
            if (snapshot.NativeUpdateInfo is not UpdateInfo info)
                throw new InvalidOperationException("Ungültiger Velopack-Update-Snapshot.");

            await mgr.DownloadUpdatesAsync(
                info,
                pct => progress?.Report(Math.Clamp(pct / 100.0, 0.0, 1.0)),
                ct).ConfigureAwait(false);
        }

        public void ApplyUpdatesAndRestart(VelopackUpdateSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            var mgr = _manager.Value ?? throw new InvalidOperationException("Velopack UpdateManager ist nicht verfügbar.");
            if (snapshot.NativeUpdateInfo is not UpdateInfo info)
                throw new InvalidOperationException("Ungültiger Velopack-Update-Snapshot.");

            mgr.ApplyUpdatesAndRestart(info.TargetFullRelease);
        }
    }
}
