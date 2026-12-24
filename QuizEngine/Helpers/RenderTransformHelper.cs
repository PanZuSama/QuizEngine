// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Media;

namespace QuizEngine.Helpers
{
    // L5: Bindet ScaleTransform.ScaleY direkt über das FrameworkElement (vermeidet Freezable-InheritanceContext-Fehler
    // „WPF Data Error 2“ in DataTemplates bei gleichzeitiger Zero-Allocation-GPU-Skalierung).
    public static class RenderTransformHelper
    {
        public static readonly DependencyProperty ScaleYProperty = DependencyProperty.RegisterAttached(
            "ScaleY",
            typeof(double),
            typeof(RenderTransformHelper),
            new PropertyMetadata(1.0, OnScaleYChanged));

        public static double GetScaleY(DependencyObject obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            return (double)obj.GetValue(ScaleYProperty);
        }

        public static void SetScaleY(DependencyObject obj, double value)
        {
            ArgumentNullException.ThrowIfNull(obj);
            obj.SetValue(ScaleYProperty, value);
        }

        private static void OnScaleYChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element || e.NewValue is not double sy) return;
            if (element.RenderTransform is ScaleTransform existing && !existing.IsFrozen)
            {
                existing.ScaleY = sy;
            }
            else
            {
                element.RenderTransform = new ScaleTransform(1.0, sy);
            }
        }
    }
}
