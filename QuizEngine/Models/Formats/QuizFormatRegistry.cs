// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using QuizEngine.Helpers;

namespace QuizEngine.Models.Formats
{
    // E1: Zentrale Registry aller Quiz-Formate – ein neues Format erfordert nur 1 neue IQuizFormatDefinition-Klasse
    public static class QuizFormatRegistry
    {
        private const string AudioShortcutFooter =
            "Leertaste: Play/Pause · R: Replay · T: Timer · 1/2: Richtig/Falsch · Enter: Weiter · Esc: Abbruch · Strg+Z/S";
        private const string VisualShortcutFooter =
            "T: Timer · H/Z: Bild-Tipps · 1/2: Richtig/Falsch · Enter: Weiter · Esc: Abbruch · Strg+Z/S";

        private static readonly ConcurrentDictionary<QuizFormat, IQuizFormatDefinition> Definitions = new();
        private static readonly IQuizFormatDefinition DefaultDefinition = new AudioVideoFormatDefinition();

        static QuizFormatRegistry()
        {
            Register(DefaultDefinition);
            Register(new ImageQuizFormatDefinition());
            Register(new TextClassicFormatDefinition());
            Register(new MixedShowFormatDefinition());
        }

        public static void Register(IQuizFormatDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            Definitions[definition.Format] = definition;
        }

        public static IQuizFormatDefinition Get(QuizFormat format) =>
            Definitions.TryGetValue(format, out var def) ? def : DefaultDefinition;

        public static IReadOnlyCollection<IQuizFormatDefinition> All => Definitions.Values.ToArray();

        public static HashSet<string> GetAllKnownDefaultCategoryTitles()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Bonus-Runde", "Kategorie 1", "Kategorie 2", "Kategorie 3", "Kategorie 4", "Kategorie 5"
            };
            foreach (var def in Definitions.Values)
            {
                foreach (string title in def.DefaultCategoryTitles)
                    set.Add(title);
            }
            return set;
        }

        internal static (bool IsReady, string TooltipText) FormatReadinessResult(QuestionTile tile, List<string> issues)
        {
            if (issues.Count == 0)
                return (true, $"✔ Kachel komplett ({tile.Points} Pkt · {tile.AnswerTitle})");

            return (false, "⚠ Unvollständig: " + string.Join(" · ", issues));
        }

        private sealed class AudioVideoFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.AudioVideo;
            public string DisplayName => "🎵 Audio & Video";
            public string LobbyBadgeText => "LIVE AUDIO & VIDEO QUIZ  ·  GLEICH GEHT'S LOS";
            public string LobbySubtitle => "Spitzt die Ohren & Augen auf – gleich startet die nächste Runde!";
            public bool ShowAudioVideoEditor => true;
            public bool ShowImageEditor => false;
            public bool ShowTextPromptEditor => false;
            public bool ShowRevealImageEditor => false;
            public bool SupportsLiveImageHints => false;
            public string ShortcutFooterText => AudioShortcutFooter;
            public IReadOnlyList<string> DefaultCategoryTitles { get; } =
                ["Film-Themes", "Serien-Intros", "Zitate", "Soundeffekte", "Rückwärts"];

            public (bool IsReady, string TooltipText) EvaluateTileReadiness(QuestionTile tile)
            {
                var issues = new List<string>();
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add("Lösungstitel fehlt");
                if (!tile.HasAudio) issues.Add("Frage-Audio/Video fehlt");
                else if (!MediaIndex.Exists(tile.AudioFilePath)) issues.Add("Frage-Media nicht gefunden");
                if (tile.HasRevealVideo && !MediaIndex.Exists(tile.RevealVideoFilePath)) issues.Add("Auflösungs-Media nicht gefunden");
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class ImageQuizFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.ImageQuiz;
            public string DisplayName => "🖼️ Bilder-Quiz";
            public string LobbyBadgeText => "LIVE BILDER-QUIZ  ·  GLEICH GEHT'S LOS";
            public string LobbySubtitle => "Augen auf – wer erkennt jedes Bild zuerst?";
            public bool ShowAudioVideoEditor => false;
            public bool ShowImageEditor => true;
            public bool ShowTextPromptEditor => false;
            public bool ShowRevealImageEditor => true;
            public bool SupportsLiveImageHints => true;
            public string ShortcutFooterText => VisualShortcutFooter;
            public IReadOnlyList<string> DefaultCategoryTitles { get; } =
                ["Orte & Länder", "Filme & Serien", "Promis & Figuren", "Nahaufnahme", "Logos & Marken"];

            public (bool IsReady, string TooltipText) EvaluateTileReadiness(QuestionTile tile)
            {
                var issues = new List<string>();
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add("Lösungstitel fehlt");
                if (!tile.HasQuestionImage) issues.Add("Frage-Bild fehlt");
                else if (!MediaIndex.Exists(tile.QuestionImagePath)) issues.Add("Frage-Bild nicht gefunden");
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add("Auflösungs-Bild nicht gefunden");
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class TextClassicFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.TextClassic;
            public string DisplayName => "❓ Klassisches Quiz";
            public string LobbyBadgeText => "LIVE QUIZ-SHOW  ·  GLEICH GEHT'S LOS";
            public string LobbySubtitle => "Macht euch bereit – gleich startet die nächste Runde!";
            public bool ShowAudioVideoEditor => false;
            public bool ShowImageEditor => false;
            public bool ShowTextPromptEditor => true;
            public bool ShowRevealImageEditor => true;
            public bool SupportsLiveImageHints => false;
            public string ShortcutFooterText => VisualShortcutFooter;
            public IReadOnlyList<string> DefaultCategoryTitles { get; } =
                ["Allgemeinwissen", "Geschichte", "Wissenschaft", "Popkultur", "Logik & Rätsel"];

            public (bool IsReady, string TooltipText) EvaluateTileReadiness(QuestionTile tile)
            {
                var issues = new List<string>();
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add("Lösungstitel fehlt");
                if (!tile.HasQuestionPrompt) issues.Add("Fragetext fehlt");
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add("Auflösungs-Bild nicht gefunden");
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class MixedShowFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.MixedShow;
            public string DisplayName => "✨ Show-Mix (Hybrid)";
            public string LobbyBadgeText => "LIVE SHOW-MIX  ·  GLEICH GEHT'S LOS";
            public string LobbySubtitle => "Audio, Video, Bilder & Wissen – alles ist möglich!";
            public bool ShowAudioVideoEditor => true;
            public bool ShowImageEditor => true;
            public bool ShowTextPromptEditor => true;
            public bool ShowRevealImageEditor => true;
            public bool SupportsLiveImageHints => true;
            public string ShortcutFooterText => AudioShortcutFooter;
            public IReadOnlyList<string> DefaultCategoryTitles { get; } =
                ["Film & TV", "Musik & Sound", "Bilder-Rätsel", "Wissen", "Kreativ-Mix"];

            public (bool IsReady, string TooltipText) EvaluateTileReadiness(QuestionTile tile)
            {
                var issues = new List<string>();
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add("Lösungstitel fehlt");
                if (!tile.HasAnyQuestionContent) issues.Add("Kein Frage-Inhalt (Text, Bild, Audio oder Video)");
                if (tile.HasAudio && !MediaIndex.Exists(tile.AudioFilePath)) issues.Add("Frage-Audio/Video nicht gefunden");
                if (tile.HasRevealVideo && !MediaIndex.Exists(tile.RevealVideoFilePath)) issues.Add("Auflösungs-Media nicht gefunden");
                if (tile.HasQuestionImage && !MediaIndex.Exists(tile.QuestionImagePath)) issues.Add("Frage-Bild nicht gefunden");
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add("Auflösungs-Bild nicht gefunden");
                return FormatReadinessResult(tile, issues);
            }
        }
    }
}
