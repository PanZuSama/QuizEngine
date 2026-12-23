// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

namespace QuizEngine.Models.QuestionKinds
{
    public enum QuestionKind
    {
        Standard = 0,
        MultipleChoice = 1,
        Estimation = 2,
        Ordering = 3,
        HotSeat = 4
    }

    // E2: Erweiterbare Plugin-Schnittstelle für beliebige Fragetypen (Schätzfrage, Sortieren, Hot-Seat, …)
    public interface IQuestionKindPlugin
    {
        QuestionKind Kind { get; }
        string DisplayName { get; }
        string BadgeText { get; }
        string Description { get; }
        bool SupportsAutoScoring { get; }

        string BuildStreamInstruction(QuestionTile tile);
        string FormatSolutionSummary(QuestionTile tile);
    }
}
