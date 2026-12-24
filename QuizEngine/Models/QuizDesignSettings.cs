// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using QuizEngine.Services;

namespace QuizEngine.Models
{
    public enum QuizFormat
    {
        AudioVideo,   // Frage = Audio (Visualizer), Auflösung = Video
        ImageQuiz,    // Frage = Bild (optional unscharf), Auflösung = Originalbild / Lösung
        TextClassic,  // Frage = Textfrage (Jeopardy / Pub-Quiz), Auflösung = Antworttext
        MixedShow     // Hybrid: Text, Bild, Audio & Video frei pro Kachel kombinierbar
    }

    public enum BackgroundMode
    {
        Solid,
        LinearGradient,
        RadialGradient,
        Image
    }

    public enum TileVisualStyle
    {
        JewelGradient,  // Farbig getönter Edelstein-Verlauf mit Glaskante
        NeonOutline,    // Dunkler Kern mit leuchtendem Neon-Rahmen
        FrostedGlass,   // Halbtransparentes dunkles Glas (ideal über Bildern)
        SolidFlat,      // Modernes, sattes Flat-Design
        ClassicTvGold   // Klassische TV-Show-Optik (Tiefblau + Gold)
    }

    public enum CategoryHeaderStyle
    {
        AccentTopBar,     // Farbiger Streifen oben + dezenter Verlauf
        SolidAccent,      // Vollflächig gefärbter Kategorie-Header
        MinimalUnderline, // Schlank dunkel mit leuchtender Unterlinie
        NeonFrame         // Dunkel mit leuchtendem Vollrahmen
    }

    public enum ColorSlot
    {
        Bg1,
        Bg2,
        Primary,
        Secondary,
        Card,
        Points,
        Text
    }

    public enum HeaderVisualStyle
    {
        StudioGlass,    // Dunkle Glasleiste mit oberem Akzentband
        FloatingPills,  // Schwebende Team-Kapseln ohne schweren Balken
        MinimalBar,     // Ultra-kompakte, moderne Kopfleiste
        TvBroadcast     // TV-Gala-Leiste mit betontem Akzentrahmen
    }

    public sealed class DesignPresetInfo : INotifyPropertyChanged
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string SubtitleDe { get; init; } = string.Empty;
        public string SubtitleEn { get; init; } = string.Empty;
        public string Subtitle => LocalizationService.T(SubtitleDe, string.IsNullOrEmpty(SubtitleEn) ? SubtitleDe : SubtitleEn);
        public string Swatch1 { get; init; } = "#0F172A";
        public string Swatch2 { get; init; } = "#38BDF8";
        public string Swatch3 { get; init; } = "#EC4899";
        public Action<QuizDesignSettings> Apply { get; init; } = _ => { };

        public void RefreshLocalizedLabels() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Subtitle)));

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class GradientPresetInfo
    {
        public string Name { get; init; } = string.Empty;
        public string Color1Hex { get; init; } = "#070A13";
        public string Color2Hex { get; init; } = "#0F172A";
        public double Angle { get; init; } = 135;
    }

    public class QuizDesignSettings : INotifyPropertyChanged
    {
        private string _presetName = "Midnight Studio";
        private BackgroundMode _backgroundMode = BackgroundMode.LinearGradient;
        private string _bgColor1Hex = "#070A13";
        private string _bgColor2Hex = "#101A33";
        private double _bgGradientAngle = 135.0;
        private string _bgImagePath = string.Empty;
        private double _bgImageDimOpacity = 0.58;
        private bool _showAmbientSpotlights = true;

        private string _primaryAccentHex = "#38BDF8";
        private string _secondaryAccentHex = "#A855F7";
        private string _cardSurfaceHex = "#11192C";
        private double _cardOpacity = 0.86;
        private string _textPrimaryHex = "#F8FAFC";
        private string _tilePointsColorHex = "#F8FAFC";

        private TileVisualStyle _tileStyle = TileVisualStyle.JewelGradient;
        private CategoryHeaderStyle _categoryHeaderStyle = CategoryHeaderStyle.AccentTopBar;
        private HeaderVisualStyle _headerStyle = HeaderVisualStyle.StudioGlass;
        private string _fontFamilyName = "Segoe UI";
        private double _tileCornerRadius = 12.0;
        private double _tileFontSize = 32.0;
        private bool _useCategoryColors = true;

        // U7: Stream-Extras (Logo/Sponsor-Einblendung, OBS Chroma-Key, Safe-Area, Pause/Intermission)
        private string _streamLogoPath = string.Empty;
        private string _streamSponsorText = string.Empty;
        private bool _useChromaKeyBackground;
        private bool _showSafeAreaGuides;
        private string _intermissionHeadline = "GLEICH GEHT'S WEITER";
        private string _intermissionSubtitle = "Kurze Show-Pause – schnappt euch ein Getränk!";

        public string PresetName
        {
            get => _presetName;
            set { _presetName = value ?? "Benutzerdefiniert"; OnPropertyChanged(); }
        }

        public BackgroundMode BackgroundMode
        {
            get => _backgroundMode;
            set
            {
                if (_backgroundMode == value) return;
                _backgroundMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSolidBackground));
                OnPropertyChanged(nameof(IsLinearGradientBackground));
                OnPropertyChanged(nameof(IsRadialGradientBackground));
                OnPropertyChanged(nameof(IsImageBackground));
                OnPropertyChanged(nameof(UsesSecondBgColor));
            }
        }

        [JsonIgnore] public bool IsSolidBackground => BackgroundMode == BackgroundMode.Solid;
        [JsonIgnore] public bool IsLinearGradientBackground => BackgroundMode == BackgroundMode.LinearGradient;
        [JsonIgnore] public bool IsRadialGradientBackground => BackgroundMode == BackgroundMode.RadialGradient;
        [JsonIgnore] public bool IsImageBackground => BackgroundMode == BackgroundMode.Image;
        [JsonIgnore] public bool UsesSecondBgColor => BackgroundMode is BackgroundMode.LinearGradient or BackgroundMode.RadialGradient;

        public string BgColor1Hex
        {
            get => _bgColor1Hex;
            set { _bgColor1Hex = value ?? "#070A13"; OnPropertyChanged(); }
        }

        public string BgColor2Hex
        {
            get => _bgColor2Hex;
            set { _bgColor2Hex = value ?? "#101A33"; OnPropertyChanged(); }
        }

        public double BgGradientAngle
        {
            get => _bgGradientAngle;
            set { _bgGradientAngle = Math.Clamp(value, 0, 360); OnPropertyChanged(); }
        }

        public string BgImagePath
        {
            get => _bgImagePath;
            set
            {
                _bgImagePath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasBgImage));
                OnPropertyChanged(nameof(BgImageFileName));
            }
        }

        [JsonIgnore] public bool HasBgImage => !string.IsNullOrWhiteSpace(BgImagePath);
        [JsonIgnore] public string BgImageFileName => HasBgImage ? System.IO.Path.GetFileName(BgImagePath) : LocalizationService.T("Kein Hintergrundbild gewählt", "No background image selected");

        public double BgImageDimOpacity
        {
            get => _bgImageDimOpacity;
            set
            {
                _bgImageDimOpacity = Math.Clamp(value, 0.0, 0.92);
                OnPropertyChanged();
                OnPropertyChanged(nameof(BgImageDimPercent));
            }
        }

        [JsonIgnore] public int BgImageDimPercent => (int)Math.Round(BgImageDimOpacity * 100);

        public bool ShowAmbientSpotlights
        {
            get => _showAmbientSpotlights;
            set { _showAmbientSpotlights = value; OnPropertyChanged(); }
        }

        public string PrimaryAccentHex
        {
            get => _primaryAccentHex;
            set { _primaryAccentHex = value ?? "#38BDF8"; OnPropertyChanged(); }
        }

        public string SecondaryAccentHex
        {
            get => _secondaryAccentHex;
            set { _secondaryAccentHex = value ?? "#A855F7"; OnPropertyChanged(); }
        }

        public string CardSurfaceHex
        {
            get => _cardSurfaceHex;
            set { _cardSurfaceHex = value ?? "#11192C"; OnPropertyChanged(); }
        }

        public double CardOpacity
        {
            get => _cardOpacity;
            set
            {
                _cardOpacity = Math.Clamp(value, 0.35, 1.0);
                OnPropertyChanged();
                OnPropertyChanged(nameof(CardOpacityPercent));
            }
        }

        [JsonIgnore] public int CardOpacityPercent => (int)Math.Round(CardOpacity * 100);

        public string TextPrimaryHex
        {
            get => _textPrimaryHex;
            set { _textPrimaryHex = value ?? "#F8FAFC"; OnPropertyChanged(); }
        }

        public string TilePointsColorHex
        {
            get => _tilePointsColorHex;
            set { _tilePointsColorHex = value ?? "#F8FAFC"; OnPropertyChanged(); }
        }

        public TileVisualStyle TileStyle
        {
            get => _tileStyle;
            set { _tileStyle = value; OnPropertyChanged(); }
        }

        public CategoryHeaderStyle CategoryHeaderStyle
        {
            get => _categoryHeaderStyle;
            set { _categoryHeaderStyle = value; OnPropertyChanged(); }
        }

        public HeaderVisualStyle HeaderStyle
        {
            get => _headerStyle;
            set { _headerStyle = value; OnPropertyChanged(); }
        }

        public string FontFamilyName
        {
            get => _fontFamilyName;
            set { _fontFamilyName = string.IsNullOrWhiteSpace(value) ? "Segoe UI" : value; OnPropertyChanged(); }
        }

        public double TileCornerRadius
        {
            get => _tileCornerRadius;
            set { _tileCornerRadius = Math.Clamp(value, 0, 28); OnPropertyChanged(); }
        }

        public double TileFontSize
        {
            get => _tileFontSize;
            set { _tileFontSize = Math.Clamp(value, 20, 54); OnPropertyChanged(); }
        }

        public bool UseCategoryColors
        {
            get => _useCategoryColors;
            set { _useCategoryColors = value; OnPropertyChanged(); }
        }

        public string StreamLogoPath
        {
            get => _streamLogoPath;
            set
            {
                _streamLogoPath = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasStreamLogo));
                OnPropertyChanged(nameof(StreamLogoFileName));
            }
        }

        [JsonIgnore] public bool HasStreamLogo => !string.IsNullOrWhiteSpace(StreamLogoPath);
        [JsonIgnore] public string StreamLogoFileName => HasStreamLogo ? System.IO.Path.GetFileName(StreamLogoPath) : LocalizationService.T("Kein Logo gewählt", "No logo selected");

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(BgImageFileName));
            OnPropertyChanged(nameof(StreamLogoFileName));
        }

        public string StreamSponsorText
        {
            get => _streamSponsorText;
            set
            {
                _streamSponsorText = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasStreamSponsor));
            }
        }

        [JsonIgnore] public bool HasStreamSponsor => !string.IsNullOrWhiteSpace(StreamSponsorText);

        public bool UseChromaKeyBackground
        {
            get => _useChromaKeyBackground;
            set { if (_useChromaKeyBackground != value) { _useChromaKeyBackground = value; OnPropertyChanged(); } }
        }

        public bool ShowSafeAreaGuides
        {
            get => _showSafeAreaGuides;
            set { if (_showSafeAreaGuides != value) { _showSafeAreaGuides = value; OnPropertyChanged(); } }
        }

        public string IntermissionHeadline
        {
            get => _intermissionHeadline;
            set { _intermissionHeadline = string.IsNullOrWhiteSpace(value) ? "GLEICH GEHT'S WEITER" : value; OnPropertyChanged(); }
        }

        public string IntermissionSubtitle
        {
            get => _intermissionSubtitle;
            set { _intermissionSubtitle = value ?? string.Empty; OnPropertyChanged(); }
        }

        public void CopyFrom(QuizDesignSettings other)
        {
            PresetName = other.PresetName;
            BackgroundMode = other.BackgroundMode;
            BgColor1Hex = other.BgColor1Hex;
            BgColor2Hex = other.BgColor2Hex;
            BgGradientAngle = other.BgGradientAngle;
            BgImagePath = other.BgImagePath;
            BgImageDimOpacity = other.BgImageDimOpacity;
            ShowAmbientSpotlights = other.ShowAmbientSpotlights;
            PrimaryAccentHex = other.PrimaryAccentHex;
            SecondaryAccentHex = other.SecondaryAccentHex;
            CardSurfaceHex = other.CardSurfaceHex;
            CardOpacity = other.CardOpacity;
            TextPrimaryHex = other.TextPrimaryHex;
            TilePointsColorHex = other.TilePointsColorHex;
            TileStyle = other.TileStyle;
            CategoryHeaderStyle = other.CategoryHeaderStyle;
            HeaderStyle = other.HeaderStyle;
            FontFamilyName = other.FontFamilyName;
            TileCornerRadius = other.TileCornerRadius;
            TileFontSize = other.TileFontSize;
            UseCategoryColors = other.UseCategoryColors;
            StreamLogoPath = other.StreamLogoPath;
            StreamSponsorText = other.StreamSponsorText;
            UseChromaKeyBackground = other.UseChromaKeyBackground;
            ShowSafeAreaGuides = other.ShowSafeAreaGuides;
            IntermissionHeadline = other.IntermissionHeadline;
            IntermissionSubtitle = other.IntermissionSubtitle;
        }

        public static List<DesignPresetInfo> GetBuiltInPresets() => new()
        {
            new DesignPresetInfo
            {
                Id = "midnight",
                Name = "Midnight Studio",
                SubtitleDe = "Modernes Late-Night-Audio-Design",
                SubtitleEn = "Modern late-night studio design",
                Swatch1 = "#0B1122", Swatch2 = "#38BDF8", Swatch3 = "#A855F7",
                Apply = d =>
                {
                    d.PresetName = "Midnight Studio";
                    d.BackgroundMode = BackgroundMode.LinearGradient;
                    d.BgColor1Hex = "#070A13"; d.BgColor2Hex = "#101A33"; d.BgGradientAngle = 135;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#38BDF8"; d.SecondaryAccentHex = "#A855F7";
                    d.CardSurfaceHex = "#11192C"; d.CardOpacity = 0.86;
                    d.TextPrimaryHex = "#F8FAFC"; d.TilePointsColorHex = "#F8FAFC";
                    d.TileStyle = TileVisualStyle.JewelGradient;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.AccentTopBar;
                    d.HeaderStyle = HeaderVisualStyle.StudioGlass;
                    d.FontFamilyName = "Segoe UI";
                    d.TileCornerRadius = 12; d.TileFontSize = 32; d.UseCategoryColors = true;
                }
            },
            new DesignPresetInfo
            {
                Id = "tvgold",
                Name = "TV-Show Gala",
                SubtitleDe = "Königsblau & edles Show-Gold",
                SubtitleEn = "Royal blue & elegant show gold",
                Swatch1 = "#081235", Swatch2 = "#FACC15", Swatch3 = "#3B82F6",
                Apply = d =>
                {
                    d.PresetName = "TV-Show Gala";
                    d.BackgroundMode = BackgroundMode.RadialGradient;
                    d.BgColor1Hex = "#112257"; d.BgColor2Hex = "#04081A"; d.BgGradientAngle = 135;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#FACC15"; d.SecondaryAccentHex = "#3B82F6";
                    d.CardSurfaceHex = "#0B1536"; d.CardOpacity = 0.92;
                    d.TextPrimaryHex = "#F8FAFC"; d.TilePointsColorHex = "#FDE047";
                    d.TileStyle = TileVisualStyle.ClassicTvGold;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.NeonFrame;
                    d.HeaderStyle = HeaderVisualStyle.TvBroadcast;
                    d.FontFamilyName = "Bahnschrift";
                    d.TileCornerRadius = 16; d.TileFontSize = 34; d.UseCategoryColors = false;
                }
            },
            new DesignPresetInfo
            {
                Id = "jeopardy",
                Name = "Jeopardy Classic",
                SubtitleDe = "Kultiges Quiz-Blau & goldene Werte",
                SubtitleEn = "Iconic quiz blue & golden points",
                Swatch1 = "#0A1E5E", Swatch2 = "#FBBF24", Swatch3 = "#2563EB",
                Apply = d =>
                {
                    d.PresetName = "Jeopardy Classic";
                    d.BackgroundMode = BackgroundMode.LinearGradient;
                    d.BgColor1Hex = "#050B24"; d.BgColor2Hex = "#0C1E59"; d.BgGradientAngle = 180;
                    d.ShowAmbientSpotlights = false;
                    d.PrimaryAccentHex = "#2563EB"; d.SecondaryAccentHex = "#FBBF24";
                    d.CardSurfaceHex = "#091540"; d.CardOpacity = 0.96;
                    d.TextPrimaryHex = "#FFFFFF"; d.TilePointsColorHex = "#FCD34D";
                    d.TileStyle = TileVisualStyle.SolidFlat;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.SolidAccent;
                    d.HeaderStyle = HeaderVisualStyle.TvBroadcast;
                    d.FontFamilyName = "Bahnschrift";
                    d.TileCornerRadius = 6; d.TileFontSize = 36; d.UseCategoryColors = false;
                }
            },
            new DesignPresetInfo
            {
                Id = "cyberpunk",
                Name = "Cyber Neon",
                SubtitleDe = "Esports & Gaming-Show Vibe",
                SubtitleEn = "Esports & gaming show vibe",
                Swatch1 = "#0B0618", Swatch2 = "#22D3EE", Swatch3 = "#EC4899",
                Apply = d =>
                {
                    d.PresetName = "Cyber Neon";
                    d.BackgroundMode = BackgroundMode.LinearGradient;
                    d.BgColor1Hex = "#090414"; d.BgColor2Hex = "#1A0A2E"; d.BgGradientAngle = 120;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#22D3EE"; d.SecondaryAccentHex = "#EC4899";
                    d.CardSurfaceHex = "#120B24"; d.CardOpacity = 0.88;
                    d.TextPrimaryHex = "#F0FDFA"; d.TilePointsColorHex = "#67E8F9";
                    d.TileStyle = TileVisualStyle.NeonOutline;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.NeonFrame;
                    d.HeaderStyle = HeaderVisualStyle.FloatingPills;
                    d.FontFamilyName = "Consolas";
                    d.TileCornerRadius = 6; d.TileFontSize = 32; d.UseCategoryColors = true;
                }
            },
            new DesignPresetInfo
            {
                Id = "pubquiz",
                Name = "Cozy Pub-Quiz",
                SubtitleDe = "Warmes Lounge-Holz & Bernstein",
                SubtitleEn = "Warm lounge wood & amber glow",
                Swatch1 = "#1A130E", Swatch2 = "#F59E0B", Swatch3 = "#10B981",
                Apply = d =>
                {
                    d.PresetName = "Cozy Pub-Quiz";
                    d.BackgroundMode = BackgroundMode.LinearGradient;
                    d.BgColor1Hex = "#140F0C"; d.BgColor2Hex = "#261B14"; d.BgGradientAngle = 145;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#F59E0B"; d.SecondaryAccentHex = "#10B981";
                    d.CardSurfaceHex = "#1F1712"; d.CardOpacity = 0.92;
                    d.TextPrimaryHex = "#FEF3C7"; d.TilePointsColorHex = "#FDE68A";
                    d.TileStyle = TileVisualStyle.JewelGradient;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.MinimalUnderline;
                    d.HeaderStyle = HeaderVisualStyle.StudioGlass;
                    d.FontFamilyName = "Georgia";
                    d.TileCornerRadius = 18; d.TileFontSize = 31; d.UseCategoryColors = true;
                }
            },
            new DesignPresetInfo
            {
                Id = "cinema",
                Name = "Cinema Noir",
                SubtitleDe = "Kino-Atmosphäre für Film-Quizze",
                SubtitleEn = "Cinema atmosphere for movie quizzes",
                Swatch1 = "#0D0E12", Swatch2 = "#EF4444", Swatch3 = "#F59E0B",
                Apply = d =>
                {
                    d.PresetName = "Cinema Noir";
                    d.BackgroundMode = BackgroundMode.RadialGradient;
                    d.BgColor1Hex = "#1E1419"; d.BgColor2Hex = "#08090C"; d.BgGradientAngle = 135;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#EF4444"; d.SecondaryAccentHex = "#F59E0B";
                    d.CardSurfaceHex = "#14151B"; d.CardOpacity = 0.90;
                    d.TextPrimaryHex = "#F8FAFC"; d.TilePointsColorHex = "#FCA5A5";
                    d.TileStyle = TileVisualStyle.FrostedGlass;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.AccentTopBar;
                    d.HeaderStyle = HeaderVisualStyle.MinimalBar;
                    d.FontFamilyName = "Trebuchet MS";
                    d.TileCornerRadius = 10; d.TileFontSize = 33; d.UseCategoryColors = false;
                }
            },
            new DesignPresetInfo
            {
                Id = "synthwave",
                Name = "Retro Synthwave",
                SubtitleDe = "80er Sunset-Farben & Arcade-Glow",
                SubtitleEn = "80s sunset colors & arcade glow",
                Swatch1 = "#160728", Swatch2 = "#F43F5E", Swatch3 = "#FB923C",
                Apply = d =>
                {
                    d.PresetName = "Retro Synthwave";
                    d.BackgroundMode = BackgroundMode.LinearGradient;
                    d.BgColor1Hex = "#140626"; d.BgColor2Hex = "#340E3B"; d.BgGradientAngle = 165;
                    d.ShowAmbientSpotlights = true;
                    d.PrimaryAccentHex = "#FB923C"; d.SecondaryAccentHex = "#F43F5E";
                    d.CardSurfaceHex = "#1D0C33"; d.CardOpacity = 0.85;
                    d.TextPrimaryHex = "#FFF7ED"; d.TilePointsColorHex = "#FDBA74";
                    d.TileStyle = TileVisualStyle.NeonOutline;
                    d.CategoryHeaderStyle = CategoryHeaderStyle.MinimalUnderline;
                    d.HeaderStyle = HeaderVisualStyle.FloatingPills;
                    d.FontFamilyName = "Bahnschrift";
                    d.TileCornerRadius = 14; d.TileFontSize = 33; d.UseCategoryColors = true;
                }
            }
        };

        public static List<GradientPresetInfo> GetGradientPresets() => new()
        {
            new() { Name = "Deep Space", Color1Hex = "#070A13", Color2Hex = "#111E3B", Angle = 135 },
            new() { Name = "Aurora Night", Color1Hex = "#071426", Color2Hex = "#1E113A", Angle = 120 },
            new() { Name = "Velvet Wine", Color1Hex = "#170914", Color2Hex = "#2E1025", Angle = 145 },
            new() { Name = "Emerald Dusk", Color1Hex = "#071716", Color2Hex = "#0E2930", Angle = 135 },
            new() { Name = "Warm Espresso", Color1Hex = "#140E0A", Color2Hex = "#291C13", Angle = 160 },
            new() { Name = "Royal Arena", Color1Hex = "#060E2B", Color2Hex = "#142B6E", Angle = 180 }
        };

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
