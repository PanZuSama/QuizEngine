# QuizEngine

**QuizEngine** ist eine moderne Dual-Window Quiz-Show-Engine für **Windows 10/11 (WPF / .NET 8)** – entwickelt für Discord-Runden, Livestreams, Spieleabende und hybride Quiz-Shows.

Ein Fenster dient als aufgeräumte, dunkle **Host-Regie** (inkl. spoilerfreier Lösungsanzeige, Editor, Trimmer & Steuerung), während das zweite **16:9 Broadcast-Stream-Fenster** (randlos per `F11`) komplett spoilerfrei und live-dynamisch gestylt für die Zuschauer übertragen wird.

---

## Highlights

- **4 Quiz-Formate mit passendem Editor:**
  - **Audio & Video:** Spoilerfreie Hörproben mit echtem 28-Band-FFT-Visualizer, 5-Sekunden-Vorlauf, integriertem Audio-/Video-Trimmer, Auto-Pegel, Host-Monitor-Routing und automatischer Video-Auflösung.
  - **Bilder-Quiz:** WYSIWYG-Bildstudio mit proportionalem Blur, Zoom & Ausschnitt, Live-Tipps (`H` / `Z`) und separatem Auflösungsbild.
  - **Klassisches Fragen- & Multiple-Choice-Quiz:** Textfragen, A/B/C/D-Optionen mit **TV-Show-Einloggen (1. Klick = Gold-Highlight)**, **Steal-Ausgrauen** bei Fehlversuchen, Antwort-Timer und Excel/CSV-Import.
  - **Show-Mix (Hybrid):** Alle Medientypen pro Kachel frei kombinierbar.
- **Dynamisches Design-Studio (Ebene 2):**
  - 7 vorgefertigte Themes + volle Kontrolle über Hintergründe (Einfarbig, Linear-/Radial-Verlauf, eigenes Bild), RGB-/Hex-Farbregler, Kachel-/Header-/Scoreboard-Stile, Schriftarten und Live-3-Tab-Vorschau – sowohl das **Host-/Editor-Fenster** als auch das **Stream-Fenster** übernehmen das Design in Echtzeit.
- **Echter Echtzeit-Buzzer & spoilerfreies Antwort-Klauen (Steal):**
  - **Eingebauter Web-Buzzer-Server** (ohne Admin-Rechte) für Handy & Browser inkl. QR-Code im Stream, Millisekunden-Warteschlange und optionalem **1-Klick Discord-Internet-Link** (Cloudflare Tunnel / Windows OpenSSH).
  - **Lokale Tastatur-Buzzer** pro Team (`Q`, `P`, `C`, `M`, `U`, `B` – frei anpassbar).
  - Buzzer- & Steal-Steuerung nur sichtbar, wenn sie für die Show oder eine Sonderfrage aktiviert wurde.
- **Flexible Spielregeln & Show-Sicherheit:**
  - Dynamisches Spielfeld (1–10 Kategorien × 1–10 Fragen), Drag-&-Drop-Kategorien/Kacheln, optionale Bonus-/Minuskategorie als Fixpunkt, Sonderfragen (`×2`, Risiko, Buzzer, Nur 1× Hören), ausgelostes Start-Team, 100-Schritt-Undo, Autosave & Live-Crash-Recovery.
- **Portables Dateiformat & Doppelklick-Öffnen:**
  - `.quiz` – Quiz-Projektdateien (kompatibel mit `.json`)
  - `.qez` – Portable Quiz-Pakete inkl. aller eingebetteten Medien (kompatibel mit `.zip`)
  - Per 1-Klick im Menü **`☰ Datei & Tools`** direkt für Windows (ohne Admin-Rechte) verknüpfbar.

---

## Schnellstart (Download & Ausführung)

1. **`QuizEngine.exe`** aus den Releases herunterladen (Standalone-Version benötigt **keine** .NET-Installation).
2. Doppelklick auf `QuizEngine.exe` starten.
   - *Hinweis zu Windows SmartScreen:* Bei unsignierten Builds erscheint beim ersten Start ggf. ein blauer Windows-Hinweis → **„Weitere Informationen“ → „Trotzdem ausführen“**.
3. Optional im Menü **`☰ Datei & Tools`** auf **`🔗 .quiz / .qez mit Windows verknüpfen`** klicken, um gespeicherte Quizze künftig direkt per Doppelklick zu öffnen.
4. Über **`📺 Stream`** das 16:9-Zuschauerfenster öffnen (mit `F11` in den randlosen Vollbildmodus schalten) und z. B. in Discord oder OBS teilen.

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
| `Strg + S` / `Strg + ⇧ + S` | Speichern / Speichern unter |
| `Strg + Z` | Letzte Live-Aktion rückgängig machen |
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
```

---

## Lizenz

Veröffentlicht unter der [MIT License](LICENSE).
