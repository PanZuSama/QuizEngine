// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;

namespace QuizEngine.Helpers
{
    // TTL-gecachte Datei-Existenzprüfung: verhindert wiederholte File.Exists-Stürme im UI-Pfad (insbesondere bei OneDrive / Netzlaufwerken, B6 / L3)
    public static class MediaIndex
    {
        private const int MaxEntries = 2048;

        private readonly record struct Entry(bool Exists, long ExpiresTimestamp);

        private static readonly ConcurrentDictionary<string, Entry> Cache = new(StringComparer.OrdinalIgnoreCase);

        // Standardmäßig 3 Sekunden TTL – kurz genug für frische Änderungen, lang genug gegen UI-Stürme
        internal static TimeSpan DefaultTtl { get; set; } = TimeSpan.FromSeconds(3);

        public static bool Exists(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;

            string key = path.Trim();
            long now = Stopwatch.GetTimestamp();

            if (Cache.TryGetValue(key, out var cached) && now < cached.ExpiresTimestamp)
            {
                return cached.Exists;
            }

            bool exists;
            try
            {
                exists = File.Exists(key);
            }
            catch
            {
                exists = false;
            }

            Store(key, exists, now);
            return exists;
        }

        public static void MarkKnownExists(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Store(path.Trim(), true, Stopwatch.GetTimestamp());
        }

        public static void Invalidate(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Cache.TryRemove(path.Trim(), out _);
        }

        public static void InvalidateAll() => Cache.Clear();

        internal static int CachedCount => Cache.Count;

        private static void Store(string key, bool exists, long nowTimestamp)
        {
            if (Cache.Count >= MaxEntries && !Cache.ContainsKey(key))
            {
                Cache.Clear();
            }

            long ttlTicks = (long)(DefaultTtl.TotalSeconds * Stopwatch.Frequency);
            Cache[key] = new Entry(exists, nowTimestamp + Math.Max(1, ttlTicks));
        }
    }
}
