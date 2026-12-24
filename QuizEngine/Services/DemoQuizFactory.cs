// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Generic;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    public enum DemoQuizPreset
    {
        ClassicTriviaShow,
        MixedStudioShow,
        AudioVideoStarterTemplate
    }

    // U6: Sofort spielbare Beispiel-Quizze (100% autark ohne fehlende externe Mediendateien)
    public static class DemoQuizFactory
    {
        public static (QuizPackage Package, List<Team> Teams) CreateDemo(DemoQuizPreset preset) => preset switch
        {
            DemoQuizPreset.MixedStudioShow => CreateMixedStudioDemo(),
            DemoQuizPreset.AudioVideoStarterTemplate => CreateAudioVideoStarterDemo(),
            _ => CreateClassicTriviaDemo()
        };

        private static List<Team> CreateDefaultDemoTeams() =>
        [
            new Team { Id = 1, Name = "Team Neon", ColorHex = "#38BDF8", BuzzerKey = "Q" },
            new Team { Id = 2, Name = "Team Nova", ColorHex = "#EC4899", BuzzerKey = "P" },
            new Team { Id = 3, Name = "Team Gold", ColorHex = "#F59E0B", BuzzerKey = "C" }
        ];

        private static (QuizPackage, List<Team>) CreateClassicTriviaDemo()
        {
            var pkg = new QuizPackage
            {
                Title = "Demo-Show: Großes Wissens-Quiz",
                Format = QuizFormat.TextClassic,
                PointStep = 100,
                MinusValue = 400,
                HasBonusCategory = true,
                EnableAnswerSteal = true,
                StealHalfPoints = true
            };

            pkg.Categories.Add(new QuizCategory
            {
                Title = "Film & Popkultur",
                AccentColorHex = "#38BDF8",
                Questions =
                [
                    MakeMc(100, "Welcher Regisseur schuf die „Herr der Ringe“-Filmtrilogie?",
                        "Christopher Nolan", "Peter Jackson", "Ridley Scott", "Denis Villeneuve", 1,
                        "Peter Jackson", "Drehte alle drei Teile am Stück in Neuseeland"),
                    MakeMc(200, "In welcher fiktiven Stadt spielt die Serie „Stranger Things“?",
                        "Hawkins", "Derry", "Riverdale", "Twin Peaks", 0,
                        "Hawkins, Indiana", "Seit Staffel 1 (2016) auf Netflix"),
                    MakeText(300, "Welcher Animationsfilm gewann als erster den Oscar für den besten Animationsfilm (2002)?",
                        "Shrek – Der tollkühne Held", "DreamWorks Animation · 2001", timer: 20),
                    MakeMc(400, "Wie heißt das Raumschiff von Han Solo in Star Wars?",
                        "Enterprise", "Serenity", "Millennium Falke", "Nostromo", 2,
                        "Millennium Falke", "Corellianischer YT-1300-Frachter", isDouble: true)
                ]
            });

            pkg.Categories.Add(new QuizCategory
            {
                Title = "Wissenschaft & Technik",
                AccentColorHex = "#10B981",
                Questions =
                [
                    MakeMc(100, "Welches chemische Element hat das Symbol „Au“?",
                        "Silber", "Gold", "Argon", "Aluminium", 1,
                        "Gold", "Lateinisch: Aurum (Ordnungszahl 79)"),
                    MakeText(200, "Wie viele Planeten gehören laut IAU-Definition zu unserem Sonnensystem?",
                        "8 Planeten", "Merkur bis Neptun (Pluto ist seit 2006 Zwergplanet)"),
                    MakeMc(300, "Welches Gas macht rund 78 % der Erdatmosphäre aus?",
                        "Sauerstoff", "Kohlendioxid", "Stickstoff", "Argon", 2,
                        "Stickstoff (N₂)", "Sauerstoff liegt bei ca. 21 %", timer: 15),
                    MakeText(400, "Wer formulierte die allgemeine Relativitätstheorie (1915)?",
                        "Albert Einstein", "Nobelpreis für Physik 1921 (für den photoelektrischen Effekt)")
                ]
            });

            pkg.Categories.Add(new QuizCategory
            {
                Title = "Welt & Geografie",
                AccentColorHex = "#A855F7",
                Questions =
                [
                    MakeMc(100, "Was ist die Hauptstadt von Australien?",
                        "Sydney", "Melbourne", "Canberra", "Brisbane", 2,
                        "Canberra", "1908 als Kompromiss zwischen Sydney und Melbourne geplant"),
                    MakeText(200, "Welcher Fluss fließt durch Kairo?",
                        "Der Nil", "Rund 6.650 km lang"),
                    MakeMc(300, "Welches Land hat die meisten Zeitzonen (inkl. Überseegebiete)?",
                        "Russland", "USA", "Frankreich", "China", 2,
                        "Frankreich (12 Zeitzonen)", "Durch Übersee-Départements weltweit"),
                    MakeText(400, "In welchem Gebirge liegt der höchste Berg Europas, der Elbrus (5.642 m)?",
                        "Im Kaukasus", "Im Süden Russlands nahe der Grenze zu Georgien")
                ]
            });

            pkg.Categories.Add(new QuizCategory
            {
                Title = "Bonus-Runde",
                AccentColorHex = "#F59E0B",
                Questions =
                [
                    MakeText(400, "RISIKO: In welchem Jahr fiel die Berliner Mauer?",
                        "1989", "9. November 1989", timer: 15),
                    MakeMc(400, "RISIKO: Welcher Planet dreht sich im Sonnensystem „rückwärts“ (im Uhrzeigersinn)?",
                        "Mars", "Venus", "Jupiter", "Saturn", 1,
                        "Venus", "Sonnenaufgang im Westen!", timer: 20),
                    MakeText(400, "RISIKO: Wie viele Tasten hat ein moderner Konzertflügel standardmäßig?",
                        "88 Tasten", "52 weiße und 36 schwarze Tasten"),
                    MakeMc(400, "RISIKO: Welches ist das einzige Säugetier, das aktiv fliegen kann?",
                        "Flughörnchen", "Fledermaus", "Gleitbeutler", "Kolibri", 1,
                        "Fledermaus", "Über 1.400 bekannte Arten weltweit")
                ]
            });

            pkg.EnsureCategoryColors();
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);
            return (pkg, CreateDefaultDemoTeams());
        }

        private static (QuizPackage, List<Team>) CreateMixedStudioDemo()
        {
            var (pkg, teams) = CreateClassicTriviaDemo();
            pkg.Title = "Demo-Show: Studio Show-Mix (Buzzer & Risiko)";
            pkg.Format = QuizFormat.MixedShow;
            pkg.EnableGlobalBuzzer = true;
            pkg.Categories[0].Questions[1].IsAllTeamsBuzzer = true;
            pkg.Categories[1].Questions[3].IsRiskQuestion = true;
            pkg.Categories[2].Questions[2].IsDoublePoints = true;
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);
            return (pkg, teams);
        }

        private static (QuizPackage, List<Team>) CreateAudioVideoStarterDemo()
        {
            var pkg = new QuizPackage
            {
                Title = "Vorlage: Film- & Serien-Audio/Video-Quiz",
                Format = QuizFormat.AudioVideo,
                PointStep = 100,
                MinusValue = 500,
                HasBonusCategory = true,
                EnableAnswerSteal = true
            };

            pkg.ResizeBoard(5, 4);
            string[] names = ["Film-Themes", "Serien-Intros", "Kult-Zitate", "Games & Soundtracks", "Bonus-Runde"];
            for (int i = 0; i < pkg.Categories.Count && i < names.Length; i++)
                pkg.Categories[i].Title = names[i];

            pkg.Categories[0].Questions[0].AnswerTitle = "Beispiel: Ziehe hier deine MP3/MP4 per Drag & Drop rein";
            pkg.Categories[0].Questions[0].AnswerSubtitle = "Tipp: Mit ✂ Schneiden legst du Frage- & Auflösungs-Ausschnitt fest";
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: true);
            return (pkg, CreateDefaultDemoTeams());
        }

        private static QuestionTile MakeText(int pts, string prompt, string answer, string subtitle, int timer = 0) => new()
        {
            Points = pts,
            QuestionPromptText = prompt,
            AnswerTitle = answer,
            AnswerSubtitle = subtitle,
            AnswerTimerSeconds = timer
        };

        private static QuestionTile MakeMc(
            int pts,
            string prompt,
            string a, string b, string c, string d,
            int correctIdx,
            string answer,
            string subtitle,
            int timer = 0,
            bool isDouble = false) => new()
            {
                Points = pts,
                QuestionPromptText = prompt,
                IsMultipleChoice = true,
                OptionA = a,
                OptionB = b,
                OptionC = c,
                OptionD = d,
                CorrectOptionIndex = correctIdx,
                AnswerTitle = answer,
                AnswerSubtitle = subtitle,
                AnswerTimerSeconds = timer,
                IsDoublePoints = isDouble
            };
    }
}
