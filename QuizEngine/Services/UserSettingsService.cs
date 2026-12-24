// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuizEngine.Services
{
    public sealed class WindowPlacementSettings
    {
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public double Width { get; set; } = double.NaN;
        public double Height { get; set; } = double.NaN;
        public bool IsMaximized { get; set; }

        public bool IsValid =>
            !double.IsNaN(Left) && !double.IsInfinity(Left) &&
            !double.IsNaN(Top) && !double.IsInfinity(Top) &&
            !double.IsNaN(Width) && Width >= 320 &&
            !double.IsNaN(Height) && Height >= 240;
    }

    public sealed class UserAppSettings
    {
        public int StreamOutputDeviceNumber { get; set; } = -1;
        public int HostMonitorDeviceNumber { get; set; } = -1;
        public bool EnableSoundEffects { get; set; } = true;
        public float SoundEffectsVolume { get; set; } = 0.65f;
        public bool UseAudioCountdown { get; set; }
        public int DefaultQuestionTimerSeconds { get; set; }
        public bool StreamWindowTopmost { get; set; }
        public bool CheckUpdatesOnStartup { get; set; } = true;
        public string SkippedUpdateVersion { get; set; } = string.Empty;
        public WindowPlacementSettings? HostWindowPlacement { get; set; }
        public WindowPlacementSettings? StreamWindowPlacement { get; set; }
        public List<string> RecentQuizFiles { get; set; } = new();

        // v3.0 / v3.1 Plattform-, Hardware-, Video-Routing-, Onboarding- & UI-Scale-Einstellungen
        public string UiLanguage { get; set; } = "de-DE";
        public bool EnableGamepadBuzzer { get; set; }
        public bool EnableSerialBuzzer { get; set; }
        public string SerialBuzzerPort { get; set; } = "COM3";
        public int SerialBuzzerBaudRate { get; set; } = 9600;
        public string ActiveVideoBackendId { get; set; } = "wpf-mediaelement";
        public bool EnableRemoteApi { get; set; }
        public int RemoteApiPort { get; set; } = Helpers.AppDefaults.DefaultRemoteApiPort;
        public string RemoteApiToken { get; set; } = string.Empty;
        public ObsSettings Obs { get; set; } = new();
        public bool HasCompletedOnboarding { get; set; }
        public int UiScalePercent { get; set; } = 100;
    }

    public sealed class UserSettingsService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static string AppDataDirectory { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuizEngine");

        public static string SavegamesDirectory { get; } =
            BuildDefaultSavegamesDirectory();

        public static string SettingsFilePath { get; } = Path.Combine(AppDataDirectory, "settings.json");
        public static string LiveSessionFilePath { get; } = Path.Combine(AppDataDirectory, "live_session.json");
        public static string AutosaveDraftFilePath { get; } = Path.Combine(AppDataDirectory, "autosave_draft.json");
        public static string CrashLogFilePath { get; } = Path.Combine(AppDataDirectory, "crash.log");

        private static string BuildDefaultSavegamesDirectory()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrWhiteSpace(docs))
                return Path.Combine(docs, "QuizEngine", "Savegames");
            return Path.Combine(AppDataDirectory, "Savegames");
        }

        public static string EnsureSavegamesDirectory()
        {
            try
            {
                Directory.CreateDirectory(SavegamesDirectory);
                return SavegamesDirectory;
            }
            catch (Exception ex)
            {
                AppLog.Warn("UserSettings", $"Savegames-Ordner '{SavegamesDirectory}' konnte nicht angelegt werden – nutze AppData-Fallback.", ex);
                string fallback = Path.Combine(AppDataDirectory, "Savegames");
                try { Directory.CreateDirectory(fallback); } catch (Exception fbEx) { AppLog.Error("UserSettings", "Fallback-Savegames-Ordner fehlgeschlagen.", fbEx); }
                return fallback;
            }
        }

        public static bool HasAutosaveDraft() => File.Exists(AutosaveDraftFilePath);

        public static void ClearAutosaveDraft()
        {
            try
            {
                if (File.Exists(AutosaveDraftFilePath)) File.Delete(AutosaveDraftFilePath);
            }
            catch (Exception ex)
            {
                AppLog.Warn("UserSettings", "Autosave-Entwurf konnte nicht gelöscht werden.", ex);
            }
        }

        public static void WriteAllTextAtomic(string targetPath, string content)
        {
            string? dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tempPath = targetPath + ".tmp";
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, targetPath, overwrite: true);
        }

        public UserAppSettings Load()
        {
            try
            {
                string sourcePath = SettingsFilePath;
                if (!File.Exists(sourcePath))
                {
                    string legacyPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "AudiophilieQuiz",
                        "settings.json");
                    if (File.Exists(legacyPath)) sourcePath = legacyPath;
                }

                if (File.Exists(sourcePath))
                {
                    string json = File.ReadAllText(sourcePath);
                    var loaded = JsonSerializer.Deserialize<UserAppSettings>(json, JsonOptions);
                    if (loaded != null)
                    {
                        loaded.RecentQuizFiles = loaded.RecentQuizFiles
                            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .Take(6)
                            .ToList();
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("UserSettings", "Einstellungen konnten nicht geladen werden – nutze Standardwerte.", ex);
            }
            return new UserAppSettings();
        }

        public void Save(UserAppSettings settings)
        {
            try
            {
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                WriteAllTextAtomic(SettingsFilePath, json);
            }
            catch (Exception ex)
            {
                AppLog.Warn("UserSettings", "Einstellungen konnten nicht gespeichert werden.", ex);
            }
        }

        public void AddRecentQuiz(UserAppSettings settings, string filePath, bool persist = true)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;
            settings.RecentQuizFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            settings.RecentQuizFiles.Insert(0, filePath);
            if (settings.RecentQuizFiles.Count > 6)
            {
                settings.RecentQuizFiles.RemoveRange(6, settings.RecentQuizFiles.Count - 6);
            }
            if (persist) Save(settings);
        }

        public static void LogException(string context, Exception? ex)
        {
            AppLog.Error(context, ex?.Message ?? "Unbekannter Fehler", ex);
            try
            {
                Directory.CreateDirectory(AppDataDirectory);
                string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}\n{ex}\n{new string('-', 60)}\n";
                File.AppendAllText(CrashLogFilePath, entry);
            }
            catch
            {
                // Best-effort Crash-Log
            }
        }
    }
}
