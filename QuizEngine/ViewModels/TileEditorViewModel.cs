// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Abstractions;

namespace QuizEngine.ViewModels
{
    // Verantwortlich für Kachel-Bearbeitung, Medien-Auswahl, Drag&Drop, Trimmer, Bild-Setup & Kachel-Tausch
    public sealed class TileEditorViewModel
    {
        private readonly Func<QuestionTile?> _getSelectedTile;
        private readonly Action<QuestionTile?> _setSelectedTile;
        private readonly Func<QuizPackage> _getPackage;
        private readonly AudioEngine _audio;
        private readonly Func<int> _getHostMonitorDevice;
        private readonly Action _cancelCountdown;
        private readonly Action<float> _syncHostVolume;
        private readonly Action<string> _setStatus;
        private readonly Action _markDirty;
        private readonly Action _syncEditorUi;
        private readonly IDialogService _dialogService;
        private readonly IWindowService _windowService;
        private readonly IUiDispatcher _dispatcher;
        private readonly Action<string, ToastKind, string?, Action?>? _showToast;
        private readonly Action<string>? _recordUndo;
        private QuestionTile? _clipboardSnapshot;

        public bool HasCopiedTile => _clipboardSnapshot != null;

        public TileEditorViewModel(
            Func<QuestionTile?> getSelectedTile,
            Action<QuestionTile?> setSelectedTile,
            Func<QuizPackage> getPackage,
            AudioEngine audio,
            Func<int> getHostMonitorDevice,
            Action cancelCountdown,
            Action<float> syncHostVolume,
            Action<string> setStatus,
            Action markDirty,
            Action syncEditorUi,
            Action<string, ToastKind, string?, Action?>? showToast = null,
            Action<string>? recordUndo = null,
            IDialogService? dialogService = null,
            IWindowService? windowService = null,
            IUiDispatcher? dispatcher = null)
        {
            _getSelectedTile = getSelectedTile;
            _setSelectedTile = setSelectedTile;
            _getPackage = getPackage;
            _audio = audio;
            _getHostMonitorDevice = getHostMonitorDevice;
            _cancelCountdown = cancelCountdown;
            _syncHostVolume = syncHostVolume;
            _setStatus = setStatus;
            _markDirty = markDirty;
            _syncEditorUi = syncEditorUi;
            _showToast = showToast;
            _recordUndo = recordUndo;
            _dialogService = dialogService ?? new WpfDialogService();
            _windowService = windowService ?? new WpfWindowService();
            _dispatcher = dispatcher ?? ImmediateUiDispatcher.Instance;
        }

        private void NotifyToast(string message, ToastKind kind, string? actionLabel = null, Action? action = null)
        {
            _setStatus(message);
            _showToast?.Invoke(message, kind, actionLabel, action);
        }

        public void AssignDroppedFile(QuestionTile tile, string filePath)
        {
            _recordUndo?.Invoke("Datei zuweisen");
            MediaIndex.MarkKnownExists(filePath);
            if (QuestionTile.IsImageExtension(filePath))
            {
                if (!tile.HasQuestionImage)
                {
                    tile.QuestionImagePath = filePath;
                    NotifyToast($"Frage-Bild zugewiesen: {Path.GetFileName(filePath)} → {tile.Points} Pkt", ToastKind.Success);
                }
                else
                {
                    tile.RevealImagePath = filePath;
                    NotifyToast($"Auflösungs-Bild zugewiesen: {Path.GetFileName(filePath)}", ToastKind.Success);
                }
            }
            else if (QuestionTile.IsVideoExtension(filePath))
            {
                bool changedVideo = !string.Equals(tile.RevealVideoFilePath, filePath, StringComparison.OrdinalIgnoreCase);
                tile.RevealVideoFilePath = filePath;
                if (changedVideo) { tile.RevealStartSeconds = 0; tile.RevealEndSeconds = 0; }

                if (!tile.HasAudio)
                {
                    if (!AudioEngine.CanDecodeAudio(filePath, out string err))
                    {
                        NotifyToast($"Als Auflösungs-Video gesetzt – Tonspur-Hinweis: {err}", ToastKind.Warning);
                    }
                    else
                    {
                        tile.AudioFilePath = filePath;
                        tile.CueStartSeconds = 0;
                        tile.CueEndSeconds = 0;
                        tile.CueDurationSeconds = 0;
                        NotifyToast($"Video als Auflösung + Frage-Audio zugewiesen: {Path.GetFileName(filePath)}", ToastKind.Success);
                    }
                }
                else
                {
                    NotifyToast($"Auflösungs-Video zugewiesen: {Path.GetFileName(filePath)}", ToastKind.Success);
                }
            }
            else
            {
                if (!AudioEngine.CanDecodeAudio(filePath, out string err))
                {
                    NotifyToast($"Audioformat nicht unterstützt: {err}", ToastKind.Warning);
                    return;
                }

                bool changedAudio = !string.Equals(tile.AudioFilePath, filePath, StringComparison.OrdinalIgnoreCase);
                tile.AudioFilePath = filePath;
                if (changedAudio) { tile.CueStartSeconds = 0; tile.CueEndSeconds = 0; tile.CueDurationSeconds = 0; }
                NotifyToast($"Frage-Audio zugewiesen: {Path.GetFileName(filePath)} → {tile.Points} Pkt", ToastKind.Success);
            }

            if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                tile.AnswerTitle = Path.GetFileNameWithoutExtension(filePath);

            _setSelectedTile(tile);
            _markDirty();
            _syncEditorUi();
            _dispatcher.InvalidateCommands();
        }

        public void SwapTiles(QuestionTile? source, QuestionTile? target)
        {
            if (source == null || target == null || ReferenceEquals(source, target)) return;

            _recordUndo?.Invoke("Kacheln tauschen");
            QuestionTile.SwapContent(source, target);
            _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _setSelectedTile(target);
            _markDirty();
            _syncEditorUi();
            NotifyToast(
                $"Kachel-Inhalte getauscht ({source.Points} Pkt ↔ {target.Points} Pkt).",
                ToastKind.Info,
                "↩ Rückgängig",
                () =>
                {
                    QuestionTile.SwapContent(source, target);
                    _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
                    _setSelectedTile(source);
                    _markDirty();
                    _syncEditorUi();
                    _setStatus("Kachel-Tausch rückgängig gemacht.");
                });
        }

        public void ClearSelectedTile() => ClearTile(_getSelectedTile());

        // U1 / K6: Kein modaler Blockier-Dialog – leert sofort und bietet nicht-blockierendes „Rückgängig“ im Toast!
        public void ClearTile(QuestionTile? tile)
        {
            if (tile == null) return;

            bool hasData = tile.HasAnyQuestionContent || tile.HasAnyRevealMedia || !string.IsNullOrWhiteSpace(tile.AnswerTitle) || tile.IsSpecialQuestion;
            QuestionTile? backup = null;
            if (hasData)
            {
                _recordUndo?.Invoke("Kachel leeren");
                backup = new QuestionTile();
                backup.CopyContentFrom(tile);
            }

            tile.ClearContent();
            _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _markDirty();
            _syncEditorUi();

            if (backup != null)
            {
                NotifyToast(
                    $"Kachel ({tile.Points} Punkte) wurde geleert.",
                    ToastKind.Warning,
                    "↩ Rückgängig",
                    () =>
                    {
                        tile.CopyContentFrom(backup);
                        _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
                        _setSelectedTile(tile);
                        _markDirty();
                        _syncEditorUi();
                        _setStatus($"Kachel ({tile.Points} Punkte) wiederhergestellt.");
                    });
            }
            else
            {
                _setStatus($"Kachel ({tile.Points} Punkte) war bereits leer.");
            }
        }

        public void CopyTileContent(QuestionTile? tile)
        {
            if (tile == null) return;
            var clone = new QuestionTile();
            clone.CopyContentFrom(tile);
            _clipboardSnapshot = clone;
            NotifyToast($"📋 Kachel kopiert ({tile.Points} Pkt · {(string.IsNullOrWhiteSpace(tile.AnswerTitle) ? "Ohne Titel" : tile.AnswerTitle)})", ToastKind.Info);
            _dispatcher.InvalidateCommands();
        }

        public void PasteTileContent(QuestionTile? target)
        {
            if (target == null || _clipboardSnapshot == null) return;
            _recordUndo?.Invoke("Kachel einfügen");
            var previous = new QuestionTile();
            previous.CopyContentFrom(target);

            target.CopyContentFrom(_clipboardSnapshot);
            _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _setSelectedTile(target);
            _markDirty();
            _syncEditorUi();
            NotifyToast(
                $"📥 Kachel-Inhalt eingefügt → {target.Points} Pkt.",
                ToastKind.Success,
                "↩ Rückgängig",
                () =>
                {
                    target.CopyContentFrom(previous);
                    _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
                    _setSelectedTile(target);
                    _markDirty();
                    _syncEditorUi();
                    _setStatus("Einfügen rückgängig gemacht.");
                });
        }

        // U4: Kachel in die nächste freie Kachel derselben Kategorie (oder des Boards) duplizieren
        public bool DuplicateTile(QuestionTile? source)
        {
            if (source == null) return false;
            var pkg = _getPackage();

            static bool IsEmpty(QuestionTile t) =>
                !t.HasAnyQuestionContent && !t.HasAnyRevealMedia && string.IsNullOrWhiteSpace(t.AnswerTitle);

            QuestionTile? target = null;
            var ownerCat = System.Linq.Enumerable.FirstOrDefault(pkg.Categories, c => c.Questions.Contains(source));
            if (ownerCat != null)
            {
                target = System.Linq.Enumerable.FirstOrDefault(ownerCat.Questions, t => !ReferenceEquals(t, source) && IsEmpty(t));
            }
            target ??= System.Linq.Enumerable.FirstOrDefault(pkg.AllTiles, t => !ReferenceEquals(t, source) && IsEmpty(t));

            if (target == null)
            {
                NotifyToast("Alle Kacheln sind bereits belegt – nutze Kopieren & Einfügen (Strg+C / Strg+V).", ToastKind.Warning);
                return false;
            }

            _recordUndo?.Invoke("Kachel duplizieren");
            target.CopyContentFrom(source);
            pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _setSelectedTile(target);
            _markDirty();
            _syncEditorUi();
            NotifyToast(
                $"📄 Kachel dupliziert → {target.Points} Pkt.",
                ToastKind.Success,
                "↩ Rückgängig",
                () =>
                {
                    target.ClearContent();
                    pkg.ApplyRightmostBonusRule(forceUpdateRightmost: false);
                    _setSelectedTile(source);
                    _markDirty();
                    _syncEditorUi();
                    _setStatus("Duplizieren rückgängig gemacht.");
                });
            return true;
        }

        public void ToggleSpecialQuestion(QuestionTile? tile)
        {
            if (tile == null) return;
            _recordUndo?.Invoke("Sonderfrage umschalten");
            tile.IsSpecialQuestion = !tile.IsSpecialQuestion;
            _getPackage().ApplyRightmostBonusRule(forceUpdateRightmost: false);
            _setSelectedTile(tile);
            _markDirty();
            _setStatus(tile.IsSpecialQuestion
                ? $"★ Kachel ({tile.Points} Pkt) als Sonderfrage markiert."
                : $"Sonderfrage-Markierung für Kachel ({tile.Points} Pkt) entfernt.");
            _syncEditorUi();
        }

        public void BrowseQuestionImage()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Frage-Bild für Kachel auswählen", "Select question image for tile"),
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Alle Dateien (*.*)|*.*"
            });
            if (!string.IsNullOrWhiteSpace(selected))
            {
                MediaIndex.MarkKnownExists(selected);
                tile.QuestionImagePath = selected;
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(selected);
                _markDirty();
                _setStatus($"Frage-Bild gewählt: {Path.GetFileName(selected)}");
                _syncEditorUi();
            }
        }

        public void ClearQuestionImage()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            tile.QuestionImagePath = string.Empty;
            tile.ResetImageAdjustments();
            _markDirty();
            _syncEditorUi();
        }

        public void ResetImageAdjustments()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            tile.ResetImageAdjustments();
            _markDirty();
            _syncEditorUi();
        }

        public void BrowseRevealImage()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Auflösungs-Bild für Kachel auswählen", "Select reveal image for tile"),
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Alle Dateien (*.*)|*.*"
            });
            if (!string.IsNullOrWhiteSpace(selected))
            {
                MediaIndex.MarkKnownExists(selected);
                tile.RevealImagePath = selected;
                _markDirty();
                _setStatus($"Auflösungs-Bild gewählt: {Path.GetFileName(selected)}");
                _syncEditorUi();
            }
        }

        public void ClearRevealImage()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            tile.RevealImagePath = string.Empty;
            _markDirty();
            _syncEditorUi();
        }

        public void BrowseAudio()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Frage-Media (Audio oder Video) für Kachel auswählen", "Select question media (audio or video) for tile"),
                Filter = "Audio & Video (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Audio-Dateien (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Video-Dateien (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Alle Dateien (*.*)|*.*"
            });

            if (!string.IsNullOrWhiteSpace(selected))
            {
                bool isVideo = QuestionTile.IsVideoExtension(selected);
                if (!isVideo && !AudioEngine.CanDecodeAudio(selected, out string err))
                {
                    NotifyToast($"Audioformat nicht unterstützt: {err}", ToastKind.Warning);
                    return;
                }

                MediaIndex.MarkKnownExists(selected);
                bool changed = !string.Equals(tile.AudioFilePath, selected, StringComparison.OrdinalIgnoreCase);
                tile.AudioFilePath = selected;
                tile.ShowQuestionVideoVisual = isVideo;
                if (changed) { tile.CueStartSeconds = 0; tile.CueEndSeconds = 0; tile.CueDurationSeconds = 0; }
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(selected);
                _markDirty();
                _setStatus(isVideo
                    ? $"🎬 Frage-Video gewählt: {Path.GetFileName(selected)} (Bild im Stream aktiv – optional abschaltbar)"
                    : $"🎵 Frage-Audio gewählt: {Path.GetFileName(selected)}");
                _syncEditorUi();
            }
        }

        public void ClearQuestionMedia()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            _cancelCountdown();
            _audio.Stop();
            tile.AudioFilePath = string.Empty;
            tile.CueStartSeconds = 0;
            tile.CueEndSeconds = 0;
            tile.CueDurationSeconds = 0;
            tile.ShowQuestionVideoVisual = false;
            tile.MuteQuestionVideo = false;
            _markDirty();
            _setStatus("Frage-Audio / -Video entfernt.");
            _syncEditorUi();
        }

        public void BrowseRevealVideo()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            string? selected = _dialogService.ShowOpenFileDialog(new FileDialogOptions
            {
                Title = LocalizationService.T("Auflösungs-Media (Video oder längeres Audio) für Kachel auswählen", "Select reveal media (video or longer audio) for tile"),
                Filter = "Video & Audio (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm;*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm;*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Video-Dateien (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Audio-Dateien (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Alle Dateien (*.*)|*.*"
            });

            if (!string.IsNullOrWhiteSpace(selected))
            {
                bool isVideo = QuestionTile.IsVideoExtension(selected);
                if (!isVideo && !AudioEngine.CanDecodeAudio(selected, out string err))
                {
                    NotifyToast($"Audioformat nicht unterstützt: {err}", ToastKind.Warning);
                    return;
                }

                MediaIndex.MarkKnownExists(selected);
                bool changed = !string.Equals(tile.RevealVideoFilePath, selected, StringComparison.OrdinalIgnoreCase);
                tile.RevealVideoFilePath = selected;
                if (changed) { tile.RevealStartSeconds = 0; tile.RevealEndSeconds = 0; }
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(selected);
                _markDirty();
                _setStatus(isVideo
                    ? $"🎬 Auflösungs-Video gewählt: {Path.GetFileName(selected)}"
                    : $"🎵 Auflösungs-Audio gewählt: {Path.GetFileName(selected)}");
                _syncEditorUi();
            }
        }

        public void ClearRevealMedia()
        {
            var tile = _getSelectedTile();
            if (tile == null) return;
            tile.RevealVideoFilePath = string.Empty;
            tile.RevealStartSeconds = 0;
            tile.RevealEndSeconds = 0;
            _markDirty();
            _setStatus("Auflösungs-Media entfernt (Lösung zeigt Text / Bild).");
            _syncEditorUi();
        }

        public void CopyQuestionMediaToReveal()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.HasAudio) return;
            tile.RevealVideoFilePath = tile.AudioFilePath;
            tile.RevealStartSeconds = 0;
            tile.RevealEndSeconds = 0;
            tile.RevealVideoVolume = tile.AudioVolume;
            _markDirty();
            _setStatus($"📋 Gleiche Datei für Auflösung übernommen: {tile.RevealVideoFileName} (jetzt über „✂ Schneiden“ längeren Bereich wählen!).");
            _syncEditorUi();
        }

        public void PreviewSelectedTileRevealAudio()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.IsRevealMediaAudio) return;

            if (_audio.IsPlaying)
            {
                _audio.Stop();
                _setStatus("⏹ Auflösungs-Audio-Vorschau gestoppt.");
                return;
            }

            _cancelCountdown();
            _syncHostVolume(tile.RevealVideoVolume);

            int monitorDev = _getHostMonitorDevice();
            bool ok = _audio.LoadAndPlay(tile.RevealVideoFilePath, tile.RevealStartSeconds, tile.EffectiveRevealDurationSeconds, monitorDev);
            _setStatus(ok
                ? $"🎧 Vorschau Auflösung (Host-Monitor): {tile.RevealVideoFileName} ({tile.RevealTrimSummary} · {tile.RevealVideoVolumePercent}%)"
                : $"Datei konnte nicht abgespielt werden: {tile.RevealVideoFilePath}");
        }

        public void PreviewSelectedTileAudio()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.HasAudio) return;

            if (_audio.IsPlaying)
            {
                _audio.Stop();
                _setStatus("⏹ Audio-Vorschau gestoppt.");
                return;
            }

            _cancelCountdown();
            _syncHostVolume(tile.AudioVolume);

            // Editor-Vorschau läuft garantiert über Host-Monitor (und bleibt auch bei Replay darauf!)
            int monitorDev = _getHostMonitorDevice();
            bool ok = _audio.LoadAndPlay(tile.AudioFilePath, tile.CueStartSeconds, tile.EffectiveCueDurationSeconds, monitorDev);
            _setStatus(ok
                ? $"🎧 Vorschau (Host-Monitor): {tile.AudioFileName} ({tile.TrimSummary} · {tile.AudioVolumePercent}%)"
                : $"Datei konnte nicht abgespielt werden: {tile.AudioFilePath}");
        }

        public async Task AutoGainSelectedTileAudioAsync()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.HasAudio || !File.Exists(tile.AudioFilePath)) return;

            string path = tile.AudioFilePath;
            _setStatus($"⚡ Analysiere Pegel für {tile.AudioFileName}…");
            var (_, rawMaxPeak) = await Task.Run(() => AudioEngine.ExtractWaveformPeaksWithMaxPeak(path, 64, CancellationToken.None));

            float recVol = AudioEngine.CalculateRecommendedVolume(rawMaxPeak);
            double db = AudioEngine.PeakToDecibels(rawMaxPeak);
            tile.AudioVolume = recVol;
            _syncHostVolume(recVol);
            _markDirty();
            _setStatus($"⚡ Auto-Pegel gesetzt: {tile.AudioVolumePercent}% (Peak {db:0.0} dB · {tile.AudioFileName}).");
        }

        public void OpenAudioTrimmer()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.HasAudio) return;
            if (!File.Exists(tile.AudioFilePath))
            {
                NotifyToast($"Audio-Datei nicht gefunden: {Path.GetFileName(tile.AudioFilePath)}", ToastKind.Warning);
                return;
            }

            _cancelCountdown();
            _audio.Stop();

            var trimResult = _windowService.OpenMediaTrimmer(new MediaTrimRequest(
                tile.AudioFilePath,
                tile.IsAudioSourceVideo,
                tile.CueStartSeconds,
                tile.CueEndSeconds,
                tile.CueDurationSeconds,
                IsRevealVideoMode: false,
                InitialVolume: tile.AudioVolume,
                OutputDeviceNumber: _getHostMonitorDevice(),
                ShowQuestionVideoVisual: tile.IsQuestionVideoActive));

            if (trimResult != null)
            {
                MediaIndex.MarkKnownExists(trimResult.FilePath);
                tile.AudioFilePath = trimResult.FilePath;
                tile.CueStartSeconds = trimResult.StartSeconds;
                tile.CueEndSeconds = trimResult.EndSeconds;
                tile.CueDurationSeconds = trimResult.EndSeconds > trimResult.StartSeconds
                    ? Math.Round(trimResult.EndSeconds - trimResult.StartSeconds, 3) : 0;
                tile.AudioVolume = trimResult.Volume;
                _syncHostVolume(trimResult.Volume);
                _markDirty();
                NotifyToast($"{(tile.IsQuestionVideoActive ? "Frage-Video" : "Frage-Audio")} gespeichert ({tile.AudioFileName}): {tile.TrimSummary}", ToastKind.Success);
                _syncEditorUi();
            }
        }

        public void OpenRevealVideoTrimmer()
        {
            var tile = _getSelectedTile();
            if (tile == null || !tile.HasRevealVideo) return;
            if (!File.Exists(tile.RevealVideoFilePath))
            {
                NotifyToast($"Auflösungs-Datei nicht gefunden: {Path.GetFileName(tile.RevealVideoFilePath)}", ToastKind.Warning);
                return;
            }

            _cancelCountdown();
            _audio.Stop();

            bool isVideoReveal = tile.IsRevealMediaVideo;
            var trimResult = _windowService.OpenMediaTrimmer(new MediaTrimRequest(
                tile.RevealVideoFilePath,
                IsVideoFile: isVideoReveal,
                tile.RevealStartSeconds,
                tile.RevealEndSeconds,
                InitialDurationFallback: 0,
                IsRevealVideoMode: true,
                InitialVolume: tile.RevealVideoVolume,
                OutputDeviceNumber: _getHostMonitorDevice()));

            if (trimResult != null)
            {
                MediaIndex.MarkKnownExists(trimResult.FilePath);
                tile.RevealVideoFilePath = trimResult.FilePath;
                tile.RevealStartSeconds = trimResult.StartSeconds;
                tile.RevealEndSeconds = trimResult.EndSeconds;
                tile.RevealVideoVolume = trimResult.Volume;
                _markDirty();
                NotifyToast($"{(isVideoReveal ? "Auflösungs-Video" : "Auflösungs-Audio")} gespeichert ({tile.RevealVideoFileName}): {tile.RevealTrimSummary}", ToastKind.Success);
                _syncEditorUi();
            }
        }
    }
}
