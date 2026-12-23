// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows;
using QuizEngine.Services;

namespace QuizEngine.Helpers
{
    // U10: Speichert & stellt Fensterposition, Größe & Maximiert-Status multi-monitor-sicher wieder her
    public static class WindowPlacementHelper
    {
        public static bool IsPlacementVisibleOnScreen(WindowPlacementSettings? placement, Rect virtualScreen)
        {
            if (placement == null || !placement.IsValid) return false;
            if (virtualScreen.Width <= 0 || virtualScreen.Height <= 0) return false;

            double w = Math.Max(320, placement.Width);
            double h = Math.Max(240, placement.Height);
            var winRect = new Rect(placement.Left, placement.Top, w, h);
            var intersection = Rect.Intersect(winRect, virtualScreen);

            if (intersection.IsEmpty) return false;
            // Mindestens 140×80 px (inkl. Titelleiste) müssen auf einem aktiven Monitor sichtbar sein
            bool topBarReachable = placement.Top >= virtualScreen.Top - 20 &&
                                   placement.Top <= virtualScreen.Bottom - 60;
            return intersection.Width >= 140 && intersection.Height >= 80 && topBarReachable;
        }

        public static bool ApplyPlacement(Window window, WindowPlacementSettings? placement)
        {
            if (window == null || placement == null) return false;

            var virtualScreen = new Rect(
                SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth,
                SystemParameters.VirtualScreenHeight);

            if (!IsPlacementVisibleOnScreen(placement, virtualScreen))
                return false;

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Width = Math.Clamp(placement.Width, Math.Max(320, window.MinWidth), Math.Max(640, virtualScreen.Width));
            window.Height = Math.Clamp(placement.Height, Math.Max(240, window.MinHeight), Math.Max(480, virtualScreen.Height));
            window.Left = placement.Left;
            window.Top = placement.Top;

            if (placement.IsMaximized)
            {
                window.Loaded += OnLoadedMaximizeOnce;
            }
            return true;
        }

        private static void OnLoadedMaximizeOnce(object sender, RoutedEventArgs e)
        {
            if (sender is Window w)
            {
                w.Loaded -= OnLoadedMaximizeOnce;
                w.WindowState = WindowState.Maximized;
            }
        }

        public static WindowPlacementSettings? CapturePlacement(Window window)
        {
            if (window == null) return null;

            bool isMax = window.WindowState == WindowState.Maximized;
            Rect bounds = window.WindowState == WindowState.Normal
                ? new Rect(window.Left, window.Top, window.Width, window.Height)
                : window.RestoreBounds;

            if (bounds.IsEmpty || double.IsNaN(bounds.Left) || double.IsNaN(bounds.Top) || bounds.Width < 320 || bounds.Height < 240)
                return null;

            return new WindowPlacementSettings
            {
                Left = Math.Round(bounds.Left),
                Top = Math.Round(bounds.Top),
                Width = Math.Round(bounds.Width),
                Height = Math.Round(bounds.Height),
                IsMaximized = isMax
            };
        }
    }
}
