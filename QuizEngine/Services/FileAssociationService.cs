// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace QuizEngine.Services
{
    // Adminfreie Windows-Dateiverknüpfung pro Benutzer (HKCU\Software\Classes) für .quiz & .qez Dateien
    public static class FileAssociationService
    {
        public const string QuizProjectExtension = ".quiz";
        public const string QuizArchiveExtension = ".qez";

        private const string QuizProjectProgId = "QuizEngine.QuizProject.1";
        private const string QuizArchiveProgId = "QuizEngine.QuizArchive.1";

        private const uint ShcneAssocChanged = 0x08000000;
        private const uint ShcnfIdList = 0x0000;

        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        public static string GetCurrentExecutablePath()
        {
            string? path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                return path;

            try
            {
                return Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static bool IsSupportedOpenExtension(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext is ".quiz" or ".json" or ".qez" or ".zip" or ".csv" or ".tsv" or ".xlsx";
        }

        public static bool IsArchiveExtension(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext is ".qez" or ".zip";
        }

        public static bool IsCsvExtension(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext is ".csv" or ".tsv";
        }

        public static bool IsXlsxExtension(string? filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            return ext is ".xlsx";
        }

        public static bool AreFileAssociationsRegistered()
        {
            try
            {
                using var k1 = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{QuizProjectExtension}");
                using var k2 = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{QuizArchiveExtension}");
                string? p1 = k1?.GetValue(null) as string;
                string? p2 = k2?.GetValue(null) as string;
                return string.Equals(p1, QuizProjectProgId, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(p2, QuizArchiveProgId, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool RegisterForCurrentUser(out string errorMessage)
        {
            errorMessage = string.Empty;
            string exePath = GetCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Konnte den Pfad zur QuizEngine.exe nicht ermitteln (bitte direkt über QuizEngine.exe starten).";
                return false;
            }

            try
            {
                RegisterExtension(QuizProjectExtension, QuizProjectProgId, "QuizEngine Quiz-Projekt", exePath);
                RegisterExtension(QuizArchiveExtension, QuizArchiveProgId, "QuizEngine Portables Quiz-Paket", exePath);
                NotifyShell();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FileAssociation", "Registrierung fehlgeschlagen.", ex);
                errorMessage = ex.Message;
                return false;
            }
        }

        public static bool UnregisterForCurrentUser(out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                DeleteSubKeySafe($@"Software\Classes\{QuizProjectExtension}");
                DeleteSubKeySafe($@"Software\Classes\{QuizArchiveExtension}");
                DeleteSubKeySafe($@"Software\Classes\{QuizProjectProgId}");
                DeleteSubKeySafe($@"Software\Classes\{QuizArchiveProgId}");
                NotifyShell();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("FileAssociation", "Registrierung fehlgeschlagen.", ex);
                errorMessage = ex.Message;
                return false;
            }
        }

        private static void RegisterExtension(string extension, string progId, string friendlyName, string exePath)
        {
            using (var extKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{extension}"))
            {
                extKey.SetValue(null, progId);
            }

            using (var progKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{progId}"))
            {
                progKey.SetValue(null, friendlyName);
                using (var iconKey = progKey.CreateSubKey("DefaultIcon"))
                {
                    iconKey.SetValue(null, $"\"{exePath}\",0");
                }
                using (var cmdKey = progKey.CreateSubKey(@"shell\open\command"))
                {
                    cmdKey.SetValue(null, $"\"{exePath}\" \"%1\"");
                }
            }
        }

        private static void DeleteSubKeySafe(string subKeyPath)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false); }
            catch (Exception ex) { AppLog.Warn("FileAssociation", $"Registry-Key '{subKeyPath}' konnte nicht entfernt werden.", ex); }
        }

        private static void NotifyShell()
        {
            try { SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception ex) { AppLog.Warn("FileAssociation", "SHChangeNotify fehlgeschlagen.", ex); }
        }
    }
}
