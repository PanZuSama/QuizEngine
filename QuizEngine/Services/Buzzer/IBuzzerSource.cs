// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;

namespace QuizEngine.Services.Buzzer
{
    // E3: Einheitliche Abstraktion für beliebige Buzzer-Quellen (Web, Tastatur, Gamepad/XInput, USB-HID, Arduino/Serial)
    public interface IBuzzerSource : IDisposable
    {
        string Name { get; }
        bool IsActive { get; }

        // (TeamId, PlayerOrDeviceLabel, ArrivalTimestampTicks)
        event Action<int, string, long>? BuzzTriggered;

        bool Start(out string errorMessage);
        void Stop();
    }

    // Bündelt beliebig viele IBuzzerSource-Instanzen in einem einzigen Echtzeit-Ereignisstrom
    public sealed class BuzzerSourceManager : IDisposable
    {
        private readonly object _sync = new();
        private readonly List<IBuzzerSource> _sources = [];
        private readonly Dictionary<IBuzzerSource, Action<int, string, long>> _handlers = [];

        public event Action<int, string, string, long>? BuzzReceived;

        public IReadOnlyList<IBuzzerSource> Sources
        {
            get { lock (_sync) return _sources.ToArray(); }
        }

        public void RegisterSource(IBuzzerSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            lock (_sync)
            {
                if (_sources.Contains(source)) return;
                Action<int, string, long> handler = (teamId, label, ticks) =>
                    BuzzReceived?.Invoke(teamId, label, source.Name, ticks);
                _sources.Add(source);
                _handlers[source] = handler;
                source.BuzzTriggered += handler;
            }
        }

        public void UnregisterSource(IBuzzerSource source)
        {
            if (source == null) return;
            lock (_sync)
            {
                if (_handlers.Remove(source, out var handler))
                {
                    source.BuzzTriggered -= handler;
                }
                _sources.Remove(source);
            }
        }

        public void StartAll()
        {
            foreach (var src in Sources)
            {
                if (!src.IsActive && !src.Start(out string err))
                {
                    AppLog.Warn("BuzzerSourceManager", $"Buzzer-Quelle '{src.Name}' konnte nicht gestartet werden: {err}");
                }
            }
        }

        public void StopAll()
        {
            foreach (var src in Sources)
            {
                try { src.Stop(); } catch (Exception ex) { AppLog.Warn("BuzzerSourceManager", $"Stoppen von '{src.Name}' fehlgeschlagen.", ex); }
            }
        }

        public void Dispose()
        {
            foreach (var src in Sources)
            {
                UnregisterSource(src);
                try { src.Dispose(); } catch { /* best-effort dispose */ }
            }
        }
    }
}
