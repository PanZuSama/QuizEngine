// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuizEngine.Helpers
{
    public static class ImageCache
    {
        private const int MaxCacheEntries = 64;
        private static readonly TimeSpan StatTtl = TimeSpan.FromSeconds(3);
        private static readonly object CacheLock = new();

        private sealed class CacheNode<T>
        {
            public string Key { get; init; } = string.Empty;
            public T Value { get; init; } = default!;
            public long FileTicks { get; set; }
            public DateTime LastCheckedUtc { get; set; }
        }

        private static readonly Dictionary<string, LinkedListNode<CacheNode<BitmapImage>>> BitmapMap = new(StringComparer.OrdinalIgnoreCase);
        private static readonly LinkedList<CacheNode<BitmapImage>> BitmapLru = new();

        private static readonly Dictionary<string, LinkedListNode<CacheNode<ImageBrush>>> BrushMap = new(StringComparer.OrdinalIgnoreCase);
        private static readonly LinkedList<CacheNode<ImageBrush>> BrushLru = new();

        public static BitmapImage? LoadBitmap(string? path, int decodePixelWidth = 1920)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            string key = $"{path}|{decodePixelWidth}";
            DateTime now = DateTime.UtcNow;

            lock (CacheLock)
            {
                if (BitmapMap.TryGetValue(key, out var existing))
                {
                    if (now - existing.Value.LastCheckedUtc < StatTtl)
                    {
                        Touch(BitmapLru, existing);
                        return existing.Value.Value;
                    }

                    if (!File.Exists(path))
                    {
                        BitmapLru.Remove(existing);
                        BitmapMap.Remove(key);
                        return null;
                    }

                    long currentTicks = File.GetLastWriteTimeUtc(path).Ticks;
                    if (currentTicks == existing.Value.FileTicks)
                    {
                        existing.Value.LastCheckedUtc = now;
                        Touch(BitmapLru, existing);
                        return existing.Value.Value;
                    }

                    BitmapLru.Remove(existing);
                    BitmapMap.Remove(key);
                }
            }

            if (!File.Exists(path)) return null;

            try
            {
                long ticks = File.GetLastWriteTimeUtc(path).Ticks;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                if (decodePixelWidth > 0)
                {
                    bmp.DecodePixelWidth = decodePixelWidth;
                }
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                lock (CacheLock)
                {
                    InsertLru(BitmapMap, BitmapLru, new CacheNode<BitmapImage>
                    {
                        Key = key,
                        Value = bmp,
                        FileTicks = ticks,
                        LastCheckedUtc = now
                    });
                }

                return bmp;
            }
            catch
            {
                return null;
            }
        }

        public static ImageBrush? LoadBackgroundBrush(string? path, int decodePixelWidth = 1920)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;

            string key = $"{path}|{decodePixelWidth}";
            DateTime now = DateTime.UtcNow;

            lock (CacheLock)
            {
                if (BrushMap.TryGetValue(key, out var existing))
                {
                    if (now - existing.Value.LastCheckedUtc < StatTtl)
                    {
                        Touch(BrushLru, existing);
                        return existing.Value.Value;
                    }

                    if (!File.Exists(path))
                    {
                        BrushLru.Remove(existing);
                        BrushMap.Remove(key);
                        return null;
                    }

                    long currentTicks = File.GetLastWriteTimeUtc(path).Ticks;
                    if (currentTicks == existing.Value.FileTicks)
                    {
                        existing.Value.LastCheckedUtc = now;
                        Touch(BrushLru, existing);
                        return existing.Value.Value;
                    }

                    BrushLru.Remove(existing);
                    BrushMap.Remove(key);
                }
            }

            var bmp = LoadBitmap(path, decodePixelWidth);
            if (bmp == null) return null;

            try
            {
                long ticks = File.GetLastWriteTimeUtc(path).Ticks;
                var brush = new ImageBrush(bmp)
                {
                    Stretch = Stretch.UniformToFill,
                    AlignmentX = AlignmentX.Center,
                    AlignmentY = AlignmentY.Center
                };
                brush.Freeze();

                lock (CacheLock)
                {
                    InsertLru(BrushMap, BrushLru, new CacheNode<ImageBrush>
                    {
                        Key = key,
                        Value = brush,
                        FileTicks = ticks,
                        LastCheckedUtc = now
                    });
                }

                return brush;
            }
            catch
            {
                return null;
            }
        }

        public static void Clear()
        {
            lock (CacheLock)
            {
                BitmapMap.Clear();
                BitmapLru.Clear();
                BrushMap.Clear();
                BrushLru.Clear();
            }
        }

        private static void Touch<T>(LinkedList<CacheNode<T>> lru, LinkedListNode<CacheNode<T>> node)
        {
            if (lru.First != node)
            {
                lru.Remove(node);
                lru.AddFirst(node);
            }
        }

        private static void InsertLru<T>(
            Dictionary<string, LinkedListNode<CacheNode<T>>> map,
            LinkedList<CacheNode<T>> lru,
            CacheNode<T> item)
        {
            if (map.TryGetValue(item.Key, out var old))
            {
                lru.Remove(old);
                map.Remove(item.Key);
            }

            var node = new LinkedListNode<CacheNode<T>>(item);
            lru.AddFirst(node);
            map[item.Key] = node;

            while (lru.Count > MaxCacheEntries && lru.Last != null)
            {
                var victim = lru.Last;
                lru.RemoveLast();
                map.Remove(victim.Value.Key);
            }
        }
    }
}
