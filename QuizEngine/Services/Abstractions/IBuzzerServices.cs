// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading;
using System.Threading.Tasks;

namespace QuizEngine.Services.Abstractions
{
    public interface IBuzzerServer : IDisposable
    {
        bool IsRunning { get; }
        int Port { get; }
        string LocalhostUrl { get; }
        string LocalLanUrl { get; }
        int ConnectedPlayersCount { get; }

        event Action<int, string, long>? BuzzReceived;
        event Action<int>? ConnectedPlayersChanged;

        bool Start(int preferredPort, out string errorMessage);
        void Stop();
        void UpdateState(BuzzerPublicState state);
    }

    public interface IBuzzerTunnelService : IDisposable
    {
        bool IsRunning { get; }
        bool IsCloudflaredInstalled { get; }
        string PublicUrl { get; }
        string ProviderName { get; }
        string StatusText { get; }

        event Action<string>? PublicUrlReady;
        event Action<string>? StatusChanged;
        event Action? TunnelStopped;

        Task<(bool Success, string UrlOrError)> StartAsync(int localPort, CancellationToken externalCt = default);
        void Stop();
        Task<(bool Success, string Message)> DownloadCloudflaredToolAsync(IProgress<double>? progress = null, CancellationToken ct = default);
    }
}
