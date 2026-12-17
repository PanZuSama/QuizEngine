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
using QuizEngine.ViewModels;

namespace QuizEngine.Views
{
    public partial class StreamWindow : Window
    {
        private readonly DispatcherTimer _revealVideoTimer;
        private readonly DispatcherTimer _confettiTimer;
        private readonly List<ConfettiPiece> _confetti = new();
        private readonly Random _rng = new();

        private StreamViewModel? _boundVm;
        private double _revealStartSeconds;
        private double _revealEndSeconds;
        private double _revealTotalDuration;
        private double _revealVolume = 0.85;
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
                _revealVolume = _boundVm.RevealVideoVolume;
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

                if (_boundVm.IsRevealPhase && _boundVm.HasRevealVideo)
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
                ScoreDeltaText.Text = positive
                    ? $"{teamName}  +{delta} PKT"
                    : $"{teamName}  {delta} PKT";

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
            {
                Color.FromRgb(250, 204, 21),
                Color.FromRgb(56, 189, 248),
                Color.FromRgb(168, 85, 247),
                Color.FromRgb(244, 63, 94),
                Color.FromRgb(34, 197, 94),
                Color.FromRgb(251, 146, 60)
            };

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
                    RevealVideoPlayer.Source = new Uri(filePath);
                    RevealVideoPlayer.Volume = _revealVolume;
                    RevealVideoPlayer.Play();
                    _isRevealVideoPlaying = true;
                    _revealVideoTimer.Start();
                }
                catch (Exception ex)
                {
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
                    _isRevealVideoPlaying = false;
                    _revealVideoTimer.Stop();
                }
                else
                {
                    RevealVideoPlayer.Volume = _revealVolume;
                    RevealVideoPlayer.Play();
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
                RevealVideoPlayer.Volume = _revealVolume;
                RevealVideoPlayer.Position = TimeSpan.FromSeconds(_revealStartSeconds);
                RevealVideoPlayer.Play();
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
                RevealVideoPlayer.Position = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, max));
            });
        }

        private void OnRevealVideoVolumeChanged(double volume)
        {
            Dispatcher.Invoke(() =>
            {
                _revealVolume = Math.Clamp(volume, 0.0, 1.0);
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
            string msg = e.ErrorException?.Message ?? "Codec wird von Windows MediaElement nicht unterstützt (empfohlen: MP4 H.264/AAC).";
            _boundVm?.ReportRevealVideoError(msg);
        }

        private void OnRevealVideoTick(object? sender, EventArgs e)
        {
            if (!_isRevealVideoPlaying) return;

            double pos = RevealVideoPlayer.Position.TotalSeconds;
            _boundVm?.ReportRevealVideoProgress(pos, _revealTotalDuration);

            if (_revealEndSeconds > _revealStartSeconds)
            {
                double remaining = _revealEndSeconds - pos;
                if (remaining <= 0)
                {
                    RevealVideoPlayer.Pause();
                    _isRevealVideoPlaying = false;
                    _revealVideoTimer.Stop();
                }
                else if (remaining < 0.45)
                {
                    RevealVideoPlayer.Volume = _revealVolume * Math.Clamp(remaining / 0.45, 0.0, 1.0);
                }
                else
                {
                    RevealVideoPlayer.Volume = _revealVolume;
                }
            }
        }

        private void RevealVideoPlayer_MediaEnded(object sender, RoutedEventArgs e)
        {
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
            catch { }
        }

        protected override void OnClosed(EventArgs e)
        {
            StopRevealVideo();
            StopConfetti();
            if (_boundVm != null)
            {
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
    }
}
