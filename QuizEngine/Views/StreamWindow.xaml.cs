// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using QuizEngine.Helpers;
using QuizEngine.Models;
using QuizEngine.Services;
using QuizEngine.Services.Video;
using QuizEngine.ViewModels;

namespace QuizEngine.Views
{
    public sealed partial class StreamWindow : Window, IDisposable
    {
        private readonly DispatcherTimer _questionVideoTimer;
        private readonly DispatcherTimer _revealVideoTimer;
        private readonly DispatcherTimer _confettiTimer;
        private readonly RoutedVideoAudioBackend _questionAudioRoute = new();
        private readonly RoutedVideoAudioBackend _revealAudioRoute = new();
        private readonly List<ConfettiPiece> _confetti = [];
        private readonly Random _rng = new();

        private StreamViewModel? _boundVm;
        private double _questionStartSeconds;
        private double _questionEndSeconds;
        private double _questionTotalDuration;
        private double _questionVolume = 0.85;
        private bool _questionMuted;
        private bool _questionAudioRouted;
        private bool _isQuestionVideoPlaying;

        private double _revealStartSeconds;
        private double _revealEndSeconds;
        private double _revealTotalDuration;
        private double _revealVolume = 0.85;
        private bool _revealAudioRouted;
        private bool _isRevealVideoPlaying;
        private bool _isBorderlessActive;

        // GPU-komponierte Konfetti-Partikel (TranslateTransform + RotateTransform ohne Layout-Pass!)
        private sealed class ConfettiPiece
        {
            public TranslateTransform Translate { get; init; } = null!;
            public RotateTransform Rotate { get; init; } = null!;
            public double X { get; set; }
            public double Y { get; set; }
            public double Vx { get; set; }
            public double Vy { get; set; }
            public double Spin { get; set; }
            public double SwayPhase { get; set; }
        }

        public StreamWindow()
        {
            InitializeComponent();
            WindowThemeHelper.EnableDarkTitleBar(this);

            _questionVideoTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(50)
            };
            _questionVideoTimer.Tick += OnQuestionVideoTick;

            _revealVideoTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(50)
            };
            _revealVideoTimer.Tick += OnRevealVideoTick;

            _confettiTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _confettiTimer.Tick += OnConfettiTick;

            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_boundVm != null)
            {
                _boundVm.QuestionVideoLoadPausedRequested -= OnQuestionVideoLoadPausedRequested;
                _boundVm.QuestionVideoPlayRequested -= OnQuestionVideoPlay;
                _boundVm.QuestionVideoPauseRequested -= OnQuestionVideoPause;
                _boundVm.QuestionVideoTogglePlayPauseRequested -= OnQuestionVideoTogglePlayPause;
                _boundVm.QuestionVideoReplayRequested -= OnQuestionVideoReplay;
                _boundVm.QuestionVideoStopRequested -= StopQuestionVideo;
                _boundVm.QuestionVideoVolumeChanged -= OnQuestionVideoVolumeChanged;
                _boundVm.QuestionVideoSeekRequested -= OnQuestionVideoSeekRequested;

                _boundVm.RevealVideoRequested -= OnRevealVideoRequested;
                _boundVm.RevealVideoTogglePlayPauseRequested -= OnRevealVideoTogglePlayPause;
                _boundVm.RevealVideoReplayRequested -= OnRevealVideoReplay;
                _boundVm.RevealVideoStopRequested -= StopRevealVideo;
                _boundVm.RevealVideoVolumeChanged -= OnRevealVideoVolumeChanged;
                _boundVm.RevealVideoSeekRequested -= OnRevealVideoSeekRequested;
                _boundVm.PhaseChanged -= OnPhaseChanged;
                _boundVm.ScoreDeltaNotified -= OnScoreDeltaNotified;
                _boundVm.PropertyChanged -= OnVmPropertyChanged;
            }

            _boundVm = DataContext as StreamViewModel;
            if (_boundVm != null)
            {
                _questionVolume = _boundVm.ActiveQuestionVideoVolume;
                _revealVolume = _boundVm.RevealVideoVolume;

                _boundVm.QuestionVideoLoadPausedRequested += OnQuestionVideoLoadPausedRequested;
                _boundVm.QuestionVideoPlayRequested += OnQuestionVideoPlay;
                _boundVm.QuestionVideoPauseRequested += OnQuestionVideoPause;
                _boundVm.QuestionVideoTogglePlayPauseRequested += OnQuestionVideoTogglePlayPause;
                _boundVm.QuestionVideoReplayRequested += OnQuestionVideoReplay;
                _boundVm.QuestionVideoStopRequested += StopQuestionVideo;
                _boundVm.QuestionVideoVolumeChanged += OnQuestionVideoVolumeChanged;
                _boundVm.QuestionVideoSeekRequested += OnQuestionVideoSeekRequested;

                _boundVm.RevealVideoRequested += OnRevealVideoRequested;
                _boundVm.RevealVideoTogglePlayPauseRequested += OnRevealVideoTogglePlayPause;
                _boundVm.RevealVideoReplayRequested += OnRevealVideoReplay;
                _boundVm.RevealVideoStopRequested += StopRevealVideo;
                _boundVm.RevealVideoVolumeChanged += OnRevealVideoVolumeChanged;
                _boundVm.RevealVideoSeekRequested += OnRevealVideoSeekRequested;
                _boundVm.PhaseChanged += OnPhaseChanged;
                _boundVm.ScoreDeltaNotified += OnScoreDeltaNotified;
                _boundVm.PropertyChanged += OnVmPropertyChanged;

                Topmost = _boundVm.IsAlwaysOnTop;
                ApplyBorderlessFullscreen(_boundVm.IsBorderlessFullscreen);

                if (_boundVm.IsFinishedPhase)
                {
                    StartConfetti();
                }

                if (_boundVm.IsQuestionPhase && _boundVm.HasActiveQuestionVideo)
                {
                    OnQuestionVideoLoadPausedRequested(
                        _boundVm.ActiveQuestionVideoFilePath,
                        _boundVm.ActiveQuestionVideoStartSeconds,
                        _boundVm.ActiveQuestionVideoEndSeconds,
                        _boundVm.ActiveQuestionVideoVolume,
                        _boundVm.ActiveQuestionVideoMuted);
                }

                if (_boundVm.IsRevealPhase && _boundVm.HasRevealVideoVisual)
                {
                    OnRevealVideoRequested(
                        _boundVm.RevealVideoFilePath,
                        _boundVm.RevealVideoStartSeconds,
                        _boundVm.RevealVideoEndSeconds);
                }
            }
        }

        private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_boundVm == null) return;
            if (e.PropertyName == nameof(StreamViewModel.IsAlwaysOnTop))
            {
                Dispatcher.Invoke(() => Topmost = _boundVm.IsAlwaysOnTop);
            }
            else if (e.PropertyName == nameof(StreamViewModel.IsBorderlessFullscreen))
            {
                Dispatcher.Invoke(() => ApplyBorderlessFullscreen(_boundVm.IsBorderlessFullscreen));
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F11)
            {
                if (_boundVm != null)
                    _boundVm.IsBorderlessFullscreen = !_boundVm.IsBorderlessFullscreen;
                else
                    ApplyBorderlessFullscreen(!_isBorderlessActive);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _isBorderlessActive)
            {
                if (_boundVm != null)
                    _boundVm.IsBorderlessFullscreen = false;
                else
                    ApplyBorderlessFullscreen(false);
                e.Handled = true;
            }
        }

        private void ApplyBorderlessFullscreen(bool borderless)
        {
            if (_isBorderlessActive == borderless) return;
            _isBorderlessActive = borderless;

            if (borderless)
            {
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
            }
        }

        // ===== ANIMIERTES ±PUNKTE DELTA-POPUP =====
        private void OnScoreDeltaNotified(string teamName, int delta)
        {
            Dispatcher.BeginInvoke(() =>
            {
                bool positive = delta > 0;
                string ptsUnit = LocalizationService.T("PKT", "PTS");
                ScoreDeltaText.Text = positive
                    ? $"{teamName}  +{delta} {ptsUnit}"
                    : $"{teamName}  {delta} {ptsUnit}";

                ScoreDeltaBanner.Background = positive
                    ? ColorPaletteHelper.FreezeBrush(Color.FromArgb(232, 12, 48, 34))
                    : ColorPaletteHelper.FreezeBrush(Color.FromArgb(232, 58, 16, 28));
                ScoreDeltaBanner.BorderBrush = positive
                    ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(34, 197, 94))
                    : ColorPaletteHelper.FreezeBrush(Color.FromRgb(244, 63, 94));
                ScoreDeltaText.Foreground = positive
                    ? ColorPaletteHelper.FreezeBrush(Color.FromRgb(134, 239, 172))
                    : ColorPaletteHelper.FreezeBrush(Color.FromRgb(253, 164, 175));

                var opacityAnim = new DoubleAnimationUsingKeyFrames();
                opacityAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, TimeSpan.Zero));
                opacityAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, TimeSpan.FromMilliseconds(180), new CubicEase { EasingMode = EasingMode.EaseOut }));
                opacityAnim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, TimeSpan.FromMilliseconds(1150)));
                opacityAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, TimeSpan.FromMilliseconds(1600), new CubicEase { EasingMode = EasingMode.EaseIn }));

                var slideAnim = new DoubleAnimation(22, -16, TimeSpan.FromMilliseconds(1600))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };

                ScoreDeltaBanner.BeginAnimation(OpacityProperty, opacityAnim);
                ScoreDeltaTranslate.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            });
        }

        // ===== SANFTE PHASEN-ÜBERGÄNGE & GPU-FINALE-KONFETTI =====
        private void OnPhaseChanged(GamePhase phase)
        {
            Dispatcher.Invoke(() =>
            {
                FrameworkElement? target = phase switch
                {
                    GamePhase.Setup => PhaseSetupPanel,
                    GamePhase.Board => PhaseBoardPanel,
                    GamePhase.Question => PhaseQuestionPanel,
                    GamePhase.Reveal => PhaseRevealPanel,
                    GamePhase.Finished => PhaseFinishedPanel,
                    _ => null
                };

                ScaleTransform? scale = phase switch
                {
                    GamePhase.Setup => PhaseSetupScale,
                    GamePhase.Board => PhaseBoardScale,
                    GamePhase.Question => PhaseQuestionScale,
                    GamePhase.Reveal => PhaseRevealScale,
                    GamePhase.Finished => PhaseFinishedScale,
                    _ => null
                };

                if (target != null && scale != null)
                {
                    AnimatePhaseEntrance(target, scale);
                }

                if (phase == GamePhase.Finished)
                    StartConfetti();
                else
                    StopConfetti();
            });
        }

        private static void AnimatePhaseEntrance(UIElement element, ScaleTransform scale)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(260);

            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.968, 1.0, dur) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.968, 1.0, dur) { EasingFunction = ease });
        }

        private void StartConfetti()
        {
            StopConfetti();

            Color[] colors =
            [
                Color.FromRgb(250, 204, 21),
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(168, 85, 247),
                Color.FromRgb(244, 63, 94),
                Color.FromRgb(34, 197, 94),
                Color.FromRgb(251, 146, 60)
            ];

            double stageW = 1540.0;
            double stageH = 780.0;

            for (int i = 0; i < 55; i++)
            {
                double startX = _rng.NextDouble() * stageW;
                double startY = -_rng.NextDouble() * stageH;
                var rot = new RotateTransform(_rng.NextDouble() * 360.0);
                var trans = new TranslateTransform(startX, startY);
                var group = new TransformGroup();
                group.Children.Add(rot);
                group.Children.Add(trans);

                var rect = new Rectangle
                {
                    Width = _rng.Next(8, 16),
                    Height = _rng.Next(5, 11),
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = ColorPaletteHelper.FreezeBrush(colors[i % colors.Length]),
                    Opacity = 0.85,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = group
                };

                ConfettiCanvas.Children.Add(rect);

                _confetti.Add(new ConfettiPiece
                {
                    Translate = trans,
                    Rotate = rot,
                    X = startX,
                    Y = startY,
                    Vx = (_rng.NextDouble() - 0.5) * 1.6,
                    Vy = 2.2 + _rng.NextDouble() * 3.4,
                    Spin = (_rng.NextDouble() - 0.5) * 8.0,
                    SwayPhase = _rng.NextDouble() * Math.PI * 2.0
                });
            }

            _confettiTimer.Start();
        }

        private void OnConfettiTick(object? sender, EventArgs e)
        {
            double maxH = ConfettiCanvas.ActualHeight > 50 ? ConfettiCanvas.ActualHeight : 780.0;
            double maxW = ConfettiCanvas.ActualWidth > 50 ? ConfettiCanvas.ActualWidth : 1540.0;

            foreach (var p in _confetti)
            {
                p.SwayPhase += 0.08;
                p.X += p.Vx + Math.Sin(p.SwayPhase) * 0.9;
                p.Y += p.Vy;
                p.Rotate.Angle = (p.Rotate.Angle + p.Spin) % 360.0;

                if (p.Y > maxH + 20)
                {
                    p.Y = -20 - _rng.NextDouble() * 60;
                    p.X = _rng.NextDouble() * maxW;
                }

                p.Translate.X = p.X;
                p.Translate.Y = p.Y;
            }
        }

        private void StopConfetti()
        {
            _confettiTimer.Stop();
            _confetti.Clear();
            ConfettiCanvas.Children.Clear();
        }

        // ===== FRAGE-VIDEO (SICHTBARER VIDEO-CLIP IN DER RATE-PHASE) =====
        private void OnQuestionVideoLoadPausedRequested(string filePath, double startSeconds, double endSeconds, double volume, bool muted)
        {
            Dispatcher.Invoke(() =>
            {
                try
                {
                    StopQuestionVideo();
                    _boundVm?.ClearQuestionVideoError();
                    _questionStartSeconds = Math.Max(0, startSeconds);
                    _questionEndSeconds = endSeconds;
                    _questionTotalDuration = 0;
                    _questionVolume = Math.Clamp(volume, 0.0, 1.0);
                    _questionMuted = muted;
                    _questionAudioRouted = false;

                    if (!muted && _boundVm?.UseRoutedVideoAudio == true)
                    {
                        _questionAudioRoute.Load(filePath, _questionStartSeconds, _questionEndSeconds, _questionVolume, muted: false, _boundVm.StreamAudioOutputDeviceNumber);
                        _questionAudioRouted = _questionAudioRoute.HasLoadedAudioTrack;
                    }

                    QuestionVideoPlayer.Source = new Uri(filePath);
                    bool muteMediaElement = muted || _questionAudioRouted;
                    QuestionVideoPlayer.IsMuted = muteMediaElement;
                    QuestionVideoPlayer.Volume = muteMediaElement ? 0.0 : _questionVolume;
                    QuestionVideoPlayer.Play();
                    QuestionVideoPlayer.Pause();
                    _isQuestionVideoPlaying = false;
                    _boundVm?.ReportQuestionVideoPlayingState(false);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("StreamWindow", $"Frage-Video konnte nicht geladen werden: '{filePath}'.", ex);
                    _boundVm?.ReportQuestionVideoError(ex.Message);
                    StopQuestionVideo();
                }
            });
        }

        private void OnQuestionVideoPlay()
        {
            Dispatcher.Invoke(() =>
            {
                if (QuestionVideoPlayer.Source == null) return;
                if (_questionEndSeconds > _questionStartSeconds &&
                    QuestionVideoPlayer.Position.TotalSeconds >= _questionEndSeconds - 0.05)
                {
                    QuestionVideoPlayer.Position = TimeSpan.FromSeconds(_questionStartSeconds);
                    if (_questionAudioRouted) _questionAudioRoute.Seek(_questionStartSeconds);
                }
                bool muteMediaElement = _questionMuted || _questionAudioRouted;
                QuestionVideoPlayer.IsMuted = muteMediaElement;
                QuestionVideoPlayer.Volume = muteMediaElement ? 0.0 : _questionVolume;
                QuestionVideoPlayer.Play();
                if (_questionAudioRouted)
                {
                    _questionAudioRoute.Seek(QuestionVideoPlayer.Position.TotalSeconds);
                    _questionAudioRoute.SetVolume(_questionVolume);
                    _questionAudioRoute.Play();
                }
                _isQuestionVideoPlaying = true;
                _questionVideoTimer.Start();
                _boundVm?.ReportQuestionVideoPlayingState(true);
            });
        }

        private void OnQuestionVideoPause()
        {
            Dispatcher.Invoke(() =>
            {
                if (QuestionVideoPlayer.Source == null) return;
                QuestionVideoPlayer.Pause();
                if (_questionAudioRouted) _questionAudioRoute.Pause();
                _isQuestionVideoPlaying = false;
                _questionVideoTimer.Stop();
                _boundVm?.ReportQuestionVideoPlayingState(false);
            });
        }

        private void OnQuestionVideoTogglePlayPause()
        {
            if (_isQuestionVideoPlaying)
                OnQuestionVideoPause();
            else
                OnQuestionVideoPlay();
        }

        private void OnQuestionVideoReplay()
        {
            Dispatcher.Invoke(() =>
            {
                if (QuestionVideoPlayer.Source == null) return;
                bool muteMediaElement = _questionMuted || _questionAudioRouted;
                QuestionVideoPlayer.IsMuted = muteMediaElement;
                QuestionVideoPlayer.Volume = muteMediaElement ? 0.0 : _questionVolume;
                QuestionVideoPlayer.Position = TimeSpan.FromSeconds(_questionStartSeconds);
                QuestionVideoPlayer.Play();
                if (_questionAudioRouted)
                {
                    _questionAudioRoute.Seek(_questionStartSeconds);
                    _questionAudioRoute.SetVolume(_questionVolume);
                    _questionAudioRoute.Play();
                }
                _isQuestionVideoPlaying = true;
                _questionVideoTimer.Start();
                _boundVm?.ReportQuestionVideoPlayingState(true);
            });
        }

        private void OnQuestionVideoSeekRequested(double seconds)
        {
            Dispatcher.Invoke(() =>
            {
                if (QuestionVideoPlayer.Source == null) return;
                double max = _questionTotalDuration > 0 ? _questionTotalDuration : Math.Max(seconds, 1);
                double target = Math.Clamp(seconds, 0, max);
                QuestionVideoPlayer.Position = TimeSpan.FromSeconds(target);
                if (_questionAudioRouted) _questionAudioRoute.Seek(target);
                _boundVm?.ReportQuestionVideoProgress(QuestionVideoPlayer.Position.TotalSeconds, _questionTotalDuration);
            });
        }

        private void OnQuestionVideoVolumeChanged(double volume)
        {
            Dispatcher.Invoke(() =>
            {
                _questionVolume = Math.Clamp(volume, 0.0, 1.0);
                if (_questionAudioRouted)
                    _questionAudioRoute.SetVolume(_questionVolume);
                else
                    QuestionVideoPlayer.Volume = _questionMuted ? 0.0 : _questionVolume;
            });
        }

        private void QuestionVideoPlayer_MediaOpened(object sender, RoutedEventArgs e)
        {
            _boundVm?.ClearQuestionVideoError();
            if (QuestionVideoPlayer.NaturalDuration.HasTimeSpan)
            {
                _questionTotalDuration = QuestionVideoPlayer.NaturalDuration.TimeSpan.TotalSeconds;
            }
            if (_questionStartSeconds > 0)
            {
                QuestionVideoPlayer.Position = TimeSpan.FromSeconds(_questionStartSeconds);
            }
            if (!_isQuestionVideoPlaying)
            {
                QuestionVideoPlayer.Pause();
            }
            else
            {
                _questionVideoTimer.Start();
            }
            _boundVm?.ReportQuestionVideoProgress(QuestionVideoPlayer.Position.TotalSeconds, _questionTotalDuration);
        }

        private void QuestionVideoPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            _isQuestionVideoPlaying = false;
            _questionVideoTimer.Stop();
            _boundVm?.ReportQuestionVideoPlayingState(false);
            string msg = e.ErrorException?.Message ?? LocalizationService.T(
                "Codec wird von Windows MediaElement nicht unterstützt (empfohlen: MP4 H.264/AAC).",
                "Codec is not supported by Windows MediaElement (recommended: MP4 H.264/AAC).");
            AppLog.Warn("StreamWindow", $"Frage-Video MediaFailed: {msg}", e.ErrorException);
            _boundVm?.ReportQuestionVideoError(msg);
        }

        private void OnQuestionVideoTick(object? sender, EventArgs e)
        {
            if (!_isQuestionVideoPlaying) return;

            double pos = QuestionVideoPlayer.Position.TotalSeconds;
            _boundVm?.ReportQuestionVideoProgress(pos, _questionTotalDuration);
            if (_questionAudioRouted) _questionAudioRoute.SyncToVideoPosition(pos);

            if (_questionEndSeconds > _questionStartSeconds)
            {
                double remaining = _questionEndSeconds - pos;
                if (remaining <= 0)
                {
                    QuestionVideoPlayer.Pause();
                    if (_questionAudioRouted) _questionAudioRoute.Pause();
                    _isQuestionVideoPlaying = false;
                    _questionVideoTimer.Stop();
                    _boundVm?.ReportQuestionVideoPlayingState(false);
                    _boundVm?.ReportQuestionVideoCompleted();
                }
                else if (!_questionMuted && remaining < 0.45)
                {
                    double faded = _questionVolume * Math.Clamp(remaining / 0.45, 0.0, 1.0);
                    if (_questionAudioRouted) _questionAudioRoute.SetVolume(faded);
                    else QuestionVideoPlayer.Volume = faded;
                }
                else if (!_questionMuted)
                {
                    if (_questionAudioRouted) _questionAudioRoute.SetVolume(_questionVolume);
                    else QuestionVideoPlayer.Volume = _questionVolume;
                }
            }
        }

        private void QuestionVideoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (_questionAudioRouted) _questionAudioRoute.Pause();
            _isQuestionVideoPlaying = false;
            _questionVideoTimer.Stop();
            _boundVm?.ReportQuestionVideoPlayingState(false);
            _boundVm?.ReportQuestionVideoProgress(_questionTotalDuration, _questionTotalDuration);
            _boundVm?.ReportQuestionVideoCompleted();
        }

        private void StopQuestionVideo()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(StopQuestionVideo);
                return;
            }

            _questionVideoTimer.Stop();
            _questionAudioRoute.Stop();
            _questionAudioRouted = false;
            _isQuestionVideoPlaying = false;
            _questionStartSeconds = 0;
            _questionEndSeconds = 0;
            _questionTotalDuration = 0;
            try
            {
                QuestionVideoPlayer.Stop();
                QuestionVideoPlayer.Close();
                QuestionVideoPlayer.Source = null;
            }
            catch (Exception ex) { AppLog.Warn("StreamWindow", $"StopQuestionVideo fehlgeschlagen: {ex.Message}"); }
        }

        // ===== AUFLÖSUNGS-VIDEO (INKL. MEDIAFAILED & FORTSCHRITTS-/SEEK-SYNC) =====
        private void OnRevealVideoRequested(string filePath, double startSeconds, double endSeconds)
        {
            Dispatcher.Invoke(() =>
            {
                try
                {
                    StopRevealVideo();
                    _boundVm?.ClearRevealVideoError();
                    _revealStartSeconds = Math.Max(0, startSeconds);
                    _revealEndSeconds = endSeconds;
                    _revealTotalDuration = 0;
                    _revealAudioRouted = false;

                    if (_boundVm?.UseRoutedVideoAudio == true)
                    {
                        _revealAudioRoute.Load(filePath, _revealStartSeconds, _revealEndSeconds, _revealVolume, muted: false, _boundVm.StreamAudioOutputDeviceNumber);
                        _revealAudioRouted = _revealAudioRoute.HasLoadedAudioTrack;
                    }

                    RevealVideoPlayer.Source = new Uri(filePath);
                    RevealVideoPlayer.IsMuted = _revealAudioRouted;
                    RevealVideoPlayer.Volume = _revealAudioRouted ? 0.0 : _revealVolume;
                    RevealVideoPlayer.Play();
                    if (_revealAudioRouted) _revealAudioRoute.Play();
                    _isRevealVideoPlaying = true;
                    _revealVideoTimer.Start();
                }
                catch (Exception ex)
                {
                    AppLog.Warn("StreamWindow", $"Auflösungs-Video konnte nicht geladen werden: '{filePath}'.", ex);
                    _boundVm?.ReportRevealVideoError(ex.Message);
                    StopRevealVideo();
                }
            });
        }

        private void OnRevealVideoTogglePlayPause()
        {
            Dispatcher.Invoke(() =>
            {
                if (RevealVideoPlayer.Source == null) return;
                if (_isRevealVideoPlaying)
                {
                    RevealVideoPlayer.Pause();
                    if (_revealAudioRouted) _revealAudioRoute.Pause();
                    _isRevealVideoPlaying = false;
                    _revealVideoTimer.Stop();
                }
                else
                {
                    RevealVideoPlayer.IsMuted = _revealAudioRouted;
                    RevealVideoPlayer.Volume = _revealAudioRouted ? 0.0 : _revealVolume;
                    RevealVideoPlayer.Play();
                    if (_revealAudioRouted)
                    {
                        _revealAudioRoute.Seek(RevealVideoPlayer.Position.TotalSeconds);
                        _revealAudioRoute.SetVolume(_revealVolume);
                        _revealAudioRoute.Play();
                    }
                    _isRevealVideoPlaying = true;
                    _revealVideoTimer.Start();
                }
            });
        }

        private void OnRevealVideoReplay()
        {
            Dispatcher.Invoke(() =>
            {
                if (RevealVideoPlayer.Source == null) return;
                RevealVideoPlayer.IsMuted = _revealAudioRouted;
                RevealVideoPlayer.Volume = _revealAudioRouted ? 0.0 : _revealVolume;
                RevealVideoPlayer.Position = TimeSpan.FromSeconds(_revealStartSeconds);
                RevealVideoPlayer.Play();
                if (_revealAudioRouted)
                {
                    _revealAudioRoute.Seek(_revealStartSeconds);
                    _revealAudioRoute.SetVolume(_revealVolume);
                    _revealAudioRoute.Play();
                }
                _isRevealVideoPlaying = true;
                _revealVideoTimer.Start();
            });
        }

        private void OnRevealVideoSeekRequested(double seconds)
        {
            Dispatcher.Invoke(() =>
            {
                if (RevealVideoPlayer.Source == null) return;
                double max = _revealTotalDuration > 0 ? _revealTotalDuration : Math.Max(seconds, 1);
                double target = Math.Clamp(seconds, 0, max);
                RevealVideoPlayer.Position = TimeSpan.FromSeconds(target);
                if (_revealAudioRouted) _revealAudioRoute.Seek(target);
            });
        }

        private void OnRevealVideoVolumeChanged(double volume)
        {
            Dispatcher.Invoke(() =>
            {
                _revealVolume = Math.Clamp(volume, 0.0, 1.0);
                if (_revealAudioRouted)
                    _revealAudioRoute.SetVolume(_revealVolume);
                else
                    RevealVideoPlayer.Volume = _revealVolume;
            });
        }

        private void RevealVideoPlayer_MediaOpened(object sender, RoutedEventArgs e)
        {
            _boundVm?.ClearRevealVideoError();
            if (RevealVideoPlayer.NaturalDuration.HasTimeSpan)
            {
                _revealTotalDuration = RevealVideoPlayer.NaturalDuration.TimeSpan.TotalSeconds;
            }
            if (_revealStartSeconds > 0)
            {
                RevealVideoPlayer.Position = TimeSpan.FromSeconds(_revealStartSeconds);
            }
            if (_isRevealVideoPlaying)
            {
                _revealVideoTimer.Start();
            }
            _boundVm?.ReportRevealVideoProgress(RevealVideoPlayer.Position.TotalSeconds, _revealTotalDuration);
        }

        private void RevealVideoPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            _isRevealVideoPlaying = false;
            _revealVideoTimer.Stop();
            string msg = e.ErrorException?.Message ?? LocalizationService.T(
                "Codec wird von Windows MediaElement nicht unterstützt (empfohlen: MP4 H.264/AAC).",
                "Codec is not supported by Windows MediaElement (recommended: MP4 H.264/AAC).");
            AppLog.Warn("StreamWindow", $"Auflösungs-Video MediaFailed: {msg}", e.ErrorException);
            _boundVm?.ReportRevealVideoError(msg);
        }

        private void OnRevealVideoTick(object? sender, EventArgs e)
        {
            if (!_isRevealVideoPlaying) return;

            double pos = RevealVideoPlayer.Position.TotalSeconds;
            _boundVm?.ReportRevealVideoProgress(pos, _revealTotalDuration);
            if (_revealAudioRouted) _revealAudioRoute.SyncToVideoPosition(pos);

            if (_revealEndSeconds > _revealStartSeconds)
            {
                double remaining = _revealEndSeconds - pos;
                if (remaining <= 0)
                {
                    RevealVideoPlayer.Pause();
                    if (_revealAudioRouted) _revealAudioRoute.Pause();
                    _isRevealVideoPlaying = false;
                    _revealVideoTimer.Stop();
                }
                else if (remaining < 0.45)
                {
                    double faded = _revealVolume * Math.Clamp(remaining / 0.45, 0.0, 1.0);
                    if (_revealAudioRouted) _revealAudioRoute.SetVolume(faded);
                    else RevealVideoPlayer.Volume = faded;
                }
                else
                {
                    if (_revealAudioRouted) _revealAudioRoute.SetVolume(_revealVolume);
                    else RevealVideoPlayer.Volume = _revealVolume;
                }
            }
        }

        private void RevealVideoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (_revealAudioRouted) _revealAudioRoute.Pause();
            _isRevealVideoPlaying = false;
            _revealVideoTimer.Stop();
            _boundVm?.ReportRevealVideoProgress(_revealTotalDuration, _revealTotalDuration);
        }

        private void StopRevealVideo()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(StopRevealVideo);
                return;
            }

            _revealVideoTimer.Stop();
            _revealAudioRoute.Stop();
            _revealAudioRouted = false;
            _isRevealVideoPlaying = false;
            _revealStartSeconds = 0;
            _revealEndSeconds = 0;
            _revealTotalDuration = 0;
            try
            {
                RevealVideoPlayer.Stop();
                RevealVideoPlayer.Close();
                RevealVideoPlayer.Source = null;
            }
            catch (Exception ex) { AppLog.Warn("StreamWindow", $"StopRevealVideo fehlgeschlagen: {ex.Message}"); }
        }

        protected override void OnClosed(EventArgs e)
        {
            StopQuestionVideo();
            StopRevealVideo();
            Dispose();
            StopConfetti();
            if (_boundVm != null)
            {
                _boundVm.QuestionVideoLoadPausedRequested -= OnQuestionVideoLoadPausedRequested;
                _boundVm.QuestionVideoPlayRequested -= OnQuestionVideoPlay;
                _boundVm.QuestionVideoPauseRequested -= OnQuestionVideoPause;
                _boundVm.QuestionVideoTogglePlayPauseRequested -= OnQuestionVideoTogglePlayPause;
                _boundVm.QuestionVideoReplayRequested -= OnQuestionVideoReplay;
                _boundVm.QuestionVideoStopRequested -= StopQuestionVideo;
                _boundVm.QuestionVideoVolumeChanged -= OnQuestionVideoVolumeChanged;
                _boundVm.QuestionVideoSeekRequested -= OnQuestionVideoSeekRequested;

                _boundVm.RevealVideoRequested -= OnRevealVideoRequested;
                _boundVm.RevealVideoTogglePlayPauseRequested -= OnRevealVideoTogglePlayPause;
                _boundVm.RevealVideoReplayRequested -= OnRevealVideoReplay;
                _boundVm.RevealVideoStopRequested -= StopRevealVideo;
                _boundVm.RevealVideoVolumeChanged -= OnRevealVideoVolumeChanged;
                _boundVm.RevealVideoSeekRequested -= OnRevealVideoSeekRequested;
                _boundVm.PhaseChanged -= OnPhaseChanged;
                _boundVm.ScoreDeltaNotified -= OnScoreDeltaNotified;
                _boundVm.PropertyChanged -= OnVmPropertyChanged;
            }
            base.OnClosed(e);
        }

        public void Dispose()
        {
            _questionAudioRoute.Dispose();
            _revealAudioRoute.Dispose();
        }
    }
}
