// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Views;
using Microsoft.Win32;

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
            Action<string>? recordUndo = null)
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
            CommandManager.InvalidateRequerySuggested();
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
            CommandManager.InvalidateRequerySuggested();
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
            var dlg = new OpenFileDialog
            {
                Title = "Frage-Bild für Kachel auswählen",
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                MediaIndex.MarkKnownExists(dlg.FileName);
                tile.QuestionImagePath = dlg.FileName;
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(dlg.FileName);
                _markDirty();
                _setStatus($"Frage-Bild gewählt: {Path.GetFileName(dlg.FileName)}");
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
            var dlg = new OpenFileDialog
            {
                Title = "Auflösungs-Bild für Kachel auswählen",
                Filter = "Bilder (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Alle Dateien (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                MediaIndex.MarkKnownExists(dlg.FileName);
                tile.RevealImagePath = dlg.FileName;
                _markDirty();
                _setStatus($"Auflösungs-Bild gewählt: {Path.GetFileName(dlg.FileName)}");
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
            var dlg = new OpenFileDialog
            {
                Title = "Frage-Media (Audio oder Video) für Kachel auswählen",
                Filter = "Audio & Video (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Audio-Dateien (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Video-Dateien (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Alle Dateien (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                bool isVideo = QuestionTile.IsVideoExtension(dlg.FileName);
                if (!isVideo && !AudioEngine.CanDecodeAudio(dlg.FileName, out string err))
                {
                    NotifyToast($"Audioformat nicht unterstützt: {err}", ToastKind.Warning);
                    return;
                }

                MediaIndex.MarkKnownExists(dlg.FileName);
                bool changed = !string.Equals(tile.AudioFilePath, dlg.FileName, StringComparison.OrdinalIgnoreCase);
                tile.AudioFilePath = dlg.FileName;
                tile.ShowQuestionVideoVisual = isVideo;
                if (changed) { tile.CueStartSeconds = 0; tile.CueEndSeconds = 0; tile.CueDurationSeconds = 0; }
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(dlg.FileName);
                _markDirty();
                _setStatus(isVideo
                    ? $"🎬 Frage-Video gewählt: {Path.GetFileName(dlg.FileName)} (Bild im Stream aktiv – optional abschaltbar)"
                    : $"🎵 Frage-Audio gewählt: {Path.GetFileName(dlg.FileName)}");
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
            var dlg = new OpenFileDialog
            {
                Title = "Auflösungs-Media (Video oder längeres Audio) für Kachel auswählen",
                Filter = "Video & Audio (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm;*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm;*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Video-Dateien (*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm)|*.mp4;*.mov;*.wmv;*.m4v;*.avi;*.mkv;*.webm|Audio-Dateien (*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac)|*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac|Alle Dateien (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                bool isVideo = QuestionTile.IsVideoExtension(dlg.FileName);
                if (!isVideo && !AudioEngine.CanDecodeAudio(dlg.FileName, out string err))
                {
                    NotifyToast($"Audioformat nicht unterstützt: {err}", ToastKind.Warning);
                    return;
                }

                MediaIndex.MarkKnownExists(dlg.FileName);
                bool changed = !string.Equals(tile.RevealVideoFilePath, dlg.FileName, StringComparison.OrdinalIgnoreCase);
                tile.RevealVideoFilePath = dlg.FileName;
                if (changed) { tile.RevealStartSeconds = 0; tile.RevealEndSeconds = 0; }
                if (string.IsNullOrWhiteSpace(tile.AnswerTitle))
                    tile.AnswerTitle = Path.GetFileNameWithoutExtension(dlg.FileName);
                _markDirty();
                _setStatus(isVideo
                    ? $"🎬 Auflösungs-Video gewählt: {Path.GetFileName(dlg.FileName)}"
                    : $"🎵 Auflösungs-Audio gewählt: {Path.GetFileName(dlg.FileName)}");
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

            using var trimmer = new MediaTrimmerWindow(
                tile.AudioFilePath,
                tile.IsAudioSourceVideo,
                tile.CueStartSeconds,
                tile.CueEndSeconds,
                tile.CueDurationSeconds,
                isRevealVideoMode: false,
                initialVolume: tile.AudioVolume,
                outputDeviceNumber: _getHostMonitorDevice(),
                showQuestionVideoVisual: tile.IsQuestionVideoActive)
            {
                Owner = Application.Current?.MainWindow
            };

            if (trimmer.ShowDialog() == true)
            {
                MediaIndex.MarkKnownExists(trimmer.ResultFilePath);
                tile.AudioFilePath = trimmer.ResultFilePath;
                tile.CueStartSeconds = trimmer.ResultStartSeconds;
                tile.CueEndSeconds = trimmer.ResultEndSeconds;
                tile.CueDurationSeconds = trimmer.ResultEndSeconds > trimmer.ResultStartSeconds
                    ? Math.Round(trimmer.ResultEndSeconds - trimmer.ResultStartSeconds, 3) : 0;
                tile.AudioVolume = trimmer.ResultVolume;
                _syncHostVolume(trimmer.ResultVolume);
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
            using var trimmer = new MediaTrimmerWindow(
                tile.RevealVideoFilePath,
                isVideoFile: isVideoReveal,
                tile.RevealStartSeconds,
                tile.RevealEndSeconds,
                initialDurationFallback: 0,
                isRevealVideoMode: true,
                initialVolume: tile.RevealVideoVolume,
                outputDeviceNumber: _getHostMonitorDevice())
            {
                Owner = Application.Current?.MainWindow
            };

            if (trimmer.ShowDialog() == true)
            {
                MediaIndex.MarkKnownExists(trimmer.ResultFilePath);
                tile.RevealVideoFilePath = trimmer.ResultFilePath;
                tile.RevealStartSeconds = trimmer.ResultStartSeconds;
                tile.RevealEndSeconds = trimmer.ResultEndSeconds;
                tile.RevealVideoVolume = trimmer.ResultVolume;
                _markDirty();
                NotifyToast($"{(isVideoReveal ? "Auflösungs-Video" : "Auflösungs-Audio")} gespeichert ({tile.RevealVideoFileName}): {tile.RevealTrimSummary}", ToastKind.Success);
                _syncEditorUi();
            }
        }
    }
}
