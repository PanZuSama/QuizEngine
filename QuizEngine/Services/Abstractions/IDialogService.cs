// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Diagnostics;
using System.Windows;
using QuizEngine.Views;

namespace QuizEngine.Services.Abstractions
{
    // W3: UI-/Shell-Abstraktion, damit ViewModels ohne Application.Current oder StudioDialogWindow.Show unit-testbar sind
    public interface IDialogService
    {
        bool HasInteractiveWindow { get; }
        MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information);
        bool TryOpenUrl(string url, out string errorMessage);
        bool TryCopyToClipboard(string text, out string errorMessage);
        void ShutdownApplication();
    }

    public sealed class WpfDialogService : IDialogService
    {
        public bool HasInteractiveWindow => Application.Current?.MainWindow != null;

        public MessageBoxResult ShowMessage(
            string message,
            string title,
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage icon = MessageBoxImage.Information)
        {
            return StudioDialogWindow.Show(message, title, buttons, icon);
        }

        public bool TryOpenUrl(string url, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Warn("WpfDialogService", $"URL '{url}' konnte nicht geöffnet werden.", ex);
                return false;
            }
        }

        public bool TryCopyToClipboard(string text, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Warn("WpfDialogService", "Text konnte nicht in die Zwischenablage kopiert werden.", ex);
                return false;
            }
        }

        public void ShutdownApplication()
        {
            Application.Current?.Shutdown();
        }
    }
}
