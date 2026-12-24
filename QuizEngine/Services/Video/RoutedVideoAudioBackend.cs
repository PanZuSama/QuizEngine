// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace QuizEngine.Services.Video
{
    // B4 / E8: Synchronisiertes Video-Audio-Routing-Backend ohne 60 MB LibVLC-Runtime.
    // Bild läuft stumm über WPF MediaElement, während die Tonspur über NAudio (MediaFoundationReader -> WaveOutEvent)
    // gezielt auf das gewählte Stream-Ausgabegerät (z. B. Virtual Audio Cable / Voicemeeter / Discord) geroutet wird.
    public sealed class RoutedVideoAudioBackend : IVideoPlaybackBackend
    {
        public const string BackendId = "wpf-mediaelement-routed-audio";

        public static VideoBackendCapabilities DefaultCapabilities { get; } = new(
            Id: BackendId,
            DisplayName: "MediaElement + NAudio Routing (Multi-Device)",
            SupportsCustomAudioOutputDevice: true,
            SupportedExtensions: [".mp4", ".mov", ".wmv", ".m4v", ".avi"],
            Notes: "Video-Bild über WPF MediaElement (stumm), Tonspur synchron über NAudio direkt auf das gewählte Stream-Ausgabegerät.");

        private readonly object _sync = new();
        private MediaFoundationReader? _reader;
        private VolumeSampleProvider? _volumeProvider;
        private WaveOutEvent? _output;
        private double _startSeconds;
        private double _endSeconds;
        private double _volume = 0.85;
        private bool _muted;
        private bool _isPlaying;
        private bool _disposed;

        public VideoBackendCapabilities Capabilities => DefaultCapabilities;

        public bool HasLoadedAudioTrack
        {
            get { lock (_sync) return _reader != null && _output != null; }
        }

        public bool IsPlaying
        {
            get { lock (_sync) return _isPlaying; }
        }

        public double PositionSeconds
        {
            get
            {
                lock (_sync)
                    return _reader?.CurrentTime.TotalSeconds ?? 0.0;
            }
        }

        public double DurationSeconds
        {
            get
            {
                lock (_sync)
                    return _reader?.TotalTime.TotalSeconds ?? 0.0;
            }
        }

        public int OutputDeviceNumber { get; private set; } = -1;

        public void Load(string filePath, double startSeconds, double endSeconds, double volume, bool muted, int outputDeviceNumber = -1)
        {
            lock (_sync)
            {
                StopInternal();
                if (_disposed || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;

                _startSeconds = Math.Max(0.0, startSeconds);
                _endSeconds = endSeconds > _startSeconds ? endSeconds : 0.0;
                _volume = Math.Clamp(volume, 0.0, 1.0);
                _muted = muted;
                OutputDeviceNumber = outputDeviceNumber;

                try
                {
                    var reader = new MediaFoundationReader(filePath);
                    if (_startSeconds > 0 && _startSeconds < reader.TotalTime.TotalSeconds)
                    {
                        reader.CurrentTime = TimeSpan.FromSeconds(_startSeconds);
                    }

                    var volProvider = new VolumeSampleProvider(reader.ToSampleProvider())
                    {
                        Volume = _muted ? 0f : (float)_volume
                    };

                    var output = CreateOutputDevice(outputDeviceNumber);
                    output.Init(volProvider);

                    _reader = reader;
                    _volumeProvider = volProvider;
                    _output = output;
                    _isPlaying = false;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RoutedVideoAudioBackend", $"Video-Tonspur konnte nicht via MediaFoundation geroutet werden ('{filePath}'): {ex.Message}");
                    StopInternal();
                }
            }
        }

        public void Play()
        {
            lock (_sync)
            {
                if (_output == null || _reader == null) return;
                try
                {
                    if (_endSeconds > _startSeconds && _reader.CurrentTime.TotalSeconds >= _endSeconds - 0.05)
                    {
                        _reader.CurrentTime = TimeSpan.FromSeconds(_startSeconds);
                    }
                    if (_volumeProvider != null)
                        _volumeProvider.Volume = _muted ? 0f : (float)_volume;
                    _output.Play();
                    _isPlaying = true;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RoutedVideoAudioBackend", $"Play fehlgeschlagen: {ex.Message}");
                }
            }
        }

        public void Pause()
        {
            lock (_sync)
            {
                if (_output == null) return;
                try
                {
                    _output.Pause();
                    _isPlaying = false;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RoutedVideoAudioBackend", $"Pause fehlgeschlagen: {ex.Message}");
                }
            }
        }

        public void Stop()
        {
            lock (_sync) StopInternal();
        }

        public void Seek(double seconds)
        {
            lock (_sync)
            {
                if (_reader == null) return;
                try
                {
                    double max = Math.Max(0.0, _reader.TotalTime.TotalSeconds - 0.05);
                    _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(seconds, 0.0, max));
                }
                catch (Exception ex)
                {
                    AppLog.Warn("RoutedVideoAudioBackend", $"Seek fehlgeschlagen: {ex.Message}");
                }
            }
        }

        public void SetVolume(double volume)
        {
            lock (_sync)
            {
                _volume = Math.Clamp(volume, 0.0, 1.0);
                if (_volumeProvider != null)
                    _volumeProvider.Volume = _muted ? 0f : (float)_volume;
            }
        }

        public void SetMuted(bool muted)
        {
            lock (_sync)
            {
                _muted = muted;
                if (_volumeProvider != null)
                    _volumeProvider.Volume = _muted ? 0f : (float)_volume;
            }
        }

        public void SyncToVideoPosition(double videoPositionSeconds, double driftThresholdSeconds = 0.28)
        {
            lock (_sync)
            {
                if (!_isPlaying || _reader == null) return;
                double audioPos = _reader.CurrentTime.TotalSeconds;
                if (Math.Abs(audioPos - videoPositionSeconds) > driftThresholdSeconds)
                {
                    double max = Math.Max(0.0, _reader.TotalTime.TotalSeconds - 0.05);
                    try
                    {
                        _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(videoPositionSeconds, 0.0, max));
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("RoutedVideoAudioBackend", $"Drift-Korrektur fehlgeschlagen: {ex.Message}");
                    }
                }
            }
        }

        private static WaveOutEvent CreateOutputDevice(int deviceNumber)
        {
            try
            {
                if (deviceNumber >= 0 && deviceNumber < WaveOut.DeviceCount)
                    return new WaveOutEvent { DeviceNumber = deviceNumber };
            }
            catch (Exception ex)
            {
                AppLog.Warn("RoutedVideoAudioBackend", $"Ausgabegerät #{deviceNumber} nicht verfügbar – nutze Standardgerät.", ex);
            }
            return new WaveOutEvent { DeviceNumber = -1 };
        }

        private void StopInternal()
        {
            _isPlaying = false;
            try { _output?.Stop(); } catch (Exception ex) { AppLog.Warn("RoutedVideoAudioBackend", $"Output Stop: {ex.Message}"); }
            try { _output?.Dispose(); } catch (Exception ex) { AppLog.Warn("RoutedVideoAudioBackend", $"Output Dispose: {ex.Message}"); }
            try { _reader?.Dispose(); } catch (Exception ex) { AppLog.Warn("RoutedVideoAudioBackend", $"Reader Dispose: {ex.Message}"); }
            _output = null;
            _reader = null;
            _volumeProvider = null;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                StopInternal();
            }
        }
    }
}
