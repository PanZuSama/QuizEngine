# Changelog

Alle nennenswerten Änderungen an **QuizEngine** werden in dieser Datei dokumentiert.

## [3.2.0] – Ultra-Low-Latency WebSocket-Buzzer, Velopack Delta-Updates, Code-Signing & M5
- **Ultra-Low-Latency WebSocket-Buzzer für Discord (`BuzzerWebServer`):** Umstellung von SSE-only + `Connection: close` auf **Vollduplex-WebSocket (`/ws`, RFC 6455)** inkl. parallelem Fan-Out-Broadcast (kein Head-of-Line-Blocking), HTTP/1.1 Keep-Alive, pre-encoded Assets, optimistischem 0-ms-Klick-Feedback, `e.repeat`-Schutz, 10-s-WS-RTT-Ping statt 5-s-HTTP-Polling-Sturm sowie automatischem SSE-Fallback (umgeht Cloudflare-Quick-Tunnel-SSE-Buffering komplett).
- **Delta-Updates via Velopack (`K13` / `L9`):** Dual-Mode-Updater mit `Velopack` `1.2.161` (`VelopackApp.Build().SetAutoApplyOnStartup(false)` + automatische `.quiz`/`.qez`-Dateiverknüpfungs-Hooks + `VelopackUpdateClient` + `vpk`-Release-Pipeline für `QuizEngine-win-Setup.exe`, `releases.win.json` und binäre Zstd-Delta-`.nupkg`-Patches) bei vollem Fallback auf den bisherigen Inno-Setup- & Portable-SHA-256-Updater.
- **Code-Signing & Build-Provenance (`K4` / `S4`):** Neuer `AuthenticodeVerifier` (`WinVerifyTrust` + Anti-Tamper- & Anti-Downgrade-Policy) in `UpdateService`, GitHub SLSA Build Provenance Attestations (`actions/attest-build-provenance@v2`), fertige `signtool.exe`-PFX-/Thumbprint-Signatur-Pipeline in `build-installer.ps1` & `release.yml` sowie Anleitung in `docs/CODE_SIGNING.md`.
- **Blur-Performance (`L8`):** Alle 3 WPF-`BlurEffect`-Stellen (`StreamWindow`, `LiveActionDockPanel`, `TileInspectorPanel`) auf schnellen `KernelType="Box"` & `RenderingBias="Performance"` umgestellt und per Test abgesichert.
- **M5 XAML-Direktbindung & Fassaden-Abbau:** Alle 394 XAML-Bindings in `HostWindow`, `FormatStageView`, `DesignStudioView`, `BoardStageView`, `TileInspectorPanel` und `LiveActionDockPanel` direkt auf die zuständigen Sub-ViewModels (`FileIo.*`, `BoardEditor.*`, `Live.*`, `Updater.*`, `BuzzerHub.*`, `Toasts.*`) umgebunden und 165+ XAML-Weiterleitungs-Fassaden entfernt (`MainHostViewModel.cs` auf **570 Zeilen** geschrumpft, **0 WPF-DataBinding-Fehler**).

## [3.1.0] – Architektur-Konsolidierung, Komfort & Ökosystem
- **MainHost-Split & MVVM-Toolkit (`W1` / `W2` / `W3`):** `MainHostViewModel` von 3.840 auf ~760 Zeilen reduziert (ausgelagert in `FileIoViewModel`, `BoardEditorViewModel`, `LiveShowViewModel`, `ShellExperienceViewModel`, `QuizSessionStore`, `CommandPaletteCatalog`), `IUiDispatcher` & `IWindowService` eingeführt, `0` `Application.Current`/`CommandManager`/`Clipboard`-Aufrufe in `ViewModels\`, breite `[ObservableProperty]`-Nutzung via `CommunityToolkit.Mvvm`.
- **Multi-Device Video-Audio-Routing (`B4` / `E8`):** Neues `RoutedVideoAudioBackend` (`MediaElement + NAudio Routing`) routet Video-Tonspuren synchron auf das gewählte Stream-Ausgabegerät (z. B. Virtual Audio Cable / Discord) ohne externe VLC-Runtime.
- **Serieller Hardware-Buzzer (`E3`):** `SerialBuzzerSource` für Arduino/ESP32/USB-TTL über COM-Port (Protokolle `BUZZ:1`, `TEAM:2:Name`, `B1`, `1..12`) direkt im Audio-/Buzzer-Drawer konfigurierbar.
- **Native Excel-Dateien & JSON-Schema (`E7`):** Abhängigkeitsfreier OpenXML-`.xlsx`-Import/Export (`XlsxQuizService`), offizielles JSON Schema Draft 2020-12 (`QuizSchemaExporter` + `docs/quiz.schema.json`).
- **Community-Themes (`E6`):** 4 fertige `.qetheme`-Vorlagen in `themes/` (`Esports Arena`, `Golden Oscars Gala`, `Retro Arcade 80s`, `Clean Broadcast Slate`).
- **Editor-Komfort (`U4`):** Live-Board-Filter (Suche + Status-/Sonderfragen-/MC-Chips mit Kachel-Dimmung), Tabellen-Quick-Editor mit Mehrfachauswahl & Bulk-Aktionen (Timer, Sonderfrage, Leeren inkl. Undo) sowie deduplizierte Projekt-Medien-Bibliothek.
- **Erststart-Assistent & UI-Skalierung (`U6` / `U9`):** 3-Schritte-Schnellstart-Overlay (jederzeit überspring- und wiederöffenbar) sowie globale UI-Skalierung (`90 % / 100 % / 110 % / 125 %` inkl. `Strg++`/`Strg+-`/`Strg+0`).
- **XAML-Modularisierung, Sicherheit, Tests & CI (`W4` / `W5` / `S3` / `L5` / `L7` / `W8` / `W9`):** `BoardStageView.xaml` in `TileInspectorPanel`, `LiveActionDockPanel` & `EditorTableAndMediaView` zerlegt, `App.xaml` in 4 ResourceDictionaries gesplittet, explizite Pack-URI-Fenster-Icons, GPU-`ScaleTransform`-Visualizer, `PublishReadyToRun=true`, Web-Buzzer Session-Token/Rate-Limit/SSE-Cap, STA-WPF-DataBinding- & Live-Netzwerk-E2E-Audit (138 Tests · 66,0 % Gesamt- / 70,1 % Service-Coverage) sowie Format-Gate in CI.

## [3.0.1] – Vollständige DE/EN-Lokalisierung
- Alle 7 XAML-Views, Media-Trimmer und Web-Buzzer-Client live zwischen Deutsch und Englisch umschaltbar (`LocExtension`, 410+ Schlüssel).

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
