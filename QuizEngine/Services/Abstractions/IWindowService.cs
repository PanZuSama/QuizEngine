// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows;
using QuizEngine.Helpers;
using QuizEngine.ViewModels;
using QuizEngine.Views;

namespace QuizEngine.Services.Abstractions
{
    public sealed record MediaTrimRequest(
        string FilePath,
        bool IsVideoFile,
        double InitialStartSeconds,
        double InitialEndSeconds,
        double InitialDurationFallback,
        bool IsRevealVideoMode,
        float InitialVolume,
        int OutputDeviceNumber,
        bool ShowQuestionVideoVisual = false);

    public sealed record MediaTrimResult(
        string FilePath,
        double StartSeconds,
        double EndSeconds,
        float Volume);

    // W3: Fenster-Abstraktion (StreamWindow & MediaTrimmerWindow) – kein direktes new Window / Application.Current in ViewModels
    public interface IWindowService : IDisposable
    {
        bool IsStreamWindowOpen { get; }
        event Action? StreamWindowStateChanged;
        bool OpenOrActivateStreamWindow(
            StreamViewModel streamVm,
            Func<WindowPlacementSettings?> getPlacement,
            Action<WindowPlacementSettings?> savePlacement);
        void CloseStreamWindow();
        MediaTrimResult? OpenMediaTrimmer(MediaTrimRequest request);
    }

    public sealed class WpfWindowService : IWindowService
    {
        private StreamWindow? _streamWindow;

        public bool IsStreamWindowOpen => _streamWindow != null && _streamWindow.IsLoaded;

        public event Action? StreamWindowStateChanged;

        public bool OpenOrActivateStreamWindow(
            StreamViewModel streamVm,
            Func<WindowPlacementSettings?> getPlacement,
            Action<WindowPlacementSettings?> savePlacement)
        {
            if (_streamWindow == null || !_streamWindow.IsLoaded)
            {
                _streamWindow = new StreamWindow { DataContext = streamVm };
                WindowPlacementHelper.ApplyPlacement(_streamWindow, getPlacement());
                _streamWindow.Closing += (_, _) =>
                {
                    if (_streamWindow != null && !streamVm.IsBorderlessFullscreen)
                    {
                        savePlacement(WindowPlacementHelper.CapturePlacement(_streamWindow));
                    }
                };
                _streamWindow.Closed += (_, _) =>
                {
                    _streamWindow = null;
                    StreamWindowStateChanged?.Invoke();
                };
                _streamWindow.Show();
                StreamWindowStateChanged?.Invoke();
                return true;
            }

            _streamWindow.Activate();
            return false;
        }

        public void CloseStreamWindow()
        {
            if (_streamWindow != null)
            {
                try { _streamWindow.Close(); }
                catch (Exception ex) { AppLog.Warn("WpfWindowService", $"StreamWindow.Close: {ex.Message}"); }
                _streamWindow = null;
            }
        }

        public MediaTrimResult? OpenMediaTrimmer(MediaTrimRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);

            using var trimmer = new MediaTrimmerWindow(
                request.FilePath,
                request.IsVideoFile,
                request.InitialStartSeconds,
                request.InitialEndSeconds,
                request.InitialDurationFallback,
                request.IsRevealVideoMode,
                request.InitialVolume,
                request.OutputDeviceNumber,
                request.ShowQuestionVideoVisual)
            {
                Owner = Application.Current?.MainWindow
            };

            return trimmer.ShowDialog() == true
                ? new MediaTrimResult(
                    trimmer.ResultFilePath,
                    trimmer.ResultStartSeconds,
                    trimmer.ResultEndSeconds,
                    trimmer.ResultVolume)
                : null;
        }

        public void Dispose()
        {
            CloseStreamWindow();
        }
    }
}
