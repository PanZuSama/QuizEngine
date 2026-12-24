// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Models.Formats;
using QuizEngine.Services.Abstractions;

namespace QuizEngine.Services
{
    // U2: Strukturierter Befund für den klickbaren Quiz-Check mit direktem Sprung zur Kachel oder zum Design-Studio
    public sealed class QuizCheckIssue
    {
        public bool IsBackgroundIssue { get; init; }
        public int CategoryIndex { get; init; } = -1;
        public string CategoryTitle { get; init; } = string.Empty;
        public QuestionTile? Tile { get; init; }
        public int Points { get; init; }
        public string Summary { get; init; } = string.Empty;
        public bool FocusSolutionTab { get; init; }

        public string LocationBadge => IsBackgroundIssue
            ? LocalizationService.T("🎨 Design-Studio", "🎨 Design Studio")
            : LocalizationService.T($"{CategoryTitle} · {Points} Pkt", $"{CategoryTitle} · {Points} pts");
    }
    public sealed class LiveSessionSnapshot
    {
        public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
        public string? SourcePackagePath { get; set; }
        public QuizPackage Package { get; set; } = new();
        public List<Team> Teams { get; set; } = new();
        public GamePhase Phase { get; set; } = GamePhase.Board;
        public int CurrentTeamIndex { get; set; }
        public string? ActiveQuestionId { get; set; }
        public Dictionary<string, TileState> TileStates { get; set; } = new();
    }

    public sealed class QuizStorageService : IQuizStorageService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public void SavePackage(QuizPackage package, string jsonFilePath, IEnumerable<Team>? teams = null)
        {
            string? baseDir = Path.GetDirectoryName(jsonFilePath);

            // Aktuelle Teams ins Paket mit übernehmen
            if (teams != null)
            {
                package.SavedTeams.Clear();
                foreach (var t in teams)
                {
                    package.SavedTeams.Add(new Team { Id = t.Id, Name = t.Name, ColorHex = t.ColorHex, BuzzerKey = t.BuzzerKey, Score = 0 });
                }
            }

            // Aktuelle Schema-Version beim Speichern immer sicherstellen (E7)
            package.SchemaVersion = QuizPackageMigrator.CurrentSchemaVersion;

            // Für portable Speicherung Kopie mit relativen Pfaden serialisieren (In-Memory bleiben absolute Pfade intakt!)
            string rawJson = JsonSerializer.Serialize(package, JsonOptions);
            var clone = JsonSerializer.Deserialize<QuizPackage>(rawJson, JsonOptions) ?? package;

            if (!string.IsNullOrEmpty(baseDir))
            {
                ConvertPathsToRelative(clone, baseDir);
            }

            string portableJson = JsonSerializer.Serialize(clone, JsonOptions);
            UserSettingsService.WriteAllTextAtomic(jsonFilePath, portableJson);

            // Rotierende Backups (max. 5 behalten)
            if (!string.IsNullOrEmpty(baseDir))
            {
                WriteRotatingBackup(baseDir, portableJson);
            }
        }

        public QuizPackage LoadPackage(string jsonFilePath) =>
            LoadPackageWithMigrationInfo(jsonFilePath).Package;

        public (QuizPackage Package, QuizMigrationResult Migration) LoadPackageWithMigrationInfo(string jsonFilePath)
        {
            string json = File.ReadAllText(jsonFilePath);
            int rawSchemaVersion = QuizPackageMigrator.DetectRawSchemaVersion(json);

            var package = JsonSerializer.Deserialize<QuizPackage>(json, JsonOptions)
                          ?? new QuizPackage();

            string? baseDir = Path.GetDirectoryName(jsonFilePath);
            if (!string.IsNullOrEmpty(baseDir))
            {
                ResolveRelativePaths(package, baseDir);
            }

            foreach (var tile in package.AllTiles)
            {
                tile.State = TileState.Open;
            }

            var migration = QuizPackageMigrator.MigrateToCurrent(package, rawSchemaVersion);
            MediaIndex.InvalidateAll();
            return (package, migration);
        }

        private const string ImportCompleteMarkerFile = ".qe_import_ok";

        // Exportiert Quiz + alle referenzierten Medien als portables .qez/.zip-Paket (synchron für bestehende Aufrufer & Tests)
        public int ExportPackageAsZip(QuizPackage package, IEnumerable<Team> teams, string zipFilePath)
        {
            var (exportJson, mediaMap) = PrepareZipExportSnapshot(package, teams);
            return WriteZipArchiveCore(exportJson, mediaMap, zipFilePath, progress: null, CancellationToken.None);
        }

        // Asynchroner, UI-freier Export inkl. Byte-genauem Fortschritt & Abbruch-Unterstützung (K1 / L1)
        public Task<int> ExportPackageAsZipAsync(
            QuizPackage package,
            IEnumerable<Team> teams,
            string zipFilePath,
            IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            // Snapshot synchron auf dem Aufrufer-Thread erstellen, damit spätere UI-Änderungen keine Race Conditions auslösen
            var (exportJson, mediaMap) = PrepareZipExportSnapshot(package, teams);
            return Task.Run(() => WriteZipArchiveCore(exportJson, mediaMap, zipFilePath, progress, ct), ct);
        }

        private static (string ExportJson, Dictionary<string, string> MediaMap) PrepareZipExportSnapshot(
            QuizPackage package,
            IEnumerable<Team> teams)
        {
            string rawJson = JsonSerializer.Serialize(package, JsonOptions);
            var exportPkg = JsonSerializer.Deserialize<QuizPackage>(rawJson, JsonOptions) ?? new QuizPackage();
            exportPkg.SavedTeams.Clear();
            foreach (var t in teams)
            {
                exportPkg.SavedTeams.Add(new Team { Id = t.Id, Name = t.Name, ColorHex = t.ColorHex, BuzzerKey = t.BuzzerKey, Score = 0 });
            }

            var mediaMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var usedZipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string MapMedia(string path)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return path;
                if (mediaMap.TryGetValue(path, out string? mapped)) return mapped;

                string baseName = Path.GetFileNameWithoutExtension(path);
                string ext = Path.GetExtension(path);
                string candidate = $"media/{baseName}{ext}";
                int suffix = 1;
                while (!usedZipNames.Add(candidate))
                {
                    candidate = $"media/{baseName}_{suffix++}{ext}";
                }

                mediaMap[path] = candidate;
                return candidate;
            }

            if (!string.IsNullOrWhiteSpace(exportPkg.Design.BgImagePath))
                exportPkg.Design.BgImagePath = MapMedia(exportPkg.Design.BgImagePath);

            foreach (var tile in exportPkg.AllTiles)
            {
                if (!string.IsNullOrWhiteSpace(tile.AudioFilePath))
                    tile.AudioFilePath = MapMedia(tile.AudioFilePath);
                if (!string.IsNullOrWhiteSpace(tile.RevealVideoFilePath))
                    tile.RevealVideoFilePath = MapMedia(tile.RevealVideoFilePath);
                if (!string.IsNullOrWhiteSpace(tile.QuestionImagePath))
                    tile.QuestionImagePath = MapMedia(tile.QuestionImagePath);
                if (!string.IsNullOrWhiteSpace(tile.RevealImagePath))
                    tile.RevealImagePath = MapMedia(tile.RevealImagePath);
            }

            return (JsonSerializer.Serialize(exportPkg, JsonOptions), mediaMap);
        }

        private static int WriteZipArchiveCore(
            string exportJson,
            Dictionary<string, string> mediaMap,
            string zipFilePath,
            IProgress<double>? progress,
            CancellationToken ct)
        {
            string? dir = Path.GetDirectoryName(zipFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tempZip = zipFilePath + ".tmp";
            if (File.Exists(tempZip)) File.Delete(tempZip);

            long totalBytes = Encoding.UTF8.GetByteCount(exportJson);
            foreach (string srcPath in mediaMap.Keys)
            {
                try { totalBytes += new FileInfo(srcPath).Length; } catch { /* ignore stat race */ }
            }
            if (totalBytes <= 0) totalBytes = 1;

            long writtenBytes = 0;
            byte[] buffer = new byte[81920];

            try
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(0.0);

                using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    var jsonEntry = archive.CreateEntry("quiz.json", CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(jsonEntry.Open(), Encoding.UTF8))
                    {
                        writer.Write(exportJson);
                    }
                    writtenBytes += Encoding.UTF8.GetByteCount(exportJson);
                    progress?.Report(Math.Clamp((double)writtenBytes / totalBytes, 0.0, 0.99));

                    foreach (var kv in mediaMap)
                    {
                        ct.ThrowIfCancellationRequested();
                        var mediaEntry = archive.CreateEntry(kv.Value, CompressionLevel.NoCompression);
                        using var src = new FileStream(kv.Key, FileMode.Open, FileAccess.Read, FileShare.Read);
                        using var dst = mediaEntry.Open();
                        int read;
                        while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            dst.Write(buffer, 0, read);
                            writtenBytes += read;
                            progress?.Report(Math.Clamp((double)writtenBytes / totalBytes, 0.0, 0.99));
                        }
                    }
                }

                ct.ThrowIfCancellationRequested();
                File.Move(tempZip, zipFilePath, overwrite: true);
                progress?.Report(1.0);
                return mediaMap.Count;
            }
            catch
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* best-effort temp cleanup */ }
                throw;
            }
        }

        public static string ComputeFileShortSha256(string filePath, int hexLength = 12)
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = SHA256.HashData(fs);
            string fullHex = Convert.ToHexString(hash).ToLowerInvariant();
            int len = Math.Clamp(hexLength, 6, fullHex.Length);
            return fullHex[..len];
        }

        // K2: Deterministischer Import-Ordner pro Paket-Hash (keine Duplikate bei wiederholtem Öffnen)
        public (QuizPackage Package, string ExtractedJsonPath, bool ReusedExisting) ImportPackageFromZipCached(
            string zipFilePath,
            string importedRootDirectory)
        {
            Directory.CreateDirectory(importedRootDirectory);
            string shortHash = ComputeFileShortSha256(zipFilePath, 12);
            string safeBaseName = SanitizeFolderSegment(Path.GetFileNameWithoutExtension(zipFilePath));
            string targetDirectory = Path.Combine(importedRootDirectory, $"{safeBaseName}_{shortHash}");
            string markerPath = Path.Combine(targetDirectory, ImportCompleteMarkerFile);

            if (Directory.Exists(targetDirectory) && File.Exists(markerPath))
            {
                string? existingJson = FindQuizJsonInDirectory(targetDirectory);
                if (!string.IsNullOrEmpty(existingJson))
                {
                    try
                    {
                        var cachedPackage = LoadPackage(existingJson);
                        try { File.SetLastWriteTimeUtc(markerPath, DateTime.UtcNow); } catch { /* best-effort LRU touch */ }
                        AppLog.Info("QuizStorage", $"Paket aus Import-Cache wiederverwendet: {Path.GetFileName(targetDirectory)}");
                        return (cachedPackage, existingJson, true);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("QuizStorage", $"Gecachter Import '{Path.GetFileName(targetDirectory)}' war beschädigt – entpacke neu.", ex);
                    }
                }
            }

            var (pkg, jsonPath) = ImportPackageFromZip(zipFilePath, targetDirectory);
            try { File.WriteAllText(markerPath, DateTime.UtcNow.ToString("O")); } catch { /* best-effort marker */ }
            AppLog.Info("QuizStorage", $"Paket neu entpackt nach: {Path.GetFileName(targetDirectory)}");
            return (pkg, jsonPath, false);
        }

        // K2: Räumt ungenutzte entpackte Import-Ordner nach maxAge (Standard: 30 Tage) automatisch auf
        public int CleanupImportedArchives(
            string importedRootDirectory,
            TimeSpan maxAge,
            string? activeDirectoryToKeep = null) =>
            CleanupStaleImportedArchives(importedRootDirectory, maxAge, activeDirectoryToKeep);

        public static int CleanupStaleImportedArchives(
            string importedRootDirectory,
            TimeSpan maxAge,
            string? activeDirectoryToKeep = null)
        {
            if (string.IsNullOrWhiteSpace(importedRootDirectory) || !Directory.Exists(importedRootDirectory))
                return 0;

            string? normalizedKeep = string.IsNullOrWhiteSpace(activeDirectoryToKeep)
                ? null
                : Path.GetFullPath(activeDirectoryToKeep).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            DateTime cutoffUtc = DateTime.UtcNow - maxAge;
            int removed = 0;

            try
            {
                foreach (string dir in Directory.GetDirectories(importedRootDirectory))
                {
                    string fullDir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (normalizedKeep != null && string.Equals(fullDir, normalizedKeep, StringComparison.OrdinalIgnoreCase))
                        continue;

                    DateTime lastUsedUtc = GetImportFolderLastUsedUtc(dir);
                    if (lastUsedUtc >= cutoffUtc) continue;

                    try
                    {
                        Directory.Delete(dir, recursive: true);
                        removed++;
                        AppLog.Info("QuizStorage", $"Veralteten Import-Ordner aufgeräumt (> {(int)maxAge.TotalDays} Tage): {Path.GetFileName(dir)}");
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("QuizStorage", $"Alter Import-Ordner '{Path.GetFileName(dir)}' konnte nicht gelöscht werden.", ex);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizStorage", "Aufräumen alter Import-Ordner fehlgeschlagen.", ex);
            }

            return removed;
        }

        private static DateTime GetImportFolderLastUsedUtc(string directory)
        {
            string marker = Path.Combine(directory, ImportCompleteMarkerFile);
            if (File.Exists(marker)) return File.GetLastWriteTimeUtc(marker);

            string? json = FindQuizJsonInDirectory(directory);
            if (!string.IsNullOrEmpty(json)) return File.GetLastWriteTimeUtc(json);

            return Directory.GetLastWriteTimeUtc(directory);
        }

        private static string? FindQuizJsonInDirectory(string directory)
        {
            string exact = Path.Combine(directory, "quiz.json");
            if (File.Exists(exact)) return exact;
            return Directory.GetFiles(directory, "*.quiz", SearchOption.TopDirectoryOnly).FirstOrDefault()
                   ?? Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly).FirstOrDefault();
        }

        private static string SanitizeFolderSegment(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Quiz";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name.Trim())
            {
                sb.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
            }
            string cleaned = sb.ToString().Trim('_', ' ', '.');
            if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "Quiz";
            return cleaned.Length > 40 ? cleaned[..40] : cleaned;
        }

        // Entpackt ein portables .zip-Paket sicher (mit Zip-Slip-Schutz & Aufräumen bei Fehler)
        public (QuizPackage Package, string ExtractedJsonPath) ImportPackageFromZip(string zipFilePath, string targetDirectory)
        {
            bool createdNewDir = !Directory.Exists(targetDirectory);
            Directory.CreateDirectory(targetDirectory);
            string fullTargetRoot = Path.GetFullPath(targetDirectory);
            if (!fullTargetRoot.EndsWith(Path.DirectorySeparatorChar))
                fullTargetRoot += Path.DirectorySeparatorChar;

            try
            {
                using (var archive = ZipFile.OpenRead(zipFilePath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        string destPath = Path.GetFullPath(Path.Combine(targetDirectory, entry.FullName));
                        if (!destPath.StartsWith(fullTargetRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException($"Unsicherer Archivpfad erkannt (Zip-Slip blockiert): {entry.FullName}");
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destPath);
                        }
                        else
                        {
                            string? parent = Path.GetDirectoryName(destPath);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                            entry.ExtractToFile(destPath, overwrite: true);
                        }
                    }
                }

                string jsonPath = Path.Combine(targetDirectory, "quiz.json");
                if (!File.Exists(jsonPath))
                {
                    jsonPath = Directory.GetFiles(targetDirectory, "*.quiz", SearchOption.TopDirectoryOnly).FirstOrDefault()
                               ?? Directory.GetFiles(targetDirectory, "*.json", SearchOption.TopDirectoryOnly).FirstOrDefault()
                               ?? throw new FileNotFoundException("Im Paket-Archiv wurde keine Quiz-Datei (.quiz / .json) gefunden.");
                }

                return (LoadPackage(jsonPath), jsonPath);
            }
            catch
            {
                if (createdNewDir)
                {
                    try { Directory.Delete(targetDirectory, recursive: true); }
                    catch (IOException ex) { AppLog.Warn("QuizStorage", $"Rollback-Cleanup für '{targetDirectory}' fehlgeschlagen: {ex.Message}"); }
                }
                throw;
            }
        }

        // ===== CSV IMPORT & EXPORT (für Excel / Google Sheets / Klassische & Multiple-Choice-Quizze) =====
        public void ExportPackageToCsv(QuizPackage package, string csvFilePath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kategorie;Punkte;Frage;OptionA;OptionB;OptionC;OptionD;Richtig;Loesung;Zusatzinfo;TimerSek");

            foreach (var cat in package.Categories)
            {
                foreach (var tile in cat.Questions)
                {
                    string correctLetter = tile.IsMultipleChoice ? tile.CorrectOptionLetter : string.Empty;
                    sb.AppendLine(string.Join(";",
                        EscapeCsv(cat.Title),
                        tile.Points.ToString(CultureInfo.InvariantCulture),
                        EscapeCsv(tile.QuestionPromptText),
                        EscapeCsv(tile.OptionA),
                        EscapeCsv(tile.OptionB),
                        EscapeCsv(tile.OptionC),
                        EscapeCsv(tile.OptionD),
                        EscapeCsv(correctLetter),
                        EscapeCsv(tile.AnswerTitle),
                        EscapeCsv(tile.AnswerSubtitle),
                        tile.AnswerTimerSeconds.ToString(CultureInfo.InvariantCulture)));
                }
            }

            UserSettingsService.WriteAllTextAtomic(csvFilePath, "\uFEFF" + sb);
        }

        public QuizPackage ImportPackageFromCsv(string csvFilePath, QuizDesignSettings? keepDesign = null)
        {
            var lines = File.ReadAllLines(csvFilePath, Encoding.UTF8)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .ToList();

            if (lines.Count == 0)
                throw new InvalidDataException("Die CSV-Datei ist leer.");

            char sep = DetectCsvDelimiter(lines[0]);
            int startIdx = IsHeaderLine(lines[0], sep) ? 1 : 0;

            var categoryMap = new Dictionary<string, QuizCategory>(StringComparer.OrdinalIgnoreCase);
            var orderedCategories = new List<QuizCategory>();

            for (int i = startIdx; i < lines.Count; i++)
            {
                var cols = ParseCsvLine(lines[i], sep);
                if (cols.Count < 3) continue;

                string catTitle = cols[0].Trim();
                if (string.IsNullOrEmpty(catTitle)) catTitle = "Allgemein";

                if (!categoryMap.TryGetValue(catTitle, out var cat))
                {
                    if (orderedCategories.Count >= 10) continue;
                    cat = new QuizCategory
                    {
                        Title = catTitle,
                        AccentColorHex = QuizPackage.CategoryColorPalette[orderedCategories.Count % QuizPackage.CategoryColorPalette.Length]
                    };
                    categoryMap[catTitle] = cat;
                    orderedCategories.Add(cat);
                }

                if (cat.Questions.Count >= 10) continue;

                int pts = int.TryParse(cols[1].Trim(), out int parsedPts) && parsedPts > 0
                    ? parsedPts
                    : (cat.Questions.Count + 1) * 100;

                string prompt = cols.Count > 2 ? cols[2].Trim() : string.Empty;
                string optA = cols.Count > 3 ? cols[3].Trim() : string.Empty;
                string optB = cols.Count > 4 ? cols[4].Trim() : string.Empty;
                string optC = cols.Count > 5 ? cols[5].Trim() : string.Empty;
                string optD = cols.Count > 6 ? cols[6].Trim() : string.Empty;
                string correctCol = cols.Count > 7 ? cols[7].Trim().ToUpperInvariant() : string.Empty;
                string answer = cols.Count > 8 ? cols[8].Trim() : string.Empty;
                string subtitle = cols.Count > 9 ? cols[9].Trim() : string.Empty;
                int timerSec = cols.Count > 10 && int.TryParse(cols[10].Trim(), out int parsedTimer) ? Math.Clamp(parsedTimer, 0, 300) : 0;

                bool hasMc = !string.IsNullOrEmpty(optA) || !string.IsNullOrEmpty(optB)
                          || !string.IsNullOrEmpty(optC) || !string.IsNullOrEmpty(optD);
                int correctIdx = correctCol switch
                {
                    "B" or "1" => 1,
                    "C" or "2" => 2,
                    "D" or "3" => 3,
                    _ => 0
                };

                if (string.IsNullOrEmpty(answer) && hasMc)
                {
                    answer = correctIdx switch { 0 => optA, 1 => optB, 2 => optC, 3 => optD, _ => optA };
                }

                cat.Questions.Add(new QuestionTile
                {
                    Points = pts,
                    HasCustomPoints = pts != (cat.Questions.Count + 1) * 100,
                    QuestionPromptText = prompt,
                    IsMultipleChoice = hasMc,
                    OptionA = optA,
                    OptionB = optB,
                    OptionC = optC,
                    OptionD = optD,
                    CorrectOptionIndex = correctIdx,
                    AnswerTitle = answer,
                    AnswerSubtitle = subtitle,
                    AnswerTimerSeconds = timerSec
                });
            }

            if (orderedCategories.Count == 0)
                throw new InvalidDataException("Es konnten keine gültigen Fragenzeilen aus der CSV-Datei gelesen werden.");

            int maxQuestions = Math.Clamp(orderedCategories.Max(c => c.Questions.Count), 1, 10);
            var pkg = new QuizPackage
            {
                Title = Path.GetFileNameWithoutExtension(csvFilePath),
                Format = QuizFormat.TextClassic,
                HasBonusCategory = false,
                PointStep = 100
            };

            if (keepDesign != null) pkg.Design.CopyFrom(keepDesign);

            foreach (var cat in orderedCategories)
            {
                while (cat.Questions.Count < maxQuestions)
                {
                    cat.Questions.Add(new QuestionTile { Points = (cat.Questions.Count + 1) * 100 });
                }
                pkg.Categories.Add(cat);
            }

            pkg.EnsureCategoryColors();
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);
            return pkg;
        }

        private static char DetectCsvDelimiter(string headerLine)
        {
            int semis = headerLine.Count(c => c == ';');
            int tabs = headerLine.Count(c => c == '\t');
            int commas = headerLine.Count(c => c == ',');
            if (tabs >= semis && tabs >= commas && tabs > 0) return '\t';
            if (semis >= commas && semis > 0) return ';';
            return ',';
        }

        private static bool IsHeaderLine(string line, char sep)
        {
            var cols = ParseCsvLine(line, sep);
            if (cols.Count < 2) return false;
            string first = cols[0].Trim().TrimStart('\uFEFF').ToLowerInvariant();
            string second = cols[1].Trim().ToLowerInvariant();
            return first.Contains("kategorie") || first.Contains("category") || second.Contains("punkte") || second.Contains("points");
        }

        private static string EscapeCsv(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            string v = value.Replace("\r\n", " ").Replace("\n", " ");
            if (v.Contains(';') || v.Contains('"') || v.Contains(','))
            {
                return $"\"{v.Replace("\"", "\"\"")}\"";
            }
            return v;
        }

        private static List<string> ParseCsvLine(string line, char delimiter)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inQuotes = true;
                    }
                    else if (c == delimiter)
                    {
                        result.Add(sb.ToString());
                        sb.Clear();
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
            }

            result.Add(sb.ToString());
            return result;
        }

        // ===== LIVE-SESSION CRASH-RECOVERY =====
        public void SaveLiveSession(GameEngine engine, string? sourcePath)
        {
            try
            {
                var snapshot = new LiveSessionSnapshot
                {
                    SavedAtUtc = DateTime.UtcNow,
                    SourcePackagePath = sourcePath,
                    Package = engine.Package,
                    Teams = engine.Teams.Select(t => new Team { Id = t.Id, Name = t.Name, ColorHex = t.ColorHex, Score = t.Score }).ToList(),
                    Phase = engine.Phase,
                    CurrentTeamIndex = engine.CurrentTeamIndex,
                    ActiveQuestionId = engine.ActiveQuestion?.Id,
                    TileStates = engine.Package.AllTiles.ToDictionary(t => t.Id, t => t.State)
                };

                UserSettingsService.WriteAllTextAtomic(
                    UserSettingsService.LiveSessionFilePath,
                    JsonSerializer.Serialize(snapshot, JsonOptions));
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizStorage", "Live-Session-Snapshot konnte nicht gespeichert werden.", ex);
            }
        }

        public LiveSessionSnapshot? TryLoadLiveSession()
        {
            try
            {
                if (!File.Exists(UserSettingsService.LiveSessionFilePath)) return null;
                string json = File.ReadAllText(UserSettingsService.LiveSessionFilePath);
                var snap = JsonSerializer.Deserialize<LiveSessionSnapshot>(json, JsonOptions);
                if (snap == null || snap.Phase == GamePhase.Setup || snap.Phase == GamePhase.Finished)
                    return null;

                snap.Package.EnsureCategoryColors();
                snap.Package.ApplyRightmostBonusRule(forceUpdateRightmost: false);
                foreach (var tile in snap.Package.AllTiles)
                {
                    if (snap.TileStates.TryGetValue(tile.Id, out var st))
                        tile.State = st;
                }
                return snap;
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizStorage", "Live-Session-Snapshot konnte nicht geladen werden.", ex);
                return null;
            }
        }

        public void ClearLiveSession()
        {
            try
            {
                if (File.Exists(UserSettingsService.LiveSessionFilePath))
                    File.Delete(UserSettingsService.LiveSessionFilePath);
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizStorage", "Live-Session-Datei konnte nicht gelöscht werden.", ex);
            }
        }

        public List<string> ValidateAudioFiles(QuizPackage package)
        {
            var missing = new List<string>();
            if (!string.IsNullOrWhiteSpace(package.Design.BgImagePath) && !File.Exists(package.Design.BgImagePath))
            {
                missing.Add($"Hintergrundbild: {package.Design.BgImagePath}");
            }

            foreach (var category in package.Categories)
            {
                foreach (var tile in category.Questions)
                {
                    if (!string.IsNullOrWhiteSpace(tile.AudioFilePath) && !File.Exists(tile.AudioFilePath))
                        missing.Add($"{category.Title} ({tile.Points}) [Frage-Media]: {tile.AudioFilePath}");
                    if (!string.IsNullOrWhiteSpace(tile.RevealVideoFilePath) && !File.Exists(tile.RevealVideoFilePath))
                        missing.Add($"{category.Title} ({tile.Points}) [Auflösungs-Media]: {tile.RevealVideoFilePath}");
                    if (!string.IsNullOrWhiteSpace(tile.QuestionImagePath) && !File.Exists(tile.QuestionImagePath))
                        missing.Add($"{category.Title} ({tile.Points}) [Frage-Bild]: {tile.QuestionImagePath}");
                    if (!string.IsNullOrWhiteSpace(tile.RevealImagePath) && !File.Exists(tile.RevealImagePath))
                        missing.Add($"{category.Title} ({tile.Points}) [Auflösungs-Bild]: {tile.RevealImagePath}");
                }
            }
            return missing;
        }

        public List<QuizCheckIssue> RunStructuredQuizCheck(QuizPackage package)
        {
            // Expliziter Check invalidiert gezielt alle Medienpfade dieses Pakets für frischen Dateisystem-Zustand
            MediaIndex.Invalidate(package.Design.BgImagePath);
            MediaIndex.Invalidate(package.Design.StreamLogoPath);
            foreach (var tile in package.AllTiles)
            {
                MediaIndex.Invalidate(tile.AudioFilePath);
                MediaIndex.Invalidate(tile.RevealVideoFilePath);
                MediaIndex.Invalidate(tile.QuestionImagePath);
                MediaIndex.Invalidate(tile.RevealImagePath);
            }

            var issues = new List<QuizCheckIssue>();
            if (!string.IsNullOrWhiteSpace(package.Design.BgImagePath) && !File.Exists(package.Design.BgImagePath))
            {
                issues.Add(new QuizCheckIssue
                {
                    IsBackgroundIssue = true,
                    Summary = LocalizationService.T(
                        $"Hintergrundbild fehlt: {Path.GetFileName(package.Design.BgImagePath)}",
                        $"Background image missing: {Path.GetFileName(package.Design.BgImagePath)}")
                });
            }

            for (int cIdx = 0; cIdx < package.Categories.Count; cIdx++)
            {
                var category = package.Categories[cIdx];
                foreach (var tile in category.Questions)
                {
                    var (isReady, text) = tile.EvaluateReadiness(package.Format);
                    if (!isReady)
                    {
                        string cleaned = text
                            .Replace(QuizFormatRegistry.IncompletePrefix, string.Empty)
                            .Replace("⚠ Unvollständig: ", string.Empty)
                            .Trim();
                        bool onlySolutionMissing =
                            string.Equals(cleaned, QuizFormatRegistry.MissingAnswerTitleText, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(cleaned, "Lösungstitel fehlt", StringComparison.OrdinalIgnoreCase);
                        issues.Add(new QuizCheckIssue
                        {
                            CategoryIndex = cIdx,
                            CategoryTitle = string.IsNullOrWhiteSpace(category.Title)
                                ? LocalizationService.T($"Kategorie {cIdx + 1}", $"Category {cIdx + 1}")
                                : category.Title,
                            Tile = tile,
                            Points = tile.Points,
                            Summary = cleaned,
                            FocusSolutionTab = onlySolutionMissing
                        });
                    }
                }
            }
            return issues;
        }

        public List<string> RunFullQuizCheck(QuizPackage package)
        {
            return RunStructuredQuizCheck(package)
                .Select(i => i.IsBackgroundIssue
                    ? $"• {i.Summary}"
                    : LocalizationService.T($"• {i.CategoryTitle} ({i.Points} Pkt): {i.Summary}", $"• {i.CategoryTitle} ({i.Points} pts): {i.Summary}"))
                .ToList();
        }

        public QuizPackage CreateDefaultPackage(int categoryCount = 5, int questionsPerCategory = 5)
        {
            var package = new QuizPackage
            {
                Title = string.Empty,
                PointStep = 100,
                MinusValue = 500
            };

            package.ResizeBoard(categoryCount, questionsPerCategory);

            string[] regularNames =
            {
                "Film-Themes",
                "Serien-Intros",
                "Zitate",
                "Soundeffekte",
                "Rückwärts",
                "Trailer & Teaser",
                "Videospiele",
                "Klassiker",
                "Geräusche"
            };

            int lastIdx = package.Categories.Count - 1;
            for (int i = 0; i < package.Categories.Count; i++)
            {
                if (i == lastIdx)
                    package.Categories[i].Title = "Bonus-Runde";
                else if (i < regularNames.Length)
                    package.Categories[i].Title = regularNames[i];
            }

            package.ApplyRightmostBonusRule(forceUpdateRightmost: true);
            return package;
        }

        private static void ConvertPathsToRelative(QuizPackage package, string baseDir)
        {
            static string ToRel(string path, string root)
            {
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return path;
                try
                {
                    string rootDrive = Path.GetPathRoot(root) ?? string.Empty;
                    string pathDrive = Path.GetPathRoot(path) ?? string.Empty;
                    if (!string.Equals(rootDrive, pathDrive, StringComparison.OrdinalIgnoreCase))
                        return path;
                    return Path.GetRelativePath(root, path);
                }
                catch
                {
                    return path;
                }
            }

            package.Design.BgImagePath = ToRel(package.Design.BgImagePath, baseDir);
            package.Design.StreamLogoPath = ToRel(package.Design.StreamLogoPath, baseDir);
            foreach (var tile in package.AllTiles)
            {
                tile.AudioFilePath = ToRel(tile.AudioFilePath, baseDir);
                tile.RevealVideoFilePath = ToRel(tile.RevealVideoFilePath, baseDir);
                tile.QuestionImagePath = ToRel(tile.QuestionImagePath, baseDir);
                tile.RevealImagePath = ToRel(tile.RevealImagePath, baseDir);
            }
        }

        private static void ResolveRelativePaths(QuizPackage package, string baseDir)
        {
            static string ToAbs(string path, string root)
            {
                if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return path;
                try { return Path.GetFullPath(Path.Combine(root, path)); }
                catch { return path; }
            }

            package.Design.BgImagePath = ToAbs(package.Design.BgImagePath, baseDir);
            package.Design.StreamLogoPath = ToAbs(package.Design.StreamLogoPath, baseDir);
            foreach (var tile in package.AllTiles)
            {
                tile.AudioFilePath = ToAbs(tile.AudioFilePath, baseDir);
                tile.RevealVideoFilePath = ToAbs(tile.RevealVideoFilePath, baseDir);
                tile.QuestionImagePath = ToAbs(tile.QuestionImagePath, baseDir);
                tile.RevealImagePath = ToAbs(tile.RevealImagePath, baseDir);
            }
        }

        private static void WriteRotatingBackup(string baseDir, string json)
        {
            try
            {
                string backupDir = Path.Combine(baseDir, "backups");
                Directory.CreateDirectory(backupDir);
                string file = Path.Combine(backupDir, $"backup_{DateTime.Now:yyyyMMdd_HHmmss}.json");
                File.WriteAllText(file, json);

                var oldBackups = Directory.GetFiles(backupDir, "backup_*.json")
                    .OrderByDescending(f => f)
                    .Skip(5)
                    .ToList();
                foreach (var old in oldBackups)
                {
                    try { File.Delete(old); } catch { /* best-effort backup prune */ }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("QuizStorage", "Rotierendes Backup konnte nicht geschrieben werden.", ex);
            }
        }
    }
}
