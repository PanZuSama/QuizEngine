# QuizEngine

**QuizEngine** ist eine moderne Dual-Window Quiz-Show-Engine für **Windows 10/11 (WPF / .NET 8)** – entwickelt für Discord-Runden, Livestreams, Spieleabende und hybride Quiz-Shows.

Ein Fenster dient als aufgeräumte, dunkle **Host-Regie** (inkl. spoilerfreier Lösungsanzeige, Editor, Trimmer & Steuerung), während das zweite **16:9 Broadcast-Stream-Fenster** (randlos per `F11`) komplett spoilerfrei und live-dynamisch gestylt für die Zuschauer übertragen wird.

---

## Highlights

- **4 Quiz-Formate mit passendem Editor:**
  - **Audio & Video:** Sowohl Frage als auch Antwort flexibel als **Audio** (mit 28-Band-FFT-Visualizer) **oder Video** (sichtbar im Stream, auch stumm schaltbar) – ideal z. B. für kurze Song-/Video-Ausschnitte als Frage und längeres Audio/Video + Lösungstext als Antwort, inkl. 1-Klick-Übernahme derselben Datei, 5s-Vorlauf, integriertem Trimmer, Auto-Pegel & Host-Monitor-Routing.
  - **Bilder-Quiz:** WYSIWYG-Bildstudio mit proportionalem Blur, Zoom & Ausschnitt, Live-Tipps (`H` / `Z`) und separatem Auflösungsbild.
  - **Klassisches Fragen- & Multiple-Choice-Quiz:** Textfragen, A/B/C/D-Optionen mit **TV-Show-Einloggen (1. Klick = Gold-Highlight)**, **Steal-Ausgrauen** bei Fehlversuchen, Antwort-Timer und Excel/CSV-Import.
  - **Show-Mix (Mix-Up / Hybrid):** **Alle Funktionen gleichzeitig** – Audio, sichtbares/stummes Video, Blur-Bild, Fragetext, A/B/C/D und Video-/Audio-/Bild-Auflösung pro Kachel beliebig kombinierbar.
- **Dynamisches Design-Studio (Ebene 2):**
  - 7 vorgefertigte Themes + volle Kontrolle über Hintergründe (Einfarbig, Linear-/Radial-Verlauf, eigenes Bild), RGB-/Hex-Farbregler inkl. **WCAG-Kontrastprüfung**, Kachel-/Header-/Scoreboard-Stile, Schriftarten, **portable `.qetheme`-Pakete** und Live-3-Tab-Vorschau – sowohl das **Host-/Editor-Fenster** als auch das **Stream-Fenster** übernehmen das Design in Echtzeit.
- **Broadcast Stream-Extras & Plattform-Integrationen (v3.0):**
  - **Stream-Extras:** 1-Klick **Show-Pause / Intermission-Screen**, Logo-/Sponsor-Einblendung, **OBS Chroma-Key-Hintergrund (`#00B140`)** und **90%/80% Broadcast Safe-Area-Guides**.
  - **OBS Studio WebSocket v5:** Eingebauter Client mit SHA-256-Authentifizierung für automatische Szenenwechsel je Spielphase (`Board`, `Frage`, `Auflösung`, `Pause`).
  - **Stream Deck / Companion Remote-API:** Token-geschützter lokaler HTTP-Endpunkt (`127.0.0.1:5843`) zur Fernsteuerung aller Show-Aktionen.
  - **Erweiterbare Fragetyp-Plugins:** Standard, Multiple Choice, **Schätzfrage**, **Sortierfrage** (automatisch gemischt im Stream) & **Hot-Seat**.
- **Echter Echtzeit-Buzzer & spoilerfreies Antwort-Klauen (Steal):**
  - **Eingebauter Web-Buzzer-Server** (ohne Admin-Rechte) für Handy & Browser inkl. QR-Code im Stream, Millisekunden-Warteschlange, WakeLock, Live-Latenz, PWA-Support und optionalem **1-Klick Discord-Internet-Link** (Cloudflare Tunnel / Windows OpenSSH).
  - **Lokale Tastatur-Buzzer** pro Team (`Q`, `P`, `C`, `M`, `U`, `B` – frei anpassbar) sowie **Windows XInput Gamepad-Buzzer** (Controller 1–4).
  - Buzzer- & Steal-Steuerung nur sichtbar, wenn sie für die Show oder eine Sonderfrage aktiviert wurde.
- **Flexible Spielregeln, Komfort & Show-Sicherheit:**
  - Dynamisches Spielfeld (1–10 Kategorien × 1–10 Fragen), Drag-&-Drop-Kategorien/Kacheln, **Kachel duplizieren**, **Editor-Undo/Redo (`Strg+Z` / `Strg+Y`)**, **Befehlspalette (`Strg+K`)**, **Demo-Quizze**, klickbarer **Quiz-Check**, **Live-Sprachwechsel (DE/EN)**, ausgelostes Start-Team, Autosave & Live-Crash-Recovery.
- **Teilbares Dateiformat, Savegames-Ordner & Doppelklick-Öffnen:**
  - **`.qez` (Standard beim Speichern)** – Eine einzige, direkt teilbare Quiz-Datei inkl. aller eingebetteten Audio-, Video- und Bilddateien (kompatibel mit `.zip`).
  - **`.quiz`** – Leichtgewichtige Quiz-Projektdateien (kompatibel mit `.json`).
  - Automatischer **`Dokumente\QuizEngine\Savegames`**-Ordner als Standard-Speicherort (direkt per 1-Klick in der App zu öffnen).
  - Vom Windows-Installer (oder per 1-Klick in **`☰ Datei & Tools`**) direkt mit Windows verknüpft, sodass Doppelklicks im Explorer sofort in QuizEngine starten.

---

## Schnellstart (Download & Installation)

1. **`QuizEngine-Setup.exe`** aus den [GitHub Releases](https://github.com/PanZuSama/QuizEngine/releases) herunterladen *(empfohlen)* – oder alternativ die portable Einzel-EXE **`QuizEngine.exe`** nutzen.
   - Der Installer läuft **ohne Admin-Rechte** (pro Benutzer), bringt **.NET 8** sowie **`cloudflared`** für den stabilen **1-Klick Discord-Internet-Buzzer** direkt mit und richtet automatisch **Desktop-/Startmenü-Icon** sowie die **`.quiz` / `.qez`-Dateiverknüpfung** ein.
   - *Hinweis zu Windows SmartScreen:* Bei unsignierten Indie-Releases erscheint beim ersten Start ggf. ein blauer Windows-Hinweis → **„Weitere Informationen“ → „Trotzdem ausführen“**.
2. **Optionale automatische Updates:** QuizEngine prüft im Hintergrund leise auf neue GitHub-Releases und bietet ein 1-Klick-Update an. **Updates sind niemals verpflichtend** – wer nicht aktualisiert oder die Meldung schließt, arbeitet einfach unverändert auf der vorhandenen Version weiter.
3. Über **`📺 Stream`** das 16:9-Zuschauerfenster öffnen (mit `F11` in den randlosen Vollbildmodus schalten) und z. B. in Discord oder OBS teilen.

---

## Wichtige Tastenkürzel (Spickzettel in der App per `F1`)

| Taste | Funktion |
| --- | --- |
| `F1` | Tastenkürzel- & Team-Buzzer-Übersicht öffnen |
| `Leertaste` | Audio / Video Play & Pause |
| `R` | Audio / Video ab Startpunkt wiederholen |
| `1` / `2` | Antwort **Richtig** / **Falsch** werten |
| `Enter` | Nach Auflösung zurück zum Spielfeld |
| `T` | Antwort-Timer starten / pausieren |
| `H` / `Z` | Bilder-Quiz Live-Tipp: Schärfer (`H`) / Rauszoomen (`Z`) |
| `Esc` | Drawer schließen / Aktive Frage abbrechen |
| `Alt + ← / →` | Vorherige / nächste Kachel im Editor-Inspector |
| `Strg + K` | **Befehlspalette & Kachel-Schnellsuche** öffnen |
| `Strg + S` / `Strg + ⇧ + S` | Speichern (`.quiz`) / Speichern unter |
| `Strg + Z` / `Strg + Y` | Rückgängig / Wiederholen (Editor & Live-Show) |
| `F11` (im Stream-Fenster) | Randloses 16:9-Vollbild umschalten |

---

## Für Entwickler: Bauen, Testen & Einzel-EXE erstellen

Voraussetzung: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) unter Windows.

```powershell
# App starten
dotnet run --project .\QuizEngine\QuizEngine.csproj

# Alle Unit- & Integrationstests ausführen
dotnet test .\QuizEngine.sln

# Standalone Einzel-EXE (inkl. .NET 8 Runtime & WPF, läuft auf jedem Win 10/11 PC)
dotnet publish .\QuizEngine\QuizEngine.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .\publish

# Kompletten Windows-Installer (dist\QuizEngine-Setup.exe inkl. cloudflared + SHA256SUMS.txt) bauen:
.\build-installer.ps1
```

> **Automatisches GitHub Release:** Ein Push eines Versions-Tags (z. B. `git tag v2.0.0; git push origin v2.0.0`) startet automatisch die GitHub Action `.github/workflows/release.yml`, führt alle Tests aus, baut `QuizEngine-Setup.exe` (inkl. `cloudflared`) + `QuizEngine.exe` und veröffentlicht sie direkt als GitHub Release.

---

## Lizenz & Urheberrecht

**Copyright © 2026 PanZuSama** · Original-Projekt: https://github.com/PanZuSama/QuizEngine

Veröffentlicht unter der **[GNU General Public License v3.0 (GPL-3.0-or-later)](LICENSE)** – siehe auch **[NOTICE](NOTICE)**.

- **Freie Nutzung & Weitergabe:** Du darfst QuizEngine kostenlos nutzen, testen und weitergeben.
- **Urheber-Credits & Copyleft:** Wenn du den Code kopierst, veränderst oder eigene Versionen (Forks) veröffentlichst, **müssen** alle bestehenden Copyright-Hinweise (`PanZuSama`), SPDX-Datei-Header, [NOTICE](NOTICE) und die Lizenz erhalten bleiben – und die veränderte Version muss **ebenfalls unter GNU GPLv3 als Open Source** veröffentlicht werden.
