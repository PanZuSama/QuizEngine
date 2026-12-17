// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace QuizEngine.Models
{
    public sealed record GameStateSnapshot(
        GamePhase Phase,
        int CurrentTeamIndex,
        string? ActiveQuestionId,
        IReadOnlyDictionary<int, int> TeamScores,
        IReadOnlyDictionary<string, TileState> TileStates
    )
    {
        public static GameStateSnapshot Create(
            GamePhase phase,
            int currentTeamIndex,
            string? activeQuestionId,
            IDictionary<int, int> teamScores,
            IDictionary<string, TileState> tileStates) =>
            new(
                phase,
                currentTeamIndex,
                activeQuestionId,
                new ReadOnlyDictionary<int, int>(new Dictionary<int, int>(teamScores)),
                new ReadOnlyDictionary<string, TileState>(new Dictionary<string, TileState>(tileStates)));
    }
}
