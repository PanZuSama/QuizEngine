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
using QuizEngine.Models;
using QuizEngine.ViewModels;

namespace QuizEngine.Views.Controls
{
    public partial class BoardStageView : UserControl
    {
        private const string CategoryDragFormat = "QuizEngine.CategoryDrag";
        private const string TileDragFormat = "QuizEngine.TileDrag";

        private MainHostViewModel? _boundVm;
        private bool _wasLiveDockVisible;
        private Point _categoryDragStartPoint;
        private QuizCategory? _draggedCategory;

        private Point _tileDragStartPoint;
        private QuestionTile? _draggedTile;
        private bool _tileDragInProgress;

        public BoardStageView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_boundVm != null) _boundVm.Live.PropertyChanged -= OnLiveVmPropertyChanged;
            _boundVm = DataContext as MainHostViewModel;
            if (_boundVm != null) _boundVm.Live.PropertyChanged += OnLiveVmPropertyChanged;
        }

        private void OnLiveVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LiveShowViewModel.IsLiveActionDockVisible))
            {
                bool isVisible = _boundVm?.Live.IsLiveActionDockVisible == true;
                bool justOpened = isVisible && !_wasLiveDockVisible;
                _wasLiveDockVisible = isVisible;

                if (justOpened)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                        var dur = TimeSpan.FromMilliseconds(220);
                        LiveActionDockHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur));
                        LiveActionDockTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(28, 0, dur) { EasingFunction = ease });
                    });
                }
            }
        }

        // ===== KACHEL-KLICK, DATEI-DROP & KACHEL-TAUSCH PER DRAG & DROP =====
        private void Tile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _tileDragStartPoint = e.GetPosition(null);
            _draggedTile = (sender as FrameworkElement)?.DataContext as QuestionTile;
            _tileDragInProgress = false;
        }

        private void Tile_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _draggedTile == null) return;
            if (DataContext is not MainHostViewModel vm || !vm.IsEditorMode) return;

            Point current = e.GetPosition(null);
            if (Math.Abs(current.X - _tileDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - _tileDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            var tileToSwap = _draggedTile;
            _draggedTile = null;
            _tileDragInProgress = true;

            if (sender is DependencyObject dragSource)
            {
                var data = new DataObject(TileDragFormat, tileToSwap);
                DragDrop.DoDragDrop(dragSource, data, DragDropEffects.Move);
            }
            _tileDragInProgress = false;
        }

        private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _draggedTile = null;
            if (_tileDragInProgress) return;

            if (DataContext is MainHostViewModel vm &&
                sender is FrameworkElement fe &&
                fe.DataContext is QuestionTile tile)
            {
                vm.TileClickCommand.Execute(tile);
            }
        }

        private void Tile_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(TileDragFormat))
            {
                e.Effects = DragDropEffects.Move;
                if (sender is Border b) b.Opacity = 0.72;
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (sender is Border b) b.Opacity = 0.78;
                e.Handled = true;
            }
        }

        private void Tile_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border b) b.Opacity = 1.0;
        }

        private void Tile_Drop(object sender, DragEventArgs e)
        {
            if (sender is Border b) b.Opacity = 1.0;

            if (DataContext is not MainHostViewModel vm ||
                sender is not FrameworkElement fe ||
                fe.DataContext is not QuestionTile targetTile)
            {
                return;
            }

            if (e.Data.GetDataPresent(TileDragFormat) &&
                e.Data.GetData(TileDragFormat) is QuestionTile sourceTile)
            {
                vm.BoardEditor.SwapTiles(sourceTile, targetTile);
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                {
                    vm.BoardEditor.AssignAudioFileToTile(targetTile, files[0]);
                }
                e.Handled = true;
            }
        }

        // ===== KATEGORIE DRAG & DROP =====
        private void CategoryDragHandle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _categoryDragStartPoint = e.GetPosition(null);
            _draggedCategory = (sender as FrameworkElement)?.DataContext as QuizCategory;
        }

        private void CategoryDragHandle_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _draggedCategory == null) return;
            if (DataContext is not MainHostViewModel vm || !vm.BoardEditor.CanMoveCategories) return;

            Point currentPos = e.GetPosition(null);
            if (Math.Abs(currentPos.X - _categoryDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(currentPos.Y - _categoryDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            var categoryToMove = _draggedCategory;
            _draggedCategory = null;

            if (sender is DependencyObject dragSource)
            {
                var data = new DataObject(CategoryDragFormat, categoryToMove);
                DragDrop.DoDragDrop(dragSource, data, DragDropEffects.Move);
            }
        }

        private void CategoryColumn_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(CategoryDragFormat))
            {
                e.Effects = DragDropEffects.Move;
                if (sender is Border colBorder) colBorder.Opacity = 0.72;
                e.Handled = true;
            }
        }

        private void CategoryColumn_DragLeave(object sender, DragEventArgs e)
        {
            if (sender is Border colBorder) colBorder.Opacity = 1.0;
        }

        private void CategoryColumn_Drop(object sender, DragEventArgs e)
        {
            if (sender is Border colBorder) colBorder.Opacity = 1.0;

            if (e.Data.GetDataPresent(CategoryDragFormat) &&
                DataContext is MainHostViewModel vm &&
                sender is FrameworkElement fe &&
                fe.DataContext is QuizCategory targetCategory &&
                e.Data.GetData(CategoryDragFormat) is QuizCategory sourceCategory)
            {
                vm.BoardEditor.MoveCategory(sourceCategory, targetCategory);
                e.Handled = true;
            }
        }
    }
}
