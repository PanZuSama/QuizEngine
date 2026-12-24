// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using QuizEngine.Models;

namespace QuizEngine.Services
{
    // E7: Nativer OpenXML-.xlsx-Import & -Export (Excel / Google Sheets / LibreOffice) ohne externe NuGet-Abhängigkeiten.
    public static class XlsxQuizService
    {
        private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";

        private static readonly string[] HeaderColumns =
        [
            "Kategorie", "Punkte", "Frage", "OptionA", "OptionB", "OptionC", "OptionD",
            "RichtigeOption", "Antwort", "Zusatzinfo", "TimerSek"
        ];

        public static void ExportPackageToXlsx(QuizPackage package, string targetPath)
        {
            ArgumentNullException.ThrowIfNull(package);
            if (string.IsNullOrWhiteSpace(targetPath))
                throw new ArgumentException("Zielpfad darf nicht leer sein.", nameof(targetPath));

            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tempPath = targetPath + ".tmp";
            if (File.Exists(tempPath)) File.Delete(tempPath);

            try
            {
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
                {
                    WriteXmlEntry(archive, "[Content_Types].xml", BuildContentTypesXml());
                    WriteXmlEntry(archive, "_rels/.rels", BuildRootRelsXml());
                    WriteXmlEntry(archive, "xl/workbook.xml", BuildWorkbookXml());
                    WriteXmlEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
                    WriteXmlEntry(archive, "xl/styles.xml", BuildStylesXml());
                    WriteXmlEntry(archive, "xl/worksheets/sheet1.xml", BuildSheetXml(package));
                }

                File.Move(tempPath, targetPath, overwrite: true);
                AppLog.Info("XlsxQuizService", $"Excel-Export gespeichert: {Path.GetFileName(targetPath)}");
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* ignore */ }
                throw;
            }
        }

        public static QuizPackage ImportPackageFromXlsx(string xlsxFilePath, QuizDesignSettings? keepDesign = null)
        {
            if (string.IsNullOrWhiteSpace(xlsxFilePath) || !File.Exists(xlsxFilePath))
                throw new FileNotFoundException("Excel-Datei (.xlsx) wurde nicht gefunden.", xlsxFilePath);

            using var fs = new FileStream(xlsxFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            var sharedStrings = ReadSharedStrings(archive);
            var sheetEntry = FindFirstWorksheetEntry(archive)
                ?? throw new InvalidDataException("Die .xlsx-Datei enthält kein lesbares Tabellenblatt (xl/worksheets/sheet1.xml).");

            var rows = ReadSheetRows(sheetEntry, sharedStrings);
            if (rows.Count == 0)
                throw new InvalidDataException("Das Tabellenblatt ist leer.");

            int startIdx = IsHeaderRow(rows[0]) ? 1 : 0;
            var categoryMap = new Dictionary<string, QuizCategory>(StringComparer.OrdinalIgnoreCase);
            var orderedCategories = new List<QuizCategory>();

            for (int r = startIdx; r < rows.Count; r++)
            {
                var cols = rows[r];
                string catTitle = GetCell(cols, 0);
                if (string.IsNullOrWhiteSpace(catTitle)) continue;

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

                string ptsRaw = GetCell(cols, 1);
                int pts = double.TryParse(ptsRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedPts) && parsedPts > 0
                    ? (int)Math.Round(parsedPts)
                    : (cat.Questions.Count + 1) * 100;

                string prompt = GetCell(cols, 2);
                string optA = GetCell(cols, 3);
                string optB = GetCell(cols, 4);
                string optC = GetCell(cols, 5);
                string optD = GetCell(cols, 6);
                string correctCol = GetCell(cols, 7).ToUpperInvariant();
                string answer = GetCell(cols, 8);
                string subtitle = GetCell(cols, 9);
                string timerRaw = GetCell(cols, 10);
                int timerSec = double.TryParse(timerRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedTimer)
                    ? Math.Clamp((int)Math.Round(parsedTimer), 0, 300)
                    : 0;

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
                throw new InvalidDataException("Es konnten keine gültigen Fragenzeilen aus der Excel-Datei (.xlsx) gelesen werden.");

            int maxQuestions = Math.Clamp(orderedCategories.Max(c => c.Questions.Count), 1, 10);
            var pkg = new QuizPackage
            {
                Title = Path.GetFileNameWithoutExtension(xlsxFilePath),
                Format = QuizFormat.TextClassic,
                HasBonusCategory = false,
                PointStep = 100
            };

            if (keepDesign != null) pkg.Design.CopyFrom(keepDesign);

            foreach (var cat in orderedCategories)
            {
                while (cat.Questions.Count < maxQuestions)
                    cat.Questions.Add(new QuestionTile { Points = (cat.Questions.Count + 1) * 100 });
                pkg.Categories.Add(cat);
            }

            pkg.EnsureCategoryColors();
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);
            AppLog.Info("XlsxQuizService", $"Excel-Import abgeschlossen: {pkg.Categories.Count} Kategorien, {pkg.AllTiles.Count()} Kacheln.");
            return pkg;
        }

        private static string GetCell(List<string> cols, int index) =>
            index < cols.Count ? cols[index].Trim() : string.Empty;

        private static bool IsHeaderRow(List<string> cols)
        {
            if (cols.Count < 2) return false;
            string c0 = cols[0].Trim().ToLowerInvariant();
            string c1 = cols[1].Trim().ToLowerInvariant();
            return c0.Contains("kategorie") || c0.Contains("category") || c1.Contains("punkte") || c1.Contains("points");
        }

        private static List<string> ReadSharedStrings(ZipArchive archive)
        {
            var list = new List<string>();
            var entry = archive.Entries.FirstOrDefault(e => e.FullName.Equals("xl/sharedStrings.xml", StringComparison.OrdinalIgnoreCase));
            if (entry == null) return list;

            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            foreach (var si in doc.Descendants(MainNs + "si"))
            {
                var sb = new StringBuilder();
                foreach (var t in si.Descendants(MainNs + "t"))
                    sb.Append(t.Value);
                list.Add(sb.ToString());
            }
            return list;
        }

        private static ZipArchiveEntry? FindFirstWorksheetEntry(ZipArchive archive)
        {
            return archive.Entries.FirstOrDefault(e => e.FullName.Equals("xl/worksheets/sheet1.xml", StringComparison.OrdinalIgnoreCase))
                ?? archive.Entries
                    .Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) &&
                                e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
        }

        private static List<List<string>> ReadSheetRows(ZipArchiveEntry sheetEntry, List<string> sharedStrings)
        {
            using var stream = sheetEntry.Open();
            var doc = XDocument.Load(stream);
            var rows = new List<List<string>>();

            foreach (var rowEl in doc.Descendants(MainNs + "row"))
            {
                var cells = new List<string>();
                int fallbackCol = 0;

                foreach (var cEl in rowEl.Elements(MainNs + "c"))
                {
                    string? cellRef = cEl.Attribute("r")?.Value;
                    int colIdx = !string.IsNullOrWhiteSpace(cellRef) ? ParseColumnIndex(cellRef) : fallbackCol;
                    fallbackCol = colIdx + 1;

                    while (cells.Count <= colIdx) cells.Add(string.Empty);

                    string? cellType = cEl.Attribute("t")?.Value;
                    string value;
                    if (string.Equals(cellType, "s", StringComparison.OrdinalIgnoreCase))
                    {
                        string? idxStr = cEl.Element(MainNs + "v")?.Value;
                        value = int.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ssIdx) &&
                                ssIdx >= 0 && ssIdx < sharedStrings.Count
                            ? sharedStrings[ssIdx]
                            : string.Empty;
                    }
                    else if (string.Equals(cellType, "inlineStr", StringComparison.OrdinalIgnoreCase))
                    {
                        var isEl = cEl.Element(MainNs + "is");
                        value = isEl != null ? string.Concat(isEl.Descendants(MainNs + "t").Select(t => t.Value)) : string.Empty;
                    }
                    else
                    {
                        value = cEl.Element(MainNs + "v")?.Value ?? string.Empty;
                    }

                    cells[colIdx] = value;
                }

                if (cells.Any(v => !string.IsNullOrWhiteSpace(v)))
                    rows.Add(cells);
            }

            return rows;
        }

        private static int ParseColumnIndex(string cellReference)
        {
            int col = 0;
            foreach (char ch in cellReference)
            {
                if (ch is >= 'A' and <= 'Z')
                    col = col * 26 + (ch - 'A' + 1);
                else if (ch is >= 'a' and <= 'z')
                    col = col * 26 + (ch - 'a' + 1);
                else
                    break;
            }
            return Math.Max(0, col - 1);
        }

        private static string GetColumnLetters(int zeroBasedColumn)
        {
            int n = zeroBasedColumn + 1;
            var chars = new Stack<char>();
            while (n > 0)
            {
                n--;
                chars.Push((char)('A' + (n % 26)));
                n /= 26;
            }
            return new string(chars.ToArray());
        }

        private static void WriteXmlEntry(ZipArchive archive, string entryPath, XDocument document)
        {
            var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            document.Save(writer, SaveOptions.DisableFormatting);
        }

        private static XDocument BuildContentTypesXml() =>
            new(new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(ContentTypesNs + "Types",
                    new XElement(ContentTypesNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(ContentTypesNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                    new XElement(ContentTypesNs + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                    new XElement(ContentTypesNs + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")),
                    new XElement(ContentTypesNs + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))));

        private static XDocument BuildRootRelsXml() =>
            new(new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(PkgRelNs + "Relationships",
                    new XElement(PkgRelNs + "Relationship",
                        new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                        new XAttribute("Target", "xl/workbook.xml"))));

        private static XDocument BuildWorkbookXml() =>
            new(new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(MainNs + "workbook",
                    new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                    new XElement(MainNs + "sheets",
                        new XElement(MainNs + "sheet",
                            new XAttribute("name", "QuizFragen"),
                            new XAttribute("sheetId", "1"),
                            new XAttribute(RelNs + "id", "rId1")))));

        private static XDocument BuildWorkbookRelsXml() =>
            new(new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(PkgRelNs + "Relationships",
                    new XElement(PkgRelNs + "Relationship",
                        new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                        new XAttribute("Target", "worksheets/sheet1.xml")),
                    new XElement(PkgRelNs + "Relationship",
                        new XAttribute("Id", "rId2"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
                        new XAttribute("Target", "styles.xml"))));

        private static XDocument BuildStylesXml() =>
            new(new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(MainNs + "styleSheet",
                    new XElement(MainNs + "fonts", new XAttribute("count", "2"),
                        new XElement(MainNs + "font",
                            new XElement(MainNs + "sz", new XAttribute("val", "11")),
                            new XElement(MainNs + "name", new XAttribute("val", "Calibri"))),
                        new XElement(MainNs + "font",
                            new XElement(MainNs + "b"),
                            new XElement(MainNs + "sz", new XAttribute("val", "11")),
                            new XElement(MainNs + "name", new XAttribute("val", "Calibri")))),
                    new XElement(MainNs + "fills", new XAttribute("count", "2"),
                        new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "none"))),
                        new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "gray125")))),
                    new XElement(MainNs + "borders", new XAttribute("count", "1"),
                        new XElement(MainNs + "border")),
                    new XElement(MainNs + "cellXfs", new XAttribute("count", "2"),
                        new XElement(MainNs + "xf", new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0")),
                        new XElement(MainNs + "xf", new XAttribute("fontId", "1"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"), new XAttribute("applyFont", "1")))));

        private static XDocument BuildSheetXml(QuizPackage package)
        {
            var sheetData = new XElement(MainNs + "sheetData");
            int rowIndex = 1;

            // Kopfzeile (fett via Style s="1")
            var headerRow = new XElement(MainNs + "row", new XAttribute("r", rowIndex));
            for (int c = 0; c < HeaderColumns.Length; c++)
                headerRow.Add(CreateInlineStringCell(c, rowIndex, HeaderColumns[c], styleIndex: 1));
            sheetData.Add(headerRow);
            rowIndex++;

            foreach (var cat in package.Categories)
            {
                foreach (var q in cat.Questions)
                {
                    var row = new XElement(MainNs + "row", new XAttribute("r", rowIndex));
                    row.Add(CreateInlineStringCell(0, rowIndex, cat.Title));
                    row.Add(CreateNumberCell(1, rowIndex, q.EffectivePoints));
                    row.Add(CreateInlineStringCell(2, rowIndex, q.QuestionPromptText));
                    row.Add(CreateInlineStringCell(3, rowIndex, q.IsMultipleChoice ? q.OptionA : string.Empty));
                    row.Add(CreateInlineStringCell(4, rowIndex, q.IsMultipleChoice ? q.OptionB : string.Empty));
                    row.Add(CreateInlineStringCell(5, rowIndex, q.IsMultipleChoice ? q.OptionC : string.Empty));
                    row.Add(CreateInlineStringCell(6, rowIndex, q.IsMultipleChoice ? q.OptionD : string.Empty));
                    row.Add(CreateInlineStringCell(7, rowIndex, q.IsMultipleChoice ? q.CorrectOptionLetter : string.Empty));
                    row.Add(CreateInlineStringCell(8, rowIndex, q.AnswerTitle));
                    row.Add(CreateInlineStringCell(9, rowIndex, q.AnswerSubtitle));
                    row.Add(CreateNumberCell(10, rowIndex, q.AnswerTimerSeconds));
                    sheetData.Add(row);
                    rowIndex++;
                }
            }

            return new XDocument(
                new XDeclaration("1.0", "UTF-8", "yes"),
                new XElement(MainNs + "worksheet", sheetData));
        }

        private static XElement CreateInlineStringCell(int colIndex, int rowIndex, string? text, int styleIndex = 0)
        {
            string sanitized = SanitizeXmlText(text ?? string.Empty);
            var cell = new XElement(MainNs + "c",
                new XAttribute("r", $"{GetColumnLetters(colIndex)}{rowIndex}"),
                new XAttribute("t", "inlineStr"));
            if (styleIndex > 0) cell.Add(new XAttribute("s", styleIndex));

            var tEl = new XElement(MainNs + "t", sanitized);
            if (sanitized.Length > 0 && (char.IsWhiteSpace(sanitized[0]) || char.IsWhiteSpace(sanitized[^1])))
                tEl.SetAttributeValue(XNamespace.Xml + "space", "preserve");

            cell.Add(new XElement(MainNs + "is", tEl));
            return cell;
        }

        private static XElement CreateNumberCell(int colIndex, int rowIndex, int value) =>
            new(MainNs + "c",
                new XAttribute("r", $"{GetColumnLetters(colIndex)}{rowIndex}"),
                new XElement(MainNs + "v", value.ToString(CultureInfo.InvariantCulture)));

        private static string SanitizeXmlText(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var sb = new StringBuilder(input.Length);
            foreach (char ch in input)
            {
                if (ch == 0x9 || ch == 0xA || ch == 0xD || ch >= 0x20)
                    sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
