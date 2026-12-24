# Code-Signing & Integrität (K4 / S4)

QuizEngine schützt Releases und Auto-Updates mehrstufig gegen Manipulation:

## 1. Bereits bei jedem Release aktiv (ohne Zusatzkosten)

1. **Kryptografische SHA-256-Prüfung (`S2`):** `UpdateService` prüft jedes heruntergeladene Binary im Constant-Time-Verfahren gegen `SHA256SUMS.txt` aus dem GitHub Release.
2. **GitHub SLSA Build Provenance (`actions/attest-build-provenance`):** Jeder Release-Build erzeugt eine kryptografisch verifizierbare Sigstore-Build-Attestation für `QuizEngine-Setup.exe`, `QuizEngine.exe` und `QuizEngine-win-Setup.exe` (prüfbar via `gh attestation verify QuizEngine-Setup.exe -R PanZuSama/QuizEngine`).
3. **In-App Authenticode- & Anti-Downgrade-Prüfung (`AuthenticodeVerifier`):**
    - Manipulierte oder nicht vertrauenswürdige Authenticode-Signaturen werden **immer hart blockiert**.
    - Sobald eine signierte `QuizEngine.exe` installiert ist, blockiert der Anti-Downgrade-Schutz automatisch jedes unsignierte oder von einem fremden Herausgeber signierte Update.

## 2. Windows Authenticode-Zertifikat aktivieren (gegen SmartScreen-Hinweise)

Die komplette Signier-Pipeline (`signtool.exe` + RFC-3161-Zeitstempel `http://timestamp.digicert.com`) ist bereits in `build-installer.ps1` und `.github/workflows/release.yml` eingebaut und signiert automatisch:

- `QuizEngine.exe` (Portabel & innerhalb der Installer)
- `QuizEngine-Setup.exe` (Inno Setup)
- `QuizEngine-win-Setup.exe` & Velopack-Binaries (`vpk pack --signParams`)

### Kostenlose / günstige Optionen für Open-Source-Projekte (GPL-3.0)

| Anbieter                            | Typ                                 | Hinweis                                                                                  |
| :---------------------------------- | :---------------------------------- | :--------------------------------------------------------------------------------------- |
| **SignPath.io Foundation**          | Kostenlos für Open Source (OSS)     | Ideal für öffentliche GPL-3.0-Projekte auf GitHub (kein eigenes Zertifikat zu verwalten) |
| **Certum Open Source Code Signing** | Cloud-Zertifikat (~30–60 €/Jahr)    | Günstiges klassisches Authenticode-Zertifikat speziell für Open-Source-Entwickler        |
| **Azure Trusted Signing**           | Microsoft Cloud HSM (~9,99 $/Monat) | Sofortige SmartScreen-Reputation ohne physischen USB-Token                               |

### Aktivierung in GitHub Secrets (PFX-Zertifikat)

Lege im Repository unter **Settings → Secrets and variables → Actions** folgende zwei Secrets an:

- `SIGNING_CERT_BASE64`: Base64-kodierte `.pfx`-Datei (`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`)
- `SIGNING_CERT_PASSWORD`: Passwort der `.pfx`-Datei

Beim nächsten Release-Tag (`v3.2.0` etc.) signiert `.github/workflows/release.yml` automatisch alle Binaries und entfernt das temporäre Zertifikat im `always()`-Cleanup-Schritt wieder vom Runner.

### Lokales Signieren

```powershell
$env:SIGNING_CERT_PASSWORD = "GEHEIM"
.\build-installer.ps1 -CertPath "C:\pfad\cert.pfx"
# oder mit Zertifikat aus dem Windows-Zertifikatsspeicher:
.\build-installer.ps1 -CertThumbprint "DEIN_SHA1_THUMBPRINT"
```
