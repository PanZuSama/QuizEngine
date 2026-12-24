// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using QuizEngine.Helpers;
using QuizEngine.Services;

namespace QuizEngine.Models.Formats
{
    // E1: Zentrale Registry aller Quiz-Formate – ein neues Format erfordert nur 1 neue IQuizFormatDefinition-Klasse
    public static class QuizFormatRegistry
    {
        private static string AudioShortcutFooter => LocalizationService.T(
            "Leertaste: Play/Pause · R: Replay · T: Timer · 1/2: Richtig/Falsch · Enter: Weiter · Esc: Abbruch · Strg+Z/S",
            "Space: Play/Pause · R: Replay · T: Timer · 1/2: Correct/Wrong · Enter: Next · Esc: Cancel · Ctrl+Z/S");
        private static string VisualShortcutFooter => LocalizationService.T(
            "T: Timer · H/Z: Bild-Tipps · 1/2: Richtig/Falsch · Enter: Weiter · Esc: Abbruch · Strg+Z/S",
            "T: Timer · H/Z: Image Hints · 1/2: Correct/Wrong · Enter: Next · Esc: Cancel · Ctrl+Z/S");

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

        internal static string IncompletePrefix => LocalizationService.T("⚠ Unvollständig: ", "⚠ Incomplete: ");
        internal static string MissingAnswerTitleText => LocalizationService.T("Lösungstitel fehlt", "Answer title missing");

        internal static (bool IsReady, string TooltipText) FormatReadinessResult(QuestionTile tile, List<string> issues)
        {
            if (issues.Count == 0)
                return (true, LocalizationService.T(
                    $"✔ Kachel komplett ({tile.Points} Pkt · {tile.AnswerTitle})",
                    $"✔ Tile complete ({tile.Points} pts · {tile.AnswerTitle})"));

            return (false, IncompletePrefix + string.Join(" · ", issues));
        }

        private sealed class AudioVideoFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.AudioVideo;
            public string DisplayName => LocalizationService.T("🎵 Audio & Video", "🎵 Audio & Video");
            public string LobbyBadgeText => LocalizationService.T("LIVE AUDIO & VIDEO QUIZ  ·  GLEICH GEHT'S LOS", "LIVE AUDIO & VIDEO QUIZ  ·  STARTING SOON");
            public string LobbySubtitle => LocalizationService.T("Spitzt die Ohren & Augen auf – gleich startet die nächste Runde!", "Ears and eyes open – the next round starts shortly!");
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
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add(MissingAnswerTitleText);
                if (!tile.HasAudio) issues.Add(LocalizationService.T("Frage-Audio/Video fehlt", "Question audio/video missing"));
                else if (!MediaIndex.Exists(tile.AudioFilePath)) issues.Add(LocalizationService.T("Frage-Media nicht gefunden", "Question media not found"));
                if (tile.HasRevealVideo && !MediaIndex.Exists(tile.RevealVideoFilePath)) issues.Add(LocalizationService.T("Auflösungs-Media nicht gefunden", "Reveal media not found"));
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class ImageQuizFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.ImageQuiz;
            public string DisplayName => LocalizationService.T("🖼️ Bilder-Quiz", "🖼️ Image Quiz");
            public string LobbyBadgeText => LocalizationService.T("LIVE BILDER-QUIZ  ·  GLEICH GEHT'S LOS", "LIVE IMAGE QUIZ  ·  STARTING SOON");
            public string LobbySubtitle => LocalizationService.T("Augen auf – wer erkennt jedes Bild zuerst?", "Eyes open – who recognizes each image first?");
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
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add(MissingAnswerTitleText);
                if (!tile.HasQuestionImage) issues.Add(LocalizationService.T("Frage-Bild fehlt", "Question image missing"));
                else if (!MediaIndex.Exists(tile.QuestionImagePath)) issues.Add(LocalizationService.T("Frage-Bild nicht gefunden", "Question image not found"));
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add(LocalizationService.T("Auflösungs-Bild nicht gefunden", "Reveal image not found"));
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class TextClassicFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.TextClassic;
            public string DisplayName => LocalizationService.T("❓ Klassisches Quiz", "❓ Classic Trivia");
            public string LobbyBadgeText => LocalizationService.T("LIVE QUIZ-SHOW  ·  GLEICH GEHT'S LOS", "LIVE QUIZ SHOW  ·  STARTING SOON");
            public string LobbySubtitle => LocalizationService.T("Macht euch bereit – gleich startet die nächste Runde!", "Get ready – the next round starts shortly!");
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
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add(MissingAnswerTitleText);
                if (!tile.HasQuestionPrompt) issues.Add(LocalizationService.T("Fragetext fehlt", "Question text missing"));
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add(LocalizationService.T("Auflösungs-Bild nicht gefunden", "Reveal image not found"));
                return FormatReadinessResult(tile, issues);
            }
        }

        private sealed class MixedShowFormatDefinition : IQuizFormatDefinition
        {
            public QuizFormat Format => QuizFormat.MixedShow;
            public string DisplayName => LocalizationService.T("✨ Show-Mix (Hybrid)", "✨ Mixed Show (Hybrid)");
            public string LobbyBadgeText => LocalizationService.T("LIVE SHOW-MIX  ·  GLEICH GEHT'S LOS", "LIVE MIXED SHOW  ·  STARTING SOON");
            public string LobbySubtitle => LocalizationService.T("Audio, Video, Bilder & Wissen – alles ist möglich!", "Audio, video, images & trivia – anything goes!");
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
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle)) issues.Add(MissingAnswerTitleText);
                if (!tile.HasAnyQuestionContent) issues.Add(LocalizationService.T("Kein Frage-Inhalt (Text, Bild, Audio oder Video)", "No question content (text, image, audio, or video)"));
                if (tile.HasAudio && !MediaIndex.Exists(tile.AudioFilePath)) issues.Add(LocalizationService.T("Frage-Audio/Video nicht gefunden", "Question audio/video not found"));
                if (tile.HasRevealVideo && !MediaIndex.Exists(tile.RevealVideoFilePath)) issues.Add(LocalizationService.T("Auflösungs-Media nicht gefunden", "Reveal media not found"));
                if (tile.HasQuestionImage && !MediaIndex.Exists(tile.QuestionImagePath)) issues.Add(LocalizationService.T("Frage-Bild nicht gefunden", "Question image not found"));
                if (tile.HasRevealImage && !MediaIndex.Exists(tile.RevealImagePath)) issues.Add(LocalizationService.T("Auflösungs-Bild nicht gefunden", "Reveal image not found"));
                return FormatReadinessResult(tile, issues);
            }
        }
    }
}
