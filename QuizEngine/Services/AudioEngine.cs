// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace QuizEngine.Services
{
    public sealed class AudioOutputDeviceInfo
    {
        public int DeviceNumber { get; init; }
        public string Name { get; init; } = string.Empty;
        public override string ToString() => Name;
    }

    public class AudioEngine : IDisposable
    {
        public const int SpectrumBandCount = 28;

        private WaveOutEvent? _outputDevice;
        private AudioFileReader? _audioReader;
        private SoundcheckSampleProvider? _soundcheckProvider;
        private FftMeteringSampleProvider? _meterProvider;
        private readonly DispatcherTimer _timer;

        private string _currentFilePath = string.Empty;
        private double _cueStartSeconds;
        private double _cueDurationSeconds;
        private float _masterVolume = 0.85f;
        private int _outputDeviceNumber = -1;
        private int _activeDeviceNumber = -1; // Merkt sich das tatsächliche Gerät (Stream vs. Host-Monitor) für Replay/Toggle!
        private bool _isPlaying;
        private bool _isAudioTestRunning;
        private bool _isDisposed;

        public event Action? PlaybackStateChanged;
        public event Action? PlaybackCompleted;
        public event Action<double, double, float, float[]?>? ProgressUpdated; // Position, Duration, PeakLevel, FftBands

        public static List<AudioOutputDeviceInfo> GetOutputDevices()
        {
            var list = new List<AudioOutputDeviceInfo>
            {
                new() { DeviceNumber = -1, Name = LocalizationService.T("System-Standard (Standardgerät)", "System Default (Default Device)") }
            };

            try
            {
                for (int i = 0; i < WaveOut.DeviceCount; i++)
                {
                    var caps = WaveOut.GetCapabilities(i);
                    list.Add(new AudioOutputDeviceInfo
                    {
                        DeviceNumber = i,
                        Name = caps.ProductName
                    });
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", "Ausgabegeräte konnten nicht vollständig abgefragt werden.", ex);
            }

            return list;
        }

        public int OutputDeviceNumber
        {
            get => _outputDeviceNumber;
            set => _outputDeviceNumber = value;
        }

        public int ActiveDeviceNumber => _activeDeviceNumber;

        public bool IsAudioTestRunning
        {
            get => _isAudioTestRunning;
            private set
            {
                if (_isAudioTestRunning != value)
                {
                    _isAudioTestRunning = value;
                    PlaybackStateChanged?.Invoke();
                }
            }
        }

        public bool IsPlaying
        {
            get => _isPlaying;
            private set
            {
                if (_isPlaying != value)
                {
                    _isPlaying = value;
                    PlaybackStateChanged?.Invoke();
                }
            }
        }

        public float Volume
        {
            get => _masterVolume;
            set
            {
                _masterVolume = Math.Clamp(value, 0f, 1f);
                if (_audioReader != null)
                {
                    _audioReader.Volume = _masterVolume;
                }
            }
        }

        public double CurrentPositionSeconds => _audioReader?.CurrentTime.TotalSeconds ?? 0;
        public double TotalDurationSeconds => _audioReader?.TotalTime.TotalSeconds ?? 0;

        public AudioEngine()
        {
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(36)
            };
            _timer.Tick += OnTimerTick;
        }

        public bool LoadAndPlay(string filePath, double cueStartSeconds = 0, double cueDurationSeconds = 0, int? overrideDeviceNumber = null)
        {
            return LoadInternal(filePath, cueStartSeconds, cueDurationSeconds, autoPlay: true, overrideDeviceNumber);
        }

        public bool LoadPaused(string filePath, double startSeconds = 0, double cueDurationSeconds = 0, int? overrideDeviceNumber = null)
        {
            return LoadInternal(filePath, startSeconds, cueDurationSeconds, autoPlay: false, overrideDeviceNumber);
        }

        // Startet einen angenehmen, musikalischen Studio-Soundcheck-Loop (ohne externe Datei) für den Stream-Audiotest
        public bool StartAudioTest(int? overrideDeviceNumber = null)
        {
            StopAndDisposeAudio();
            try
            {
                _activeDeviceNumber = overrideDeviceNumber ?? _outputDeviceNumber;
                _soundcheckProvider = new SoundcheckSampleProvider(() => _masterVolume);
                _meterProvider = new FftMeteringSampleProvider(_soundcheckProvider, SpectrumBandCount);
                _meterProvider.TriggerFadeIn();
                _outputDevice = CreateOutputDevice(_activeDeviceNumber);
                _outputDevice.PlaybackStopped += OnPlaybackStopped;
                _outputDevice.Init(_meterProvider);
                _outputDevice.Play();

                IsAudioTestRunning = true;
                IsPlaying = true;
                _timer.Start();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", "Studio-Soundcheck konnte nicht gestartet werden.", ex);
                StopAndDisposeAudio();
                return false;
            }
        }

        public void SetCueWindow(double startSeconds, double durationSeconds)
        {
            _cueStartSeconds = Math.Max(0, startSeconds);
            _cueDurationSeconds = Math.Max(0, durationSeconds);
            if (_audioReader != null)
            {
                _audioReader.Volume = _masterVolume;
            }
        }

        public void PlayFrom(double positionSeconds, double stopAtSeconds = 0)
        {
            if (_audioReader == null || _outputDevice == null)
            {
                if (!string.IsNullOrWhiteSpace(_currentFilePath))
                {
                    double dur = stopAtSeconds > positionSeconds ? stopAtSeconds - positionSeconds : 0;
                    LoadAndPlay(_currentFilePath, positionSeconds, dur, _activeDeviceNumber);
                }
                return;
            }

            double clamped = Math.Clamp(positionSeconds, 0, Math.Max(0, TotalDurationSeconds - 0.02));
            _cueStartSeconds = clamped;
            _cueDurationSeconds = stopAtSeconds > clamped ? (stopAtSeconds - clamped) : 0;
            _audioReader.Volume = _masterVolume;
            _audioReader.CurrentTime = TimeSpan.FromSeconds(clamped);
            _meterProvider?.TriggerFadeIn();

            _outputDevice.Play();
            IsPlaying = true;
            _timer.Start();
            ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, _meterProvider?.PeakLevel ?? 0f, _meterProvider?.GetSpectrumBands());
        }

        private static WaveOutEvent CreateOutputDevice(int deviceNumber)
        {
            try
            {
                if (deviceNumber >= 0 && deviceNumber < WaveOut.DeviceCount)
                {
                    return new WaveOutEvent { DeviceNumber = deviceNumber };
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", $"Ausgabegerät #{deviceNumber} nicht verfügbar – nutze Systemstandard.", ex);
            }
            return new WaveOutEvent { DeviceNumber = -1 };
        }

        private bool LoadInternal(string filePath, double cueStartSeconds, double cueDurationSeconds, bool autoPlay, int? overrideDeviceNumber)
        {
            StopAndDisposeAudio();

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                ProgressUpdated?.Invoke(0, 0, 0f, null);
                return false;
            }

            try
            {
                _currentFilePath = filePath;
                _cueStartSeconds = Math.Max(0, cueStartSeconds);
                _cueDurationSeconds = Math.Max(0, cueDurationSeconds);
                _activeDeviceNumber = overrideDeviceNumber ?? _outputDeviceNumber;

                _audioReader = new AudioFileReader(filePath)
                {
                    Volume = _masterVolume
                };

                if (_cueStartSeconds > 0 && _cueStartSeconds < _audioReader.TotalTime.TotalSeconds)
                {
                    _audioReader.CurrentTime = TimeSpan.FromSeconds(_cueStartSeconds);
                }

                _meterProvider = new FftMeteringSampleProvider(_audioReader, SpectrumBandCount);
                _meterProvider.TriggerFadeIn();
                _outputDevice = CreateOutputDevice(_activeDeviceNumber);
                _outputDevice.PlaybackStopped += OnPlaybackStopped;
                _outputDevice.Init(_meterProvider);

                if (autoPlay)
                {
                    _outputDevice.Play();
                    IsPlaying = true;
                    _timer.Start();
                }
                else
                {
                    IsPlaying = false;
                    ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, 0f, null);
                }

                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", $"Audio-Datei konnte nicht geladen werden: '{Path.GetFileName(filePath)}'.", ex);
                StopAndDisposeAudio();
                return false;
            }
        }

        public void TogglePlayPause()
        {
            if (_outputDevice == null || _audioReader == null)
            {
                if (!string.IsNullOrWhiteSpace(_currentFilePath))
                {
                    LoadAndPlay(_currentFilePath, _cueStartSeconds, _cueDurationSeconds, _activeDeviceNumber);
                }
                return;
            }

            if (_outputDevice.PlaybackState == PlaybackState.Playing)
            {
                _outputDevice.Pause();
                IsPlaying = false;
                _timer.Stop();
                ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, 0f, null);
            }
            else
            {
                if (_audioReader.TotalTime.TotalSeconds > 0 &&
                    _audioReader.CurrentTime.TotalSeconds >= _audioReader.TotalTime.TotalSeconds - 0.05)
                {
                    _audioReader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(_cueStartSeconds, 0, Math.Max(0, _audioReader.TotalTime.TotalSeconds - 0.02)));
                }
                _audioReader.Volume = _masterVolume;
                _meterProvider?.TriggerFadeIn();
                _outputDevice.Play();
                IsPlaying = true;
                _timer.Start();
            }
        }

        public void Pause()
        {
            if (_outputDevice != null && _outputDevice.PlaybackState == PlaybackState.Playing)
            {
                _outputDevice.Pause();
                IsPlaying = false;
                _timer.Stop();
                ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, 0f, null);
            }
        }

        public void Replay()
        {
            if (!string.IsNullOrWhiteSpace(_currentFilePath))
            {
                LoadAndPlay(_currentFilePath, _cueStartSeconds, _cueDurationSeconds, _activeDeviceNumber);
            }
        }

        public void Seek(double seconds)
        {
            if (_audioReader == null) return;
            double clamped = Math.Clamp(seconds, 0, Math.Max(0, TotalDurationSeconds - 0.02));
            _audioReader.CurrentTime = TimeSpan.FromSeconds(clamped);
            _audioReader.Volume = _masterVolume;
            _meterProvider?.TriggerFadeIn();
            ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, IsPlaying ? (_meterProvider?.PeakLevel ?? 0f) : 0f, IsPlaying ? _meterProvider?.GetSpectrumBands() : null);
        }

        public void Stop()
        {
            StopAndDisposeAudio();
            ProgressUpdated?.Invoke(0, 0, 0f, null);
        }

        public static double TryGetDurationSeconds(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return 0;
            try
            {
                using var reader = new AudioFileReader(filePath);
                return reader.TotalTime.TotalSeconds;
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", $"Dauer konnte nicht ermittelt werden: '{Path.GetFileName(filePath)}'.", ex);
                return 0;
            }
        }

        public static bool CanDecodeAudio(string filePath, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                error = "Datei wurde nicht gefunden.";
                return false;
            }
            try
            {
                using var reader = new AudioFileReader(filePath);
                if (reader.TotalTime.TotalSeconds <= 0)
                {
                    error = "Datei enthält keine abspielbare Tonspur.";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = $"Format wird von Windows/NAudio nicht unterstützt ({ex.Message}). Empfohlen: MP3, WAV, M4A, MP4.";
                return false;
            }
        }

        public static float[] ExtractWaveformPeaks(string filePath, int barCount, CancellationToken ct)
        {
            return ExtractWaveformPeaksWithMaxPeak(filePath, barCount, ct).Peaks;
        }

        // Extrahiert normalisierte Wellenform-Balken UND den echten Roh-Spitzenpegel (für Auto-Gain / Pegel-Abgleich)
        public static (float[] Peaks, float RawMaxPeak) ExtractWaveformPeaksWithMaxPeak(string filePath, int barCount, CancellationToken ct)
        {
            barCount = Math.Clamp(barCount, 24, 300);
            var peaks = new float[barCount];
            float rawMaxPeak = 0f;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return (peaks, 0f);

            try
            {
                using var reader = new AudioFileReader(filePath);
                long totalSamples = reader.Length / sizeof(float);
                if (totalSamples <= 0) return (peaks, 0f);

                long samplesPerBar = Math.Max(1, totalSamples / barCount);
                float[] buffer = new float[16384];
                long globalSampleIndex = 0;

                int read;
                while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (ct.IsCancellationRequested) break;

                    int step = totalSamples > 6_000_000 ? 8 : (totalSamples > 2_000_000 ? 4 : 2);
                    for (int i = 0; i < read; i += step)
                    {
                        int bucket = (int)Math.Min(barCount - 1, (globalSampleIndex + i) / samplesPerBar);
                        float abs = Math.Abs(buffer[i]);
                        if (abs > peaks[bucket]) peaks[bucket] = abs;
                        if (abs > rawMaxPeak) rawMaxPeak = abs;
                    }
                    globalSampleIndex += read;
                }

                float norm = Math.Max(0.001f, rawMaxPeak);
                for (int i = 0; i < barCount; i++)
                {
                    peaks[i] = Math.Clamp(peaks[i] / norm, 0.04f, 1.0f);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("AudioEngine", $"Wellenform konnte nicht gelesen werden: '{Path.GetFileName(filePath)}'.", ex);
                for (int i = 0; i < barCount; i++) peaks[i] = 0.25f;
            }

            return (peaks, rawMaxPeak);
        }

        // Berechnet eine angenehme Ziel-Lautstärke (0..1) für gleichmäßigen Stream-Pegel
        public static float CalculateRecommendedVolume(float rawMaxPeak, float targetPeak = 0.78f)
        {
            if (rawMaxPeak <= 0.01f) return 0.85f;
            return Math.Clamp(targetPeak / rawMaxPeak, 0.25f, 1.0f);
        }

        public static double PeakToDecibels(float peak)
        {
            if (peak <= 0.0001f) return -80.0;
            return 20.0 * Math.Log10(peak);
        }

        public static bool ExportTrimmedWav(string inputPath, string outputWavPath, double startSeconds, double endSeconds, out string errorMessage)
        {
            errorMessage = string.Empty;
            if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            {
                errorMessage = "Quelldatei wurde nicht gefunden.";
                return false;
            }

            try
            {
                using var reader = new AudioFileReader(inputPath);
                double total = reader.TotalTime.TotalSeconds;
                double start = Math.Clamp(startSeconds, 0, Math.Max(0, total - 0.05));
                double end = endSeconds > start ? Math.Min(endSeconds, total) : total;
                double take = Math.Max(0.05, end - start);

                var trimmed = new OffsetSampleProvider(reader)
                {
                    SkipOver = TimeSpan.FromSeconds(start),
                    Take = TimeSpan.FromSeconds(take)
                };

                WaveFileWriter.CreateWaveFile16(outputWavPath, trimmed);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            if (_outputDevice == null) return;

            if (_soundcheckProvider != null)
            {
                float testPeak = _meterProvider?.PeakLevel ?? 0f;
                ProgressUpdated?.Invoke(_soundcheckProvider.ElapsedLoopSeconds, 8.0, testPeak, _meterProvider?.GetSpectrumBands());
                return;
            }

            if (_audioReader == null) return;

            double pos = CurrentPositionSeconds;
            double dur = TotalDurationSeconds;
            float peak = _meterProvider?.PeakLevel ?? 0f;

            if (_cueDurationSeconds > 0)
            {
                double endCue = _cueStartSeconds + _cueDurationSeconds;
                double remaining = endCue - pos;

                if (remaining <= 0)
                {
                    Pause();
                    Seek(_cueStartSeconds);
                    PlaybackCompleted?.Invoke();
                    return;
                }
                else if (remaining < 0.45)
                {
                    float fadeFactor = (float)Math.Clamp(remaining / 0.45, 0.0, 1.0);
                    _audioReader.Volume = _masterVolume * fadeFactor;
                }
                else
                {
                    _audioReader.Volume = _masterVolume;
                }
            }

            ProgressUpdated?.Invoke(pos, dur, peak, _meterProvider?.GetSpectrumBands());
        }

        // Sauber auf den UI-Thread marshallen (WaveOutEvent feuert PlaybackStopped auf Background-Thread!)
        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (_isDisposed) return;

            void HandleOnUiThread()
            {
                if (_isDisposed) return;
                bool wasActive = IsPlaying && !IsAudioTestRunning;
                _timer.Stop();
                IsAudioTestRunning = false;
                IsPlaying = false;
                ProgressUpdated?.Invoke(CurrentPositionSeconds, TotalDurationSeconds, 0f, null);
                if (wasActive && e.Exception == null)
                {
                    PlaybackCompleted?.Invoke();
                }
            }

            if (_timer.Dispatcher.CheckAccess())
                HandleOnUiThread();
            else
                _timer.Dispatcher.BeginInvoke(HandleOnUiThread);
        }

        private void StopAndDisposeAudio()
        {
            _timer.Stop();
            IsAudioTestRunning = false;
            IsPlaying = false;

            if (_outputDevice != null)
            {
                _outputDevice.PlaybackStopped -= OnPlaybackStopped;
                try { _outputDevice.Stop(); } catch { /* best-effort audio stop */ }
                try { _outputDevice.Dispose(); } catch { /* best-effort audio dispose */ }
                _outputDevice = null;
            }

            if (_audioReader != null)
            {
                try { _audioReader.Dispose(); } catch { /* best-effort reader dispose */ }
                _audioReader = null;
            }

            _soundcheckProvider = null;
            _meterProvider = null;
        }

        public void Dispose()
        {
            _isDisposed = true;
            StopAndDisposeAudio();
            GC.SuppressFinalize(this);
        }

        // Zero-Allocation Echtzeit-FFT (vorberechnete Hann-LUT + wiederverwendete Puffer) + 25ms Mikro-Fade-In
        private sealed class FftMeteringSampleProvider : ISampleProvider
        {
            private const int FftLength = 1024;
            private static readonly int FftM = (int)Math.Log2(FftLength);
            private static readonly float[] HannLut = BuildHannLut();

            private readonly ISampleProvider _source;
            private readonly int _bandCount;
            private readonly Complex[] _fftBuffer = new Complex[FftLength];
            private readonly Complex[] _fftWork = new Complex[FftLength];
            private readonly float[] _bands;
            private readonly float[] _readoutBands;
            private readonly int[] _bandStartBins;
            private readonly int[] _bandEndBins;
            private readonly double[] _bandBoosts;
            private readonly object _bandLock = new();
            private readonly int _fadeInFrames;

            private int _fftPos;
            private volatile int _fadeInFramesRemaining;

            public float PeakLevel { get; private set; }
            public WaveFormat WaveFormat => _source.WaveFormat;

            private static float[] BuildHannLut()
            {
                var lut = new float[FftLength];
                for (int i = 0; i < FftLength; i++)
                {
                    lut[i] = (float)FastFourierTransform.HannWindow(i, FftLength);
                }
                return lut;
            }

            public FftMeteringSampleProvider(ISampleProvider source, int bandCount)
            {
                _source = source;
                _bandCount = bandCount;
                _bands = new float[bandCount];
                _readoutBands = new float[bandCount];
                _bandStartBins = new int[bandCount];
                _bandEndBins = new int[bandCount];
                _bandBoosts = new double[bandCount];
                _fadeInFrames = Math.Max(64, (int)(source.WaveFormat.SampleRate * 0.025)); // 25ms Soft-Attack

                int half = FftLength / 2;
                double minBin = 1.0;
                double maxBin = Math.Min(half - 1, 280.0);

                for (int b = 0; b < bandCount; b++)
                {
                    double t0 = (double)b / bandCount;
                    double t1 = (double)(b + 1) / bandCount;
                    int s = Math.Max(1, (int)(minBin * Math.Pow(maxBin / minBin, t0)));
                    int e = Math.Min(half, Math.Max(s + 1, (int)(minBin * Math.Pow(maxBin / minBin, t1))));
                    _bandStartBins[b] = s;
                    _bandEndBins[b] = e;
                    _bandBoosts[b] = 1.0 + (b / (double)bandCount) * 1.45;
                }
            }

            public void TriggerFadeIn() => _fadeInFramesRemaining = _fadeInFrames;

            public float[] GetSpectrumBands()
            {
                lock (_bandLock)
                {
                    Array.Copy(_bands, _readoutBands, _bandCount);
                }
                return _readoutBands;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int read = _source.Read(buffer, offset, count);
                int channels = Math.Max(1, WaveFormat.Channels);
                float max = 0f;
                int fadeRem = _fadeInFramesRemaining;

                for (int i = 0; i < read; i += channels)
                {
                    float fadeGain = 1f;
                    if (fadeRem > 0)
                    {
                        fadeGain = 1f - (float)fadeRem / _fadeInFrames;
                        fadeRem--;
                    }

                    float mono = 0f;
                    for (int ch = 0; ch < channels && i + ch < read; ch++)
                    {
                        int idx = offset + i + ch;
                        float s = buffer[idx] * fadeGain;
                        buffer[idx] = s;
                        float abs = Math.Abs(s);
                        if (abs > max) max = abs;
                        mono += s;
                    }
                    mono /= channels;

                    _fftBuffer[_fftPos].X = mono * HannLut[_fftPos];
                    _fftBuffer[_fftPos].Y = 0;
                    _fftPos++;

                    if (_fftPos >= FftLength)
                    {
                        _fftPos = 0;
                        ComputeBands();
                    }
                }

                _fadeInFramesRemaining = fadeRem;
                PeakLevel = Math.Min(1f, max);
                return read;
            }

            private void ComputeBands()
            {
                Array.Copy(_fftBuffer, _fftWork, FftLength);
                FastFourierTransform.FFT(true, FftM, _fftWork);

                lock (_bandLock)
                {
                    for (int b = 0; b < _bandCount; b++)
                    {
                        int startBin = _bandStartBins[b];
                        int endBin = _bandEndBins[b];

                        double sum = 0;
                        int cnt = 0;
                        for (int k = startBin; k < endBin; k++)
                        {
                            double re = _fftWork[k].X;
                            double im = _fftWork[k].Y;
                            sum += Math.Sqrt(re * re + im * im);
                            cnt++;
                        }

                        double avg = cnt > 0 ? sum / cnt : 0;
                        _bands[b] = (float)Math.Clamp(Math.Log10(1.0 + avg * 24.0 * _bandBoosts[b]) * 1.15, 0.0, 1.0);
                    }
                }
            }
        }

        private sealed class SoundcheckSampleProvider : ISampleProvider
        {
            private const int SampleRate = 44100;
            private const double LoopDurationSeconds = 8.0;
            private static readonly double[][] Chords =
            {
                new[] { 110.00, 261.63, 329.63, 392.00 },
                new[] { 87.31,  261.63, 329.63, 440.00 },
                new[] { 130.81, 261.63, 329.63, 493.88 },
                new[] { 98.00,  293.66, 329.63, 493.88 }
            };
            private static readonly double[] ArpNotes =
            {
                523.25, 659.25, 783.99, 659.25,
                523.25, 659.25, 880.00, 659.25,
                523.25, 659.25, 783.99, 987.77,
                587.33, 659.25, 783.99, 587.33
            };

            private readonly Func<float> _getVolume;
            private long _sampleCounter;

            public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);
            public double ElapsedLoopSeconds => ((double)_sampleCounter / SampleRate) % LoopDurationSeconds;

            public SoundcheckSampleProvider(Func<float> getVolume)
            {
                _getVolume = getVolume;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                float vol = _getVolume();
                int frames = count / 2;

                for (int f = 0; f < frames; f++)
                {
                    double t = (double)_sampleCounter / SampleRate;
                    double loopT = t % LoopDurationSeconds;
                    int barIndex = Math.Clamp((int)(loopT / 2.0), 0, 3);
                    double barT = loopT - barIndex * 2.0;

                    double barEnv = Math.Min(1.0, barT / 0.08) * Math.Min(1.0, (2.0 - barT) / 0.12);
                    var chord = Chords[barIndex];

                    double bass = Math.Sin(2.0 * Math.PI * chord[0] * t) * 0.28;
                    double n1 = Math.Sin(2.0 * Math.PI * chord[1] * t) * 0.16;
                    double n2 = Math.Sin(2.0 * Math.PI * chord[2] * t) * 0.14;
                    double n3 = Math.Sin(2.0 * Math.PI * chord[3] * t) * 0.12;

                    int stepIndex = Math.Clamp((int)(loopT / 0.5), 0, ArpNotes.Length - 1);
                    double stepT = loopT - stepIndex * 0.5;
                    double stepEnv = Math.Min(1.0, stepT / 0.012) * Math.Exp(-stepT * 5.2);
                    double arpFreq = ArpNotes[stepIndex];
                    double arp = (Math.Sin(2.0 * Math.PI * arpFreq * t) * 0.22 +
                                  Math.Sin(2.0 * Math.PI * arpFreq * 2.0 * t) * 0.05) * stepEnv;

                    double pan = 0.5 + 0.35 * Math.Sin(2.0 * Math.PI * loopT / 4.0);
                    double arpL = arp * (1.0 - pan * 0.45);
                    double arpR = arp * (0.55 + pan * 0.45);

                    double padL = (bass + n1 * 0.9 + n2 * 1.1 + n3 * 0.85) * barEnv + arpL;
                    double padR = (bass + n1 * 1.1 + n2 * 0.85 + n3 * 1.0) * barEnv + arpR;

                    buffer[offset + f * 2] = (float)Math.Clamp(padL * 0.85 * vol, -0.95, 0.95);
                    buffer[offset + f * 2 + 1] = (float)Math.Clamp(padR * 0.85 * vol, -0.95, 0.95);
                    _sampleCounter++;
                }

                return frames * 2;
            }
        }
    }
}
