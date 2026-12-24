// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using Xunit;

// Prozessweite Singletons (LocalizationService, MediaIndex, VideoBackendRegistry, settings.json) deterministisch ohne Race-Conditions testen
[assembly: CollectionBehavior(DisableTestParallelization = true)]
