// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace QuizEngine.ViewModels
{
    public enum ToastKind
    {
        Info,
        Success,
        Warning,
        Error
    }

    // U1: Nicht-blockierende Toast-/Snackbar-Benachrichtigung mit optionalem Rückgängig-/Sprung-Button
    public sealed class ToastNotification
    {
        public string Message { get; init; } = string.Empty;
        public ToastKind Kind { get; init; } = ToastKind.Info;
        public string? ActionLabel { get; init; }
        public Action? ActionCallback { get; init; }

        public bool HasAction => !string.IsNullOrWhiteSpace(ActionLabel) && ActionCallback != null;

        public string Icon => Kind switch
        {
            ToastKind.Success => "✔",
            ToastKind.Warning => "⚠",
            ToastKind.Error => "✖",
            _ => "ℹ"
        };

        public string AccentHex => Kind switch
        {
            ToastKind.Success => "#22C55E",
            ToastKind.Warning => "#F59E0B",
            ToastKind.Error => "#F43F5E",
            _ => "#38BDF8"
        };

        public string BackgroundHex => Kind switch
        {
            ToastKind.Success => "#0D2A20",
            ToastKind.Warning => "#2E200B",
            ToastKind.Error => "#31111C",
            _ => "#0F1D36"
        };
    }
}
