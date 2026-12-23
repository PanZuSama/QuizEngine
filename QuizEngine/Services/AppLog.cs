// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace QuizEngine.Services
{
    public enum LogLevel
    {
        Info,
        Warn,
        Error
    }

    // Zentrales, threadsicheres Protokoll mit Tages-Rotation (7 Tage Aufbewahrung) & Diagnose-Paket-Export
    public static class AppLog
    {
        private static readonly object Sync = new();
        private static readonly JsonSerializerOptions ReadJsonOptions = new() { PropertyNameCaseInsensitive = true };
        private static readonly JsonSerializerOptions WriteJsonOptions = new() { WriteIndented = true };
        private static bool _prunedOnce;

        public static string LogsDirectory => Path.Combine(UserSettingsService.AppDataDirectory, "logs");

        public static void Info(string source, string message) =>
            Write(LogLevel.Info, source, message, null);

        public static void Warn(string source, string message, Exception? ex = null) =>
            Write(LogLevel.Warn, source, message, ex);

        public static void Error(string source, string message, Exception? ex = null) =>
            Write(LogLevel.Error, source, message, ex);

        internal static void Write(
            LogLevel level,
            string source,
            string message,
            Exception? ex = null,
            string? logsDirOverride = null)
        {
            try
            {
                string dir = string.IsNullOrWhiteSpace(logsDirOverride) ? LogsDirectory : logsDirOverride;
                Directory.CreateDirectory(dir);

                string safeSource = string.IsNullOrWhiteSpace(source) ? "App" : source.Trim();
                string fileName = $"quizengine-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";
                string filePath = Path.Combine(dir, fileName);

                var sb = new StringBuilder();
                sb.Append('[')
                  .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                  .Append("] [")
                  .Append(level.ToString().ToUpperInvariant())
                  .Append("] [")
                  .Append(safeSource)
                  .Append("] ")
                  .AppendLine(message);

                if (ex != null)
                {
                    sb.Append("  Exception: ")
                      .Append(ex.GetType().FullName)
                      .Append(": ")
                      .AppendLine(ex.Message);
                    if (!string.IsNullOrWhiteSpace(ex.StackTrace))
                    {
                        sb.AppendLine(ex.StackTrace);
                    }
                    if (ex.InnerException != null)
                    {
                        sb.Append("  Inner: ")
                          .Append(ex.InnerException.GetType().FullName)
                          .Append(": ")
                          .AppendLine(ex.InnerException.Message);
                    }
                }

                bool shouldPrune = false;
                lock (Sync)
                {
                    File.AppendAllText(filePath, sb.ToString(), Encoding.UTF8);
                    if (string.IsNullOrWhiteSpace(logsDirOverride) && !_prunedOnce)
                    {
                        _prunedOnce = true;
                        shouldPrune = true;
                    }
                }

                if (shouldPrune)
                {
                    PruneOldLogs(dir, keepDays: 7);
                }
            }
            catch
            {
                // Logging darf niemals selbst eine Exception nach außen werfen
            }
        }

        public static int PruneOldLogs(string? logsDir = null, int keepDays = 7)
        {
            string dir = string.IsNullOrWhiteSpace(logsDir) ? LogsDirectory : logsDir;
            if (!Directory.Exists(dir)) return 0;

            int removed = 0;
            DateTime cutoffUtc = DateTime.UtcNow.AddDays(-Math.Max(1, keepDays));
            try
            {
                foreach (string file in Directory.GetFiles(dir, "quizengine-*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                        {
                            File.Delete(file);
                            removed++;
                        }
                    }
                    catch
                    {
                        // Gesperrte Log-Datei beim nächsten Durchlauf aufräumen
                    }
                }
            }
            catch
            {
                // Best-effort Cleanup
            }
            return removed;
        }

        public static string ExportDiagnosticBundle(string targetZipPath, string? appDataDirOverride = null)
        {
            string appData = string.IsNullOrWhiteSpace(appDataDirOverride)
                ? UserSettingsService.AppDataDirectory
                : appDataDirOverride;
            string logsDir = Path.Combine(appData, "logs");

            string? parentDir = Path.GetDirectoryName(targetZipPath);
            if (!string.IsNullOrEmpty(parentDir))
                Directory.CreateDirectory(parentDir);

            string tempZip = targetZipPath + ".tmp";
            if (File.Exists(tempZip)) File.Delete(tempZip);

            try
            {
                using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    // 1. System- & Versions-Infos (ohne persönliche Pfade oder Geheimnisse)
                    var infoEntry = archive.CreateEntry("system-info.txt", CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(infoEntry.Open(), Encoding.UTF8))
                    {
                        writer.WriteLine($"QuizEngine Version: {UpdateService.FormatVersion(UpdateService.GetCurrentAppVersion())}");
                        writer.WriteLine($"Erstellt (UTC):     {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
                        writer.WriteLine($"OS:                 {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
                        writer.WriteLine($".NET Runtime:       {RuntimeInformation.FrameworkDescription}");
                        writer.WriteLine($"Installationsmodus: {(UpdateService.IsInstalledViaSetup() ? "Windows-Installer (Setup)" : "Portabel / Entwicklung")}");
                    }

                    // 2. Rotierende Anwendungs-Logs
                    if (Directory.Exists(logsDir))
                    {
                        foreach (string logFile in Directory.GetFiles(logsDir, "*.log").OrderByDescending(f => f).Take(14))
                        {
                            AddFileSnapshotToZip(archive, logFile, $"logs/{Path.GetFileName(logFile)}");
                        }
                    }

                    // 3. Crash-Log falls vorhanden
                    string crashLog = Path.Combine(appData, "crash.log");
                    if (File.Exists(crashLog))
                    {
                        AddFileSnapshotToZip(archive, crashLog, "crash.log");
                    }

                    // 4. Bereinigte Einstellungen (RecentQuizFiles auf Dateinamen gekürzt, um Benutzerpfade zu schützen)
                    string settingsFile = Path.Combine(appData, "settings.json");
                    if (File.Exists(settingsFile))
                    {
                        try
                        {
                            string raw = File.ReadAllText(settingsFile, Encoding.UTF8);
                            var parsed = JsonSerializer.Deserialize<UserAppSettings>(raw, ReadJsonOptions);
                            if (parsed != null)
                            {
                                parsed.RecentQuizFiles = parsed.RecentQuizFiles
                                    .Select(p => Path.GetFileName(p))
                                    .Where(n => !string.IsNullOrWhiteSpace(n))
                                    .ToList();
                                string sanitized = JsonSerializer.Serialize(parsed, WriteJsonOptions);
                                var settingsEntry = archive.CreateEntry("settings-sanitized.json", CompressionLevel.Optimal);
                                using var sw = new StreamWriter(settingsEntry.Open(), Encoding.UTF8);
                                sw.Write(sanitized);
                            }
                        }
                        catch (Exception ex)
                        {
                            Warn("AppLog", "settings.json konnte für Diagnose-Paket nicht bereinigt werden.", ex);
                        }
                    }
                }

                File.Move(tempZip, targetZipPath, overwrite: true);
                return targetZipPath;
            }
            catch
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* best-effort cleanup */ }
                throw;
            }
        }

        private static void AddFileSnapshotToZip(ZipArchive archive, string sourcePath, string entryName)
        {
            try
            {
                using var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using var dst = entry.Open();
                fs.CopyTo(dst);
            }
            catch
            {
                // Datei eventuell kurz gesperrt – überspringen statt Export abzubrechen
            }
        }
    }
}
