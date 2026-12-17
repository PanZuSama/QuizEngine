// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public sealed class GameEngine
    {
        public const int MaxUndoSnapshots = 100;
        private readonly LinkedList<GameStateSnapshot> _undoStack = new();

        public QuizPackage Package { get; private set; } = new();
        public List<Team> Teams { get; private set; } = new();
        public GamePhase Phase { get; private set; } = GamePhase.Setup;
        public int CurrentTeamIndex { get; private set; }
        public QuestionTile? ActiveQuestion { get; private set; }

        public int TotalQuestionsCount => Package.AllTiles.Count();
        public int PlayedQuestionsCount => Package.AllTiles.Count(t => t.State == TileState.Played);
        public bool CanUndo => _undoStack.Count > 0;
        public int UndoCount => _undoStack.Count;

        public void InitializePreview(QuizPackage package, List<Team> teams)
        {
            Package = package;
            Teams = teams;
            Phase = GamePhase.Setup;
            CurrentTeamIndex = 0;
            ActiveQuestion = null;
            _undoStack.Clear();
        }

        public void StartNewGame(QuizPackage package, List<Team> teams, int startingTeamIndex = 0)
        {
            if (teams.Count == 0) throw new ArgumentException("Mindestens ein Team erforderlich.");
            if (!package.AllTiles.Any()) throw new ArgumentException("Das Quiz enthält keine Fragen.");

            _undoStack.Clear();
            Package = package;
            Teams = teams;
            CurrentTeamIndex = Math.Clamp(startingTeamIndex, 0, teams.Count - 1);
            ActiveQuestion = null;

            foreach (var team in Teams) team.Score = 0;
            foreach (var tile in Package.AllTiles) tile.State = TileState.Open;

            Phase = GamePhase.Board;
        }

        public void RestoreSession(QuizPackage package, List<Team> teams, GamePhase phase, int currentTeamIndex, string? activeQuestionId)
        {
            _undoStack.Clear();
            Package = package;
            Teams = teams;
            CurrentTeamIndex = teams.Count > 0 ? Math.Clamp(currentTeamIndex, 0, teams.Count - 1) : 0;
            ActiveQuestion = !string.IsNullOrWhiteSpace(activeQuestionId)
                ? Package.AllTiles.FirstOrDefault(t => t.Id == activeQuestionId)
                : null;
            Phase = (phase is GamePhase.Question or GamePhase.Reveal) && ActiveQuestion == null
                ? GamePhase.Board
                : phase;
        }

        public void OpenQuestion(QuestionTile tile)
        {
            if (Phase != GamePhase.Board) return;

            SaveSnapshot();
            ActiveQuestion = tile;
            tile.State = TileState.Active;
            Phase = GamePhase.Question;
        }

        public void CancelActiveQuestion()
        {
            if (Phase != GamePhase.Question || ActiveQuestion == null) return;

            ActiveQuestion.State = TileState.Open;
            ActiveQuestion = null;
            Phase = GamePhase.Board;

            if (_undoStack.Count > 0) _undoStack.RemoveLast();
        }

        public int GetEffectivePoints(QuestionTile? tile)
        {
            if (tile == null) return 0;
            return tile.EffectivePoints;
        }

        public int GetStealPoints(QuestionTile? tile)
        {
            if (tile == null) return 0;
            int full = GetEffectivePoints(tile);
            return Package.StealHalfPoints
                ? (int)Math.Round(full * 0.5, MidpointRounding.AwayFromZero)
                : full;
        }

        public int GetEffectivePenalty(QuestionTile? tile)
        {
            if (tile == null) return 0;

            bool inBonus = Package.HasBonusCategory && Package.IsTileInRightmostCategory(tile);
            bool isRiskSpecial = tile.IsSpecialQuestion && tile.IsRiskQuestion;

            if (!inBonus && !isRiskSpecial)
                return 0;

            int basePenalty = tile.PenaltyOnWrong > 0 ? tile.PenaltyOnWrong : tile.Points;
            return (tile.IsSpecialQuestion && tile.IsDoublePoints) ? basePenalty * 2 : basePenalty;
        }

        public void EvaluateAnswer(bool isCorrect)
        {
            if (Phase != GamePhase.Question || ActiveQuestion == null || Teams.Count == 0) return;

            SaveSnapshot();
            var team = Teams[CurrentTeamIndex];

            int points = GetEffectivePoints(ActiveQuestion);
            int penalty = GetEffectivePenalty(ActiveQuestion);
            team.Score += isCorrect ? points : -penalty;

            ActiveQuestion.State = TileState.Played;
            Phase = GamePhase.Reveal;
        }

        // Spoilerfreier Fehlversuch: zieht ggf. Risiko-/Bonus-Minuspunkte ab, lässt die Frage aber OFFEN (für Abstauber-/Buzzer-Runde!)
        public bool RecordWrongAttemptKeepQuestionOpen(int teamId)
        {
            if (Phase != GamePhase.Question || ActiveQuestion == null) return false;
            var team = Teams.FirstOrDefault(t => t.Id == teamId);
            if (team == null) return false;

            SaveSnapshot();
            int penalty = GetEffectivePenalty(ActiveQuestion);
            if (penalty > 0)
            {
                team.Score -= penalty;
            }
            return true;
        }

        // Buzzer / Steal: Punkte direkt für ein beliebiges Team werten (z. B. offene Buzzer-Frage oder Abstauber-Runde)
        public bool EvaluateAnswerForTeam(int teamId, bool isCorrect, bool isStealAward = false)
        {
            if (Phase != GamePhase.Question || ActiveQuestion == null) return false;
            var team = Teams.FirstOrDefault(t => t.Id == teamId);
            if (team == null) return false;

            SaveSnapshot();
            int points = isStealAward ? GetStealPoints(ActiveQuestion) : GetEffectivePoints(ActiveQuestion);
            int penalty = GetEffectivePenalty(ActiveQuestion);
            team.Score += isCorrect ? points : -penalty;

            ActiveQuestion.State = TileState.Played;
            Phase = GamePhase.Reveal;
            return true;
        }

        // Steal nach falscher Antwort: vergibt volle (oder 50% halbe) Punkte an ein abstaubendes Team
        public bool AwardStealToTeam(int teamId)
        {
            if ((Phase != GamePhase.Reveal && Phase != GamePhase.Question) || ActiveQuestion == null) return false;
            var team = Teams.FirstOrDefault(t => t.Id == teamId);
            if (team == null) return false;

            SaveSnapshot();
            team.Score += GetStealPoints(ActiveQuestion);
            ActiveQuestion.State = TileState.Played;
            Phase = GamePhase.Reveal;
            return true;
        }

        // Beendet eine offene Frage / Abstauber-Runde ohne Gewinner direkt in die Auflösung
        public void RevealActiveQuestionWithoutWinner()
        {
            if (Phase != GamePhase.Question || ActiveQuestion == null) return;

            SaveSnapshot();
            ActiveQuestion.State = TileState.Played;
            Phase = GamePhase.Reveal;
        }

        public void ReturnToBoard()
        {
            if (Phase != GamePhase.Reveal) return;

            SaveSnapshot();
            ActiveQuestion = null;
            if (Teams.Count > 0)
            {
                CurrentTeamIndex = (CurrentTeamIndex + 1) % Teams.Count;
            }

            Phase = PlayedQuestionsCount >= TotalQuestionsCount
                ? GamePhase.Finished
                : GamePhase.Board;
        }

        public void ReturnToSetup()
        {
            Phase = GamePhase.Setup;
            ActiveQuestion = null;
        }

        public void AdjustTeamScore(int teamId, int delta)
        {
            var team = Teams.FirstOrDefault(t => t.Id == teamId);
            if (team == null) return;

            SaveSnapshot();
            team.Score += delta;
        }

        // Manuelles Umschalten einer Kachel zwischen Offen & Gespielt im Live-Board (inkl. Undo!)
        public bool ToggleTilePlayedState(QuestionTile? tile)
        {
            if (Phase != GamePhase.Board || tile == null) return false;
            if (!Package.AllTiles.Contains(tile)) return false;

            SaveSnapshot();
            tile.State = tile.State == TileState.Played ? TileState.Open : TileState.Played;
            return true;
        }

        public void SetCurrentTeam(int teamIndex)
        {
            if (teamIndex < 0 || teamIndex >= Teams.Count) return;

            SaveSnapshot();
            CurrentTeamIndex = teamIndex;
        }

        public void SetPreviewCurrentTeam(int teamIndex)
        {
            if (teamIndex < 0 || teamIndex >= Teams.Count) return;
            CurrentTeamIndex = teamIndex;
        }

        public void Undo()
        {
            if (_undoStack.Count == 0 || _undoStack.Last == null) return;

            var snapshot = _undoStack.Last.Value;
            _undoStack.RemoveLast();

            Phase = snapshot.Phase;
            CurrentTeamIndex = snapshot.CurrentTeamIndex;

            foreach (var team in Teams)
            {
                if (snapshot.TeamScores.TryGetValue(team.Id, out int savedScore))
                    team.Score = savedScore;
            }

            foreach (var tile in Package.AllTiles)
            {
                if (snapshot.TileStates.TryGetValue(tile.Id, out TileState savedState))
                    tile.State = savedState;
            }

            ActiveQuestion = snapshot.ActiveQuestionId != null
                ? Package.AllTiles.FirstOrDefault(t => t.Id == snapshot.ActiveQuestionId)
                : null;
        }

        public List<Team> GetRanking() =>
            Teams.OrderByDescending(t => t.Score).ToList();

        // Dense-Ranking bei Gleichstand: Gleiche Punktzahl = gleicher Platz & gleiche Medaille (1, 1, 2)
        public List<(int Rank, Team Team)> GetDenseRanking()
        {
            var sorted = GetRanking();
            var result = new List<(int Rank, Team Team)>();
            int currentRank = 0;
            int? lastScore = null;

            foreach (var team in sorted)
            {
                if (lastScore == null || team.Score < lastScore.Value)
                {
                    currentRank++;
                    lastScore = team.Score;
                }
                result.Add((currentRank, team));
            }

            return result;
        }

        private void SaveSnapshot()
        {
            var snapshot = GameStateSnapshot.Create(
                Phase,
                CurrentTeamIndex,
                ActiveQuestion?.Id,
                Teams.ToDictionary(t => t.Id, t => t.Score),
                Package.AllTiles.ToDictionary(t => t.Id, t => t.State)
            );
            _undoStack.AddLast(snapshot);
            while (_undoStack.Count > MaxUndoSnapshots)
            {
                _undoStack.RemoveFirst();
            }
        }
    }
}
