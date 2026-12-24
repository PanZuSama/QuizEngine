// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using QuizEngine.Services;

namespace QuizEngine.Models.QuestionKinds
{
    public sealed record EstimationResultEntry(int TeamId, double Guess, double Distance, int Rank);

    // E2: Zentrale Plugin-Registry für alle Fragetypen – neue Fragetypen lassen sich per Register() ergänzen
    public static class QuestionKindRegistry
    {
        private static readonly ConcurrentDictionary<QuestionKind, IQuestionKindPlugin> Plugins = new();
        private static readonly IQuestionKindPlugin FallbackPlugin = new StandardQuestionPlugin();

        static QuestionKindRegistry()
        {
            Register(FallbackPlugin);
            Register(new MultipleChoiceQuestionPlugin());
            Register(new EstimationQuestionPlugin());
            Register(new OrderingQuestionPlugin());
            Register(new HotSeatQuestionPlugin());
        }

        public static void Register(IQuestionKindPlugin plugin)
        {
            ArgumentNullException.ThrowIfNull(plugin);
            Plugins[plugin.Kind] = plugin;
        }

        public static IQuestionKindPlugin Get(QuestionKind kind) =>
            Plugins.TryGetValue(kind, out var p) ? p : FallbackPlugin;

        public static IReadOnlyList<IQuestionKindPlugin> All =>
            Plugins.Values.OrderBy(p => (int)p.Kind).ToArray();

        // Hilfslogik für Schätzfragen: berechnet das Team mit dem geringsten Abstand zum Zielwert (inkl. Gleichstand)
        public static List<EstimationResultEntry> EvaluateEstimationGuesses(
            double targetValue,
            IReadOnlyDictionary<int, double> teamGuesses)
        {
            if (teamGuesses == null || teamGuesses.Count == 0) return [];

            var ordered = teamGuesses
                .Select(kv => (TeamId: kv.Key, Guess: kv.Value, Distance: Math.Abs(kv.Value - targetValue)))
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.TeamId)
                .ToList();

            var results = new List<EstimationResultEntry>(ordered.Count);
            int rank = 1;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (i > 0 && Math.Abs(ordered[i].Distance - ordered[i - 1].Distance) > 0.0001)
                {
                    rank = i + 1;
                }
                results.Add(new EstimationResultEntry(ordered[i].TeamId, ordered[i].Guess, ordered[i].Distance, rank));
            }
            return results;
        }

        // Hilfslogik für Sortierfragen: trennt Elemente per Zeilenumbruch oder '|'
        public static List<string> ParseOrderingItems(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return [];
            return raw
                .Split(['\r', '\n', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();
        }

        // Deterministische Mischung für die spoilerfreie Anzeige im Stream (weicht bei >= 2 Elementen garantiert ab)
        public static List<string> GetShuffledOrderingItems(IReadOnlyList<string> orderedItems, string seedKey)
        {
            var list = orderedItems.ToList();
            if (list.Count < 2) return list;

            int seed = StringComparer.Ordinal.GetHashCode(seedKey ?? string.Empty);
            var rng = new Random(seed);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }

            // Falls der Zufall exakt die Ausgangsreihenfolge erzeugt hat -> erste zwei tauschen
            bool identical = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!string.Equals(list[i], orderedItems[i], StringComparison.Ordinal))
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
            {
                (list[0], list[1]) = (list[1], list[0]);
            }

            return list;
        }

        private sealed class StandardQuestionPlugin : IQuestionKindPlugin
        {
            public QuestionKind Kind => QuestionKind.Standard;
            public string DisplayName => LocalizationService.T("Standard-Frage", "Standard Question");
            public string BadgeText => string.Empty;
            public string Description => LocalizationService.T("Freie Antwort (Audio, Video, Bild oder Text)", "Open answer (audio, video, image or text)");
            public bool SupportsAutoScoring => false;
            public string BuildStreamInstruction(QuestionTile tile) => string.Empty;
            public string FormatSolutionSummary(QuestionTile tile) => tile.AnswerTitle;
        }

        private sealed class MultipleChoiceQuestionPlugin : IQuestionKindPlugin
        {
            public QuestionKind Kind => QuestionKind.MultipleChoice;
            public string DisplayName => "Multiple Choice (A–D)";
            public string BadgeText => "🅰 MULTIPLE CHOICE";
            public string Description => LocalizationService.T("4 Antwortoptionen mit Einlogg-Highlight & Steal-Eliminierung", "4 options with lock-in highlight & steal elimination");
            public bool SupportsAutoScoring => true;
            public string BuildStreamInstruction(QuestionTile tile) => LocalizationService.T("Wählt die richtige Option (A, B, C oder D)", "Choose the right option (A, B, C or D)");
            public string FormatSolutionSummary(QuestionTile tile) =>
                $"Option {tile.CorrectOptionLetter}: {tile.AnswerTitle}";
        }

        private sealed class EstimationQuestionPlugin : IQuestionKindPlugin
        {
            public QuestionKind Kind => QuestionKind.Estimation;
            public string DisplayName => LocalizationService.T("📏 Schätzfrage", "📏 Estimation");
            public string BadgeText => LocalizationService.T("📏 SCHÄTZFRAGE", "📏 ESTIMATION");
            public string Description => LocalizationService.T("Alle Teams tippen eine Zahl – der nächste Tipp gewinnt!", "All teams guess a number – closest guess wins!");
            public bool SupportsAutoScoring => true;

            public string BuildStreamInstruction(QuestionTile tile)
            {
                string unit = string.IsNullOrWhiteSpace(tile.EstimationUnit)
                    ? string.Empty
                    : LocalizationService.T($" (Einheit: {tile.EstimationUnit.Trim()})", $" (Unit: {tile.EstimationUnit.Trim()})");
                return LocalizationService.T("Schätzt so nah wie möglich am Zielwert!", "Estimate as close as possible to the target!") + unit;
            }

            public string FormatSolutionSummary(QuestionTile tile)
            {
                string formattedVal = tile.EstimationTargetValue.ToString("0.##", CultureInfo.CurrentCulture);
                string unit = string.IsNullOrWhiteSpace(tile.EstimationUnit) ? string.Empty : $" {tile.EstimationUnit.Trim()}";
                return string.IsNullOrWhiteSpace(tile.AnswerTitle)
                    ? $"{formattedVal}{unit}"
                    : $"{tile.AnswerTitle} ({formattedVal}{unit})";
            }
        }

        private sealed class OrderingQuestionPlugin : IQuestionKindPlugin
        {
            public QuestionKind Kind => QuestionKind.Ordering;
            public string DisplayName => LocalizationService.T("🔢 Sortierfrage", "🔢 Ordering");
            public string BadgeText => LocalizationService.T("🔢 SORTIERFRAGE", "🔢 ORDERING");
            public string Description => LocalizationService.T("Begriffe / Ereignisse in die richtige Reihenfolge bringen", "Put items / events into the correct order");
            public bool SupportsAutoScoring => false;

            public string BuildStreamInstruction(QuestionTile tile)
            {
                var items = ParseOrderingItems(tile.OrderingItemsRaw);
                if (items.Count == 0)
                    return LocalizationService.T("Bringt die Begriffe in die richtige Reihenfolge!", "Put the items in the correct order!");
                var shuffled = GetShuffledOrderingItems(items, tile.Id);
                return LocalizationService.T("Sortiert:  ", "Order:  ") + string.Join("  ·  ", shuffled);
            }

            public string FormatSolutionSummary(QuestionTile tile)
            {
                var items = ParseOrderingItems(tile.OrderingItemsRaw);
                return items.Count > 0 ? string.Join("  →  ", items) : tile.AnswerTitle;
            }
        }

        private sealed class HotSeatQuestionPlugin : IQuestionKindPlugin
        {
            public QuestionKind Kind => QuestionKind.HotSeat;
            public string DisplayName => LocalizationService.T("🔥 Hot-Seat (Schnellfeuer)", "🔥 Hot Seat (Rapid Fire)");
            public string BadgeText => "🔥 HOT-SEAT";
            public string Description => LocalizationService.T("Schnellfeuer-Runde gegen die Uhr für ein einzelnes Team", "Rapid-fire round against the clock for one team");
            public bool SupportsAutoScoring => false;

            public string BuildStreamInstruction(QuestionTile tile) =>
                tile.AnswerTimerSeconds > 0
                    ? LocalizationService.T(
                        $"Schnellfeuer-Runde: {tile.AnswerTimerSeconds} Sekunden auf dem Hot-Seat!",
                        $"Rapid-fire round: {tile.AnswerTimerSeconds} seconds on the Hot Seat!")
                    : LocalizationService.T("Schnellfeuer-Runde auf dem Hot-Seat!", "Rapid-fire round on the Hot Seat!");

            public string FormatSolutionSummary(QuestionTile tile) =>
                string.IsNullOrWhiteSpace(tile.HotSeatNotes) ? tile.AnswerTitle : $"{tile.AnswerTitle} · {tile.HotSeatNotes}";
        }
    }
}
