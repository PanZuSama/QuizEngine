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

        private readonly record struct LinearGradientKey(uint StartArgb, uint EndArgb, int EndX100, int EndY100);
        private readonly record struct AngleGradientKey(uint StartArgb, uint EndArgb, int AngleDeg);
        private readonly record struct RadialGradientKey(uint InnerArgb, uint OuterArgb, int CenterX100, int CenterY100, int OriginY100, int Radius100);

        private static readonly ConcurrentDictionary<string, Color> ParsedHexCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<uint, SolidColorBrush> SolidBrushCache = new();
        private static readonly ConcurrentDictionary<LinearGradientKey, LinearGradientBrush> LinearGradientCache = new();
        private static readonly ConcurrentDictionary<AngleGradientKey, LinearGradientBrush> AngleGradientCache = new();
        private static readonly ConcurrentDictionary<RadialGradientKey, RadialGradientBrush> RadialGradientCache = new();

        private static uint PackArgb(Color c) =>
            ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

        public static bool IsValidHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return false;
            string trimmed = hex.Trim();
            if (!trimmed.StartsWith('#') || (trimmed.Length != 7 && trimmed.Length != 9 && trimmed.Length != 4))
                return false;
            if (ParsedHexCache.ContainsKey(trimmed)) return true;
            try
            {
                if (ColorConverter.ConvertFromString(trimmed) is Color c)
                {
                    StoreParsedHex(trimmed, c);
                    return true;
                }
                return false;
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
                string trimmed = hex.Trim();
                if (ParsedHexCache.TryGetValue(trimmed, out Color cached))
                {
                    return cached;
                }

                try
                {
                    var parsed = ColorConverter.ConvertFromString(trimmed);
                    if (parsed is Color c)
                    {
                        StoreParsedHex(trimmed, c);
                        return c;
                    }
                }
                catch
                {
                    // Ungültiger Farbwert -> Fallback
                }
            }
            return fallback;
        }

        private static void StoreParsedHex(string key, Color color)
        {
            if (ParsedHexCache.Count >= MaxBrushCacheEntries && !ParsedHexCache.ContainsKey(key))
            {
                ParsedHexCache.Clear();
            }
            ParsedHexCache[key] = color;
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

        // U9: WCAG 2.1 relative Luminanz & Kontrastverhältnis (1:1 bis 21:1)
        public static double ComputeRelativeLuminance(Color c)
        {
            static double Linearize(byte channel)
            {
                double s = channel / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
        }

        public static double ComputeContrastRatio(Color c1, Color c2)
        {
            double l1 = ComputeRelativeLuminance(c1);
            double l2 = ComputeRelativeLuminance(c2);
            double lighter = Math.Max(l1, l2);
            double darker = Math.Min(l1, l2);
            return (lighter + 0.05) / (darker + 0.05);
        }

        public static bool IsWcagAaReadable(Color foreground, Color background) =>
            ComputeContrastRatio(foreground, background) >= 4.5;

        public static SolidColorBrush FreezeBrush(Color c)
        {
            uint key = PackArgb(c);
            if (SolidBrushCache.Count >= MaxBrushCacheEntries && !SolidBrushCache.ContainsKey(key))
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
            var key = new LinearGradientKey(
                PackArgb(start),
                PackArgb(end),
                (int)Math.Round(endX * 100.0),
                (int)Math.Round(endY * 100.0));

            if (LinearGradientCache.Count >= MaxBrushCacheEntries && !LinearGradientCache.ContainsKey(key))
            {
                LinearGradientCache.Clear();
            }

            return LinearGradientCache.GetOrAdd(key, _ =>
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
            var key = new AngleGradientKey(PackArgb(start), PackArgb(end), roundedAngle);

            if (AngleGradientCache.Count >= MaxBrushCacheEntries && !AngleGradientCache.ContainsKey(key))
            {
                AngleGradientCache.Clear();
            }

            return AngleGradientCache.GetOrAdd(key, _ =>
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
            var key = new RadialGradientKey(
                PackArgb(inner),
                PackArgb(outer),
                (int)Math.Round(centerX * 100.0),
                (int)Math.Round(centerY * 100.0),
                (int)Math.Round(originY * 100.0),
                (int)Math.Round(radius * 100.0));

            if (RadialGradientCache.Count >= MaxBrushCacheEntries && !RadialGradientCache.ContainsKey(key))
            {
                RadialGradientCache.Clear();
            }

            return RadialGradientCache.GetOrAdd(key, _ =>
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
