// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace QuizEngine.Services.Video
{
    public sealed record VideoBackendCapabilities(
        string Id,
        string DisplayName,
        bool SupportsCustomAudioOutputDevice,
        IReadOnlyList<string> SupportedExtensions,
        string Notes);

    // E8: Austauschbare Video-Backend-Schnittstelle (Standard: WPF MediaElement; bereit für künftige LibVLC-/MediaFoundation-Plugins)
    public interface IVideoPlaybackBackend : IDisposable
    {
        VideoBackendCapabilities Capabilities { get; }
        bool IsPlaying { get; }
        double PositionSeconds { get; }
        double DurationSeconds { get; }

        void Load(string filePath, double startSeconds, double endSeconds, double volume, bool muted, int outputDeviceNumber = -1);
        void Play();
        void Pause();
        void Stop();
        void Seek(double seconds);
        void SetVolume(double volume);
        void SetMuted(bool muted);
    }

    public static class VideoBackendRegistry
    {
        private static readonly object Sync = new();
        private static readonly List<VideoBackendCapabilities> Registered =
        [
            new VideoBackendCapabilities(
                Id: "wpf-mediaelement",
                DisplayName: "Windows MediaElement (Standard)",
                SupportsCustomAudioOutputDevice: false,
                SupportedExtensions: [".mp4", ".mov", ".wmv", ".m4v", ".avi"],
                Notes: "Eingebautes Windows-Videobackend (Video-Ton läuft über das Windows-Standardgerät)."),
            RoutedVideoAudioBackend.DefaultCapabilities
        ];

        public static string ActiveBackendId { get; private set; } = "wpf-mediaelement";

        public static IReadOnlyList<VideoBackendCapabilities> AvailableBackends
        {
            get { lock (Sync) return Registered.ToArray(); }
        }

        public static VideoBackendCapabilities ActiveBackend
        {
            get
            {
                lock (Sync)
                    return Registered.FirstOrDefault(b => b.Id.Equals(ActiveBackendId, StringComparison.OrdinalIgnoreCase))
                           ?? Registered[0];
            }
        }

        public static void RegisterBackend(VideoBackendCapabilities capabilities)
        {
            ArgumentNullException.ThrowIfNull(capabilities);
            lock (Sync)
            {
                Registered.RemoveAll(b => b.Id.Equals(capabilities.Id, StringComparison.OrdinalIgnoreCase));
                Registered.Add(capabilities);
            }
        }

        public static bool SelectBackend(string backendId)
        {
            lock (Sync)
            {
                var found = Registered.FirstOrDefault(b => b.Id.Equals(backendId, StringComparison.OrdinalIgnoreCase));
                if (found == null) return false;
                ActiveBackendId = found.Id;
                return true;
            }
        }
    }
}
