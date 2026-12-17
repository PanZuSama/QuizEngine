// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using QuizEngine.Helpers;
using QuizEngine.Models;

namespace QuizEngine.Converters
{
    public class TileStateToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is TileState state
                ? state switch
                {
                    TileState.Open => ColorPaletteHelper.FreezeGradient(
                        Color.FromRgb(23, 52, 108),
                        Color.FromRgb(16, 31, 68)),
                    TileState.Active => ColorPaletteHelper.FreezeGradient(
                        Color.FromRgb(217, 119, 6),
                        Color.FromRgb(146, 64, 14)),
                    TileState.Played => ColorPaletteHelper.FreezeGradient(
                        Color.FromRgb(14, 20, 34),
                        Color.FromRgb(10, 14, 24)),
                    _ => ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.StudioDarkBase)
                }
                : ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.StudioDarkBase);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class TileStateToForegroundConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is TileState state
                ? state switch
                {
                    TileState.Played => ColorPaletteHelper.FreezeBrush(Color.FromRgb(71, 85, 105)),
                    TileState.Active => ColorPaletteHelper.FreezeBrush(Color.FromRgb(254, 249, 195)),
                    _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(248, 250, 252))
                }
                : ColorPaletteHelper.FreezeBrush(Color.FromRgb(248, 250, 252));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class TileStateColorToBrushConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var state = values.Length > 0 && values[0] is TileState s ? s : TileState.Open;
            var accent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);

            return state switch
            {
                TileState.Open => ColorPaletteHelper.FreezeGradient(
                    ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDarkBase, accent, 0.36),
                    ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDeepBase, accent, 0.15)),
                TileState.Active => ColorPaletteHelper.FreezeGradient(
                    Color.FromRgb(217, 119, 6),
                    Color.FromRgb(146, 64, 14)),
                TileState.Played => ColorPaletteHelper.FreezeGradient(
                    Color.FromRgb(13, 19, 33),
                    Color.FromRgb(9, 13, 24)),
                _ => ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.StudioDarkBase)
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class TileStateColorToBorderConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var state = values.Length > 0 && values[0] is TileState s ? s : TileState.Open;
            var accent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);

            return state switch
            {
                TileState.Open => ColorPaletteHelper.FreezeBrush(Color.FromArgb(175, accent.R, accent.G, accent.B)),
                TileState.Active => ColorPaletteHelper.FreezeBrush(Color.FromRgb(253, 224, 71)),
                TileState.Played => ColorPaletteHelper.FreezeBrush(Color.FromRgb(28, 38, 59)),
                _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(51, 65, 85))
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class TileSelectionBorderConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length >= 2 && values[0] != null && values[0] != DependencyProperty.UnsetValue && ReferenceEquals(values[0], values[1]))
            {
                return ColorPaletteHelper.FreezeBrush(Color.FromRgb(248, 250, 252));
            }

            var state = values.Length > 2 && values[2] is TileState s ? s : TileState.Open;
            var accent = ColorPaletteHelper.ParseHex(values.Length > 3 ? values[3] : null, ColorPaletteHelper.DefaultAccent);

            return state switch
            {
                TileState.Open => ColorPaletteHelper.FreezeBrush(Color.FromArgb(165, accent.R, accent.G, accent.B)),
                TileState.Active => ColorPaletteHelper.FreezeBrush(Color.FromRgb(253, 224, 71)),
                TileState.Played => ColorPaletteHelper.FreezeBrush(Color.FromRgb(30, 41, 59)),
                _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(51, 65, 85))
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class TileSelectionThicknessConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            bool selected = values.Length >= 2 && values[0] != null && values[0] != DependencyProperty.UnsetValue && ReferenceEquals(values[0], values[1]);
            return selected ? new Thickness(2.2) : new Thickness(1.2);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class HexToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.ParseHex(value, ColorPaletteHelper.DefaultAccent));

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class HexToReadableBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var c = ColorPaletteHelper.ParseHex(value, ColorPaletteHelper.DefaultAccent);
            return ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.EnsureReadableOnDark(c));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class HexToTintBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var c = ColorPaletteHelper.ParseHex(value, ColorPaletteHelper.DefaultAccent);
            double amount = 0.18;
            if (parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                amount = parsed;
            return ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDarkBase, c, amount));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class HexToHeaderGradientConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var c = ColorPaletteHelper.ParseHex(value, ColorPaletteHelper.DefaultAccent);
            return ColorPaletteHelper.FreezeGradient(
                ColorPaletteHelper.Blend(Color.FromRgb(18, 27, 46), c, 0.22),
                Color.FromRgb(14, 21, 37),
                0, 1);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class ReferenceEqualsToVisibilityConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = values.Length >= 2 && values[0] != null && values[0] != DependencyProperty.UnsetValue && ReferenceEquals(values[0], values[1]);
            return match ? Visibility.Visible : Visibility.Collapsed;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class ActiveTeamBackgroundConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            bool isActive = values.Length >= 2 && values[0] != null && values[0] != DependencyProperty.UnsetValue && ReferenceEquals(values[0], values[1]);
            var color = ColorPaletteHelper.ParseHex(values.Length > 2 ? values[2] : null, ColorPaletteHelper.DefaultAccent);

            if (isActive)
            {
                return ColorPaletteHelper.FreezeGradient(
                    ColorPaletteHelper.Blend(Color.FromRgb(19, 28, 49), color, 0.28),
                    ColorPaletteHelper.Blend(Color.FromRgb(13, 20, 36), color, 0.14));
            }

            return ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.Blend(Color.FromRgb(15, 22, 38), color, 0.08));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class ActiveTeamBorderThicknessConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            bool isActive = values.Length >= 2 && values[0] != null && values[0] != DependencyProperty.UnsetValue && ReferenceEquals(values[0], values[1]);
            return isActive ? new Thickness(2.2) : new Thickness(1.0);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class PhaseToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var color = value is GamePhase phase
                ? phase switch
                {
                    GamePhase.Setup => Color.FromRgb(168, 85, 247),
                    GamePhase.Board => Color.FromRgb(56, 189, 248),
                    GamePhase.Question => Color.FromRgb(245, 158, 11),
                    GamePhase.Reveal => Color.FromRgb(34, 197, 94),
                    GamePhase.Finished => Color.FromRgb(250, 204, 21),
                    _ => ColorPaletteHelper.DefaultAccent
                }
                : ColorPaletteHelper.DefaultAccent;

            if (parameter is string mode && mode.Equals("bg", StringComparison.OrdinalIgnoreCase))
            {
                return ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDarkBase, color, 0.22));
            }
            return ColorPaletteHelper.FreezeBrush(color);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class BoolToAudioDotBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b
                ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(34, 197, 94))
                : ColorPaletteHelper.FreezeBrush(Color.FromRgb(71, 85, 105));

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class BoolToVideoDotBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b
                ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(236, 72, 153))
                : ColorPaletteHelper.FreezeBrush(Color.FromRgb(71, 85, 105));

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    // Format-abhängige Kachel-Vollständigkeits-Anzeige (✔ komplett / ⚠ unvollständig)
    public class TileFormatReadinessConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var tile = values.Length > 0 ? values[0] as QuestionTile : null;
            var format = values.Length > 1 && values[1] is QuizFormat f ? f : QuizFormat.AudioVideo;
            string mode = parameter as string ?? "icon";

            if (tile == null) return mode == "brush" ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(100, 116, 139)) : "⚠";

            var (isReady, issueText) = tile.EvaluateReadiness(format);

            return mode switch
            {
                "brush" => isReady
                    ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(34, 197, 94))
                    : ColorPaletteHelper.FreezeBrush(Color.FromRgb(245, 158, 11)),
                "bg" => isReady
                    ? ColorPaletteHelper.FreezeBrush(Color.FromArgb(140, 12, 46, 30))
                    : ColorPaletteHelper.FreezeBrush(Color.FromArgb(145, 58, 35, 8)),
                "tooltip" => issueText,
                _ => isReady ? "✔" : "⚠"
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class NullableBoolToResultBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            Color accent = value switch
            {
                true => Color.FromRgb(34, 197, 94),
                false => Color.FromRgb(244, 63, 94),
                _ => Color.FromRgb(129, 140, 248)
            };

            string mode = parameter as string ?? "fg";
            return mode.ToLowerInvariant() switch
            {
                "bg" => ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDarkBase, accent, 0.22)),
                "border" => ColorPaletteHelper.FreezeBrush(Color.FromArgb(190, accent.R, accent.G, accent.B)),
                _ => ColorPaletteHelper.FreezeBrush(ColorPaletteHelper.EnsureReadableOnDark(accent))
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class PenaltyVisibleOnOpenConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            bool hasPenalty = values.Length > 0 && values[0] is bool b && b;
            var state = values.Length > 1 && values[1] is TileState s ? s : TileState.Open;
            return (hasPenalty && state != TileState.Played) ? Visibility.Visible : Visibility.Collapsed;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class StringNotEmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string s && !string.IsNullOrWhiteSpace(s) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    // Multiple-Choice Option Highlight:
    // - Frage-Phase: Eingeloggte Option in TV-Gold, bereits falsch geratene Optionen ausgegraut
    // - Auflösungs-Phase: Richtige Antwort in Smaragd, zuvor falsch geratene Optionen gedimmt
    public class MultipleChoiceOptionBrushConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            int optionIdx = 0;
            string kind = "bg";

            if (parameter is string ps)
            {
                var parts = ps.Split(':');
                if (parts.Length >= 1 && int.TryParse(parts[0], out int pi)) optionIdx = pi;
                if (parts.Length >= 2) kind = parts[1];
            }

            int correctIdx = values.Length > 0 && values[0] is int ci ? ci : -1;
            bool isReveal = values.Length > 1 && values[1] is bool rev && rev;
            int selectedIdx = values.Length > 2 && values[2] is int si ? si : -1;
            bool isEliminated = values.Length > 3 && values[3] is bool elim && elim;

            bool isCorrectReveal = isReveal && optionIdx == correctIdx;
            bool isHighlighted = !isReveal && !isEliminated && optionIdx == selectedIdx;

            if (kind == "opacity")
            {
                if (isCorrectReveal) return 1.0;
                if (isEliminated) return isReveal ? 0.48 : 0.32;
                return 1.0;
            }

            if (isCorrectReveal)
            {
                return kind switch
                {
                    "border" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(34, 197, 94)),
                    "fg" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(134, 239, 172)),
                    _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(17, 56, 37))
                };
            }

            if (isHighlighted)
            {
                return kind switch
                {
                    "border" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(245, 158, 11)),
                    "fg" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(254, 243, 199)),
                    _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(59, 38, 8))
                };
            }

            if (isEliminated)
            {
                if (isReveal)
                {
                    return kind switch
                    {
                        "border" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(127, 29, 29)),
                        "fg" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(148, 163, 184)),
                        _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(35, 16, 24))
                    };
                }

                return kind switch
                {
                    "border" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(35, 44, 63)),
                    "fg" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(100, 116, 139)),
                    _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(11, 15, 26))
                };
            }

            return kind switch
            {
                "border" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(47, 66, 102)),
                "fg" => ColorPaletteHelper.FreezeBrush(Color.FromRgb(248, 250, 252)),
                _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(14, 22, 40))
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class FileNameOnlyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string path || string.IsNullOrWhiteSpace(path)) return string.Empty;
            try { return System.IO.Path.GetFileName(path); }
            catch { return path; }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
