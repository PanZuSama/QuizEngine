// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Windows.Input;
using System.Windows.Threading;

namespace QuizEngine.Services.Abstractions
{
    public enum UiDispatchPriority
    {
        Normal,
        DataBind
    }

    public interface IUiTimer : IDisposable
    {
        TimeSpan Interval { get; set; }
        void Start();
        void Stop();
    }

    // W3: UI-Thread-, Timer- und Command-Requery-Abstraktion – eliminiert Application.Current & DispatcherTimer aus ViewModels
    public interface IUiDispatcher
    {
        bool CheckAccess();
        void BeginInvoke(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal);
        T Invoke<T>(Func<T> func);
        void InvalidateCommands();
        IUiTimer CreateTimer(TimeSpan interval, Action onTick);
    }

    public sealed class WpfUiDispatcher : IUiDispatcher
    {
        private readonly Dispatcher _dispatcher;

        public WpfUiDispatcher(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }

        public bool CheckAccess() => _dispatcher.CheckAccess();

        public void BeginInvoke(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (priority == UiDispatchPriority.Normal && _dispatcher.CheckAccess())
            {
                action();
                return;
            }

            var wpfPriority = priority == UiDispatchPriority.DataBind
                ? DispatcherPriority.DataBind
                : DispatcherPriority.Normal;
            _dispatcher.BeginInvoke(action, wpfPriority);
        }

        public T Invoke<T>(Func<T> func)
        {
            ArgumentNullException.ThrowIfNull(func);
            return _dispatcher.CheckAccess() ? func() : _dispatcher.Invoke(func);
        }

        public void InvalidateCommands()
        {
            if (_dispatcher.CheckAccess())
                CommandManager.InvalidateRequerySuggested();
            else
                _dispatcher.BeginInvoke(CommandManager.InvalidateRequerySuggested);
        }

        public IUiTimer CreateTimer(TimeSpan interval, Action onTick) =>
            new WpfUiTimer(_dispatcher, interval, onTick);

        private sealed class WpfUiTimer : IUiTimer
        {
            private readonly DispatcherTimer _timer;

            public WpfUiTimer(Dispatcher dispatcher, TimeSpan interval, Action onTick)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
                {
                    Interval = interval
                };
                _timer.Tick += (_, _) => onTick();
            }

            public TimeSpan Interval
            {
                get => _timer.Interval;
                set => _timer.Interval = value;
            }

            public void Start() => _timer.Start();
            public void Stop() => _timer.Stop();
            public void Dispose() => _timer.Stop();
        }
    }

    // Deterministischer Headless-Dispatcher für Unit-Tests (ohne WPF Application/Dispatcher)
    public sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public static ImmediateUiDispatcher Instance { get; } = new();

        public int InvalidateCommandsCallCount { get; private set; }

        public bool CheckAccess() => true;

        public void BeginInvoke(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal)
        {
            ArgumentNullException.ThrowIfNull(action);
            action();
        }

        public T Invoke<T>(Func<T> func)
        {
            ArgumentNullException.ThrowIfNull(func);
            return func();
        }

        public void InvalidateCommands()
        {
            InvalidateCommandsCallCount++;
        }

        public IUiTimer CreateTimer(TimeSpan interval, Action onTick) => new NoOpUiTimer(interval, onTick);

        private sealed class NoOpUiTimer : IUiTimer
        {
            private readonly Action _onTick;
            public bool IsRunning { get; private set; }
            public TimeSpan Interval { get; set; }

            public NoOpUiTimer(TimeSpan interval, Action onTick)
            {
                Interval = interval;
                _onTick = onTick;
            }

            public void Start() => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void TriggerForTesting() { if (IsRunning) _onTick(); }
            public void Dispose() => IsRunning = false;
        }
    }
}
