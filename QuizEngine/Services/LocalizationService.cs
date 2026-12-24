// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace QuizEngine.Services
{
    public enum AppLanguage
    {
        German,
        English
    }

    // U11: Vollständige Live-Lokalisierung (DE / EN) mit INotifyPropertyChanged & LanguageChanged-Event für alle Views & ViewModels
    public sealed class LocalizationService : INotifyPropertyChanged
    {
        public static LocalizationService Instance { get; } = new();

        private static readonly Dictionary<string, (string De, string En)> Strings = new(StringComparer.OrdinalIgnoreCase)
        {
            // ===== TOP BAR & NAVIGATION =====
            ["Stage.Format"] = ("① Format", "① Format"),
            ["Stage.Design"] = ("② Design-Studio", "② Design Studio"),
            ["Stage.Board"] = ("③ Board & Regie", "③ Board & Control"),
            ["Header.CmdPaletteBtn"] = ("⌘ Strg+K", "⌘ Ctrl+K"),
            ["Header.CmdPaletteTip"] = ("Schnellsuche & Befehlspalette für Aktionen und Kacheln öffnen (Strg+K)", "Open quick search & command palette for actions and tiles (Ctrl+K)"),
            ["Header.FileTools"] = ("☰ Datei & Tools", "☰ File & Tools"),
            ["Header.FileToolsTip"] = ("Speichern, Laden, ZIP, CSV, Quiz-Check, Demo-Quizze & Themes", "Save, open, ZIP, CSV, Quiz Check, demo quizzes & themes"),
            ["Header.StreamTip"] = ("16:9 Broadcast Stream-Fenster öffnen / fokussieren", "Open / focus 16:9 broadcast stream window"),
            ["Header.ShortcutsTip"] = ("Tastenkürzel & Regie-Spickzettel anzeigen (F1)", "Show keyboard shortcuts & control cheat sheet (F1)"),
            ["Header.DirtyTip"] = ("Ungespeicherte Änderungen (Strg+S)", "Unsaved changes (Ctrl+S)"),
            ["Header.UpdateHint"] = (" · Optional – deine aktuelle Version läuft auch ohne Update weiter", " · Optional – your current version keeps running without updating"),
            ["Header.UpdateInfos"] = ("🌐 Infos", "🌐 Release Notes"),
            ["Header.UpdateSkip"] = ("Überspringen", "Skip"),
            ["Header.CancelExport"] = ("✕ Abbrechen", "✕ Cancel"),

            // ===== FILE & TOOLS DRAWER =====
            ["Drawer.File.Title"] = ("Datei & Studio-Tools", "File & Studio Tools"),
            ["Drawer.File.Sub"] = ("Speichern, Export, Import & Quiz-Check", "Save, export, import & Quiz Check"),
            ["Drawer.File.SecProject"] = ("PROJEKT", "PROJECT"),
            ["Menu.NewQuiz"] = ("✦  Neues Quiz erstellen", "✦  Create New Quiz"),
            ["Menu.OpenQuiz"] = ("📂  Quiz öffnen (.qez / .quiz)", "📂  Open Quiz (.qez / .quiz)"),
            ["Menu.SaveFast"] = ("💾  Schnell speichern (.quiz)", "💾  Quick Save (.quiz)"),
            ["Menu.SaveAs"] = ("📝  Speichern unter…", "📝  Save As…"),
            ["Menu.OpenSavegames"] = ("📁  Savegames-Ordner öffnen", "📁  Open Savegames Folder"),
            ["Drawer.File.SecQuality"] = ("QUALITÄT & TEILEN", "QUALITY & SHARING"),
            ["Menu.QuizCheck"] = ("✔  Quiz-Check ausführen (Medien & Lösungen)", "✔  Run Quiz Check (Media & Answers)"),
            ["Menu.ExportQez"] = ("📦  Als teilbare Datei exportieren (.qez)", "📦  Export Shareable Package (.qez)"),
            ["Menu.ImportQez"] = ("📥  Paket importieren (.qez / .zip)", "📥  Import Package (.qez / .zip)"),
            ["Drawer.File.SecCsv"] = ("TABELLEN (EXCEL / GOOGLE SHEETS)", "SPREADSHEETS (EXCEL / GOOGLE SHEETS)"),
            ["Menu.ImportCsv"] = ("📊  Fragen aus CSV / TSV importieren", "📊  Import Questions from CSV / TSV"),
            ["Menu.ExportCsv"] = ("📤  Aktuelles Quiz als CSV exportieren", "📤  Export Current Quiz as CSV"),
            ["Drawer.File.SecDemos"] = ("DEMO-QUIZZE & DESIGN-THEMES", "DEMO QUIZZES & DESIGN THEMES"),
            ["Menu.DemoClassic"] = ("🎯  Demo-Quiz laden: Klassisch & MC", "🎯  Load Demo Quiz: Classic & MC"),
            ["Menu.DemoMixed"] = ("✨  Demo-Quiz laden: Show-Mix (Buzzer)", "✨  Load Demo Quiz: Mixed Show (Buzzer)"),
            ["Menu.ExportTheme"] = ("🎨  Aktuelles Design als Theme exportieren (.qetheme)", "🎨  Export Current Design as Theme (.qetheme)"),
            ["Menu.ImportTheme"] = ("🖌  Design-Theme importieren (.qetheme)", "🖌  Import Design Theme (.qetheme)"),
            ["Drawer.File.SecRecent"] = ("ZULETZT GEÖFFNET", "RECENTLY OPENED"),
            ["Drawer.File.SecSystem"] = ("SYSTEM & INFO", "SYSTEM & INFO"),
            ["Menu.AutoCheckUpdates"] = ("Beim Start automatisch nach Updates suchen (optional)", "Automatically check for updates on startup (optional)"),
            ["Menu.DiagBundle"] = ("🩺  Diagnose-Paket exportieren (.zip)", "🩺  Export Diagnostic Bundle (.zip)"),
            ["Menu.LanguageToggle"] = ("🌍  Sprache: Deutsch → English", "🌍  Language: English → Deutsch"),
            ["Menu.About"] = ("ℹ️  Über QuizEngine", "ℹ️  About QuizEngine"),
            ["Key.CtrlS"] = ("Strg+S", "Ctrl+S"),
            ["Key.CtrlShiftS"] = ("Strg+⇧+S", "Ctrl+⇧+S"),

            // ===== BOARD SETUP & TEAMS DRAWER =====
            ["Drawer.Board.Title"] = ("⚙ Board-Setup & Teams", "⚙ Board Setup & Teams"),
            ["Drawer.Board.Sub"] = ("Titel, Spielfeld-Größe, Bonus-Regel & Team-Lineup", "Title, board size, bonus rule & team lineup"),
            ["Drawer.Board.ShowTitle"] = ("SHOW-TITEL", "SHOW TITLE"),
            ["Drawer.Board.Dimensions"] = ("Spielfeld-Dimensionen", "Board Dimensions"),
            ["Drawer.Board.Categories"] = ("Kategorien (1–10)", "Categories (1–10)"),
            ["Drawer.Board.QuestionsPerCat"] = ("Fragen / Kat. (1–10)", "Questions / Cat. (1–10)"),
            ["Drawer.Board.PointStep"] = ("Punkteschritt (normal)", "Point Step (normal)"),
            ["Drawer.Board.MinusVal"] = ("⚡ Minus-Wert (Bonus)", "⚡ Penalty Value (Bonus)"),
            ["Drawer.Board.BonusCheck"] = ("⚡ Bonus-Kategorie (ganz rechts als Fixpunkt mit Minuspunkten)", "⚡ Bonus Category (rightmost anchor with minus points)"),
            ["Drawer.Board.TeamsHeader"] = ("Teams (2–6)", "Teams (2–6)"),
            ["Drawer.Board.AddTeam"] = ("+ Team hinzufügen", "+ Add Team"),
            ["Drawer.Board.TeamTip"] = ("Tipp: Farbpunkt links = Farbe wechseln · Feld rechts = lokale Tastatur-Buzzer-Taste (z. B. Q, P, C, M).", "Tip: Left color dot = cycle team color · Right field = local keyboard buzzer key (e.g. Q, P, C, M)."),

            // ===== AUDIO, BUZZER, STREAM EXTRAS & OBS DRAWER =====
            ["Drawer.Audio.Title"] = ("🔊 Audio, Buzzer & Show-Regie", "🔊 Audio, Buzzer & Show Control"),
            ["Drawer.Audio.Sub"] = ("Web-Buzzer, Antwort-Klauen, Audio-Routing & SFX", "Web buzzer, answer steal, audio routing & SFX"),
            ["Drawer.Audio.StreamCard"] = ("📺 STREAM-FENSTER (DISCORD / OBS)", "📺 STREAM WINDOW (DISCORD / OBS)"),
            ["Drawer.Audio.Borderless"] = ("🖥 Randlos (F11)", "🖥 Borderless (F11)"),
            ["Drawer.Audio.AlwaysOnTop"] = ("Immer im Vordergrund (Always on Top)", "Always on Top"),
            ["Drawer.Audio.StreamExtras"] = ("🎬 BROADCAST STREAM-EXTRAS", "🎬 BROADCAST STREAM EXTRAS"),
            ["Drawer.Audio.ChromaKey"] = ("🟩 Chroma-Key", "🟩 Chroma Key"),
            ["Drawer.Audio.SafeArea"] = ("📐 Safe-Area", "📐 Safe Area"),
            ["Drawer.Audio.IntermissionHeadline"] = ("Pause-Überschrift:", "Intermission Headline:"),
            ["Drawer.Audio.SponsorText"] = ("Sponsor- / Kanal-Text (unten links im Stream):", "Sponsor / Channel Text (bottom-left on stream):"),
            ["Drawer.Audio.LogoChoose"] = ("🖼️ Logo…", "🖼️ Logo…"),
            ["Drawer.Audio.RoutingCard"] = ("🎚 AUDIO-ROUTING & SOUNDCHECK", "🎚 AUDIO ROUTING & SOUNDCHECK"),
            ["Drawer.Audio.StreamOut"] = ("🔊 Stream-Ausgabe (Show-Audio & SFX):", "🔊 Stream Output (Show Audio & SFX):"),
            ["Drawer.Audio.VideoOutHint"] = ("ℹ Hinweis: Audio-Fragen, Audio-Auflösungen & SFX nutzen das gewählte Ausgabegerät. Video-Ton läuft aktuell über das Windows-Standardgerät.", "ℹ Note: Audio questions, audio reveals & SFX use the selected output device. Video audio currently plays via the Windows default device."),
            ["Drawer.Audio.HostMon"] = ("🎧 Host-Monitor (Vorhören & Trimmer – spoilerfrei!):", "🎧 Host Monitor (Preview & Trimmer – spoiler-free!):"),
            ["Drawer.Audio.Countdown5s"] = ("⏳ 5-Sekunden-Vorlauf vor jeder Frage-Audio", "⏳ 5-second countdown before each question audio"),
            ["Drawer.Audio.TimerSfxCard"] = ("⏱ TIMER & SHOW-SOUNDEFFEKTE", "⏱ TIMER & SHOW SOUND EFFECTS"),
            ["Drawer.Audio.DefaultTimer"] = ("Standard Antwort-Timer pro Frage:", "Default answer timer per question:"),
            ["Drawer.Audio.EnableSfx"] = ("🔔 Polyphone Show-SFX aktivieren (Richtig/Falsch/Würfel/Timer)", "🔔 Enable polyphonic show SFX (Correct/Wrong/Dice/Timer)"),
            ["Drawer.Audio.SfxVolume"] = ("SFX-Lautstärke:", "SFX Volume:"),
            ["Drawer.Audio.BuzzerCard"] = ("🔔 BUZZER & ANTWORT KLAUEN", "🔔 BUZZER & ANSWER STEAL"),
            ["Drawer.Audio.EnableSteal"] = ("⚡ Antwort klauen (Steal) bei falscher Antwort aktivieren", "⚡ Enable answer steal on wrong answer"),
            ["Drawer.Audio.StealHalf"] = ("Halbe Punkte (50%) beim Antwort-Klauen vergeben", "Award half points (50%) on successful steal"),
            ["Drawer.Audio.GlobalBuzzer"] = ("🔔 Globaler Buzzer-Modus (alle Teams bei jeder Frage)", "🔔 Global buzzer mode (all teams on every question)"),
            ["Drawer.Audio.PauseOnBuzz"] = ("⏸ Frage-Audio automatisch pausieren bei Buzzer", "⏸ Auto-pause question audio on buzz"),
            ["Drawer.Audio.KeyboardBuzzer"] = ("⌨ Lokale Tastatur-Buzzer aktiv (Team-Tasten im Board-Setup)", "⌨ Local keyboard buzzers enabled (team keys in Board Setup)"),
            ["Drawer.Audio.GamepadBuzzer"] = ("🎮 Gamepad-Buzzer (XInput Controller 1–4 → Team 1–4)", "🎮 Gamepad Buzzer (XInput Controllers 1–4 → Teams 1–4)"),
            ["Drawer.Audio.WebBuzzerTitle"] = ("📱 WEB-BUZZER (HANDY · BROWSER · DISCORD)", "📱 WEB BUZZER (PHONE · BROWSER · DISCORD)"),
            ["Drawer.Audio.ActiveJoinLink"] = ("Aktiver Beitritts-Link:", "Active Join Link:"),
            ["Drawer.Audio.Copy"] = ("📋 Kopieren", "📋 Copy"),
            ["Drawer.Audio.QrOnStream"] = ("📺 QR im Stream", "📺 QR on Stream"),
            ["Drawer.Audio.PlatformCard"] = ("🎛 STREAM DECK API & OBS STUDIO (v3.0)", "🎛 STREAM DECK API & OBS STUDIO (v3.0)"),
            ["Drawer.Audio.CopyUrlToken"] = ("📋 URL & Token", "📋 URL & Token"),
            ["Drawer.Audio.ObsTitle"] = ("🎥 OBS Studio WebSocket v5 (Auto-Szenenwechsel)", "🎥 OBS Studio WebSocket v5 (Auto Scene Switch)"),
            ["Drawer.Audio.ObsUrl"] = ("WebSocket-URL:", "WebSocket URL:"),
            ["Drawer.Audio.ObsPass"] = ("Passwort (optional):", "Password (optional):"),
            ["Drawer.Audio.ObsSceneBoard"] = ("Szene Board:", "Board Scene:"),
            ["Drawer.Audio.ObsSceneQuestion"] = ("Szene Frage:", "Question Scene:"),
            ["Drawer.Audio.ObsSceneReveal"] = ("Szene Auflösung:", "Reveal Scene:"),
            ["Drawer.Audio.ObsScenePause"] = ("Szene Pause:", "Pause Scene:"),

            // ===== SHORTCUTS, QUIZ CHECK & COMMAND PALETTE DRAWERS =====
            ["Drawer.Shortcuts.Title"] = ("⌨ Tastenkürzel & Regie-Spickzettel", "⌨ Keyboard Shortcuts & Control Cheat Sheet"),
            ["Drawer.Shortcuts.Sub"] = ("Schnellsteuerung für Live-Show, Editor & lokale Team-Buzzer", "Quick controls for live show, editor & local team buzzers"),
            ["Drawer.Shortcuts.ColLive"] = ("🎬 LIVE-REGIE & MEDIEN", "🎬 LIVE CONTROL & MEDIA"),
            ["Drawer.Shortcuts.KeySpace"] = ("Leertaste", "Space"),
            ["Drawer.Shortcuts.DescSpace"] = ("Audio / Video Play & Pause", "Audio / Video Play & Pause"),
            ["Drawer.Shortcuts.DescR"] = ("Audio / Video ab Startpunkt wiederholen", "Replay audio / video from start"),
            ["Drawer.Shortcuts.Desc12"] = ("Antwort Richtig (1) oder Falsch (2)", "Mark answer Correct (1) or Wrong (2)"),
            ["Drawer.Shortcuts.DescEnter"] = ("Weiter zum Spielfeld (nach Auflösung)", "Return to board (after reveal)"),
            ["Drawer.Shortcuts.DescT"] = ("Antwort-Timer starten / pausieren", "Start / pause answer timer"),
            ["Drawer.Shortcuts.DescHZ"] = ("Bilder-Tipp: Schärfer (H) · Rauszoomen (Z)", "Image hint: Sharpen (H) · Zoom out (Z)"),
            ["Drawer.Shortcuts.DescEsc"] = ("Drawer schließen / Frage abbrechen", "Close drawer / Cancel question"),
            ["Drawer.Shortcuts.DescF11"] = ("Stream-Fenster: Randloses 16:9-Vollbild", "Stream window: Borderless 16:9 fullscreen"),
            ["Drawer.Shortcuts.ColEditor"] = ("✎ EDITOR & PROJEKT", "✎ EDITOR & PROJECT"),
            ["Drawer.Shortcuts.KeyCtrlK"] = ("Strg + K", "Ctrl + K"),
            ["Drawer.Shortcuts.DescCtrlK"] = ("Befehlspalette & Kachel-Schnellsuche", "Command palette & quick tile search"),
            ["Drawer.Shortcuts.KeyCtrlS"] = ("Strg + S", "Ctrl + S"),
            ["Drawer.Shortcuts.DescCtrlS"] = ("Speichern (mit ⇧: Speichern unter)", "Save (with ⇧: Save As)"),
            ["Drawer.Shortcuts.KeyCtrlZY"] = ("Strg + Z / Y", "Ctrl + Z / Y"),
            ["Drawer.Shortcuts.DescCtrlZY"] = ("Rückgängig / Wiederholen (Editor & Live)", "Undo / Redo (Editor & Live)"),
            ["Drawer.Shortcuts.DescAltArrows"] = ("Vorherige / nächste Kachel im Inspector", "Previous / next tile in Inspector"),
            ["Drawer.Shortcuts.KeyRightClick"] = ("Rechtsklick", "Right-click"),
            ["Drawer.Shortcuts.DescRightClick"] = ("Kachel kopieren, einfügen, schneiden, öffnen", "Copy, paste, trim, duplicate or toggle tile"),
            ["Drawer.Shortcuts.DescF1"] = ("Diese Hilfe ein- / ausblenden", "Show / hide this cheat sheet"),
            ["Drawer.Shortcuts.TeamBuzzerHeader"] = ("🔔 AKTIVE TEAM-TASTATUR-BUZZER", "🔔 ACTIVE TEAM KEYBOARD BUZZERS"),
            ["Drawer.Shortcuts.TeamBuzzerHint"] = ("Tasten anpassbar im Drawer „⚙ Board & Teams“.", "Customize keys in the \"⚙ Board & Teams\" drawer."),

            ["Drawer.Check.StartAnyway"] = ("▶ Trotzdem Show starten", "▶ Start Show Anyway"),
            ["Drawer.Check.Rerun"] = ("🔄 Quiz-Check erneut ausführen", "🔄 Re-run Quiz Check"),
            ["Drawer.Check.AllReadyTitle"] = ("✔ Alle Kacheln sind startklar!", "✔ All tiles are ready!"),
            ["Drawer.Check.AllReadyBody"] = ("Alle benötigten Medien, Fragen und Lösungen für das aktive Format sind vorhanden. Deine Show kann sofort losgehen!", "All required media, questions and answers for the active format are in place. Your show is ready to launch!"),

            ["Drawer.Palette.Footer"] = ("↑ / ↓ auswählen  ·  Enter ausführen  ·  Esc schließen  ·  Sucht Aktionen & alle Kacheln", "↑ / ↓ select  ·  Enter run  ·  Esc close  ·  Searches actions & all tiles"),

            // ===== STAGE 1: FORMAT HUB =====
            ["Format.Badge"] = ("EBENE 1 VON 3  ·  QUIZ-FORMAT & PROJEKT-HUB", "STAGE 1 OF 3  ·  QUIZ FORMAT & PROJECT HUB"),
            ["Format.Hero"] = ("Welche Show möchtest du heute produzieren?", "Which show do you want to produce today?"),
            ["Format.HeroSub"] = ("Jedes Format blendet automatisch nur die passenden Werkzeuge ein – Design, Farben und Texte bleiben jederzeit voll dynamisch.", "Each format automatically shows only the relevant tools – design, colors and texts stay fully dynamic at all times."),
            ["Format.ActiveBadge"] = ("✔ AKTIV", "✔ ACTIVE"),
            ["Format.AV.Title"] = ("Audio & Video", "Audio & Video"),
            ["Format.AV.Sub"] = ("Audio oder Video frei für Frage & Auflösung", "Audio or video freely for question & reveal"),
            ["Format.AV.Desc"] = ("Kurze Song- oder Video-Clips als Frage (mit Visualizer oder sichtbarem Video, auch stumm) und längeres Audio, Video + Lösungstext als Auflösung – inkl. integriertem Trimmer.", "Short song or video clips as questions (with visualizer or visible video, even muted) and longer audio, video + solution text as reveal – including built-in trimmer."),
            ["Format.AV.Tag1"] = ("Audio & Video flexibel", "Flexible Audio & Video"),
            ["Format.AV.Tag2"] = ("Trimmer & FFT", "Trimmer & FFT"),
            ["Format.AV.Tag3"] = ("Host-Monitor-Routing", "Host Monitor Routing"),
            ["Format.Img.Title"] = ("Bilder-Quiz (Wer kennt's?)", "Image Quiz (Guess the Picture)"),
            ["Format.Img.Sub"] = ("Blur · Zoom · Ausschnitt · Live-Tipps", "Blur · Zoom · Crop · Live Hints"),
            ["Format.Img.Desc"] = ("Zeige Screenshots, Orte, Filmstills oder Logos mit proportionalem WYSIWYG-Blur & Zoom und gib während der Show live schärfere Tipps.", "Show screenshots, places, film stills or logos with proportional WYSIWYG blur & zoom and reveal sharper hints live during the show."),
            ["Format.Img.Tag1"] = ("WYSIWYG Bildstudio", "WYSIWYG Image Studio"),
            ["Format.Img.Tag2"] = ("Live-Tipps (H/Z)", "Live Hints (H/Z)"),
            ["Format.Img.Tag3"] = ("Separates Lösungsbild", "Separate Reveal Image"),
            ["Format.Text.Title"] = ("Klassisches Fragen-Quiz", "Classic Trivia Quiz"),
            ["Format.Text.Sub"] = ("Jeopardy · Pub-Quiz · Multiple-Choice", "Jeopardy · Pub Quiz · Multiple Choice"),
            ["Format.Text.Desc"] = ("Aufgeräumte Text- & Multiple-Choice-Fragen (A–D) mit Antwort-Timer, Excel/CSV-Import, Bonus-Runde und individuellem Show-Styling.", "Clean text & multiple-choice (A–D) questions with answer timer, Excel/CSV import, bonus round and custom show styling."),
            ["Format.Text.Tag1"] = ("Multiple-Choice A–D", "Multiple Choice A–D"),
            ["Format.Text.Tag2"] = ("Excel / CSV Import", "Excel / CSV Import"),
            ["Format.Text.Tag3"] = ("Antwort-Timer", "Answer Timer"),
            ["Format.Mix.Title"] = ("Show-Mix (Mix-Up · Alle Features)", "Mixed Show (All Features)"),
            ["Format.Mix.Sub"] = ("Audio · Video · Bild · Text · MC komplett frei kombinierbar", "Audio · Video · Image · Text · MC freely combinable"),
            ["Format.Mix.Desc"] = ("Alle Funktionen der Engine gleichzeitig freigeschaltet: Jede einzelne Kachel kann Audio, sichtbares/stummes Video, Blur-Bild, Fragetext, A/B/C/D und Audio-/Video-/Bild-Auflösung beliebig mischen.", "All engine features unlocked simultaneously: every tile can freely combine audio, visible/muted video, blurred image, text prompt, A/B/C/D and audio/video/image reveal."),
            ["Format.Mix.Tag1"] = ("Alle Medien pro Kachel", "All Media per Tile"),
            ["Format.Mix.Tag2"] = ("Sonderfragen & Steal", "Special Rounds & Steal"),
            ["Format.BoardTeamsBtn"] = ("⚙ Board & Teams konfigurieren", "⚙ Configure Board & Teams"),
            ["Format.OpenBtn"] = ("📂 Öffnen", "📂 Open"),
            ["Format.SavegamesBtn"] = ("📁 Savegames", "📁 Savegames"),
            ["Format.CsvBtn"] = ("📊 CSV", "📊 CSV"),
            ["Format.SkipToBoard"] = ("Direkt zu ③ Board", "Jump to ③ Board"),
            ["Format.NextDesign"] = ("Weiter zu ② Design-Studio →", "Next: ② Design Studio →"),
            ["Format.QuickDemos"] = ("🎯 SOFORT LOSLEGEN:", "🎯 QUICK START:"),
            ["Format.DemoClassicBtn"] = ("🎯 Demo: Klassisch & MC", "🎯 Demo: Classic & MC"),
            ["Format.DemoMixedBtn"] = ("✨ Demo: Show-Mix (Buzzer)", "✨ Demo: Mixed Show (Buzzer)"),
            ["Format.DemoAvBtn"] = ("🎬 Vorlage: Audio & Video", "🎬 Template: Audio & Video"),
            ["Format.Recent"] = ("🕒 ZULETZT:", "🕒 RECENT:"),

            // ===== STAGE 2: DESIGN STUDIO =====
            ["Design.Rail.Themes"] = ("Themes", "Themes"),
            ["Design.Rail.Bg"] = ("BG", "BG"),
            ["Design.Rail.Colors"] = ("Farben", "Colors"),
            ["Design.Rail.Styles"] = ("Stile", "Styles"),
            ["Design.Rail.Reset"] = ("Reset", "Reset"),
            ["Design.Rail.Panel"] = ("Panel", "Panel"),
            ["Design.Sec0.Title"] = ("🎨 Show-Design Vorlagen", "🎨 Show Design Presets"),
            ["Design.Sec0.Sub"] = ("1-Klick-Startpunkte – danach frei anpassbar", "1-click starting points – freely customizable"),
            ["Design.Sec0.Community"] = ("COMMUNITY-THEMES (.QETHEME)", "COMMUNITY THEMES (.QETHEME)"),
            ["Design.Sec0.Export"] = ("📤 Exportieren", "📤 Export"),
            ["Design.Sec0.Import"] = ("📥 Importieren", "📥 Import"),
            ["Design.Sec1.Title"] = ("🌌 Hintergrund & Atmosphäre", "🌌 Background & Atmosphere"),
            ["Design.Sec1.Sub"] = ("Farbe, Verlauf, Radial-Glow oder eigenes Bild", "Solid color, gradient, radial glow or custom image"),
            ["Design.Sec1.Solid"] = ("Einfarbig", "Solid Color"),
            ["Design.Sec1.Linear"] = ("Linear-Verlauf", "Linear Gradient"),
            ["Design.Sec1.Radial"] = ("Radial-Glow", "Radial Glow"),
            ["Design.Sec1.Image"] = ("🖼️ Eigenes Bild", "🖼️ Custom Image"),
            ["Design.Sec1.QuickGradients"] = ("SCHNELL-VERLÄUFE", "QUICK GRADIENTS"),
            ["Design.Sec1.Angle"] = ("Verlaufswinkel:", "Gradient Angle:"),
            ["Design.Sec1.BgImageHeader"] = ("HINTERGRUNDBILD", "BACKGROUND IMAGE"),
            ["Design.Sec1.ChooseImg"] = ("🖼️ Bild wählen...", "🖼️ Choose Image…"),
            ["Design.Sec1.RemoveImg"] = ("✕ Entfernen", "✕ Remove"),
            ["Design.Sec1.Dim"] = ("Abdunklung:", "Dimming:"),
            ["Design.Sec1.Spotlights"] = ("✨ Farbige Studio-Spotlights im Hintergrund", "✨ Colored studio spotlights in background"),
            ["Design.Sec2.Title"] = ("💧 Farb-Studio (RGB & Hex)", "💧 Color Studio (RGB & Hex)"),
            ["Design.Sec2.Sub"] = ("Jedes Element live im Stream einfärben", "Color every element live on stream"),
            ["Design.Sec2.SlotHeader"] = ("FARBSLOT WÄHLEN", "SELECT COLOR SLOT"),
            ["Design.Sec2.Bg1"] = ("BG Farbe 1", "BG Color 1"),
            ["Design.Sec2.Bg2"] = ("BG Farbe 2", "BG Color 2"),
            ["Design.Sec2.Primary"] = ("Haupt-Akzent", "Primary Accent"),
            ["Design.Sec2.Secondary"] = ("Zweit-Akzent", "Secondary Accent"),
            ["Design.Sec2.Card"] = ("Karten-Fläche", "Card Surface"),
            ["Design.Sec2.Points"] = ("Punkte-Farbe", "Points Color"),
            ["Design.Sec2.Text"] = ("Textfarbe", "Text Color"),
            ["Design.Sec2.QuickPalette"] = ("SCHNELL-PALETTE", "QUICK PALETTE"),
            ["Design.Sec3.Title"] = ("🧩 Elemente & Typografie", "🧩 Elements & Typography"),
            ["Design.Sec3.Sub"] = ("Kacheln, Header, Schriftart, Radius & Deckkraft", "Tiles, headers, font, corner radius & opacity"),
            ["Design.Sec3.TileStyle"] = ("KACHEL-STIL", "TILE STYLE"),
            ["Design.Sec3.TileJewel"] = ("Jewel-Verlauf", "Jewel Gradient"),
            ["Design.Sec3.TileNeon"] = ("Neon-Rahmen", "Neon Outline"),
            ["Design.Sec3.CatHeader"] = ("KATEGORIE-HEADER", "CATEGORY HEADER"),
            ["Design.Sec3.CatTopBar"] = ("Streifen oben", "Accent Top Bar"),
            ["Design.Sec3.CatSolid"] = ("Vollfarbe", "Solid Accent"),
            ["Design.Sec3.CatUnderline"] = ("Unterlinie", "Underline"),
            ["Design.Sec3.CatNeon"] = ("Neon-Rahmen", "Neon Frame"),
            ["Design.Sec3.HeaderStyle"] = ("SCOREBOARD-LEISTE", "SCOREBOARD BAR"),
            ["Design.Sec3.Font"] = ("SCHRIFTART (STREAM)", "FONT FAMILY (STREAM)"),
            ["Design.Sec3.Radius"] = ("Ecken-Radius:", "Corner Radius:"),
            ["Design.Sec3.FontSize"] = ("Punkte-Größe:", "Points Size:"),
            ["Design.Sec3.Opacity"] = ("Deckkraft:", "Opacity:"),
            ["Design.Sec3.CatColors"] = ("🌈 Eigene Farbe je Kategorie", "🌈 Individual color per category"),
            ["Design.LiveStage"] = ("LIVE-BÜHNE", "LIVE STAGE"),
            ["Design.TabBoard"] = ("📋 Spielfeld", "📋 Board"),
            ["Design.TabQuestion"] = ("❓ Frage", "❓ Question"),
            ["Design.TabReveal"] = ("✔ Auflösung", "✔ Reveal"),
            ["Design.BackFormat"] = ("← Zurück zu ① Format", "← Back to ① Format"),
            ["Design.NextBoard"] = ("Weiter zu ③ Board & Regie →", "Next: ③ Board & Control →"),

            // ===== STAGE 3: BOARD & INSPECTOR & LIVE DOCK =====
            ["Board.ModeEditor"] = ("✎ Editor", "✎ Editor"),
            ["Board.ModeLive"] = ("🎬 Live-Regie", "🎬 Live Control"),
            ["Board.BtnBoardTeams"] = ("⚙ Board & Teams", "⚙ Board & Teams"),
            ["Board.BtnAudioShow"] = ("🔊 Audio & Show", "🔊 Audio & Show"),
            ["Board.BtnInspector"] = ("◫ Inspector", "◫ Inspector"),
            ["Board.RollStartTeam"] = ("🎲 Start-Team würfeln", "🎲 Roll Starting Team"),
            ["Board.StartShow"] = ("▶ Show starten", "▶ Start Show"),
            ["Board.StartRestart"] = ("▶ Start / Neustart", "▶ Start / Restart"),
            ["Board.BackToSetup"] = ("Zurück ins Setup", "Back to Setup"),
            ["Board.TeamTurnBtn"] = ("Dran", "Turn"),
            ["Board.BonusBadge"] = ("⚡ BONUS · MINUS", "⚡ BONUS · PENALTY"),
            ["Board.CtxTrim"] = ("✂  Medien schneiden (Trimmer)", "✂  Trim Media (Trimmer)"),
            ["Board.CtxSpecial"] = ("★  Sonderfrage umschalten", "★  Toggle Special Question"),
            ["Board.CtxCopy"] = ("📋  Kachel-Inhalt kopieren", "📋  Copy Tile Content"),
            ["Board.CtxPaste"] = ("📥  Kachel-Inhalt einfügen", "📥  Paste Tile Content"),
            ["Board.CtxDuplicate"] = ("📄  Kachel duplizieren (in nächste freie)", "📄  Duplicate Tile (next empty slot)"),
            ["Board.CtxClear"] = ("🗑  Kachel-Inhalt leeren", "🗑  Clear Tile Content"),
            ["Board.CtxTogglePlayed"] = ("🔄  Offen / Gespielt umschalten", "🔄  Toggle Open / Played"),

            ["Inspector.Tab1"] = ("① Frage & Medien", "① Question & Media"),
            ["Inspector.Tab2"] = ("② Lösung & Regeln", "② Answer & Rules"),
            ["Inspector.PromptHeader"] = ("❓ FRAGETEXT (GROSS IM STREAM)", "❓ QUESTION PROMPT (LARGE ON STREAM)"),
            ["Inspector.ImageHeader"] = ("🖼️ FRAGE-BILD (WYSIWYG)", "🖼️ QUESTION IMAGE (WYSIWYG)"),
            ["Inspector.ImageDropHint"] = ("Bild hochladen oder direkt auf eine Kachel ziehen", "Upload an image or drag & drop directly onto a tile"),
            ["Inspector.ChooseQuestionImg"] = ("🖼️ Frage-Bild wählen...", "🖼️ Choose Question Image…"),
            ["Inspector.ImageCaption"] = ("Bild-Untertitel / Frage (optional):", "Image Caption / Question (optional):"),
            ["Inspector.ShowVideoVisual"] = ("🎬 Videobild im Stream anzeigen (aus = nur Ton)", "🎬 Show video picture on stream (off = audio only)"),
            ["Inspector.MuteQuestionVideo"] = ("🔇 Stumm abspielen (ohne Ton)", "🔇 Play muted (no audio)"),
            ["Inspector.StartSec"] = ("Start (Sek.):", "Start (sec):"),
            ["Inspector.EndSec"] = ("Ende (Sek., 0=voll):", "End (sec, 0=full):"),
            ["Inspector.Volume"] = ("🔊 Pegel", "🔊 Level"),
            ["Inspector.FileBtn"] = ("📁 Datei", "📁 File"),
            ["Inspector.TrimBtn"] = ("✂ Schneiden", "✂ Trim"),
            ["Inspector.ChooseRevealMedia"] = ("📁 Video / Audio...", "📁 Video / Audio…"),
            ["Inspector.CopyQToReveal"] = ("📋 Gleiche Datei wie Frage übernehmen", "📋 Reuse same file as question"),
            ["Inspector.McCheck"] = ("🔘 Multiple-Choice Optionen (A / B / C / D)", "🔘 Multiple Choice Options (A / B / C / D)"),
            ["Inspector.McCorrect"] = ("Richtige Option:", "Correct Option:"),
            ["Inspector.SolutionHeader"] = ("✔ LÖSUNG / RICHTIGE ANTWORT", "✔ SOLUTION / CORRECT ANSWER"),
            ["Inspector.SolutionSub"] = ("Zusatzinfo / Jahr / Erklärung (optional):", "Extra Info / Year / Explanation (optional):"),
            ["Inspector.Points"] = ("Punkte:", "Points:"),
            ["Inspector.Penalty"] = ("Abzug:", "Penalty:"),
            ["Inspector.Timer"] = ("⏱ Timer (s):", "⏱ Timer (s):"),
            ["Inspector.RevealImgHeader"] = ("🖼️ SEPARATES AUFLÖSUNGS-BILD (OPTIONAL)", "🖼️ SEPARATE REVEAL IMAGE (OPTIONAL)"),
            ["Inspector.ChooseRevealImg"] = ("🖼️ Bild wählen...", "🖼️ Choose Image…"),
            ["Inspector.KindHeader"] = ("🧩 FRAGETYP-MODUS (PLUGIN)", "🧩 QUESTION KIND (PLUGIN)"),
            ["Inspector.EstTarget"] = ("Exakter Zielwert:", "Exact Target Value:"),
            ["Inspector.EstUnit"] = ("Einheit (z. B. km, €):", "Unit (e.g. km, $):"),
            ["Inspector.OrderLabel"] = ("Begriffe in richtiger Reihenfolge (1 pro Zeile – im Stream automatisch gemischt):", "Items in correct order (1 per line – auto-shuffled on stream):"),
            ["Inspector.HotSeatNotes"] = ("Hot-Seat Regie-Hinweis (optional):", "Hot-Seat Host Note (optional):"),
            ["Inspector.SpecialCheck"] = ("★ Als Sonderfrage markieren", "★ Mark as Special Question"),
            ["Inspector.SpecialDouble"] = ("×2 Doppelte Punkte", "×2 Double Points"),
            ["Inspector.SpecialRisk"] = ("Risiko / Minus", "Risk / Penalty"),
            ["Inspector.SpecialBuzzer"] = ("Alle Teams / Buzzer", "All Teams / Buzzer"),
            ["Inspector.SpecialOneShot"] = ("Nur 1× Hören", "Play Once Only"),
            ["Inspector.SpecialNote"] = ("Eigene Fragenart / Hinweis:", "Custom Rule / Note:"),

            ["Live.Title"] = ("🎬 LIVE-REGIE", "🎬 LIVE CONTROL"),
            ["Live.HostAnswer"] = ("LÖSUNG (NUR HOST)", "SOLUTION (HOST ONLY)"),
            ["Live.UnlockOneShot"] = ("🔓 Entsperren", "🔓 Unlock"),
            ["Live.OneShotLocked"] = ("🎧 Nur 1× Hören: Replay gesperrt", "🎧 Play Once Only: Replay locked"),
            ["Live.McHeader"] = ("🔘 MULTIPLE-CHOICE", "🔘 MULTIPLE CHOICE"),
            ["Live.Sharpen"] = ("💧 Schärfer (H)", "💧 Sharpen (H)"),
            ["Live.ZoomOut"] = ("🔍 Zoom (Z)", "🔍 Zoom Out (Z)"),
            ["Live.BuzzerFree"] = ("↺ Frei", "↺ Reset"),
            ["Live.Cancel"] = ("↩ Abbruch (Esc)", "↩ Cancel (Esc)"),
            ["Live.RevealBtn"] = ("👁 Auflösen", "👁 Reveal"),
            ["Live.NextBtn"] = ("➡ Weiter (Enter)", "➡ Next (Enter)"),

            // ===== STREAM WINDOW =====
            ["Stream.OnTurn"] = ("AM ZUG: ", "UP NEXT: "),
            ["Stream.PtsShort"] = (" PKT", " PTS"),
            ["Stream.AudioTestTitle"] = ("🔊 STREAM AUDIO-TEST LÄUFT", "🔊 STREAM AUDIO TEST RUNNING"),
            ["Stream.AudioTestSub"] = ("Hört ihr den Sound? Stellt jetzt eure Discord-Stream-Lautstärke angenehm ein!", "Can you hear the sound? Adjust your Discord stream volume now!"),
            ["Stream.AudioTestBoard"] = ("🔊 STREAM AUDIO-TEST LÄUFT  ·  Hört ihr den Sound? Bitte Lautstärke einstellen!", "🔊 STREAM AUDIO TEST RUNNING  ·  Can you hear the sound? Please adjust your volume!"),
            ["Stream.SpecialBadge"] = ("★ SONDERFRAGE", "★ SPECIAL QUESTION"),
            ["Stream.DoubleBadge"] = ("✦ ×2 DOPPELTE PUNKTE", "✦ ×2 DOUBLE POINTS"),
            ["Stream.BuzzerBadge"] = ("🔔 ALLE TEAMS · BUZZER", "🔔 ALL TEAMS · BUZZER"),
            ["Stream.OneShotBadge"] = ("🎧 NUR 1× HÖREN", "🎧 PLAY ONCE ONLY"),
            ["Stream.AudioCountdown"] = ("AUDIO STARTET IN", "AUDIO STARTS IN"),
            ["Stream.VideoCountdown"] = ("VIDEO STARTET IN", "VIDEO STARTS IN"),
            ["Stream.VideoReady"] = ("VIDEO-CLIP BEREIT", "VIDEO CLIP READY"),
            ["Stream.VideoReadySub"] = ("Startet auf Signal der Regie...", "Starts on host signal…"),
            ["Stream.MutedBadge"] = ("🔇 STUMM", "🔇 MUTED"),
            ["Stream.StealOpen"] = ("⚡ ABSTAUBER-RUNDE OFFEN – JETZT KLAUEN!", "⚡ STEAL ROUND OPEN – BUZZ IN TO STEAL!"),
            ["Stream.FinalResults"] = ("ENDERGEBNIS", "FINAL RESULTS"),
            ["Stream.JoinBuzzer"] = ("📱 MITBUZZERN", "📱 JOIN BUZZER"),
            ["Stream.IntermissionBadge"] = ("⏸  SHOW-PAUSE  ·  INTERMISSION", "⏸  SHOW BREAK  ·  INTERMISSION"),
            ["Stream.TimeBadge"] = ("⏱ ZEIT", "⏱ TIME"),
            ["Stream.QuestionVideoError"] = ("⚠ Frage-Video konnte nicht abgespielt werden", "⚠ Question video could not be played"),
            ["Stream.VideoRevealPrefix"] = ("🎬 VIDEO-AUFLÖSUNG  ·  ", "🎬 VIDEO REVEAL  ·  "),
            ["Stream.RevealVideoError"] = ("⚠ Video konnte nicht abgespielt werden", "⚠ Video could not be played"),
            ["Stream.ImageRevealPrefix"] = ("🖼️ AUFLÖSUNG  ·  ", "🖼️ REVEAL  ·  "),

            // ===== TOOLTIPS, PREVIEW & BADGES =====
            ["Host.TeamColor.Tip"] = ("Klicken für nächste Team-Farbe", "Click for next team color"),
            ["Host.TeamBuzzerKey.Tip"] = ("Lokale Tastatur-Buzzer-Taste für dieses Team (z. B. Q, P, C, M)", "Local keyboard buzzer key for this team (e.g. Q, P, C, M)"),
            ["Host.TeamHex.Tip"] = ("Hex-Farbcode", "Hex color code"),
            ["Host.QuizCheck.JumpTip"] = ("Klicken, um direkt zu dieser Kachel zu springen", "Click to jump directly to this tile"),
            ["Host.CloseEsc.Tip"] = ("Schließen (Esc)", "Close (Esc)"),
            ["Host.CloseEscF1.Tip"] = ("Schließen (Esc / F1)", "Close (Esc / F1)"),
            ["Host.Close.Tip"] = ("Schließen", "Close"),

            ["Board.BuzzerPill.Tip"] = ("Web-Buzzer-Server läuft – klicken für Link, QR-Code & Einstellungen", "Web buzzer server running – click for link, QR code & settings"),
            ["Board.ReadinessJump.Tip"] = ("Klicken, um direkt zur nächsten unvollständigen Kachel zu springen", "Click to jump directly to the next incomplete tile"),
            ["Board.QuizCheck.Tip"] = ("Klickbaren Quiz-Check öffnen (alle fehlenden Medien & Lösungen mit Kachel-Sprung)", "Open clickable Quiz Check (all missing media & answers with tile jump)"),
            ["Board.TeamBuzzerKey.Tip"] = ("Tastatur-Buzzer-Taste dieses Teams", "Keyboard buzzer key for this team"),
            ["Board.CatColor.Tip"] = ("Kategorie-Akzentfarbe wechseln", "Change category accent color"),
            ["Board.CatDrag.Tip"] = ("Kategorie ziehen, um Position zu ändern", "Drag category to reorder"),
            ["Board.Insp.PrevTip"] = ("Vorherige Kachel (Alt+←)", "Previous tile (Alt+←)"),
            ["Board.Insp.NextTip"] = ("Nächste Kachel (Alt+→)", "Next tile (Alt+→)"),
            ["Board.Insp.DupTip"] = ("Kachel in nächste freie Kachel duplizieren", "Duplicate tile into next empty tile"),
            ["Board.Insp.ClearTip"] = ("Kachel-Inhalte leeren (Punktwert bleibt erhalten)", "Clear tile contents (keeps point value)"),
            ["Board.Insp.CloseTip"] = ("Inspector einklappen", "Collapse inspector"),
            ["Board.Insp.RemoveQMediaTip"] = ("Frage-Audio / -Video entfernen", "Remove question audio / video"),
            ["Board.Insp.RemoveRMediaTip"] = ("Auflösungs-Media entfernen (Auflösung zeigt dann nur Text/Bild)", "Remove reveal media (reveal will show text/image only)"),
            ["Board.Live.TimerResetTip"] = ("Timer zurücksetzen", "Reset timer"),
            ["Board.Live.McLockATip"] = ("1. Klick: Antwort A im Stream einloggen (TV-Gold)", "1st click: Lock in option A on stream (TV gold)"),
            ["Board.Live.McLockBTip"] = ("1. Klick: Antwort B im Stream einloggen (TV-Gold)", "1st click: Lock in option B on stream (TV gold)"),
            ["Board.Live.McLockCTip"] = ("1. Klick: Antwort C im Stream einloggen (TV-Gold)", "1st click: Lock in option C on stream (TV gold)"),
            ["Board.Live.McLockDTip"] = ("1. Klick: Antwort D im Stream einloggen (TV-Gold)", "1st click: Lock in option D on stream (TV gold)"),
            ["Board.Live.StealAwardTip"] = ("Direkt Punkte an dieses Team vergeben (Steal / Buzzer-Treffer)", "Directly award points to this team (steal / buzzer hit)"),

            ["Design.Rail.ResetTip"] = ("Standard-Design „Midnight Studio“ wiederherstellen", "Restore default 'Midnight Studio' design"),
            ["Design.Rail.PanelTip"] = ("Werkzeug-Drawer ein-/ausblenden für maximale Live-Vorschau", "Toggle tool drawer for maximum live preview"),
            ["Design.Rail.ThemesTip"] = ("Vorgefertigte Show-Designs", "Built-in show themes"),
            ["Design.Rail.BgTip"] = ("Hintergrund, Farbverläufe & eigenes Bild", "Background, gradients & custom image"),
            ["Design.Rail.CloseTip"] = ("Panel einklappen", "Collapse panel"),
            ["Design.Prev.TeamPts"] = ("300 PKT", "300 PTS"),
            ["Design.Prev.CatSpecial"] = ("Beispiel-Kategorie  ·  ★ Sonderfrage", "Sample Category  ·  ★ Special Question"),
            ["Design.Prev.PointsHero"] = ("300 PUNKTE", "300 POINTS"),
            ["Design.Prev.QuestionSample"] = ("Aus welchem legendären Sci-Fi-Film stammt diese unverkennbare Titelmelodie?", "Which legendary sci-fi film features this unmistakable theme melody?"),
            ["Design.Prev.CorrectSample"] = ("✔ RICHTIG · Rotes Team (+300 Punkte)", "✔ CORRECT · Red Team (+300 Points)"),
            ["Design.Prev.RevealHeaderSample"] = ("✦  AUFLÖSUNG  ·  Beispiel-Kategorie (300 Punkte)  ✦", "✦  ANSWER  ·  Sample Category (300 Points)  ✦"),
            ["Design.Prev.SubtitleSample"] = ("Erschienen 2014 · Orgel-Soundtrack von Hans Zimmer", "Released 2014 · Organ soundtrack by Hans Zimmer"),

            // ===== MEDIA TRIMMER & DIALOGS =====
            ["Trimmer.Title"] = ("QuizEngine – Media-Trimmer (Audio & Video)", "QuizEngine – Media Trimmer (Audio & Video)"),
            ["Trimmer.Header"] = ("✂ MEDIA-TRIMMER", "✂ MEDIA TRIMMER"),
            ["Trimmer.TotalDurationZero"] = ("Gesamtlänge: 00:00.0", "Total length: 00:00.0"),
            ["Trimmer.PlaySpace"] = ("▶ Play (Leertaste)", "▶ Play (Space)"),
            ["Trimmer.Analyzing"] = ("Wellenform wird analysiert...", "Analyzing waveform…"),
            ["Trimmer.Tip"] = ("Tipp: Ziehe die grüne IN- oder rote OUT-Linie direkt auf der Wellenform · Klicke zum Springen · Shortcuts: Leertaste (Play/Pause), P (Ausschnitt), I (Start), O (Ende), ←/→ (±1s)", "Tip: Drag the green IN or red OUT line on the waveform · Click to seek · Shortcuts: Space (Play/Pause), P (Selection), I (In), O (Out), ←/→ (±1s)"),
            ["Trimmer.PlaySelection"] = ("▶ Ausschnitt (P)", "▶ Selection (P)"),
            ["Trimmer.MarkIn"] = ("[ I ] Start hier", "[ I ] Mark In"),
            ["Trimmer.MarkOut"] = ("[ O ] Ende hier", "[ O ] Mark Out"),
            ["Trimmer.AutoGain"] = ("⚡ Pegel angleichen", "⚡ Auto Level"),
            ["Trimmer.StartPoint"] = ("Startpunkt (IN):", "Start (IN):"),
            ["Trimmer.EndPoint"] = ("Endpunkt (OUT):", "End (OUT):"),
            ["Trimmer.FullLength"] = ("↺ Volle Länge", "↺ Full Length"),
            ["Trimmer.ExportWav"] = ("💾 Ausschnitt als .wav speichern", "💾 Export selection as .wav"),
            ["Trimmer.Cancel"] = ("Abbrechen", "Cancel"),
            ["Trimmer.Apply"] = ("✔ Schnitt übernehmen", "✔ Apply Trim"),

            ["Dialog.Notice"] = ("Hinweis", "Notice"),
            ["Dialog.Cancel"] = ("Abbrechen", "Cancel"),
            ["Dialog.No"] = ("Nein", "No"),
            ["Dialog.Yes"] = ("Ja", "Yes"),
            ["Dialog.Ok"] = ("OK", "OK"),

            // ===== v3.1 EDITOR-FILTER, TABELLE, MEDIEN, EXCEL, SERIAL, VIDEO-ROUTING, ONBOARDING & UI-SCALE =====
            ["Editor.View.Board"] = ("🎛 Board", "🎛 Board"),
            ["Editor.View.Table"] = ("📋 Tabelle", "📋 Table"),
            ["Editor.View.Media"] = ("🗂 Medien", "🗂 Media"),
            ["Editor.Filter.All"] = ("Alle", "All"),
            ["Editor.Filter.Incomplete"] = ("⚠ Offen", "⚠ Incomplete"),
            ["Editor.Filter.Special"] = ("★ Sonder", "★ Special"),
            ["Editor.Filter.MC"] = ("A–D MC", "A–D MC"),
            ["Editor.Filter.SearchHint"] = ("🔍 Kacheln, Fragen, Antworten oder Medien filtern...", "🔍 Filter tiles, prompts, answers or media..."),
            ["Editor.Bulk.SelectAll"] = ("☑ Alle", "☑ All"),
            ["Editor.Bulk.ClearSel"] = ("☐ Keine", "☐ None"),
            ["Editor.Bulk.TimerSec"] = ("Timer (s):", "Timer (s):"),
            ["Editor.Bulk.ApplyTimer"] = ("⏱ Timer setzen", "⏱ Set Timer"),
            ["Editor.Bulk.ToggleSpecial"] = ("★ Sonderfrage", "★ Toggle Special"),
            ["Editor.Bulk.ClearTiles"] = ("🗑 Leeren", "🗑 Clear"),
            ["Editor.Table.ColCat"] = ("Kategorie", "Category"),
            ["Editor.Table.ColPts"] = ("Punkte", "Points"),
            ["Editor.Table.ColPrompt"] = ("Frage / Hinweis", "Question / Prompt"),
            ["Editor.Table.ColAnswer"] = ("Lösung", "Answer"),
            ["Editor.Table.ColTimer"] = ("Timer", "Timer"),
            ["Editor.Media.Title"] = ("🗂 PROJEKT-MEDIEN-BIBLIOTHEK", "🗂 PROJECT MEDIA LIBRARY"),
            ["Editor.Media.Refresh"] = ("↻ Aktualisieren", "↻ Refresh"),
            ["Editor.Media.Empty"] = ("Noch keine Medien im Quiz hinterlegt. Ziehe Audio-, Video- oder Bilddateien auf eine Kachel oder wähle sie im Inspector.", "No media files in this quiz yet. Drop audio, video or image files onto a tile or pick them in the inspector."),
            ["Editor.Media.AssignQ"] = ("→ Frage", "→ Question"),
            ["Editor.Media.AssignR"] = ("→ Auflösung", "→ Reveal"),

            ["Menu.ImportXlsx"] = ("📗  Excel-Arbeitsmappe importieren (.xlsx)", "📗  Import Excel workbook (.xlsx)"),
            ["Menu.ExportXlsx"] = ("📗  Als Excel-Arbeitsmappe exportieren (.xlsx)", "📗  Export as Excel workbook (.xlsx)"),
            ["Menu.ExportSchema"] = ("📐  JSON-Schema v3 exportieren (.json)", "📐  Export JSON Schema v3 (.json)"),
            ["Menu.UiScale"] = ("🔎 UI-Skalierung (Strg +/-/0)", "🔎 UI Scale (Ctrl +/-/0)"),
            ["Menu.Onboarding"] = ("👋  Erststart-Assistent öffnen", "👋  Open Getting Started Guide"),

            ["Drawer.Audio.SerialBuzzer"] = ("🔌 Serial / Arduino-Buzzer (COM-Port)", "🔌 Serial / Arduino buzzer (COM port)"),
            ["Drawer.Audio.SerialPort"] = ("COM-Port:", "COM Port:"),
            ["Drawer.Audio.SerialBaud"] = ("Baud:", "Baud:"),
            ["Drawer.Audio.VideoBackend"] = ("🎬 Video-Playback-Backend (Audio-Routing)", "🎬 Video Playback Backend (Audio Routing)"),

            ["Onboarding.Badge"] = ("✨ SCHNELLSTART-ASSISTENT", "✨ GETTING STARTED GUIDE"),
            ["Onboarding.Skip"] = ("Überspringen", "Skip"),
            ["Onboarding.Back"] = ("◀ Zurück", "◀ Back"),
            ["Onboarding.Next"] = ("Weiter ▶", "Next ▶"),
            ["Onboarding.Finish"] = ("✔ Loslegen!", "✔ Get Started!"),
            ["Onboarding.Step1.Title"] = ("1 / 3 · Quiz-Format wählen oder Demo starten", "1 / 3 · Pick a Quiz Format or Load a Demo"),
            ["Onboarding.Step1.Body"] = ("Wähle dein Show-Format (Audio/Video, Bilder, Klassisch/MC oder Show-Mix) – oder lade mit einem Klick eine spielfertige Demo-Show zum Ausprobieren.", "Pick your show format (Audio/Video, Picture Quiz, Classic/MC or Mixed Show) – or load a ready-to-play demo show in one click."),
            ["Onboarding.Step1.Action"] = ("🎯 Spielfertige Demo-Show laden", "🎯 Load Ready-to-Play Demo Show"),
            ["Onboarding.Step2.Title"] = ("2 / 3 · Stream-Fenster & Audio-Routing einrichten", "2 / 3 · Configure Stream Window & Audio Routing"),
            ["Onboarding.Step2.Body"] = ("Öffne das 16:9-Stream-Fenster für Discord/OBS (F11 = Vollbild). Im Audio-Drawer kannst du getrennte Ausgabegeräte für Stream und Host sowie Multi-Device Video-Audio-Routing wählen.", "Open the 16:9 Stream Window for Discord/OBS (F11 = fullscreen). In the Audio drawer you can pick separate stream/host outputs and multi-device video audio routing."),
            ["Onboarding.Step2.Action"] = ("🔊 Audio & Stream-Drawer öffnen", "🔊 Open Audio & Stream Drawer"),
            ["Onboarding.Step3.Title"] = ("3 / 3 · Live Web-Buzzer für Handy & Discord", "3 / 3 · Live Web Buzzer for Phones & Discord"),
            ["Onboarding.Step3.Body"] = ("Starte den eingebauten Web-Buzzer inkl. QR-Code & 1-Klick-Discord-Link. Teilnehmer buzzern ohne App direkt im Browser – oder lokal per Tastatur, Gamepad oder Arduino-COM-Port.", "Start the built-in Web Buzzer with QR code & 1-click Discord link. Players buzz straight from any browser – or locally via keyboard, gamepad or Arduino serial port."),
            ["Onboarding.Step3.Action"] = ("⚡ Web-Buzzer jetzt starten", "⚡ Start Web Buzzer Now")
        };

        private AppLanguage _currentLanguage = AppLanguage.German;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action<AppLanguage>? LanguageChanged;

        public bool IsEnglish => _currentLanguage == AppLanguage.English;

        public AppLanguage CurrentLanguage
        {
            get => _currentLanguage;
            set
            {
                if (_currentLanguage == value) return;
                _currentLanguage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LanguageCode)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
                LanguageChanged?.Invoke(_currentLanguage);
            }
        }

        public string LanguageCode => CurrentLanguage == AppLanguage.English ? "en-US" : "de-DE";

        public string this[string key] => Get(key);

        public string Get(string key)
        {
            if (Strings.TryGetValue(key, out var pair))
                return CurrentLanguage == AppLanguage.English ? pair.En : pair.De;
            return key;
        }

        // Praktischer Inline-Helfer für dynamische C#-Texte (ViewModels, Plugins, Formate)
        public static string T(string german, string english) =>
            Instance.IsEnglish ? english : german;

        public void SetLanguageCode(string? code)
        {
            CurrentLanguage = !string.IsNullOrWhiteSpace(code) && code.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                ? AppLanguage.English
                : AppLanguage.German;
        }
    }
}
