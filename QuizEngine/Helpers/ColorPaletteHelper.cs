// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace QuizEngine.Helpers
{
    public static class ColorPaletteHelper
    {
        public static readonly Color StudioDarkBase = Color.FromRgb(13, 19, 34);     // #0D1322
        public static readonly Color StudioDeepBase = Color.FromRgb(9, 14, 26);      // #090E1A
        public static readonly Color DefaultAccent = Color.FromRgb(56, 189, 248);    // #38BDF8

        public static readonly string[] TeamColorPalette =
        {
            "#F43F5E", "#38BDF8", "#22C55E", "#F59E0B",
            "#A855F7", "#14B8A6", "#EC4899", "#FB923C",
            "#6366F1", "#84CC16"
        };

        private const int MaxBrushCacheEntries = 512;
        private static readonly ConcurrentDictionary<uint, SolidColorBrush> SolidBrushCache = new();
        private static readonly ConcurrentDictionary<string, LinearGradientBrush> GradientCache = new();
        private static readonly ConcurrentDictionary<string, RadialGradientBrush> RadialCache = new();

        public static bool IsValidHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string trimmed = hex.Trim();
            if (!trimmed.StartsWith('#') || (trimmed.Length != 7 && trimmed.Length != 9 && trimmed.Length != 4))
                return false;
            try
            {
                return ColorConverter.ConvertFromString(trimmed) is Color;
            }
            catch
            {
                return false;
            }
        }

        public static Color ParseHex(object? value, Color fallback)
        {
            if (value is string hex && !string.IsNullOrWhiteSpace(hex))
            {
                try
                {
                    var parsed = ColorConverter.ConvertFromString(hex.Trim());
                    if (parsed is Color c) return c;
                }
                catch
                {
                }
            }
            return fallback;
        }

        public static Color Blend(Color baseColor, Color accent, double amount)
        {
            amount = Math.Clamp(amount, 0.0, 1.0);
            byte r = (byte)Math.Round(baseColor.R + (accent.R - baseColor.R) * amount);
            byte g = (byte)Math.Round(baseColor.G + (accent.G - baseColor.G) * amount);
            byte b = (byte)Math.Round(baseColor.B + (accent.B - baseColor.B) * amount);
            return Color.FromRgb(r, g, b);
        }

        public static Color EnsureReadableOnDark(Color color)
        {
            double luminance = (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
            if (luminance < 0.42)
            {
                double lift = Math.Clamp((0.46 - luminance) * 1.35, 0.18, 0.55);
                return Blend(color, Colors.White, lift);
            }
            return color;
        }

        public static SolidColorBrush FreezeBrush(Color c)
        {
            uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            if (SolidBrushCache.Count > MaxBrushCacheEntries && !SolidBrushCache.ContainsKey(key))
            {
                SolidBrushCache.Clear();
            }
            return SolidBrushCache.GetOrAdd(key, _ =>
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            });
        }

        public static LinearGradientBrush FreezeGradient(Color start, Color end, double endX = 1, double endY = 1)
        {
            string key = $"{start.A:X2}{start.R:X2}{start.G:X2}{start.B:X2}-{end.A:X2}{end.R:X2}{end.G:X2}{end.B:X2}-{endX:0.##}-{endY:0.##}";
            if (GradientCache.Count > MaxBrushCacheEntries && !GradientCache.ContainsKey(key))
            {
                GradientCache.Clear();
            }

            return GradientCache.GetOrAdd(key, _ =>
            {
                var g = new LinearGradientBrush(start, end, new Point(0, 0), new Point(endX, endY));
                g.Freeze();
                return g;
            });
        }

        public static LinearGradientBrush FreezeAngleGradient(Color start, Color end, double angleDegrees)
        {
            int roundedAngle = (int)Math.Round(angleDegrees) % 360;
            if (roundedAngle < 0) roundedAngle += 360;
            string key = $"A:{start.R:X2}{start.G:X2}{start.B:X2}-{end.R:X2}{end.G:X2}{end.B:X2}-{roundedAngle}";
            if (GradientCache.Count > MaxBrushCacheEntries && !GradientCache.ContainsKey(key))
            {
                GradientCache.Clear();
            }

            return GradientCache.GetOrAdd(key, _ =>
            {
                double rad = roundedAngle * Math.PI / 180.0;
                double dx = Math.Cos(rad) * 0.5;
                double dy = Math.Sin(rad) * 0.5;
                var lin = new LinearGradientBrush(start, end, new Point(0.5 - dx, 0.5 - dy), new Point(0.5 + dx, 0.5 + dy));
                lin.Freeze();
                return lin;
            });
        }

        public static RadialGradientBrush FreezeRadialGradient(Color inner, Color outer, double centerX = 0.5, double centerY = 0.5, double originY = 0.5, double radius = 0.5)
        {
            string key = $"R:{inner.A:X2}{inner.R:X2}{inner.G:X2}{inner.B:X2}-{outer.A:X2}{outer.R:X2}{outer.G:X2}{outer.B:X2}-{centerX:0.##}-{centerY:0.##}-{originY:0.##}-{radius:0.##}";
            if (RadialCache.Count > MaxBrushCacheEntries && !RadialCache.ContainsKey(key))
            {
                RadialCache.Clear();
            }

            return RadialCache.GetOrAdd(key, _ =>
            {
                var rad = new RadialGradientBrush(inner, outer)
                {
                    Center = new Point(centerX, centerY),
                    GradientOrigin = new Point(centerX, originY),
                    RadiusX = radius,
                    RadiusY = radius
                };
                rad.Freeze();
                return rad;
            });
        }

        public static string GetNextColorFromPalette(string? currentHex, string[] palette)
        {
            if (palette.Length == 0) return "#38BDF8";
            for (int i = 0; i < palette.Length; i++)
            {
                if (string.Equals(palette[i], currentHex?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return palette[(i + 1) % palette.Length];
                }
            }
            return palette[0];
        }
    }
}
