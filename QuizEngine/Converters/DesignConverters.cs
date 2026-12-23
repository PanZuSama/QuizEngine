// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using QuizEngine.Helpers;
using QuizEngine.Models;

namespace QuizEngine.Converters
{
    public class DesignBackgroundBrushConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var mode = values.Length > 0 && values[0] is BackgroundMode m ? m : BackgroundMode.LinearGradient;
            var c1 = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, Color.FromRgb(7, 10, 19));
            var c2 = ColorPaletteHelper.ParseHex(values.Length > 2 ? values[2] : null, Color.FromRgb(16, 26, 51));
            double angle = values.Length > 3 && values[3] is double a ? a : 135.0;
            string? imgPath = values.Length > 4 ? values[4] as string : null;

            if (mode == BackgroundMode.Image)
            {
                var cachedBrush = ImageCache.LoadBackgroundBrush(imgPath, 1920);
                if (cachedBrush != null) return cachedBrush;
            }

            if (mode == BackgroundMode.Solid)
            {
                return ColorPaletteHelper.FreezeBrush(c1);
            }

            if (mode == BackgroundMode.RadialGradient)
            {
                return ColorPaletteHelper.FreezeRadialGradient(c1, c2, 0.5, 0.42, 0.35, 0.85);
            }

            return ColorPaletteHelper.FreezeAngleGradient(c1, c2, angle);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignBgDimBrushConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var mode = values.Length > 0 && values[0] is BackgroundMode m ? m : BackgroundMode.LinearGradient;
            double dim = values.Length > 1 && values[1] is double d ? d : 0.55;
            if (mode != BackgroundMode.Image) return Brushes.Transparent;

            byte alpha = (byte)Math.Clamp((int)Math.Round(dim * 255.0), 0, 240);
            return ColorPaletteHelper.FreezeBrush(Color.FromArgb(alpha, 5, 8, 16));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignAmbientGlowBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var c = ColorPaletteHelper.ParseHex(value, ColorPaletteHelper.DefaultAccent);
            byte alpha = 34;
            if (parameter is string s && byte.TryParse(s, out byte parsed)) alpha = parsed;

            return ColorPaletteHelper.FreezeRadialGradient(
                Color.FromArgb(alpha, c.R, c.G, c.B),
                Color.FromArgb(0, c.R, c.G, c.B),
                0.5, 0.5, 0.5, 0.5);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignAccentGradientConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var c1 = ColorPaletteHelper.ParseHex(values.Length > 0 ? values[0] : null, Color.FromRgb(56, 189, 248));
            var c2 = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, Color.FromRgb(168, 85, 247));
            bool vertical = parameter is string p && p.Equals("vertical", StringComparison.OrdinalIgnoreCase);

            return vertical
                ? ColorPaletteHelper.FreezeGradient(c2, c1, 0, 1)
                : ColorPaletteHelper.FreezeGradient(c1, c2, 1, 0);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignCardSurfaceConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var c = ColorPaletteHelper.ParseHex(values.Length > 0 ? values[0] : null, Color.FromRgb(17, 25, 44));
            double opacity = values.Length > 1 && values[1] is double o ? o : 0.86;
            string mode = parameter as string ?? string.Empty;

            if (mode.Equals("drawer", StringComparison.OrdinalIgnoreCase))
            {
                byte a = (byte)Math.Clamp((int)Math.Round(Math.Max(0.95, opacity) * 255.0), 240, 255);
                return ColorPaletteHelper.FreezeBrush(Color.FromArgb(a, c.R, c.G, c.B));
            }
            if (mode.Equals("panel", StringComparison.OrdinalIgnoreCase))
            {
                byte a = (byte)Math.Clamp((int)Math.Round(Math.Max(0.78, opacity) * 255.0), 195, 250);
                return ColorPaletteHelper.FreezeBrush(Color.FromArgb(a, c.R, c.G, c.B));
            }
            if (mode.Equals("subtle", StringComparison.OrdinalIgnoreCase))
            {
                var darker = ColorPaletteHelper.Blend(c, Color.FromRgb(5, 8, 16), 0.38);
                return ColorPaletteHelper.FreezeBrush(Color.FromArgb(232, darker.R, darker.G, darker.B));
            }

            byte alpha = (byte)Math.Clamp((int)Math.Round(opacity * 255.0), 40, 255);
            return ColorPaletteHelper.FreezeBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignPanelBorderConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var accent = ColorPaletteHelper.ParseHex(values.Length > 0 ? values[0] : null, ColorPaletteHelper.DefaultAccent);
            var surface = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, Color.FromRgb(17, 25, 44));
            double ratio = parameter is string p && p.Equals("bright", StringComparison.OrdinalIgnoreCase) ? 0.68 : 0.34;
            var blended = ColorPaletteHelper.Blend(surface, accent, ratio);
            return ColorPaletteHelper.FreezeBrush(Color.FromArgb(220, blended.R, blended.G, blended.B));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignHeaderBarBgConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var style = values.Length > 0 && values[0] is HeaderVisualStyle s ? s : HeaderVisualStyle.StudioGlass;
            var surface = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, Color.FromRgb(17, 25, 44));
            double opacity = values.Length > 2 && values[2] is double o ? o : 0.86;

            if (style == HeaderVisualStyle.FloatingPills) return Brushes.Transparent;
            if (style == HeaderVisualStyle.MinimalBar)
            {
                byte minAlpha = (byte)Math.Clamp((int)Math.Round(opacity * 175.0), 45, 210);
                return ColorPaletteHelper.FreezeBrush(Color.FromArgb(minAlpha, surface.R, surface.G, surface.B));
            }

            byte alpha = (byte)Math.Clamp((int)Math.Round(opacity * 255.0), 80, 255);
            return ColorPaletteHelper.FreezeBrush(Color.FromArgb(alpha, surface.R, surface.G, surface.B));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignHeaderBarBorderConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var style = values.Length > 0 && values[0] is HeaderVisualStyle s ? s : HeaderVisualStyle.StudioGlass;
            var accent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);

            return style switch
            {
                HeaderVisualStyle.FloatingPills => Brushes.Transparent,
                HeaderVisualStyle.TvBroadcast => ColorPaletteHelper.FreezeBrush(Color.FromArgb(215, accent.R, accent.G, accent.B)),
                HeaderVisualStyle.MinimalBar => ColorPaletteHelper.FreezeBrush(Color.FromArgb(95, accent.R, accent.G, accent.B)),
                _ => ColorPaletteHelper.FreezeBrush(Color.FromRgb(37, 53, 86))
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignTileBackgroundConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var state = values.Length > 0 && values[0] is TileState st ? st : TileState.Open;
            var catAccent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);
            var style = values.Length > 2 && values[2] is TileVisualStyle ts ? ts : TileVisualStyle.JewelGradient;
            var primaryAccent = ColorPaletteHelper.ParseHex(values.Length > 3 ? values[3] : null, ColorPaletteHelper.DefaultAccent);
            var surface = ColorPaletteHelper.ParseHex(values.Length > 4 ? values[4] : null, Color.FromRgb(17, 25, 44));
            bool useCatColors = values.Length <= 5 || values[5] is not bool b || b;
            double cardOpacity = values.Length > 6 && values[6] is double o ? o : 0.86;

            var accent = useCatColors ? catAccent : primaryAccent;

            if (state == TileState.Active)
                return ColorPaletteHelper.FreezeGradient(Color.FromRgb(217, 119, 6), Color.FromRgb(146, 64, 14));
            if (state == TileState.Played)
                return ColorPaletteHelper.FreezeBrush(Color.FromArgb(115, 11, 16, 29));

            return style switch
            {
                TileVisualStyle.NeonOutline => ColorPaletteHelper.FreezeBrush(
                    Color.FromArgb((byte)Math.Clamp((int)(cardOpacity * 225), 90, 235), surface.R, surface.G, surface.B)),

                TileVisualStyle.FrostedGlass => ColorPaletteHelper.FreezeGradient(
                    WithAlpha(ColorPaletteHelper.Blend(surface, accent, 0.24), (byte)Math.Clamp((int)(cardOpacity * 175), 65, 200)),
                    WithAlpha(ColorPaletteHelper.Blend(surface, accent, 0.10), (byte)Math.Clamp((int)(cardOpacity * 145), 50, 175))),

                TileVisualStyle.SolidFlat => ColorPaletteHelper.FreezeBrush(
                    ColorPaletteHelper.Blend(surface, accent, 0.50)),

                TileVisualStyle.ClassicTvGold => ColorPaletteHelper.FreezeGradient(
                    ColorPaletteHelper.Blend(Color.FromRgb(12, 26, 74), accent, 0.22),
                    Color.FromRgb(6, 13, 42)),

                _ => ColorPaletteHelper.FreezeGradient(
                    ColorPaletteHelper.Blend(surface, accent, 0.38),
                    ColorPaletteHelper.Blend(ColorPaletteHelper.StudioDeepBase, accent, 0.16))
            };
        }

        private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignTileBorderConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var state = values.Length > 0 && values[0] is TileState st ? st : TileState.Open;
            var catAccent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);
            var style = values.Length > 2 && values[2] is TileVisualStyle ts ? ts : TileVisualStyle.JewelGradient;
            var primaryAccent = ColorPaletteHelper.ParseHex(values.Length > 3 ? values[3] : null, ColorPaletteHelper.DefaultAccent);
            bool useCatColors = values.Length <= 4 || values[4] is not bool b || b;

            var accent = useCatColors ? catAccent : primaryAccent;

            // Optional: Editor-Kachel-Auswahlring (Bindings 5 & 6 = Tile & SelectedTile)
            if (values.Length >= 7 &&
                values[5] != null && values[5] != DependencyProperty.UnsetValue &&
                values[6] != null && values[6] != DependencyProperty.UnsetValue &&
                ReferenceEquals(values[5], values[6]))
            {
                return ColorPaletteHelper.FreezeBrush(Color.FromRgb(248, 250, 252));
            }

            if (state == TileState.Active) return ColorPaletteHelper.FreezeBrush(Color.FromRgb(253, 224, 71));
            if (state == TileState.Played) return ColorPaletteHelper.FreezeBrush(Color.FromArgb(90, 51, 65, 85));

            return style switch
            {
                TileVisualStyle.NeonOutline => ColorPaletteHelper.FreezeBrush(accent),
                TileVisualStyle.ClassicTvGold => ColorPaletteHelper.FreezeBrush(Color.FromRgb(234, 179, 8)),
                TileVisualStyle.FrostedGlass => ColorPaletteHelper.FreezeBrush(Color.FromArgb(145, accent.R, accent.G, accent.B)),
                _ => ColorPaletteHelper.FreezeBrush(Color.FromArgb(185, accent.R, accent.G, accent.B))
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignTileForegroundConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var state = values.Length > 0 && values[0] is TileState st ? st : TileState.Open;
            var pointsColor = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, Color.FromRgb(248, 250, 252));

            return state switch
            {
                TileState.Played => ColorPaletteHelper.FreezeBrush(Color.FromRgb(71, 85, 105)),
                TileState.Active => ColorPaletteHelper.FreezeBrush(Color.FromRgb(254, 249, 195)),
                _ => ColorPaletteHelper.FreezeBrush(pointsColor)
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignCategoryHeaderBgConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var catAccent = ColorPaletteHelper.ParseHex(values.Length > 0 ? values[0] : null, ColorPaletteHelper.DefaultAccent);
            var style = values.Length > 1 && values[1] is CategoryHeaderStyle s ? s : CategoryHeaderStyle.AccentTopBar;
            var primaryAccent = ColorPaletteHelper.ParseHex(values.Length > 2 ? values[2] : null, ColorPaletteHelper.DefaultAccent);
            var surface = ColorPaletteHelper.ParseHex(values.Length > 3 ? values[3] : null, Color.FromRgb(17, 25, 44));
            bool useCatColors = values.Length <= 4 || values[4] is not bool b || b;
            double opacity = values.Length > 5 && values[5] is double o ? o : 0.88;

            var accent = useCatColors ? catAccent : primaryAccent;
            byte alpha = (byte)Math.Clamp((int)(opacity * 245), 90, 250);

            return style switch
            {
                CategoryHeaderStyle.SolidAccent => ColorPaletteHelper.FreezeGradient(
                    ColorPaletteHelper.Blend(surface, accent, 0.70),
                    ColorPaletteHelper.Blend(surface, accent, 0.48), 0, 1),
                CategoryHeaderStyle.NeonFrame => ColorPaletteHelper.FreezeBrush(Color.FromArgb(alpha, surface.R, surface.G, surface.B)),
                CategoryHeaderStyle.MinimalUnderline => ColorPaletteHelper.FreezeBrush(Color.FromArgb((byte)(alpha * 0.85), surface.R, surface.G, surface.B)),
                _ => ColorPaletteHelper.FreezeGradient(
                    Color.FromArgb(alpha,
                        ColorPaletteHelper.Blend(surface, accent, 0.24).R,
                        ColorPaletteHelper.Blend(surface, accent, 0.24).G,
                        ColorPaletteHelper.Blend(surface, accent, 0.24).B),
                    Color.FromArgb(alpha, surface.R, surface.G, surface.B), 0, 1)
            };
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DesignCategoryAccentConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var catAccent = ColorPaletteHelper.ParseHex(values.Length > 0 ? values[0] : null, ColorPaletteHelper.DefaultAccent);
            var primaryAccent = ColorPaletteHelper.ParseHex(values.Length > 1 ? values[1] : null, ColorPaletteHelper.DefaultAccent);
            bool useCatColors = values.Length <= 2 || values[2] is not bool b || b;
            return ColorPaletteHelper.FreezeBrush(useCatColors ? catAccent : primaryAccent);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class DoubleToCornerRadiusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            new CornerRadius(value is double d ? Math.Clamp(d, 0, 32) : 12.0);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class StringToFontFamilyConverter : IValueConverter
    {
        private static readonly ConcurrentDictionary<string, FontFamily> FontCache = new(StringComparer.OrdinalIgnoreCase);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string name = value is string s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : "Segoe UI";
            return FontCache.GetOrAdd(name, static n => new FontFamily(n));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class FilePathToImageSourceConverter : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int decodeWidth = 1920;
            if (parameter is string s && int.TryParse(s, out int parsed)) decodeWidth = parsed;
            return ImageCache.LoadBitmap(value as string, decodeWidth);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class BoolToBlurRadiusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b ? 22.0 : 0.0;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    // WYSIWYG Ausschnitt-Offset: skaliert exakt proportional zur tatsächlichen Bild-Containergröße (Editor == Stream!)
    public class RelativeOffsetToPixelsConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            double ratio = values.Length > 0 && values[0] is double r ? r : 0.0;
            double containerDim = values.Length > 1 && values[1] is double dim && dim > 0 ? dim : 300.0;
            double zoom = values.Length > 2 && values[2] is double z ? Math.Max(1.0, z) : 1.0;

            // Bei Zoom > 1 exakt bis zum Rand verschiebbar; bei Zoom == 1 sanfter 25%-Versatz
            double maxPan = zoom > 1.01
                ? containerDim * (zoom - 1.0) * 0.5
                : containerDim * 0.25;
            return ratio * maxPan;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    // WYSIWYG Blur-Radius: skaliert proportional zur Container-Breite (Editor-Vorschau == 1080p Stream!)
    public class RelativeBlurRadiusConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            double baseBlur = values.Length > 0 && values[0] is double b ? b : 0.0;
            double containerWidth = values.Length > 1 && values[1] is double w && w > 0 ? w : 1000.0;
            if (baseBlur <= 0.05) return 0.0;

            // Normiert auf Referenzbreite 1000px
            return Math.Clamp(baseBlur * (containerWidth / 1000.0), 0.0, 90.0);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class OffsetRatioToPixelsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double ratio = value is double d ? d : 0.0;
            double scale = 220.0;
            if (parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
                scale = parsed;
            return ratio * scale;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class EnumEqualsToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || parameter == null) return Visibility.Collapsed;
            return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class SelectionHighlightBorderConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = value != null && parameter != null &&
                         string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
            return match
                ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(56, 189, 248))
                : ColorPaletteHelper.FreezeBrush(Color.FromRgb(38, 53, 84));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public class SelectionHighlightBgConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = value != null && parameter != null &&
                         string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
            return match
                ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(23, 41, 74))
                : ColorPaletteHelper.FreezeBrush(Color.FromRgb(15, 22, 38));
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
