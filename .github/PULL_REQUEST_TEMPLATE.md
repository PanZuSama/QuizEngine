## Zusammenfassung
Was wurde geändert und warum?

## Bezug zu Issue / Plan
- Referenz: `#...`

## Checkliste vor dem Merge
- [ ] `dotnet build QuizEngine.sln -c Release` baut mit **0 Fehlern, 0 Warnungen**
- [ ] `dotnet test QuizEngine.sln -c Release` besteht zu **100 %**
- [ ] Neue/geänderte `.cs`-Dateien tragen den SPDX-Lizenzheader (`GPL-3.0-or-later`)
- [ ] Keine unnötigen `Application.Current`- oder modalen Dialog-Kopplungen in ViewModels eingeführt
- [ ] DE/EN-Lokalisierung für neue UI-Texte ergänzt (`LocalizationService.cs` + `{loc:Loc ...}`)
