// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using QuizEngine.Services.Abstractions;
using ToolkitObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace QuizEngine.ViewModels
{
    // W1 / W2 / W3: Eigenständiger Toast-/Snackbar-Koordinator (CommunityToolkit.Mvvm + IUiDispatcher)
    public sealed partial class ToastManager : ToolkitObservableObject, IDisposable
    {
        private readonly IUiDispatcher _dispatcher;
        private readonly IUiTimer _timer;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasActiveToast))]
        private ToastNotification? _activeToast;

        public bool HasActiveToast => ActiveToast != null;

        public ICommand DismissCommand { get; }
        public ICommand InvokeActionCommand { get; }

        public ToastManager(IUiDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _timer = _dispatcher.CreateTimer(TimeSpan.FromSeconds(4.5), Dismiss);
            DismissCommand = new RelayCommand(_ => Dismiss());
            InvokeActionCommand = new RelayCommand(_ => InvokeAction(), _ => ActiveToast?.HasAction == true);
        }

        public void Show(
            string message,
            ToastKind kind = ToastKind.Info,
            string? actionLabel = null,
            Action? actionCallback = null,
            double durationSeconds = 4.5)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            _dispatcher.BeginInvoke(() =>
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
            _timer.Dispose();
        }
    }
}
