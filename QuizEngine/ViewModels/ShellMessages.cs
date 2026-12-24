// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using QuizEngine.Models;
using QuizEngine.Services;

namespace QuizEngine.ViewModels
{
    // Typisierte, entkoppelte Domain-Messages für instanzbezogenen StrongReferenceMessenger (ohne statisches .Default-Singleton)
    public sealed record PackageLoadedMessage(
        string Source,
        int? TargetStage = 2,
        bool EnterEditorMode = true,
        LiveSessionSnapshot? LiveRestore = null);

    public sealed record BoardStructureChangedMessage(
        bool RefreshStreamPreview = true,
        bool PushBuzzerState = false,
        bool ResetPreviewEngine = false);

    public sealed record DesignChangedMessage(
        bool RefreshStreamExtras = false,
        bool RefreshDesignStudio = false);

    public sealed record GamePhaseChangedMessage(GamePhase Phase, bool IsIntermission);

    public sealed record AudioPlaybackStateChangedMessage(bool IsPlaying, bool IsAudioTestRunning);

    public sealed record PreStartQuizCheckRequestedMessage(IReadOnlyList<QuizCheckIssue> Issues);

    public sealed record NavigationRequestMessage(int? Stage = null, StudioOverlayDrawer? Drawer = null);

    public sealed record UserNotificationMessage(
        string? StatusText = null,
        string? ToastMessage = null,
        ToastKind ToastKind = ToastKind.Info,
        string? ToastActionLabel = null,
        Action? ToastActionCallback = null,
        double ToastDurationSeconds = 4.5);

    public sealed record LanguageChangedMessage(AppLanguage Language);

    public sealed record BuzzerStateDirtyMessage;

    public sealed record PackageTitleChangedMessage;

    public sealed record CategoryTitleChangedMessage;

    public sealed record StopTransientLiveActivityMessage;

    public sealed record RecordEditorUndoRequestMessage(string ActionLabel);

    public sealed record TileVolumeChangedMessage(QuestionTile Tile, float Volume, bool IsRevealVolume);

    public sealed record EditorUndoStateChangedMessage;

    public sealed record CancelCountdownRequestMessage;
}
