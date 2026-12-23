// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace QuizEngine.Services
{
    public enum SoundEffectType
    {
        Correct,
        Wrong,
        DiceTick,
        DiceWinner,
        TimerTick,
        TimeUp,
        VictoryFanfare,
        Buzzer,
        StealOpen,
        OptionLockIn
    }

    // Eingebauter polyphoner Studio-SFX-Synthesizer mit dauerhaftem NAudio MixingSampleProvider (knackfrei!)
    public sealed class SoundEffectEngine : IDisposable
    {
        private static readonly WaveFormat MixerFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        private readonly object _lock = new();
        private WaveOutEvent? _outputDevice;
        private MixingSampleProvider? _mixer;
        private int _initializedDeviceNumber = int.MinValue;
        private int _outputDeviceNumber = -1;
        private bool _isDisposed;

        public bool IsEnabled { get; set; } = true;
        public float Volume { get; set; } = 0.65f;

        public int OutputDeviceNumber
        {
            get => _outputDeviceNumber;
            set
            {
                if (_outputDeviceNumber == value) return;
                _outputDeviceNumber = value;
                lock (_lock)
                {
                    DisposeDeviceInternal();
                }
            }
        }

        public void Play(SoundEffectType type)
        {
            if (_isDisposed || !IsEnabled || Volume <= 0.01f) return;

            try
            {
                var provider = CreateEffectProvider(type, Volume);
                lock (_lock)
                {
                    if (_isDisposed) return;
                    EnsureMixerInitializedLocked();
                    _mixer?.AddMixerInput(provider);
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("SoundEffectEngine", $"SFX '{type}' konnte nicht abgespielt werden.", ex);
            }
        }

        internal static ISampleProvider CreateEffectProvider(SoundEffectType type, float volume) => type switch
        {
            SoundEffectType.Correct => new ToneSequenceProvider(volume, new[]
            {
                (523.25, 0.00, 0.14, 0.35), // C5
                (659.25, 0.08, 0.16, 0.35), // E5
                (783.99, 0.16, 0.22, 0.40), // G5
                (1046.50, 0.24, 0.34, 0.38) // C6
            }, useWarmHarmonic: true),

            SoundEffectType.Wrong => new ToneSequenceProvider(volume, new[]
            {
                (233.08, 0.00, 0.22, 0.36), // Bb3
                (196.00, 0.14, 0.36, 0.40)  // G3
            }, useWarmHarmonic: false),

            SoundEffectType.DiceTick => new ToneSequenceProvider(volume, new[]
            {
                (880.00, 0.00, 0.045, 0.24)
            }, useWarmHarmonic: false),

            SoundEffectType.DiceWinner => new ToneSequenceProvider(volume, new[]
            {
                (587.33, 0.00, 0.12, 0.32), // D5
                (739.99, 0.09, 0.14, 0.34), // F#5
                (880.00, 0.18, 0.16, 0.36), // A5
                (1174.66, 0.27, 0.40, 0.40) // D6
            }, useWarmHarmonic: true),

            SoundEffectType.TimerTick => new ToneSequenceProvider(volume, new[]
            {
                (1046.50, 0.00, 0.06, 0.22)
            }, useWarmHarmonic: false),

            SoundEffectType.TimeUp => new ToneSequenceProvider(volume, new[]
            {
                (440.00, 0.00, 0.18, 0.38),
                (349.23, 0.18, 0.42, 0.40)
            }, useWarmHarmonic: false),

            SoundEffectType.VictoryFanfare => new ToneSequenceProvider(volume, new[]
            {
                (523.25, 0.00, 0.15, 0.34),
                (659.25, 0.12, 0.15, 0.34),
                (783.99, 0.24, 0.18, 0.36),
                (1046.50, 0.38, 0.24, 0.38),
                (783.99, 0.56, 0.14, 0.32),
                (1046.50, 0.68, 0.55, 0.42)
            }, useWarmHarmonic: true),

            SoundEffectType.Buzzer => new ToneSequenceProvider(volume, new[]
            {
                (740.00, 0.00, 0.16, 0.40), // F#5 punchy TV buzzer
                (987.77, 0.02, 0.24, 0.44), // B5 bright overtone
                (1480.00, 0.04, 0.18, 0.28) // F#6 crisp attack
            }, useWarmHarmonic: true),

            SoundEffectType.StealOpen => new ToneSequenceProvider(volume, new[]
            {
                (587.33, 0.00, 0.11, 0.32), // D5
                (880.00, 0.09, 0.20, 0.38)  // A5
            }, useWarmHarmonic: true),

            SoundEffectType.OptionLockIn => new ToneSequenceProvider(volume, new[]
            {
                (440.00, 0.00, 0.09, 0.26), // A4
                (554.37, 0.06, 0.16, 0.30)  // C#5 subtle TV lock-in chime
            }, useWarmHarmonic: true),

            _ => new ToneSequenceProvider(volume, new[] { (660.0, 0.0, 0.1, 0.25) }, false)
        };

        private void EnsureMixerInitializedLocked()
        {
            if (_outputDevice != null && _mixer != null && _initializedDeviceNumber == _outputDeviceNumber)
                return;

            DisposeDeviceInternal();

            int targetDev = (_outputDeviceNumber >= 0 && _outputDeviceNumber < WaveOut.DeviceCount)
                ? _outputDeviceNumber
                : -1;

            _mixer = new MixingSampleProvider(MixerFormat) { ReadFully = true };
            _outputDevice = new WaveOutEvent { DeviceNumber = targetDev, DesiredLatency = 85 };
            _outputDevice.Init(_mixer);
            _outputDevice.Play();
            _initializedDeviceNumber = _outputDeviceNumber;
        }

        private void DisposeDeviceInternal()
        {
            if (_outputDevice != null)
            {
                try { _outputDevice.Stop(); } catch { /* best-effort sfx stop */ }
                try { _outputDevice.Dispose(); } catch { /* best-effort sfx dispose */ }
                _outputDevice = null;
            }
            _mixer = null;
            _initializedDeviceNumber = int.MinValue;
        }

        public void Dispose()
        {
            _isDisposed = true;
            lock (_lock)
            {
                DisposeDeviceInternal();
            }
        }

        private sealed class ToneSequenceProvider : ISampleProvider
        {
            private const int SampleRate = 44100;
            private readonly float _volume;
            private readonly (double Freq, double Start, double Dur, double Amp)[] _notes;
            private readonly bool _warmHarmonic;
            private readonly long _totalSamples;
            private long _position;

            public WaveFormat WaveFormat { get; } = MixerFormat;

            public ToneSequenceProvider(float volume, (double Freq, double Start, double Dur, double Amp)[] notes, bool useWarmHarmonic)
            {
                _volume = Math.Clamp(volume, 0f, 1f);
                _notes = notes;
                _warmHarmonic = useWarmHarmonic;
                double maxEnd = 0;
                foreach (var n in notes)
                {
                    if (n.Start + n.Dur > maxEnd) maxEnd = n.Start + n.Dur;
                }
                _totalSamples = (long)((maxEnd + 0.05) * SampleRate);
            }

            public int Read(float[] buffer, int offset, int count)
            {
                int frames = count / 2;
                int writtenFrames = 0;

                for (int f = 0; f < frames; f++)
                {
                    if (_position >= _totalSamples) break;

                    double t = (double)_position / SampleRate;
                    double sample = 0;

                    for (int i = 0; i < _notes.Length; i++)
                    {
                        var n = _notes[i];
                        if (t < n.Start || t > n.Start + n.Dur) continue;

                        double localT = t - n.Start;
                        double attack = Math.Min(1.0, localT / 0.012);
                        double decay = Math.Exp(-localT * (3.2 / Math.Max(0.06, n.Dur)));
                        double env = attack * decay;

                        double wave = Math.Sin(2.0 * Math.PI * n.Freq * localT);
                        if (_warmHarmonic)
                        {
                            wave += 0.25 * Math.Sin(2.0 * Math.PI * n.Freq * 2.0 * localT);
                        }
                        else
                        {
                            wave += 0.18 * Math.Sin(2.0 * Math.PI * n.Freq * 1.5 * localT);
                        }
                        sample += wave * n.Amp * env;
                    }

                    float outVal = (float)Math.Clamp(sample * _volume, -0.92, 0.92);
                    buffer[offset + f * 2] = outVal;
                    buffer[offset + f * 2 + 1] = outVal;
                    _position++;
                    writtenFrames++;
                }

                return writtenFrames * 2;
            }
        }
    }
}
