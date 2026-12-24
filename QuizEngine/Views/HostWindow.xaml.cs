// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QuizEngine.Helpers;
using QuizEngine.ViewModels;

namespace QuizEngine.Views
{
    public partial class HostWindow : Window
    {
        private MainHostViewModel? _boundVm;
        private bool _hasAppliedPlacement;

        public HostWindow()
        {
            InitializeComponent();
            WindowThemeHelper.EnableDarkTitleBar(this);
            Closing += Window_Closing;
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_boundVm != null)
            {
                _boundVm.OverlayDrawerChanged -= OnOverlayDrawerChanged;
            }

            _boundVm = DataContext as MainHostViewModel;
            if (_boundVm != null)
            {
                _boundVm.OverlayDrawerChanged += OnOverlayDrawerChanged;
                if (!_hasAppliedPlacement)
                {
                    _hasAppliedPlacement = true;
                    WindowPlacementHelper.ApplyPlacement(this, _boundVm.GetHostWindowPlacement());
                }
            }
        }

        private void OnOverlayDrawerChanged(StudioOverlayDrawer drawer)
        {
            if (drawer == StudioOverlayDrawer.None) return;

            Dispatcher.BeginInvoke(() =>
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var dur = TimeSpan.FromMilliseconds(220);

                DrawerBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)));

                switch (drawer)
                {
                    case StudioOverlayDrawer.FileMenu:
                        FileMenuDrawerTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(340, 0, dur) { EasingFunction = ease });
                        break;
                    case StudioOverlayDrawer.BoardSetup:
                        BoardSetupDrawerTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-430, 0, dur) { EasingFunction = ease });
                        break;
                    case StudioOverlayDrawer.AudioShow:
                        AudioShowDrawerTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(415, 0, dur) { EasingFunction = ease });
                        break;
                    case StudioOverlayDrawer.ShortcutsHelp:
                        ShortcutsDrawerTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22, 0, dur) { EasingFunction = ease });
                        break;
                    case StudioOverlayDrawer.QuizCheck:
                        QuizCheckDrawerTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(430, 0, dur) { EasingFunction = ease });
                        break;
                    case StudioOverlayDrawer.CommandPalette:
                        CommandPaletteTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-18, 0, dur) { EasingFunction = ease });
                        CommandPaletteSearchBox.Focus();
                        CommandPaletteSearchBox.SelectAll();
                        break;
                }
            });
        }

        private void CommandPaletteList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is MainHostViewModel vm && CommandPaletteList.SelectedItem is CommandPaletteItem item)
            {
                vm.CommandPalette.ExecuteItem(item);
            }
        }

        private void DrawerBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is MainHostViewModel vm)
            {
                vm.CloseDrawersCommand.Execute(null);
            }
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (DataContext is MainHostViewModel vm)
            {
                if (!vm.ConfirmCanDiscardChanges())
                {
                    e.Cancel = true;
                    return;
                }

                vm.SaveHostWindowPlacement(WindowPlacementHelper.CapturePlacement(this));
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not MainHostViewModel vm) return;

            bool isCtrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            bool isAlt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

            // U9: Globale UI-Skalierung per Strg++ / Strg+- / Strg+0
            if (isCtrl && e.Key is Key.OemPlus or Key.Add)
            {
                vm.Shell.StepUiScale(+1);
                e.Handled = true;
                return;
            }
            if (isCtrl && e.Key is Key.OemMinus or Key.Subtract)
            {
                vm.Shell.StepUiScale(-1);
                e.Handled = true;
                return;
            }
            if (isCtrl && e.Key is Key.D0 or Key.NumPad0)
            {
                vm.Shell.ResetUiScale();
                e.Handled = true;
                return;
            }

            // Strg+K öffnet/schließt jederzeit die Befehlspalette (auch aus TextBoxen heraus!)
            if (isCtrl && e.Key == Key.K)
            {
                if (vm.IsCommandPaletteOpen) vm.CloseDrawersCommand.Execute(null);
                else vm.OpenCommandPaletteCommand.Execute(null);
                e.Handled = true;
                return;
            }

            // Tastatur-Navigation innerhalb der offenen Befehlspalette
            if (vm.IsCommandPaletteOpen)
            {
                if (e.Key == Key.Down)
                {
                    vm.CommandPalette.MoveSelection(+1);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Up)
                {
                    vm.CommandPalette.MoveSelection(-1);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Enter)
                {
                    vm.CommandPalette.ExecuteSelected();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Escape)
                {
                    vm.CloseDrawersCommand.Execute(null);
                    e.Handled = true;
                    return;
                }
            }

            // F1 öffnet/schließt jederzeit den Shortcut-Spickzettel
            if (e.Key == Key.F1)
            {
                vm.OpenDrawerCommand.Execute("ShortcutsHelp");
                e.Handled = true;
                return;
            }

            // Alt+← / Alt+→ wechselt im Editor blitzschnell zur vorherigen/nächsten Kachel (auch aus TextBoxen heraus!)
            if (isAlt && vm.IsStageBoard && vm.IsEditorMode && !vm.IsAnyOverlayDrawerOpen)
            {
                Key actual = e.Key == Key.System ? e.SystemKey : e.Key;
                if (actual == Key.Left)
                {
                    vm.BoardEditor.NavigateSelectedTile(-1);
                    e.Handled = true;
                    return;
                }
                if (actual == Key.Right)
                {
                    vm.BoardEditor.NavigateSelectedTile(+1);
                    e.Handled = true;
                    return;
                }
            }

            // Escape schließt zuerst offene Drawers (funktioniert in allen Ebenen!)
            if (e.Key == Key.Escape && vm.IsAnyOverlayDrawerOpen)
            {
                vm.CloseDrawersCommand.Execute(null);
                e.Handled = true;
                return;
            }

            // Strg+Umschalt+S = Speichern unter / Strg+S = Speichern (global)
            if (isCtrl && e.Key == Key.S)
            {
                if (isShift)
                {
                    if (vm.FileIo.SaveQuizAsCommand.CanExecute(null)) vm.FileIo.SaveQuizAsCommand.Execute(null);
                }
                else
                {
                    if (vm.FileIo.SaveQuizCommand.CanExecute(null)) vm.FileIo.SaveQuizCommand.Execute(null);
                }
                e.Handled = true;
                return;
            }

            // Übrige Regie-Shortcuts ignorieren bei Texteingabe, offenem Drawer oder Ebene 1/2
            if (Keyboard.FocusedElement is TextBox or PasswordBox) return;
            if (vm.IsAnyOverlayDrawerOpen || !vm.IsStageBoard) return;

            // Lokale Team-Tastatur-Buzzer (z. B. Q / P / C / M) bei freigegebenem Buzzer
            if (!isCtrl && !isShift && vm.Live.HandleKeyboardBuzzer(e.Key))
            {
                e.Handled = true;
                return;
            }

            if (isCtrl && e.Key == Key.Z)
            {
                if (isShift)
                {
                    if (vm.BoardEditor.RedoCommand.CanExecute(null)) vm.BoardEditor.RedoCommand.Execute(null);
                }
                else
                {
                    if (vm.UndoCommand.CanExecute(null)) vm.UndoCommand.Execute(null);
                }
                e.Handled = true;
            }
            else if (isCtrl && e.Key == Key.Y)
            {
                if (vm.BoardEditor.RedoCommand.CanExecute(null)) vm.BoardEditor.RedoCommand.Execute(null);
                e.Handled = true;
            }
            else if (isCtrl && e.Key == Key.O)
            {
                if (vm.FileIo.LoadQuizCommand.CanExecute(null)) vm.FileIo.LoadQuizCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Space && vm.Live.ShowLiveMediaPlayer)
            {
                vm.Live.PlayPauseAudioCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.R && vm.Live.ShowLiveMediaPlayer)
            {
                if (vm.Live.ReplayAudioCommand.CanExecute(null)) vm.Live.ReplayAudioCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.T && vm.Live.IsQuestionPhase)
            {
                if (vm.Live.ToggleAnswerTimerCommand.CanExecute(null)) vm.Live.ToggleAnswerTimerCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.H && vm.Live.ShowLiveImageHintControls)
            {
                if (vm.Live.LiveReduceImageBlurCommand.CanExecute(null)) vm.Live.LiveReduceImageBlurCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Z && !isCtrl && vm.Live.ShowLiveImageHintControls)
            {
                if (vm.Live.LiveZoomOutImageCommand.CanExecute(null)) vm.Live.LiveZoomOutImageCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key is Key.D1 or Key.NumPad1)
            {
                if (vm.Live.AnswerCorrectCommand.CanExecute(null)) vm.Live.AnswerCorrectCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key is Key.D2 or Key.NumPad2)
            {
                if (vm.Live.AnswerWrongCommand.CanExecute(null)) vm.Live.AnswerWrongCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && vm.Live.IsRevealPhase)
            {
                if (vm.Live.ReturnToBoardCommand.CanExecute(null)) vm.Live.ReturnToBoardCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (vm.Live.CancelQuestionCommand.CanExecute(null)) vm.Live.CancelQuestionCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
