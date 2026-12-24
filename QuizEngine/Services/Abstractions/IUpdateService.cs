// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading;
using System.Threading.Tasks;

namespace QuizEngine.Services.Abstractions
{
    public interface IUpdateService
    {
        Version CurrentAppVersion { get; }
        bool IsInstalledViaSetup { get; }
        bool IsDeltaUpdateSupported => false;
        Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default);
        Task<(bool Success, PreparedUpdate? Prepared, string ErrorMessage)> DownloadUpdateAsync(
            UpdateReleaseInfo release,
            IProgress<double>? progress = null,
            CancellationToken ct = default);
        bool LaunchPreparedUpdate(PreparedUpdate prepared, out string errorMessage);
    }
}
