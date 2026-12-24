// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;

namespace QuizEngine.ViewModels
{
    public sealed class DesignStudioViewModel : ObservableObject
    {
        private readonly Func<QuizDesignSettings> _getDesign;
        private readonly Action<string> _onStatus;
        private readonly Action _onDesignModified;
        private readonly IDialogService _dialogService;
        private readonly IUiDispatcher _dispatcher;

        private ColorSlot _activeColorSlot = ColorSlot.Bg1;
        private int _previewTab; // 0 = Board, 1 = Frage, 2 = Auflösung
        private int _activeToolSection; // 0 = Vorlagen, 1 = Hintergrund, 2 = Farben, 3 = Elemente & Schrift
        private bool _isToolDrawerOpen = true;
        private bool _updatingColorSliders;
        private int _editorColorR = 7;
        private int _editorColorG = 10;
        private int _editorColorB = 19;
        private string _editorColorHex = "#070A13";

        public QuizDesignSettings Design => _getDesign();

        public List<DesignPresetInfo> DesignPresets { get; } = QuizDesignSettings.GetBuiltInPresets();
        public List<GradientPresetInfo> GradientPresets { get; } = QuizDesignSettings.GetGradientPresets();
        public List<string> AvailableFonts { get; } = new() { "Segoe UI", "Bahnschrift", "Trebuchet MS", "Georgia", "Consolas" };
        public List<string> QuickColorSwatches { get; } = new()
        {
            "#070A13", "#0F172A", "#101A33", "#1A0A2E", "#1F1410",
            "#091540", "#38BDF8", "#6366F1", "#A855F7", "#EC4899",
            "#EF4444", "#F59E0B", "#FACC15", "#22C55E", "#F8FAFC"
        };

        public ColorSlot ActiveColorSlot
        {
            get => _activeColorSlot;
            set
            {
                if (_activeColorSlot == value) return;
                _activeColorSlot = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ActiveColorSlotLabel));
                LoadSlidersFromActiveColorSlot();
            }
        }

        public string ActiveColorSlotLabel => ActiveColorSlot switch
        {
            ColorSlot.Bg1 => LocalizationService.T("Hintergrund Farbe 1", "Background Color 1"),
            ColorSlot.Bg2 => LocalizationService.T("Hintergrund Farbe 2 (Verlauf)", "Background Color 2 (Gradient)"),
            ColorSlot.Primary => LocalizationService.T("Haupt-Akzentfarbe", "Primary Accent Color"),
            ColorSlot.Secondary => LocalizationService.T("Zweit-Akzentfarbe", "Secondary Accent Color"),
            ColorSlot.Card => LocalizationService.T("Karten- & Panel-Fläche", "Card & Panel Surface"),
            ColorSlot.Points => LocalizationService.T("Punkte-Farbe auf Kacheln", "Tile Points Color"),
            ColorSlot.Text => LocalizationService.T("Haupt-Textfarbe", "Primary Text Color"),
            _ => LocalizationService.T("Farbe", "Color")
        };

        public int EditorColorR
        {
            get => _editorColorR;
            set
            {
                int c = Math.Clamp(value, 0, 255);
                if (_editorColorR == c) return;
                _editorColorR = c;
                OnPropertyChanged();
                if (!_updatingColorSliders) PushSlidersToActiveColorSlot();
            }
        }

        public int EditorColorG
        {
            get => _editorColorG;
            set
            {
                int c = Math.Clamp(value, 0, 255);
                if (_editorColorG == c) return;
                _editorColorG = c;
                OnPropertyChanged();
                if (!_updatingColorSliders) PushSlidersToActiveColorSlot();
            }
        }

        public int EditorColorB
        {
            get => _editorColorB;
            set
            {
                int c = Math.Clamp(value, 0, 255);
                if (_editorColorB == c) return;
                _editorColorB = c;
                OnPropertyChanged();
                if (!_updatingColorSliders) PushSlidersToActiveColorSlot();
            }
        }

        public string EditorColorHex
        {
            get => _editorColorHex;
            set
            {
                _editorColorHex = value ?? "#070A13";
                OnPropertyChanged();
                if (!_updatingColorSliders && _editorColorHex.Trim().Length is 7 or 9)
                {
                    try
                    {
                        var parsed = ColorConverter.ConvertFromString(_editorColorHex.Trim());
                        if (parsed is Color col)
                        {
                            _updatingColorSliders = true;
                            _editorColorR = col.R;
                            _editorColorG = col.G;
                            _editorColorB = col.B;
                            OnPropertyChanged(nameof(EditorColorR));
                            OnPropertyChanged(nameof(EditorColorG));
                            OnPropertyChanged(nameof(EditorColorB));
                            _updatingColorSliders = false;
                            ApplyHexToActiveColorSlot($"#{col.R:X2}{col.G:X2}{col.B:X2}");
                        }
                    }
                    catch (FormatException)
                    {
                        // Nutzer tippt noch unvollständigen Hex-Code (z. B. "#38B")
                    }
                }
            }
        }

        public int PreviewTab
        {
            get => _previewTab;
            set
            {
                int c = Math.Clamp(value, 0, 2);
                if (_previewTab == c) return;
                _previewTab = c;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPreviewBoard));
                OnPropertyChanged(nameof(IsPreviewQuestion));
                OnPropertyChanged(nameof(IsPreviewReveal));
            }
        }

        public bool IsPreviewBoard => PreviewTab == 0;
        public bool IsPreviewQuestion => PreviewTab == 1;
        public bool IsPreviewReveal => PreviewTab == 2;

        public int ActiveToolSection
        {
            get => _activeToolSection;
            set
            {
                int c = Math.Clamp(value, 0, 3);
                if (_activeToolSection == c) return;
                _activeToolSection = c;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSectionPresets));
                OnPropertyChanged(nameof(IsSectionBackground));
                OnPropertyChanged(nameof(IsSectionColors));
                OnPropertyChanged(nameof(IsSectionElements));
                if (_activeToolSection == 2) LoadSlidersFromActiveColorSlot();
            }
        }

        public bool IsSectionPresets => ActiveToolSection == 0;
        public bool IsSectionBackground => ActiveToolSection == 1;
        public bool IsSectionColors => ActiveToolSection == 2;
        public bool IsSectionElements => ActiveToolSection == 3;

        public bool IsToolDrawerOpen
        {
            get => _isToolDrawerOpen;
            set { if (_isToolDrawerOpen != value) { _isToolDrawerOpen = value; OnPropertyChanged(); } }
        }

        // U9: WCAG 2.1 Kontrast-Feedback (Textfarbe gegen Kartenfläche)
        public double TextContrastRatio
        {
            get
            {
                var fg = ColorPaletteHelper.ParseHex(Design.TextPrimaryHex, Colors.White);
                var bg = ColorPaletteHelper.ParseHex(Design.CardSurfaceHex, ColorPaletteHelper.StudioDarkBase);
                return ColorPaletteHelper.ComputeContrastRatio(fg, bg);
            }
        }

        public bool HasLowTextContrastWarning => TextContrastRatio < 4.5;

        public string TextContrastRatioLabel
        {
            get
            {
                double ratio = TextContrastRatio;
                string ratioStr = ratio.ToString("0.0", CultureInfo.CurrentCulture);
                if (ratio >= 7.0) return LocalizationService.T($"✔ Kontrast {ratioStr}:1 (WCAG AAA)", $"✔ Contrast {ratioStr}:1 (WCAG AAA)");
                if (ratio >= 4.5) return LocalizationService.T($"✔ Kontrast {ratioStr}:1 (WCAG AA)", $"✔ Contrast {ratioStr}:1 (WCAG AA)");
                return LocalizationService.T($"⚠ Niedriger Kontrast {ratioStr}:1 (< 4,5:1)", $"⚠ Low contrast {ratioStr}:1 (< 4.5:1)");
            }
        }

        public void RefreshLocalizedLabels()
        {
            OnPropertyChanged(nameof(ActiveColorSlotLabel));
            NotifyContrastChanged();
            foreach (var preset in DesignPresets)
                preset.RefreshLocalizedLabels();
        }

        public void NotifyContrastChanged()
        {
            OnPropertyChanged(nameof(TextContrastRatio));
            OnPropertyChanged(nameof(HasLowTextContrastWarning));
            OnPropertyChanged(nameof(TextContrastRatioLabel));
        }

        public ICommand SetPreviewTabCommand { get; }
        public ICommand SelectToolSectionCommand { get; }
        public ICommand ToggleToolDrawerCommand { get; }
        public ICommand ApplyDesignPresetCommand { get; }
        public ICommand ApplyGradientPresetCommand { get; }
        public ICommand SetBackgroundModeCommand { get; }
        public ICommand SetTileStyleCommand { get; }
        public ICommand SetCategoryHeaderStyleCommand { get; }
        public ICommand SetHeaderStyleCommand { get; }
        public ICommand SetFontFamilyCommand { get; }
        public ICommand SelectColorSlotCommand { get; }
        public ICommand ApplyQuickSwatchCommand { get; }
        public ICommand BrowseBackgroundImageCommand { get; }
        public ICommand ClearBackgroundImageCommand { get; }
        public ICommand ResetDesignCommand { get; }

        public DesignStudioViewModel(
            Func<QuizDesignSettings> getDesign,
            Action<string> onStatus,
            Action onDesignModified,
            IDialogService? dialogService = null,
            IUiDispatcher? dispatcher = null)
        {
            _getDesign = getDesign;
            _onStatus = onStatus;
            _onDesignModified = onDesignModified;
            _dialogService = dialogService ?? new WpfDialogService();
            _dispatcher = dispatcher ?? ImmediateUiDispatcher.Instance;

            SetPreviewTabCommand = new RelayCommand(p =>
            {
                if (p != null && int.TryParse(p.ToString(), out int tab)) PreviewTab = tab;
            });

            SelectToolSectionCommand = new RelayCommand(p =>
            {
                if (p != null && int.TryParse(p.ToString(), out int sec))
                {
                    if (IsToolDrawerOpen && ActiveToolSection == sec)
                    {
                        IsToolDrawerOpen = false;
                    }
                    else
                    {
                        ActiveToolSection = sec;
                        IsToolDrawerOpen = true;
                    }
                }
            });

            ToggleToolDrawerCommand = new RelayCommand(_ => IsToolDrawerOpen = !IsToolDrawerOpen);

            ApplyDesignPresetCommand = new RelayCommand(p =>
            {
                if (p is DesignPresetInfo preset)
                {
                    preset.Apply(Design);
                    LoadSlidersFromActiveColorSlot();
                    NotifyContrastChanged();
                    _onStatus($"Design-Vorlage „{preset.Name}“ angewendet.");
                    _onDesignModified();
                }
            });

            ApplyGradientPresetCommand = new RelayCommand(p =>
            {
                if (p is GradientPresetInfo gp)
                {
                    Design.BackgroundMode = BackgroundMode.LinearGradient;
                    Design.BgColor1Hex = gp.Color1Hex;
                    Design.BgColor2Hex = gp.Color2Hex;
                    Design.BgGradientAngle = gp.Angle;
                    Design.PresetName = $"Verlauf: {gp.Name}";
                    LoadSlidersFromActiveColorSlot();
                    NotifyContrastChanged();
                    _onStatus(LocalizationService.T($"Farbverlauf „{gp.Name}“ übernommen.", $"Gradient \"{gp.Name}\" applied."));
                    _onDesignModified();
                }
            });

            SetBackgroundModeCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<BackgroundMode>(p.ToString(), true, out var mode))
                {
                    Design.BackgroundMode = mode;
                    Design.PresetName = "Benutzerdefiniert";
                    _onDesignModified();
                }
            });

            SetTileStyleCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<TileVisualStyle>(p.ToString(), true, out var style))
                {
                    Design.TileStyle = style;
                    Design.PresetName = "Benutzerdefiniert";
                    _onDesignModified();
                }
            });

            SetCategoryHeaderStyleCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<CategoryHeaderStyle>(p.ToString(), true, out var style))
                {
                    Design.CategoryHeaderStyle = style;
                    Design.PresetName = "Benutzerdefiniert";
                    _onDesignModified();
                }
            });

            SetHeaderStyleCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<HeaderVisualStyle>(p.ToString(), true, out var style))
                {
                    Design.HeaderStyle = style;
                    Design.PresetName = "Benutzerdefiniert";
                    _onDesignModified();
                }
            });

            SetFontFamilyCommand = new RelayCommand(p =>
            {
                if (p is string font && !string.IsNullOrWhiteSpace(font))
                {
                    Design.FontFamilyName = font;
                    Design.PresetName = "Benutzerdefiniert";
                    _onDesignModified();
                }
            });

            SelectColorSlotCommand = new RelayCommand(p =>
            {
                if (p != null && Enum.TryParse<ColorSlot>(p.ToString(), true, out var slot))
                {
                    ActiveColorSlot = slot;
                }
            });

            ApplyQuickSwatchCommand = new RelayCommand(p =>
            {
                if (p is string hex && !string.IsNullOrWhiteSpace(hex))
                {
                    ApplyHexToActiveColorSlot(hex);
                    LoadSlidersFromActiveColorSlot();
                }
            });

            BrowseBackgroundImageCommand = new RelayCommand(_ => BrowseBackgroundImage());
            ClearBackgroundImageCommand = new RelayCommand(_ => ClearBackgroundImage(), _ => Design.HasBgImage);
            ResetDesignCommand = new RelayCommand(_ => ResetDesign());
        }

        public void RefreshFromPackage()
        {
            OnPropertyChanged(nameof(Design));
            LoadSlidersFromActiveColorSlot();
            NotifyContrastChanged();
        }

        public void LoadSlidersFromActiveColorSlot()
        {
            string hex = GetHexFromActiveColorSlot();
            var c = ColorPaletteHelper.ParseHex(hex, Color.FromRgb(15, 23, 42));
            _updatingColorSliders = true;
            _editorColorR = c.R;
            _editorColorG = c.G;
            _editorColorB = c.B;
            _editorColorHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            OnPropertyChanged(nameof(EditorColorR));
            OnPropertyChanged(nameof(EditorColorG));
            OnPropertyChanged(nameof(EditorColorB));
            OnPropertyChanged(nameof(EditorColorHex));
            _updatingColorSliders = false;
        }

        private string GetHexFromActiveColorSlot() => ActiveColorSlot switch
        {
            ColorSlot.Bg1 => Design.BgColor1Hex,
            ColorSlot.Bg2 => Design.BgColor2Hex,
            ColorSlot.Primary => Design.PrimaryAccentHex,
            ColorSlot.Secondary => Design.SecondaryAccentHex,
            ColorSlot.Card => Design.CardSurfaceHex,
            ColorSlot.Points => Design.TilePointsColorHex,
            ColorSlot.Text => Design.TextPrimaryHex,
            _ => Design.BgColor1Hex
        };

        private void ApplyHexToActiveColorSlot(string hex)
        {
            switch (ActiveColorSlot)
            {
                case ColorSlot.Bg1: Design.BgColor1Hex = hex; break;
                case ColorSlot.Bg2: Design.BgColor2Hex = hex; break;
                case ColorSlot.Primary: Design.PrimaryAccentHex = hex; break;
                case ColorSlot.Secondary: Design.SecondaryAccentHex = hex; break;
                case ColorSlot.Card: Design.CardSurfaceHex = hex; break;
                case ColorSlot.Points: Design.TilePointsColorHex = hex; break;
                case ColorSlot.Text: Design.TextPrimaryHex = hex; break;
            }
            Design.PresetName = "Benutzerdefiniert";
            NotifyContrastChanged();
            _onDesignModified();
        }

        private void PushSlidersToActiveColorSlot()
        {
            string hex = $"#{EditorColorR:X2}{EditorColorG:X2}{EditorColorB:X2}";
            _updatingColorSliders = true;
            _editorColorHex = hex;
            OnPropertyChanged(nameof(EditorColorHex));
            _updatingColorSliders = false;
            ApplyHexToActiveColorSlot(hex);
        }

        private void BrowseBackgroundImage()
        {
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Hintergrundbild für das Stream-Design auswählen", "Select background image for stream design"),
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|Alle Dateien (*.*)|*.*"
            });
            if (!string.IsNullOrWhiteSpace(selected))
            {
                Design.BgImagePath = selected;
                Design.BackgroundMode = BackgroundMode.Image;
                Design.PresetName = "Eigenes Hintergrundbild";
                _onStatus($"Hintergrundbild geladen: {Path.GetFileName(selected)}");
                _onDesignModified();
                _dispatcher.InvalidateCommands();
            }
        }

        private void ClearBackgroundImage()
        {
            Design.BgImagePath = string.Empty;
            if (Design.BackgroundMode == BackgroundMode.Image)
            {
                Design.BackgroundMode = BackgroundMode.LinearGradient;
            }
            _onStatus("Hintergrundbild entfernt.");
            _onDesignModified();
            _dispatcher.InvalidateCommands();
        }

        private void ResetDesign()
        {
            Design.BgImagePath = string.Empty;
            DesignPresets[0].Apply(Design);
            LoadSlidersFromActiveColorSlot();
            NotifyContrastChanged();
            _onStatus("Standard-Design „Midnight Studio“ wiederhergestellt.");
            _onDesignModified();
            _dispatcher.InvalidateCommands();
        }
    }
}
