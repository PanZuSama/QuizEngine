// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using QuizEngine.Helpers;
using QuizEngine.Services;
using Microsoft.Win32;

namespace QuizEngine.Views
{
    public sealed partial class MediaTrimmerWindow : Window, IDisposable
    {
        private enum TimelineDragMode
        {
            None,
            StartHandle,
            EndHandle,
            ScrubPlayhead
        }

        private readonly string _filePath;
        private readonly bool _isVideo;
        private readonly int _outputDeviceNumber;
        private readonly double _initialStartSeconds;
        private readonly double _initialEndSeconds;
        private readonly double _initialDurationFallback;
        private readonly DispatcherTimer _videoTimer;
        private readonly CancellationTokenSource _waveformCts = new();
        private readonly List<Rectangle> _waveformBars = [];

        private AudioEngine? _audioEngine;
        private bool _useSeparateMonitorAudioForVideo;
        private double _totalDuration;
        private double _startSeconds;
        private double _endSeconds;
        private double _currentPosition;
        private float _rawMaxPeak;
        private bool _isPlaying;
        private bool _isPlayingSelectionOnly;
        private bool _isClosed;
        private bool _isDisposed;
        private double _volume = 0.85;
        private float[] _waveformPeaks = [];
        private TimelineDragMode _dragMode = TimelineDragMode.None;
        private DateTime _lastVideoSeekUtc = DateTime.MinValue;

        private Brush? _activeBarBrush;
        private SolidColorBrush? _dimBarBrush;

        public string ResultFilePath { get; private set; }
        public double ResultStartSeconds { get; private set; }
        public double ResultEndSeconds { get; private set; }
        public float ResultVolume { get; private set; }

        public MediaTrimmerWindow(
            string filePath,
            bool isVideoFile,
            double initialStartSeconds,
            double initialEndSeconds,
            double initialDurationFallback = 0,
            bool isRevealVideoMode = false,
            float initialVolume = 0.85f,
            int outputDeviceNumber = -1,
            bool showQuestionVideoVisual = false)
        {
            InitializeComponent();
            WindowThemeHelper.EnableDarkTitleBar(this);

            _filePath = filePath;
            _isVideo = isVideoFile;
            _outputDeviceNumber = outputDeviceNumber;
            _initialStartSeconds = Math.Max(0, initialStartSeconds);
            _initialEndSeconds = Math.Max(0, initialEndSeconds);
            _initialDurationFallback = Math.Max(0, initialDurationFallback);
            _volume = Math.Clamp(initialVolume, 0f, 1f);
            ResultFilePath = filePath;
            ResultVolume = (float)_volume;
            VolumeSlider.Value = _volume;
            VolumePercentText.Text = $"{(int)Math.Round(_volume * 100)}%";

            FileNameText.Text = System.IO.Path.GetFileName(filePath);
            if (isRevealVideoMode && _isVideo)
            {
                Title = LocalizationService.T("QuizEngine – Auflösungs-Video zuschneiden", "QuizEngine – Trim Reveal Video");
                MediaTypeBadgeText.Text = LocalizationService.T("🎬 AUFLÖSUNGS-VIDEO", "🎬 REVEAL VIDEO");
                MediaTypeBadge.BorderBrush = ColorPaletteHelper.FreezeBrush(Color.FromRgb(236, 72, 153));
                MediaTypeBadgeText.Foreground = ColorPaletteHelper.FreezeBrush(Color.FromRgb(251, 207, 232));
                VideoPreviewContainer.Visibility = Visibility.Visible;
                ExportWavButton.Visibility = Visibility.Collapsed;
                Height = 720;
            }
            else if (isRevealVideoMode)
            {
                Title = LocalizationService.T("QuizEngine – Auflösungs-Audio zuschneiden", "QuizEngine – Trim Reveal Audio");
                MediaTypeBadgeText.Text = LocalizationService.T("🎵 AUFLÖSUNGS-AUDIO", "🎵 REVEAL AUDIO");
                MediaTypeBadge.BorderBrush = ColorPaletteHelper.FreezeBrush(Color.FromRgb(236, 72, 153));
                MediaTypeBadgeText.Foreground = ColorPaletteHelper.FreezeBrush(Color.FromRgb(251, 207, 232));
                VideoPreviewContainer.Visibility = Visibility.Collapsed;
                Height = 500;
            }
            else if (_isVideo && showQuestionVideoVisual)
            {
                Title = LocalizationService.T("QuizEngine – Frage-Video zuschneiden", "QuizEngine – Trim Question Video");
                MediaTypeBadgeText.Text = LocalizationService.T("🎬 FRAGE-VIDEO (Bild im Stream)", "🎬 QUESTION VIDEO (Visible on Stream)");
                MediaTypeBadge.BorderBrush = ColorPaletteHelper.FreezeBrush(Color.FromRgb(56, 189, 248));
                MediaTypeBadgeText.Foreground = ColorPaletteHelper.FreezeBrush(Color.FromRgb(186, 230, 253));
                VideoPreviewContainer.Visibility = Visibility.Visible;
                ExportWavButton.Visibility = Visibility.Collapsed;
                Height = 720;
            }
            else if (_isVideo)
            {
                Title = LocalizationService.T("QuizEngine – Frage-Audio aus Video zuschneiden", "QuizEngine – Trim Question Audio from Video");
                MediaTypeBadgeText.Text = LocalizationService.T("🎵 FRAGE-AUDIO (nur Ton im Quiz)", "🎵 QUESTION AUDIO (Audio only in Quiz)");
                MediaTypeBadge.BorderBrush = ColorPaletteHelper.FreezeBrush(Color.FromRgb(56, 189, 248));
                MediaTypeBadgeText.Foreground = ColorPaletteHelper.FreezeBrush(Color.FromRgb(186, 230, 253));
                VideoPreviewContainer.Visibility = Visibility.Visible;
                Height = 720;
            }
            else
            {
                Title = LocalizationService.T("QuizEngine – Frage-Audio zuschneiden", "QuizEngine – Trim Question Audio");
                MediaTypeBadgeText.Text = LocalizationService.T("🎵 FRAGE-AUDIO", "🎵 QUESTION AUDIO");
                VideoPreviewContainer.Visibility = Visibility.Collapsed;
                Height = 500;
            }
            PlayPauseButton.Content = LocalizationService.T("▶ Play (Leertaste)", "▶ Play (Space)");

            _videoTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _videoTimer.Tick += OnVideoTimerTick;

            _startSeconds = _initialStartSeconds;
            _endSeconds = _initialEndSeconds > _startSeconds
                ? _initialEndSeconds
                : (_initialDurationFallback > 0 ? _startSeconds + _initialDurationFallback : 0);
            _currentPosition = _startSeconds;

            UpdateLabels();
            Loaded += OnTrimmerLoaded;
        }

        private async void OnTrimmerLoaded(object sender, RoutedEventArgs e)
        {
            var token = _waveformCts.Token;

            // Dauer asynchron ermitteln (blockiert den UI-Thread beim Öffnen großer Videos nicht mehr!)
            double detectedDuration = 0;
            try
            {
                detectedDuration = await Task.Run(() => AudioEngine.TryGetDurationSeconds(_filePath), token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { AppLog.Warn("MediaTrimmer", $"Dauer konnte für '{_filePath}' nicht ermittelt werden.", ex); }

            if (_isClosed || !IsLoaded) return;

            if (detectedDuration > 0 && _totalDuration <= 0)
            {
                _totalDuration = detectedDuration;
                ApplyInitialRange();
            }

            if (_isVideo)
            {
                InitVideoPlayer();
            }
            else
            {
                InitAudioOnlyEngine();
            }

            UpdateLabels();
            UpdateOverlayPositions();

            // Wellenform + Peak-Pegel asynchron analysieren (ohne Race-Condition!)
            try
            {
                var (peaks, rawPeak) = await Task.Run(() => AudioEngine.ExtractWaveformPeaksWithMaxPeak(_filePath, 160, token), token);
                if (_isClosed || !IsLoaded || token.IsCancellationRequested) return;

                _waveformPeaks = peaks;
                _rawMaxPeak = rawPeak;
                WaveformLoadingText.Visibility = Visibility.Collapsed;

                if (_rawMaxPeak > 0.005f)
                {
                    double db = AudioEngine.PeakToDecibels(_rawMaxPeak);
                    PeakDbText.Text = $"Peak: {db:0.0} dB";
                    PeakBadge.Visibility = Visibility.Visible;
                    AutoGainButton.Visibility = Visibility.Visible;
                }

                RebuildWaveformGeometry();
                UpdateOverlayPositions();
            }
            catch (OperationCanceledException)
            {
                // Fenster wurde während Analyse geschlossen
            }
            catch (Exception ex)
            {
                AppLog.Warn("MediaTrimmer", $"Wellenform-Analyse fehlgeschlagen für '{_filePath}'.", ex);
            }
        }

        private void ApplyInitialRange()
        {
            _startSeconds = _initialStartSeconds;
            if (_initialEndSeconds > _startSeconds)
                _endSeconds = _initialEndSeconds;
            else if (_initialDurationFallback > 0)
                _endSeconds = _startSeconds + _initialDurationFallback;
            else
                _endSeconds = _totalDuration;

            ClampRangeToTotal();
            _currentPosition = _startSeconds;
        }

        private void InitAudioOnlyEngine()
        {
            _audioEngine = new AudioEngine { Volume = (float)_volume, OutputDeviceNumber = _outputDeviceNumber };
            _audioEngine.PlaybackStateChanged += OnAudioStateChanged;
            _audioEngine.ProgressUpdated += OnAudioProgressUpdated;
            if (_audioEngine.LoadPaused(_filePath, _startSeconds, overrideDeviceNumber: _outputDeviceNumber))
            {
                if (_audioEngine.TotalDurationSeconds > 0)
                {
                    _totalDuration = _audioEngine.TotalDurationSeconds;
                    ApplyInitialRange();
                }
            }
        }

        private void InitVideoPlayer()
        {
            try
            {
                // Falls ein separates Host-Monitor-Gerät (Kopfhörer) gewählt ist, Video stumm schalten und Ton über NAudio-Monitor leiten!
                if (_outputDeviceNumber >= 0)
                {
                    var monitorAudio = new AudioEngine { Volume = (float)_volume, OutputDeviceNumber = _outputDeviceNumber };
                    if (monitorAudio.LoadPaused(_filePath, _startSeconds, overrideDeviceNumber: _outputDeviceNumber))
                    {
                        _audioEngine = monitorAudio;
                        _useSeparateMonitorAudioForVideo = true;
                        VideoPlayer.IsMuted = true;
                        MediaTypeBadgeText.Text += " · 🎧 Monitor";
                    }
                    else
                    {
                        monitorAudio.Dispose();
                    }
                }

                VideoPlayer.Source = new Uri(_filePath);
                VideoPlayer.Volume = _useSeparateMonitorAudioForVideo ? 0.0 : _volume;
                VideoPlayer.Play();
                VideoPlayer.Pause();
                VideoPlayer.Position = TimeSpan.FromSeconds(_startSeconds);
            }
            catch (Exception ex)
            {
                StudioDialogWindow.Show($"Video konnte nicht geladen werden:\n{ex.Message}", "Video-Fehler", MessageBoxButton.OK, MessageBoxImage.Warning, this);
            }
        }

        private void VideoPlayer_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (VideoPlayer.NaturalDuration.HasTimeSpan)
            {
                double videoDur = VideoPlayer.NaturalDuration.TimeSpan.TotalSeconds;
                if (videoDur > 0)
                {
                    _totalDuration = videoDur;
                    ApplyInitialRange();
                }
            }

            VideoPlayer.Position = TimeSpan.FromSeconds(_startSeconds);
            _currentPosition = _startSeconds;
            UpdateLabels();
            UpdateWaveformColors();
            UpdateOverlayPositions();
        }

        private void VideoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
            StopPlayback(seekToStart: false);
        }

        private void VideoPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            StudioDialogWindow.Show(
                $"Video-Vorschau konnte nicht wiedergegeben werden:\n{e.ErrorException?.Message}",
                "Video-Vorschau",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                this);
        }

        private void ClampRangeToTotal()
        {
            if (_totalDuration <= 0) return;

            _startSeconds = Math.Clamp(_startSeconds, 0, Math.Max(0, _totalDuration - 0.1));
            if (_endSeconds <= _startSeconds || _endSeconds > _totalDuration)
            {
                _endSeconds = _totalDuration;
            }
            _currentPosition = Math.Clamp(_currentPosition, 0, _totalDuration);
        }

        private void OnAudioStateChanged()
        {
            if (_isClosed) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(OnAudioStateChanged);
                return;
            }
            if (_audioEngine == null || _isVideo) return;
            _isPlaying = _audioEngine.IsPlaying;
            PlayPauseButton.Content = _isPlaying
                ? LocalizationService.T("⏸ Pause (Leertaste)", "⏸ Pause (Space)")
                : LocalizationService.T("▶ Play (Leertaste)", "▶ Play (Space)");
        }

        private void OnAudioProgressUpdated(double pos, double dur, float peak, float[]? spectrum)
        {
            if (_isClosed) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(() => OnAudioProgressUpdated(pos, dur, peak, spectrum));
                return;
            }
            if (_isVideo) return;

            if (dur > 0 && Math.Abs(_totalDuration - dur) > 0.1)
            {
                _totalDuration = dur;
                ClampRangeToTotal();
            }

            _currentPosition = pos;
            UpdateLabels();
            UpdateOverlayPositions();
        }

        private void OnVideoTimerTick(object? sender, EventArgs e)
        {
            if (!_isVideo || !_isPlaying) return;

            double pos = VideoPlayer.Position.TotalSeconds;
            _currentPosition = pos;

            if (_isPlayingSelectionOnly && _endSeconds > _startSeconds)
            {
                double remaining = _endSeconds - pos;
                if (remaining <= 0)
                {
                    StopPlayback(seekToStart: true);
                    return;
                }
                else if (remaining < 0.45 && !_useSeparateMonitorAudioForVideo)
                {
                    VideoPlayer.Volume = _volume * Math.Clamp(remaining / 0.45, 0.0, 1.0);
                }
                else if (!_useSeparateMonitorAudioForVideo)
                {
                    VideoPlayer.Volume = _volume;
                }
            }

            UpdateLabels();
            UpdateOverlayPositions();
        }

        private void PlayPause()
        {
            if (_isPlaying)
            {
                PausePlayback();
                return;
            }

            _isPlayingSelectionOnly = false;
            double startPos = (_totalDuration > 0 && _currentPosition >= _totalDuration - 0.08)
                ? _startSeconds
                : _currentPosition;

            if (_isVideo)
            {
                VideoPlayer.Volume = _useSeparateMonitorAudioForVideo ? 0.0 : _volume;
                VideoPlayer.Position = TimeSpan.FromSeconds(startPos);
                VideoPlayer.Play();
                if (_useSeparateMonitorAudioForVideo)
                {
                    _audioEngine?.PlayFrom(startPos, stopAtSeconds: 0);
                }
                _isPlaying = true;
                _videoTimer.Start();
                PlayPauseButton.Content = "⏸ Pause (Leertaste)";
            }
            else
            {
                _audioEngine?.PlayFrom(startPos, stopAtSeconds: 0);
            }
        }

        private void PlaySelectionOnly()
        {
            if (_totalDuration <= 0) return;

            _isPlayingSelectionOnly = true;
            _currentPosition = _startSeconds;

            if (_isVideo)
            {
                VideoPlayer.Volume = _useSeparateMonitorAudioForVideo ? 0.0 : _volume;
                VideoPlayer.Position = TimeSpan.FromSeconds(_startSeconds);
                VideoPlayer.Play();
                if (_useSeparateMonitorAudioForVideo)
                {
                    _audioEngine?.PlayFrom(_startSeconds, stopAtSeconds: _endSeconds);
                }
                _isPlaying = true;
                _videoTimer.Start();
                PlayPauseButton.Content = "⏸ Pause (Leertaste)";
            }
            else
            {
                _audioEngine?.PlayFrom(_startSeconds, stopAtSeconds: _endSeconds);
            }

            UpdateLabels();
            UpdateOverlayPositions();
        }

        private void PausePlayback()
        {
            _isPlaying = false;
            _isPlayingSelectionOnly = false;
            PlayPauseButton.Content = "▶ Play (Leertaste)";

            if (_isVideo)
            {
                _videoTimer.Stop();
                VideoPlayer.Pause();
                VideoPlayer.Volume = _useSeparateMonitorAudioForVideo ? 0.0 : _volume;
                if (_useSeparateMonitorAudioForVideo) _audioEngine?.Pause();
            }
            else
            {
                _audioEngine?.Pause();
            }
        }

        private void StopPlayback(bool seekToStart)
        {
            PausePlayback();
            if (seekToStart)
            {
                SeekTo(_startSeconds, forceImmediate: true);
            }
        }

        private void SeekTo(double seconds, bool forceImmediate = false)
        {
            if (_totalDuration <= 0) return;
            double clamped = Math.Clamp(seconds, 0, _totalDuration);
            _currentPosition = clamped;

            if (_isVideo)
            {
                // Video-Scrubbing während Drag auf ~65ms drosseln für flüssige UI
                var now = DateTime.UtcNow;
                if (forceImmediate || (now - _lastVideoSeekUtc).TotalMilliseconds >= 65)
                {
                    _lastVideoSeekUtc = now;
                    VideoPlayer.Position = TimeSpan.FromSeconds(clamped);
                    if (_useSeparateMonitorAudioForVideo) _audioEngine?.Seek(clamped);
                }
            }
            else
            {
                _audioEngine?.Seek(clamped);
            }

            UpdateLabels();
            UpdateOverlayPositions();
        }

        private void SetStart(double seconds, bool scrubPlayhead)
        {
            if (_totalDuration <= 0) return;
            double maxStart = Math.Max(0, _endSeconds - 0.1);
            _startSeconds = Math.Clamp(seconds, 0, maxStart);

            if (scrubPlayhead)
            {
                SeekTo(_startSeconds);
            }

            UpdateLabels();
            UpdateWaveformColors();
            UpdateOverlayPositions();
        }

        private void SetEnd(double seconds, bool scrubPlayhead)
        {
            if (_totalDuration <= 0) return;
            double minEnd = Math.Min(_totalDuration, _startSeconds + 0.1);
            _endSeconds = Math.Clamp(seconds, minEnd, _totalDuration);

            if (scrubPlayhead)
            {
                SeekTo(_endSeconds);
            }

            UpdateLabels();
            UpdateWaveformColors();
            UpdateOverlayPositions();
        }

        private void UpdateLabels()
        {
            TotalDurationText.Text = LocalizationService.T($"Gesamtlänge: {FormatTime(_totalDuration)}", $"Total length: {FormatTime(_totalDuration)}");
            StartSummaryText.Text = $"IN: {FormatTime(_startSeconds)}";
            EndSummaryText.Text = $"OUT: {FormatTime(_endSeconds)}";
            double clipLen = Math.Max(0, _endSeconds - _startSeconds);
            SelectionLengthText.Text = LocalizationService.T($"Ausschnitt: {clipLen:0.0} s", $"Selection: {clipLen:0.0} s");
            CurrentPositionText.Text = $"Playhead: {FormatTime(_currentPosition)}";
            VideoTimecodeOverlay.Text = $"{FormatTime(_currentPosition)} / {FormatTime(_totalDuration)}";

            if (!StartTimeInput.IsKeyboardFocused)
                StartTimeInput.Text = FormatTime(_startSeconds);
            if (!EndTimeInput.IsKeyboardFocused)
                EndTimeInput.Text = FormatTime(_endSeconds);
        }

        private void TimelineSurface_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RebuildWaveformGeometry();
            UpdateOverlayPositions();
        }

        // Legt die 160 Wellenform-Balken NUR bei Peak-Load / Resize an (keine Neu-Allokation beim Draggen!)
        private void RebuildWaveformGeometry()
        {
            double width = TimelineSurface.ActualWidth;
            double height = TimelineSurface.ActualHeight;
            if (width <= 10 || height <= 10) return;

            int count = _waveformPeaks.Length;
            if (count == 0) return;

            _activeBarBrush ??= (Brush)FindResource("VisualizerBarGradient");
            _dimBarBrush ??= ColorPaletteHelper.FreezeBrush(Color.FromRgb(42, 56, 84));

            if (_waveformBars.Count != count)
            {
                WaveformCanvas.Children.Clear();
                _waveformBars.Clear();
                for (int i = 0; i < count; i++)
                {
                    var rect = new Rectangle();
                    _waveformBars.Add(rect);
                    WaveformCanvas.Children.Add(rect);
                }
            }

            double step = width / count;
            double barWidth = Math.Max(2.0, step - 2.0);
            double maxBarHeight = Math.Max(16.0, height - 28.0);
            double centerY = height / 2.0;

            for (int i = 0; i < count; i++)
            {
                double barHeight = Math.Max(4.0, _waveformPeaks[i] * maxBarHeight);
                var rect = _waveformBars[i];
                rect.Width = barWidth;
                rect.Height = barHeight;
                rect.RadiusX = barWidth / 2.0;
                rect.RadiusY = barWidth / 2.0;
                Canvas.SetLeft(rect, i * step + (step - barWidth) / 2.0);
                Canvas.SetTop(rect, centerY - barHeight / 2.0);
            }

            UpdateWaveformColors();
        }

        // In-Place-Färbung beim Ziehen von IN/OUT (0 Allokationen!)
        private void UpdateWaveformColors()
        {
            int count = _waveformBars.Count;
            if (count == 0) return;

            _activeBarBrush ??= (Brush)FindResource("VisualizerBarGradient");
            _dimBarBrush ??= ColorPaletteHelper.FreezeBrush(Color.FromRgb(42, 56, 84));

            double startRatio = _totalDuration > 0 ? _startSeconds / _totalDuration : 0;
            double endRatio = _totalDuration > 0 ? _endSeconds / _totalDuration : 1;

            for (int i = 0; i < count; i++)
            {
                double ratio = (i + 0.5) / count;
                bool inSelection = ratio >= startRatio && ratio <= endRatio;
                var rect = _waveformBars[i];
                Brush targetBrush = inSelection ? _activeBarBrush : _dimBarBrush;
                double targetOpacity = inSelection ? 0.95 : 0.55;
                if (!ReferenceEquals(rect.Fill, targetBrush)) rect.Fill = targetBrush;
                if (Math.Abs(rect.Opacity - targetOpacity) > 0.01) rect.Opacity = targetOpacity;
            }
        }

        private void UpdateOverlayPositions()
        {
            double width = TimelineSurface.ActualWidth;
            double height = TimelineSurface.ActualHeight;
            if (width <= 10 || height <= 10) return;

            double startX = TimeToX(_startSeconds, width);
            double endX = TimeToX(_endSeconds, width);
            double playX = TimeToX(_currentPosition, width);

            LeftDimMask.Width = Math.Max(0, startX);
            LeftDimMask.Height = height;

            Canvas.SetLeft(RightDimMask, endX);
            RightDimMask.Width = Math.Max(0, width - endX);
            RightDimMask.Height = height;

            Canvas.SetLeft(SelectionFrame, startX);
            Canvas.SetTop(SelectionFrame, 0);
            SelectionFrame.Width = Math.Max(2, endX - startX);
            SelectionFrame.Height = height;

            Canvas.SetLeft(StartMarkerLine, startX - 1.5);
            StartMarkerLine.Height = height;
            Canvas.SetLeft(StartMarkerTab, Math.Min(startX + 1.5, Math.Max(0, width - 34)));

            Canvas.SetLeft(EndMarkerLine, endX - 1.5);
            EndMarkerLine.Height = height;
            Canvas.SetLeft(EndMarkerTab, Math.Max(0, endX - 36));

            Canvas.SetLeft(PlayheadLine, playX - 1);
            PlayheadLine.Height = height;
            Canvas.SetLeft(PlayheadHead, playX - 5);
        }

        private double TimeToX(double seconds, double width)
        {
            if (_totalDuration <= 0) return 0;
            return Math.Clamp(seconds / _totalDuration, 0.0, 1.0) * width;
        }

        private double XToTime(double x, double width)
        {
            if (width <= 0 || _totalDuration <= 0) return 0;
            return Math.Clamp(x / width, 0.0, 1.0) * _totalDuration;
        }

        private void TimelineSurface_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_totalDuration <= 0) return;

            double width = TimelineSurface.ActualWidth;
            double x = e.GetPosition(TimelineSurface).X;
            double startX = TimeToX(_startSeconds, width);
            double endX = TimeToX(_endSeconds, width);

            double distStart = Math.Abs(x - startX);
            double distEnd = Math.Abs(x - endX);

            if (distStart <= 16 && distStart <= distEnd)
            {
                _dragMode = TimelineDragMode.StartHandle;
            }
            else if (distEnd <= 16)
            {
                _dragMode = TimelineDragMode.EndHandle;
            }
            else
            {
                _dragMode = TimelineDragMode.ScrubPlayhead;
                SeekTo(XToTime(x, width), forceImmediate: true);
            }

            TimelineSurface.CaptureMouse();
            e.Handled = true;
        }

        private void TimelineSurface_MouseMove(object sender, MouseEventArgs e)
        {
            double width = TimelineSurface.ActualWidth;
            double x = e.GetPosition(TimelineSurface).X;

            if (_dragMode == TimelineDragMode.None)
            {
                double startX = TimeToX(_startSeconds, width);
                double endX = TimeToX(_endSeconds, width);
                TimelineSurface.Cursor = (Math.Abs(x - startX) <= 16 || Math.Abs(x - endX) <= 16)
                    ? Cursors.SizeWE
                    : Cursors.Hand;
                return;
            }

            double t = XToTime(x, width);
            switch (_dragMode)
            {
                case TimelineDragMode.StartHandle:
                    SetStart(t, scrubPlayhead: true);
                    break;
                case TimelineDragMode.EndHandle:
                    SetEnd(t, scrubPlayhead: true);
                    break;
                case TimelineDragMode.ScrubPlayhead:
                    SeekTo(t);
                    break;
            }
        }

        private void TimelineSurface_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragMode != TimelineDragMode.None)
            {
                _dragMode = TimelineDragMode.None;
                TimelineSurface.ReleaseMouseCapture();
                SeekTo(_currentPosition, forceImmediate: true);
                e.Handled = true;
            }
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e) => PlayPause();
        private void PlaySelectionButton_Click(object sender, RoutedEventArgs e) => PlaySelectionOnly();
        private void StopButton_Click(object sender, RoutedEventArgs e) => StopPlayback(seekToStart: true);
        private void MarkStartHereButton_Click(object sender, RoutedEventArgs e) => SetStart(_currentPosition, scrubPlayhead: false);
        private void MarkEndHereButton_Click(object sender, RoutedEventArgs e) => SetEnd(_currentPosition, scrubPlayhead: false);

        private void AutoGainButton_Click(object sender, RoutedEventArgs e)
        {
            if (_rawMaxPeak <= 0.005f) return;
            float rec = AudioEngine.CalculateRecommendedVolume(_rawMaxPeak);
            VolumeSlider.Value = rec;
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _volume = Math.Clamp(e.NewValue, 0.0, 1.0);
            ResultVolume = (float)_volume;
            if (VolumePercentText != null)
                VolumePercentText.Text = $"{(int)Math.Round(_volume * 100)}%";
            if (_audioEngine != null) _audioEngine.Volume = (float)_volume;
            if (VideoPlayer != null && !_useSeparateMonitorAudioForVideo) VideoPlayer.Volume = _volume;
        }

        private void NudgeStart_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && double.TryParse(fe.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double delta))
            {
                SetStart(_startSeconds + delta, scrubPlayhead: true);
            }
        }

        private void NudgeEnd_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && double.TryParse(fe.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double delta))
            {
                SetEnd(_endSeconds + delta, scrubPlayhead: true);
            }
        }

        private void StartTimeInput_Commit(object sender, RoutedEventArgs e)
        {
            if (TryParseFlexibleTime(StartTimeInput.Text, out double sec))
                SetStart(sec, scrubPlayhead: true);
            else
                UpdateLabels();
        }

        private void StartTimeInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                StartTimeInput_Commit(sender, e);
                Keyboard.ClearFocus();
            }
        }

        private void EndTimeInput_Commit(object sender, RoutedEventArgs e)
        {
            if (TryParseFlexibleTime(EndTimeInput.Text, out double sec))
                SetEnd(sec, scrubPlayhead: true);
            else
                UpdateLabels();
        }

        private void EndTimeInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                EndTimeInput_Commit(sender, e);
                Keyboard.ClearFocus();
            }
        }

        private void ResetFullLengthButton_Click(object sender, RoutedEventArgs e)
        {
            _startSeconds = 0;
            _endSeconds = _totalDuration;
            SeekTo(0, forceImmediate: true);
            UpdateLabels();
            UpdateWaveformColors();
            UpdateOverlayPositions();
        }

        private void ExportWavButton_Click(object sender, RoutedEventArgs e)
        {
            PausePlayback();

            string baseName = System.IO.Path.GetFileNameWithoutExtension(_filePath);
            var dlg = new SaveFileDialog
            {
                Title = "Geschnittenen Audio-Ausschnitt als .wav speichern",
                Filter = "WAV Audio (*.wav)|*.wav",
                FileName = $"{baseName}_clip.wav",
                InitialDirectory = System.IO.Path.GetDirectoryName(_filePath) ?? string.Empty
            };

            if (dlg.ShowDialog() != true) return;

            if (AudioEngine.ExportTrimmedWav(_filePath, dlg.FileName, _startSeconds, _endSeconds, out string err))
            {
                var useExported = StudioDialogWindow.Show(
                    $"Ausschnitt erfolgreich gespeichert:\n{dlg.FileName}\n\nSoll diese Kachel direkt auf die neue geschnittene .wav-Datei umgestellt werden?",
                    "Export erfolgreich",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information,
                    this);

                if (useExported == MessageBoxResult.Yes)
                {
                    ResultFilePath = dlg.FileName;
                    ResultStartSeconds = 0;
                    ResultEndSeconds = 0;
                    ResultVolume = (float)_volume;
                    DialogResult = true;
                    Close();
                }
            }
            else
            {
                StudioDialogWindow.Show($"Export fehlgeschlagen:\n{err}", "Export-Fehler", MessageBoxButton.OK, MessageBoxImage.Error, this);
            }
        }

        private void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            bool isFullLength = _startSeconds < 0.05 && (_totalDuration <= 0 || Math.Abs(_endSeconds - _totalDuration) < 0.1);
            ResultFilePath = _filePath;
            ResultStartSeconds = isFullLength ? 0 : Math.Round(_startSeconds, 2);
            ResultEndSeconds = isFullLength ? 0 : Math.Round(_endSeconds, 2);
            ResultVolume = (float)_volume;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox) return;

            if (e.Key == Key.Space) { PlayPause(); e.Handled = true; }
            else if (e.Key is Key.P or Key.R) { PlaySelectionOnly(); e.Handled = true; }
            else if (e.Key == Key.I) { SetStart(_currentPosition, scrubPlayhead: false); e.Handled = true; }
            else if (e.Key == Key.O) { SetEnd(_currentPosition, scrubPlayhead: false); e.Handled = true; }
            else if (e.Key == Key.Left)
            {
                double step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 0.1 : 1.0;
                SeekTo(_currentPosition - step, forceImmediate: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                double step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 0.1 : 1.0;
                SeekTo(_currentPosition + step, forceImmediate: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosed = true;
            Dispose();
            base.OnClosed(e);
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            try { _waveformCts.Cancel(); } catch { /* already cancelled */ }
            _waveformCts.Dispose();
            _videoTimer.Stop();

            if (_isVideo)
            {
                try
                {
                    VideoPlayer.Stop();
                    VideoPlayer.Close();
                    VideoPlayer.Source = null;
                }
                catch { /* best-effort video shutdown */ }
            }

            if (_audioEngine != null)
            {
                _audioEngine.PlaybackStateChanged -= OnAudioStateChanged;
                _audioEngine.ProgressUpdated -= OnAudioProgressUpdated;
                _audioEngine.Dispose();
                _audioEngine = null;
            }
        }

        private static string FormatTime(double seconds)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return $"{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 100}";
        }

        // Akzeptiert sowohl reine Sekunden ("12.5" / "12,5") als auch "mm:ss" / "mm:ss.f"
        public static bool TryParseFlexibleTime(string input, out double seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(input)) return false;

            string cleaned = input.Trim().Replace(',', '.');
            if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double rawSec))
            {
                seconds = Math.Max(0, rawSec);
                return true;
            }

            var parts = cleaned.Split(':');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mins) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double secs) &&
                mins >= 0 && secs >= 0)
            {
                seconds = Math.Max(0, mins * 60.0 + secs);
                return true;
            }

            return false;
        }
    }
}
