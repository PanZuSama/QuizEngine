// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Models;

namespace QuizEngine.Services.Abstractions
{
    public interface IQuizStorageService
    {
        void SavePackage(QuizPackage package, string jsonFilePath, IEnumerable<Team>? teams = null);
        QuizPackage LoadPackage(string jsonFilePath);
        (QuizPackage Package, QuizMigrationResult Migration) LoadPackageWithMigrationInfo(string jsonFilePath);
        int ExportPackageAsZip(QuizPackage package, IEnumerable<Team> teams, string zipFilePath);
        Task<int> ExportPackageAsZipAsync(
            QuizPackage package,
            IEnumerable<Team> teams,
            string zipFilePath,
            IProgress<double>? progress = null,
            CancellationToken ct = default);
        (QuizPackage Package, string ExtractedJsonPath) ImportPackageFromZip(string zipFilePath, string targetDirectory);
        (QuizPackage Package, string ExtractedJsonPath, bool ReusedExisting) ImportPackageFromZipCached(
            string zipFilePath,
            string importedRootDirectory);
        int CleanupImportedArchives(string importedRootDirectory, TimeSpan maxAge, string? activeDirectoryToKeep = null);
        void ExportPackageToCsv(QuizPackage package, string csvFilePath);
        QuizPackage ImportPackageFromCsv(string csvFilePath, QuizDesignSettings? keepDesign = null);
        void SaveLiveSession(GameEngine engine, string? sourcePath);
        LiveSessionSnapshot? TryLoadLiveSession();
        void ClearLiveSession();
        List<string> ValidateAudioFiles(QuizPackage package);
        List<QuizCheckIssue> RunStructuredQuizCheck(QuizPackage package);
        List<string> RunFullQuizCheck(QuizPackage package);
        QuizPackage CreateDefaultPackage(int categoryCount = 5, int questionsPerCategory = 5);
    }
}
