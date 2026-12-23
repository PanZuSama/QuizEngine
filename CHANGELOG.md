# Changelog

Alle nennenswerten Änderungen an **QuizEngine** werden in dieser Datei dokumentiert.

## [3.0.0] – Plattform-Release
- **Fragetyp-Plugins (`E2`):** Erweiterbare `IQuestionKindPlugin`-Registry inkl. Standard, Multiple Choice, **Schätzfrage** (mit automatischem Nächster-Tipp-Gewinner), **Sortierfrage** (mit gemischter Stream-Anzeige & geordneter Auflösung) und **Hot-Seat**.
- **Hardware- & Gamepad-Buzzer (`E3`):** `IBuzzerSource`-Abstraktion, `BuzzerSourceManager` und eingebaute Windows-XInput-Gamepad-Unterstützung (Controller 1–4 ohne Zusatz-Abhängigkeiten).
- **Lokale Steuer-API (`E4`):** Optionaler lokaler HTTP-Endpunkt (Port 5843, Token-geschützt) für Stream Deck, Bitfocus Companion und Fernsteuerung.
- **OBS WebSocket v5 (`E5`):** Eingebauter OBS-WebSocket-v5-Client mit Challenge/SHA-256-Auth und automatischem Szenenwechsel je Spielphase.
- **Theme-Pakete (`.qetheme`, `E6`):** Export & Import vollständiger Design-Themes.
- **Stream-Extras (`U7`):** Pausen-/Intermission-Bildschirm, Logo-/Sponsor-Slot, OBS-Chroma-Key-Hintergrund (`#00B140`) und Broadcast-Safe-Area-Hilfslinien.
- **Video-Backend-Abstraktion (`E8`):** `IVideoPlaybackBackend` + `VideoBackendRegistry` für zukünftige Player-Backends (z. B. LibVLC).
- **DE/EN-Lokalisierung & Barrierefreiheit (`U11` / `U9`):** Live umschaltbare Sprache (Deutsch / Englisch), WCAG-Kontrastprüfung im Design-Studio und `AutomationProperties`.
- **Schema v3:** Automatische, rückwärtskompatible Migration von v1/v2-Dateien auf Schema v3.

## [2.5.0] – Komfort & XAML-Bereinigung
- **Editor-Undo/Redo (`U3`):** `Strg+Z` / `Strg+Y` im Editor-Modus (Kachel leeren/einfügen/tauschen/duplizieren, Kategorie verschieben, Board-Größe).
- **Befehlspalette (`Strg+K`, `U5`):** Blitzschnelle Live-Suche über alle Studio-Aktionen und Kacheln.
- **Demo-Quizze (`U6`):** Sofort spielbare Beispiel-Shows (Klassisch/MC, Show-Mix, Audio/Video-Vorlage) direkt aus der App ladbar.
- **Kachel duplizieren (`U4`):** Kopiert eine Kachel per 1-Klick in den nächsten freien Slot.
- **XAML-Tokens & Controls (`W4` / `W5`):** `DesignTokens.xaml`, `MultipleChoiceGridControl`, `AppDefaults` sowie `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`.

## [2.4.0] – Architektur
- `IQuizFormatDefinition` + `QuizFormatRegistry` (`E1`), `SchemaVersion` + `QuizPackageMigrator` (`E7`), Service-Interfaces (`W3`), `CommunityToolkit.Mvvm` (`W2`) und schrittweiser Split (`UpdateViewModel`, `BuzzerHubViewModel`, `ToastManager`).
- `AnalysisLevel=latest-recommended` mit 0 Warnungen & 0 Fehlern.

## [2.3.0] – Performance & UX
- `MediaIndex` TTL-Cache (`L3`), Zero-Allocation Brush-/Font-Cache (`L6`), Web-Buzzer Push-Diffing (`L4`), `SyncAll()`-Zerlegung (< 5 ms auf 10×10-Board, `L2`), Toasts mit Rückgängig (`U1`/`K6`), klickbarer Quiz-Check-Drawer (`U2`) und Multi-Monitor-sichere Fenster-Geometrie (`U10`).

## [2.2.0] – Stabil & Sicher
- Web-Buzzer XSS-/CSP-Härtung + WakeLock/Latenz/Reconnect/PWA (`S1`/`U8`), Updater SHA-256-Prüfung (`S2`), schnelles `.quiz`-Speichern + asynchroner `.qez`-Export (`K1`), Hash-Import-Cache + 30-Tage-Aufräumen (`K2`), `AppLog` + Diagnose-Paket (`W6`), CI (`W8`).
