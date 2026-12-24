// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using QuizEngine.Views;

namespace QuizEngine.Services.Abstractions
{
    public sealed class FileDialogOptions
    {
        public string Title { get; init; } = string.Empty;
        public string Filter { get; init; } = "Alle Dateien (*.*)|*.*";
        public string? InitialDirectory { get; init; }
        public string? DefaultExt { get; init; }
        public string? FileName { get; init; }
    }

    // W3: UI-/Shell-Abstraktion, damit ViewModels ohne Application.Current oder StudioDialogWindow.Show unit-testbar sind
    public interface IDialogService
    {
        bool HasInteractiveWindow { get; }
        MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.Information);
        string? ShowOpenFileDialog(FileDialogOptions options);
        string? ShowSaveFileDialog(FileDialogOptions options);
        bool TryOpenFolder(string folderPath, out string errorMessage);
        bool TryOpenUrl(string url, out string errorMessage);
        bool TryCopyToClipboard(string text, out string errorMessage);
        void ShutdownApplication();
    }

    public sealed class WpfDialogService : IDialogService
    {
        public bool HasInteractiveWindow
        {
            get
            {
                var app = Application.Current;
                if (app?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                    return false;
                if (!dispatcher.CheckAccess())
                    return false;
                return app.MainWindow != null;
            }
        }

        public MessageBoxResult ShowMessage(
            string message,
            string title,
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage icon = MessageBoxImage.Information)
        {
            return StudioDialogWindow.Show(message, title, buttons, icon);
        }

        public string? ShowOpenFileDialog(FileDialogOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var dlg = new OpenFileDialog
            {
                Title = options.Title,
                Filter = options.Filter
            };
            if (!string.IsNullOrWhiteSpace(options.InitialDirectory) && Directory.Exists(options.InitialDirectory))
                dlg.InitialDirectory = options.InitialDirectory;
            if (!string.IsNullOrWhiteSpace(options.DefaultExt))
                dlg.DefaultExt = options.DefaultExt;
            if (!string.IsNullOrWhiteSpace(options.FileName))
                dlg.FileName = options.FileName;

            return dlg.ShowDialog() == true ? dlg.FileName : null;
        }

        public string? ShowSaveFileDialog(FileDialogOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var dlg = new SaveFileDialog
            {
                Title = options.Title,
                Filter = options.Filter
            };
            if (!string.IsNullOrWhiteSpace(options.InitialDirectory) && Directory.Exists(options.InitialDirectory))
                dlg.InitialDirectory = options.InitialDirectory;
            if (!string.IsNullOrWhiteSpace(options.DefaultExt))
                dlg.DefaultExt = options.DefaultExt;
            if (!string.IsNullOrWhiteSpace(options.FileName))
                dlg.FileName = options.FileName;

            return dlg.ShowDialog() == true ? dlg.FileName : null;
        }

        public bool TryOpenFolder(string folderPath, out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                Directory.CreateDirectory(folderPath);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{folderPath}\"",
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                AppLog.Warn("WpfDialogService", $"Ordner '{folderPath}' konnte nicht geöffnet werden.", ex);
                return false;
            }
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
            var app = Application.Current;
            if (app?.Dispatcher is not { HasShutdownStarted: false, HasShutdownFinished: false } dispatcher)
                return;
            if (dispatcher.CheckAccess())
                app.Shutdown();
            else
                dispatcher.BeginInvoke(new Action(app.Shutdown));
        }
    }
}
