// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Generic;

namespace QuizEngine.Models.Formats
{
    // E1: Erweiterbare Schnittstelle pro Quiz-Format (ersetzt verstreute switch-Blöcke auf QuizFormat)
    public interface IQuizFormatDefinition
    {
        QuizFormat Format { get; }
        string DisplayName { get; }
        string LobbyBadgeText { get; }
        string LobbySubtitle { get; }
        bool ShowAudioVideoEditor { get; }
        bool ShowImageEditor { get; }
        bool ShowTextPromptEditor { get; }
        bool ShowRevealImageEditor { get; }
        bool SupportsLiveImageHints { get; }
        string ShortcutFooterText { get; }
        IReadOnlyList<string> DefaultCategoryTitles { get; }

        (bool IsReady, string TooltipText) EvaluateTileReadiness(QuestionTile tile);
    }
}
