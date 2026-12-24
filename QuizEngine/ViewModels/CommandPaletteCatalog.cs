// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Generic;
using QuizEngine.Services;

namespace QuizEngine.ViewModels
{
    // U5 / W1: Katalog-Generator für die Befehlspalette (Strg+K) – hält MainHostViewModel schlank
    internal static class CommandPaletteCatalog
    {
        public static List<CommandPaletteItem> Build(MainHostViewModel vm, System.Action undoAction)
        {
            static string T(string de, string en) => LocalizationService.T(de, en);
            var items = new List<CommandPaletteItem>
            {
                new() { Icon = "💾", Title = T("Schnell speichern (.quiz)", "Quick Save (.quiz)"), Category = T("Datei", "File"), Shortcut = T("Strg+S", "Ctrl+S"), Keywords = "save speichern quiz", Execute = () => vm.FileIo.SaveQuiz(false) },
                new() { Icon = "📦", Title = T("Teilbares Paket exportieren (.qez)", "Export Shareable Package (.qez)"), Category = T("Datei", "File"), Keywords = "export zip qez teilen", CanExecute = () => !vm.FileIo.IsExportingArchive, Execute = () => _ = vm.FileIo.ExportQuizZipAsync() },
                new() { Icon = "📂", Title = T("Quiz öffnen (.qez / .quiz)", "Open Quiz (.qez / .quiz)"), Category = T("Datei", "File"), Shortcut = T("Strg+O", "Ctrl+O"), Keywords = "load open laden", Execute = vm.FileIo.LoadQuiz },
                new() { Icon = "✔", Title = T("Quiz-Check ausführen", "Run Quiz Check"), Category = T("Prüfung", "Check"), Keywords = "check validation medien", Execute = () => vm.BoardEditor.RunQuizCheck(false) },
                new() { Icon = "📺", Title = T("Stream-Fenster öffnen / fokussieren", "Open / Focus Stream Window"), Category = "Show", Keywords = "stream discord obs fenster", Execute = vm.Live.OpenStreamWindow },
                new() { Icon = "▶", Title = T("Live-Show starten", "Start Live Show"), Category = "Show", Keywords = "start play los", Execute = () => vm.Live.StartGame(false) },
                new() { Icon = "⏸", Title = vm.Live.IsIntermissionActive ? T("Show-Pause beenden", "End Show Break") : T("Show-Pause (Intermission) einblenden", "Show Break / Intermission"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "pause break intermission", Execute = () => vm.Live.IsIntermissionActive = !vm.Live.IsIntermissionActive },
                new() { Icon = "🟩", Title = vm.Design.UseChromaKeyBackground ? T("OBS Chroma-Key ausschalten", "Disable OBS Chroma Key") : T("OBS Chroma-Key (Greenscreen) einschalten", "Enable OBS Chroma Key (Greenscreen)"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "chroma green obs key", Execute = () => vm.Design.UseChromaKeyBackground = !vm.Design.UseChromaKeyBackground },
                new() { Icon = "📐", Title = vm.Design.ShowSafeAreaGuides ? T("Broadcast Safe-Area ausblenden", "Hide Broadcast Safe Area") : T("Broadcast Safe-Area einblenden", "Show Broadcast Safe Area"), Category = T("Stream-Extras", "Stream Extras"), Keywords = "safe area guide", Execute = () => vm.Design.ShowSafeAreaGuides = !vm.Design.ShowSafeAreaGuides },
                new() { Icon = "🔊", Title = vm.Live.AudioTestButtonLabel, Category = "Audio", Keywords = "audio test sound", CanExecute = () => !vm.Live.IsQuestionPhase && !vm.Live.IsRevealPhase, Execute = vm.Live.ToggleAudioTest },
                new() { Icon = "📡", Title = vm.BuzzerHub.ServerButtonLabel, Category = "Buzzer", Keywords = "web buzzer server qr", Execute = () => vm.BuzzerHub.ToggleServer() },
                new() { Icon = "🎛", Title = vm.Platform.RemoteApiButtonLabel, Category = T("Plattform", "Platform"), Keywords = "stream deck companion remote api", Execute = () => vm.Platform.ToggleRemoteApi() },
                new() { Icon = "🎯", Title = T("Demo-Quiz laden: Klassisch & Multiple Choice", "Load Demo Quiz: Classic & Multiple Choice"), Category = "Demo", Keywords = "demo beispiel vorlage", Execute = () => vm.FileIo.LoadDemoQuiz(DemoQuizPreset.ClassicTriviaShow) },
                new() { Icon = "✨", Title = T("Demo-Quiz laden: Studio Show-Mix", "Load Demo Quiz: Studio Mixed Show"), Category = "Demo", Keywords = "demo mix buzzer", Execute = () => vm.FileIo.LoadDemoQuiz(DemoQuizPreset.MixedStudioShow) },
                new() { Icon = "🎨", Title = T("Design als Theme exportieren (.qetheme)", "Export Design as Theme (.qetheme)"), Category = "Design", Keywords = "theme export design", Execute = vm.FileIo.ExportThemePackage },
                new() { Icon = "🖌", Title = T("Design-Theme importieren (.qetheme)", "Import Design Theme (.qetheme)"), Category = "Design", Keywords = "theme import design", Execute = vm.FileIo.ImportThemePackage },
                new() { Icon = "📄", Title = T("Ausgewählte Kachel duplizieren", "Duplicate Selected Tile"), Category = "Editor", Keywords = "duplicate copy kachel", CanExecute = () => vm.IsEditorMode && vm.BoardEditor.SelectedTile != null, Execute = () => vm.TileEditor.DuplicateTile(vm.BoardEditor.SelectedTile) },
                new() { Icon = "↩", Title = T("Rückgängig", "Undo"), Category = T("Verlauf", "History"), Shortcut = T("Strg+Z", "Ctrl+Z"), CanExecute = () => vm.CanUndo, Execute = undoAction },
                new() { Icon = "↪", Title = T("Wiederholen", "Redo"), Category = T("Verlauf", "History"), Shortcut = T("Strg+Y", "Ctrl+Y"), CanExecute = () => vm.CanRedo, Execute = () => vm.BoardEditor.EditorRedo() },
                new() { Icon = "🌍", Title = vm.L10n["Menu.LanguageToggle"], Category = T("Sprache", "Language"), Keywords = "language deutsch english sprache", Execute = vm.ToggleLanguage },
                new() { Icon = "①", Title = T("Zu Ebene 1: Quiz-Format wechseln", "Switch to Stage 1: Quiz Format"), Category = "Navigation", Keywords = "format ebene stage", Execute = () => vm.ActiveStage = 0 },
                new() { Icon = "②", Title = T("Zu Ebene 2: Design-Studio wechseln", "Switch to Stage 2: Design Studio"), Category = "Navigation", Keywords = "design studio farben", Execute = () => vm.ActiveStage = 1 },
                new() { Icon = "③", Title = T("Zu Ebene 3: Board & Regie wechseln", "Switch to Stage 3: Board & Control"), Category = "Navigation", Keywords = "board regie editor", Execute = () => vm.ActiveStage = 2 },
                new() { Icon = "⚙", Title = T("Drawer: Board, Kategorien & Teams", "Drawer: Board, Categories & Teams"), Category = "Drawer", Keywords = "setup teams kategorien", Execute = () => vm.ActiveOverlayDrawer = StudioOverlayDrawer.BoardSetup },
                new() { Icon = "🎛", Title = T("Drawer: Audio, Buzzer, Stream-Extras & OBS", "Drawer: Audio, Buzzer, Stream Extras & OBS"), Category = "Drawer", Keywords = "audio buzzer obs streamdeck", Execute = () => vm.ActiveOverlayDrawer = StudioOverlayDrawer.AudioShow }
            };

            foreach (var cat in vm.Package.Categories)
            {
                foreach (var tile in cat.Questions)
                {
                    string summary = !string.IsNullOrWhiteSpace(tile.AnswerTitle)
                        ? tile.AnswerTitle.Trim()
                        : (!string.IsNullOrWhiteSpace(tile.QuestionPromptText)
                            ? tile.QuestionPromptText.Trim()
                            : (tile.HasAudio ? tile.AudioFileName : "Leere Kachel"));
                    if (summary.Length > 46) summary = summary[..45] + "…";
                    var captured = tile;
                    items.Add(new CommandPaletteItem
                    {
                        Icon = tile.IsSpecialQuestion ? "★" : "🧩",
                        Title = $"{cat.Title} · {tile.Points} Pkt — {summary}",
                        Category = "Kachel",
                        Keywords = $"{cat.Title} {tile.Points} {tile.AnswerTitle} {tile.QuestionPromptText} {tile.AudioFileName}",
                        Execute = () =>
                        {
                            vm.ActiveStage = 2;
                            vm.BoardEditor.SelectedTile = captured;
                            if (vm.IsEditorMode) vm.BoardEditor.IsTileInspectorOpen = true;
                            vm.StatusMessage = $"🎯 Zur Kachel gesprungen: {cat.Title} · {captured.Points} Pkt";
                        }
                    });
                }
            }
            return items;
        }
    }
}
