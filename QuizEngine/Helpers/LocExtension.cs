// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows.Data;
using System.Windows.Markup;
using QuizEngine.Services;

namespace QuizEngine.Helpers
{
    // U11: WPF-MarkupExtension für sofortige Live-Lokalisierung (DE/EN) überall im XAML (inkl. DataTemplates & ContextMenus)
    [MarkupExtensionReturnType(typeof(object))]
    public sealed class LocExtension : MarkupExtension
    {
        public string Key { get; set; } = string.Empty;

        public LocExtension()
        {
        }

        public LocExtension(string key)
        {
            Key = key ?? string.Empty;
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new Binding($"[{Key}]")
            {
                Source = LocalizationService.Instance,
                Mode = BindingMode.OneWay
            };
            return binding.ProvideValue(serviceProvider);
        }
    }
}
