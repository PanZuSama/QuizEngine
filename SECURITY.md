# Sicherheitsrichtlinie (Security Policy)

## Unterstützte Versionen
Sicherheits-Updates werden jeweils für die aktuelle Minor-/Major-Version bereitgestellt:

| Version | Unterstützt |
| --- | :-: |
| 3.0.x | ✅ |
| 2.2.x – 2.5.x | ✅ (kritische Fixes) |
| < 2.2.0 | ❌ (bitte aktualisieren) |

## Eingebaute Schutzmaßnahmen
- **Web-Buzzer:** Serverseitige Validierung von Farbwerten & Spielernamen, strikte `Content-Security-Policy` (`script-src 'self'`), reines DOM-Rendering ohne `innerHTML`.
- **Auto-Updater:** Zwingende SHA-256-Prüfsummenverifizierung gegen `SHA256SUMS.txt` des GitHub-Releases vor jeder Ausführung.
- **Paket-Import (`.qez` / `.zip`):** Strikter Zip-Slip-Schutz gegen Pfad-Traversal.
- **Lokale Steuer-API:** Standardmäßig nur auf `127.0.0.1` gebunden und per API-Token geschützt.

## Schwachstelle melden
Bitte melde Sicherheitsprobleme **nicht** öffentlich in einem regulären Issue, sondern privat über **GitHub Security Advisories** im Repository https://github.com/PanZuSama/QuizEngine/security/advisories.
