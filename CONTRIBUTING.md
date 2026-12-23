# Mitwirken an QuizEngine

Vielen Dank für dein Interesse an **QuizEngine** (GNU GPL-3.0-or-later)!

## Voraussetzungen
- Windows 10 / 11 (64-Bit)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Optional für Installer-Builds: Inno Setup 6 (`winget install JRSoftware.InnoSetup`)

## Lokal bauen & testen
```powershell
dotnet build QuizEngine.sln -c Debug
dotnet test QuizEngine.sln -c Debug --no-build
```

## Code-Richtlinien
1. **Lizenz-Header:** Jede neue `.cs`-Datei enthält den 3-zeiligen SPDX-Header (`Copyright (c) 2026 PanZuSama`, `SPDX-License-Identifier: GPL-3.0-or-later`).
2. **0 Warnungen:** `AnalysisLevel=latest-recommended` ist aktiviert – bitte keine Compiler- oder Analyzer-Warnungen einführen.
3. **Tests:** Neue Features und Bugfixes mit xUnit-Tests in `QuizEngine.Tests\` absichern.
4. **Formatierung:** Bitte [.editorconfig](.editorconfig) beachten.

## Pull Requests
- Ein fokussierter PR pro Feature oder Fix.
- Kurz beschreiben, was geändert wurde und wie getestet wurde.
- CI (`ci.yml`) muss grün sein.
