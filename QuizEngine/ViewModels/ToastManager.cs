// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2: Eigenständiger Toast-/Snackbar-Koordinator (CommunityToolkit.Mvvm)
    public sealed partial class ToastManager : ToolkitObservableObject, IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly Action<Action> _dispatchToUi;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasActiveToast))]
        private ToastNotification? _activeToast;

        public bool HasActiveToast => ActiveToast != null;

        public ToastManager(Action<Action> dispatchToUi)
        {
            _dispatchToUi = dispatchToUi;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            _timer.Tick += (_, _) => Dismiss();
        }

        public void Show(
            string message,
            ToastKind kind = ToastKind.Info,
            string? actionLabel = null,
            Action? actionCallback = null,
            double durationSeconds = 4.5)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            _dispatchToUi(() =>
            {
                _timer.Stop();
                ActiveToast = new ToastNotification
                {
                    Message = message,
                    Kind = kind,
                    ActionLabel = actionLabel,
                    ActionCallback = actionCallback
                };
                double effectiveSeconds = actionCallback != null ? Math.Max(durationSeconds, 6.0) : durationSeconds;
                _timer.Interval = TimeSpan.FromSeconds(Math.Clamp(effectiveSeconds, 2.0, 12.0));
                _timer.Start();
            });
        }

        public void Dismiss()
        {
            _timer.Stop();
            ActiveToast = null;
        }

        public void InvokeAction()
        {
            var cb = ActiveToast?.ActionCallback;
            Dismiss();
            cb?.Invoke();
        }

        public void Dispose()
        {
            _timer.Stop();
        }
    }
}
