// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using QuizEngine.Helpers;

namespace QuizEngine.Views
{
    public partial class StudioDialogWindow : Window
    {
        public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;
        private readonly MessageBoxButton _buttons;

        internal StudioDialogWindow(string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
        {
            InitializeComponent();
            WindowThemeHelper.EnableDarkTitleBar(this);

            _buttons = buttons;
            Title = title;
            HeaderTitleText.Text = title;
            MessageBodyText.Text = message;

            ApplyIconTheme(icon);
            ApplyButtons(buttons);
        }

        public static MessageBoxResult Show(
            string message,
            string title = "QuizEngine",
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage icon = MessageBoxImage.Information,
            Window? owner = null)
        {
            if (Application.Current == null)
                return buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.No;

            if (!Application.Current.Dispatcher.CheckAccess())
            {
                return Application.Current.Dispatcher.Invoke(() => Show(message, title, buttons, icon, owner));
            }

            var dlg = new StudioDialogWindow(message, title, buttons, icon);

            Window? resolvedOwner = owner;
            if (resolvedOwner == null)
            {
                foreach (Window w in Application.Current.Windows)
                {
                    if (w.IsActive && w.IsLoaded) { resolvedOwner = w; break; }
                }
                if (resolvedOwner == null && Application.Current.MainWindow is { IsLoaded: true } mw)
                {
                    resolvedOwner = mw;
                }
            }

            if (resolvedOwner != null && resolvedOwner != dlg)
            {
                dlg.Owner = resolvedOwner;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            dlg.ShowDialog();
            return dlg.Result;
        }

        private void ApplyIconTheme(MessageBoxImage icon)
        {
            (string glyph, Color accent, Color bg) = icon switch
            {
                MessageBoxImage.Warning => ("⚠", Color.FromRgb(245, 158, 11), Color.FromRgb(45, 31, 9)),
                MessageBoxImage.Error => ("✖", Color.FromRgb(244, 63, 94), Color.FromRgb(54, 16, 28)),
                MessageBoxImage.Question => ("?", Color.FromRgb(168, 85, 247), Color.FromRgb(37, 22, 62)),
                _ => ("✔", Color.FromRgb(56, 189, 248), Color.FromRgb(14, 38, 63))
            };

            IconGlyph.Text = glyph;
            var accentBrush = ColorPaletteHelper.FreezeBrush(accent);
            AccentStripe.Background = accentBrush;
            IconBadge.BorderBrush = accentBrush;
            IconBadge.Background = ColorPaletteHelper.FreezeBrush(bg);
            IconGlyph.Foreground = ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.EnsureReadableOnDark(accent));
        }

        private void ApplyButtons(MessageBoxButton buttons)
        {
            switch (buttons)
            {
                case MessageBoxButton.YesNo:
                    YesBtn.Visibility = Visibility.Visible;
                    NoBtn.Visibility = Visibility.Visible;
                    Result = MessageBoxResult.No;
                    break;

                case MessageBoxButton.YesNoCancel:
                    YesBtn.Visibility = Visibility.Visible;
                    NoBtn.Visibility = Visibility.Visible;
                    CancelBtn.Visibility = Visibility.Visible;
                    Result = MessageBoxResult.Cancel;
                    break;

                case MessageBoxButton.OKCancel:
                    OkBtn.Visibility = Visibility.Visible;
                    CancelBtn.Visibility = Visibility.Visible;
                    Result = MessageBoxResult.Cancel;
                    break;

                default:
                    OkBtn.Visibility = Visibility.Visible;
                    Result = MessageBoxResult.OK;
                    break;
            }
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e) { Result = MessageBoxResult.OK; Close(); }
        private void YesBtn_Click(object sender, RoutedEventArgs e) { Result = MessageBoxResult.Yes; Close(); }
        private void NoBtn_Click(object sender, RoutedEventArgs e) { Result = MessageBoxResult.No; Close(); }
        private void CancelBtn_Click(object sender, RoutedEventArgs e) { Result = MessageBoxResult.Cancel; Close(); }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Result = _buttons switch
                {
                    MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
                    MessageBoxButton.YesNo => MessageBoxResult.No,
                    _ => MessageBoxResult.OK
                };
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.Enter)
            {
                Result = _buttons is MessageBoxButton.YesNo or MessageBoxButton.YesNoCancel
                    ? MessageBoxResult.Yes
                    : MessageBoxResult.OK;
                e.Handled = true;
                Close();
            }
        }
    }
}
