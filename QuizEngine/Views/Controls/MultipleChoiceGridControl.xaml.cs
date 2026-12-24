// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace QuizEngine.Views.Controls
{
    public partial class MultipleChoiceGridControl : UserControl
    {
        public static readonly DependencyProperty OptionAProperty = DependencyProperty.Register(nameof(OptionA), typeof(string), typeof(MultipleChoiceGridControl), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty OptionBProperty = DependencyProperty.Register(nameof(OptionB), typeof(string), typeof(MultipleChoiceGridControl), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty OptionCProperty = DependencyProperty.Register(nameof(OptionC), typeof(string), typeof(MultipleChoiceGridControl), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty OptionDProperty = DependencyProperty.Register(nameof(OptionD), typeof(string), typeof(MultipleChoiceGridControl), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty CorrectIndexProperty = DependencyProperty.Register(nameof(CorrectIndex), typeof(int), typeof(MultipleChoiceGridControl), new PropertyMetadata(-1));
        public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(MultipleChoiceGridControl), new PropertyMetadata(-1));
        public static readonly DependencyProperty IsRevealProperty = DependencyProperty.Register(nameof(IsReveal), typeof(bool), typeof(MultipleChoiceGridControl), new PropertyMetadata(false));
        public static readonly DependencyProperty IsOptionAEliminatedProperty = DependencyProperty.Register(nameof(IsOptionAEliminated), typeof(bool), typeof(MultipleChoiceGridControl), new PropertyMetadata(false));
        public static readonly DependencyProperty IsOptionBEliminatedProperty = DependencyProperty.Register(nameof(IsOptionBEliminated), typeof(bool), typeof(MultipleChoiceGridControl), new PropertyMetadata(false));
        public static readonly DependencyProperty IsOptionCEliminatedProperty = DependencyProperty.Register(nameof(IsOptionCEliminated), typeof(bool), typeof(MultipleChoiceGridControl), new PropertyMetadata(false));
        public static readonly DependencyProperty IsOptionDEliminatedProperty = DependencyProperty.Register(nameof(IsOptionDEliminated), typeof(bool), typeof(MultipleChoiceGridControl), new PropertyMetadata(false));
        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(nameof(Columns), typeof(int), typeof(MultipleChoiceGridControl), new PropertyMetadata(2));
        public static readonly DependencyProperty OptionFontSizeProperty = DependencyProperty.Register(nameof(OptionFontSize), typeof(double), typeof(MultipleChoiceGridControl), new PropertyMetadata(18.0));
        public static readonly DependencyProperty CardPaddingProperty = DependencyProperty.Register(nameof(CardPadding), typeof(Thickness), typeof(MultipleChoiceGridControl), new PropertyMetadata(new Thickness(14, 9, 14, 9)));

        public string OptionA { get => (string)GetValue(OptionAProperty); set => SetValue(OptionAProperty, value); }
        public string OptionB { get => (string)GetValue(OptionBProperty); set => SetValue(OptionBProperty, value); }
        public string OptionC { get => (string)GetValue(OptionCProperty); set => SetValue(OptionCProperty, value); }
        public string OptionD { get => (string)GetValue(OptionDProperty); set => SetValue(OptionDProperty, value); }
        public int CorrectIndex { get => (int)GetValue(CorrectIndexProperty); set => SetValue(CorrectIndexProperty, value); }
        public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
        public bool IsReveal { get => (bool)GetValue(IsRevealProperty); set => SetValue(IsRevealProperty, value); }
        public bool IsOptionAEliminated { get => (bool)GetValue(IsOptionAEliminatedProperty); set => SetValue(IsOptionAEliminatedProperty, value); }
        public bool IsOptionBEliminated { get => (bool)GetValue(IsOptionBEliminatedProperty); set => SetValue(IsOptionBEliminatedProperty, value); }
        public bool IsOptionCEliminated { get => (bool)GetValue(IsOptionCEliminatedProperty); set => SetValue(IsOptionCEliminatedProperty, value); }
        public bool IsOptionDEliminated { get => (bool)GetValue(IsOptionDEliminatedProperty); set => SetValue(IsOptionDEliminatedProperty, value); }
        public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
        public double OptionFontSize { get => (double)GetValue(OptionFontSizeProperty); set => SetValue(OptionFontSizeProperty, value); }
        public Thickness CardPadding { get => (Thickness)GetValue(CardPaddingProperty); set => SetValue(CardPaddingProperty, value); }

        public MultipleChoiceGridControl()
        {
            InitializeComponent();
        }
    }
}
