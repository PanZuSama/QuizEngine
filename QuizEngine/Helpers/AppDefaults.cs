// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace QuizEngine.Helpers
{
    // W10: Gebündelte Standard-Konstanten statt verstreuter Magic Numbers
    public static class AppDefaults
    {
        public const int DefaultBuzzerPort = 5842;
        public const int DefaultRemoteApiPort = 5843;
        public const int DefaultObsWebSocketPort = 4455;
        public const int MaxEditorUndoSnapshots = 40;
        public const int MaxLiveUndoSnapshots = 30;
        public const int MaxRecentQuizFiles = 6;
        public const int MaxRotatingBackups = 5;
        public const int LogRetentionDays = 7;
        public const int StaleImportRetentionDays = 30;
        public const int AutosaveIntervalMinutes = 2;
        public const double DefaultToastDurationSeconds = 4.5;
        public const double UndoToastDurationSeconds = 6.0;
        public static readonly TimeSpan MediaIndexDefaultTtl = TimeSpan.FromSeconds(3);
    }
}
