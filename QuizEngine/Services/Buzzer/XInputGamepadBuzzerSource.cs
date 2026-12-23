// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace QuizEngine.Services.Buzzer
{
    // E3: Eingebaute Windows-XInput-Gamepad-Buzzer-Quelle (Controller 1–4 -> Team 1–4, 0 Zusatz-Abhängigkeiten!)
    public sealed class XInputGamepadBuzzerSource : IBuzzerSource
    {
        private const uint ErrorSuccess = 0;
        // A, B, X, Y, LB, RB, Start, Back -> jeder Action-Button löst Buzzer aus
        private const ushort BuzzButtonMask = 0xF330;

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(uint dwUserIndex, out XInputState pState);

        private readonly Func<int, int?> _mapControllerIndexToTeamId;
        private readonly ushort[] _prevButtons = new ushort[4];
        private CancellationTokenSource? _cts;
        private bool _useLegacyDll;

        public string Name => "Gamepad (XInput)";
        public bool IsActive => _cts != null && !_cts.IsCancellationRequested;
        public int ConnectedControllersCount { get; private set; }

        public event Action<int, string, long>? BuzzTriggered;

        public XInputGamepadBuzzerSource(Func<int, int?>? mapControllerIndexToTeamId = null)
        {
            _mapControllerIndexToTeamId = mapControllerIndexToTeamId ?? (idx => idx + 1);
        }

        public bool Start(out string errorMessage)
        {
            errorMessage = string.Empty;
            if (IsActive) return true;

            if (!ProbeXInputAvailable(out errorMessage))
            {
                return false;
            }

            Array.Clear(_prevButtons);
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => PollLoopAsync(_cts.Token));
            AppLog.Info("XInputBuzzer", "Gamepad-Buzzer-Abfrage gestartet (Controller 1–4).");
            return true;
        }

        public void Stop()
        {
            var cts = _cts;
            _cts = null;
            try { cts?.Cancel(); } catch { /* shutdown */ }
            try { cts?.Dispose(); } catch { /* shutdown */ }
            ConnectedControllersCount = 0;
        }

        private bool ProbeXInputAvailable(out string errorMessage)
        {
            errorMessage = string.Empty;
            try
            {
                _ = XInputGetState14(0, out _);
                _useLegacyDll = false;
                return true;
            }
            catch (DllNotFoundException)
            {
                try
                {
                    _ = XInputGetState910(0, out _);
                    _useLegacyDll = true;
                    return true;
                }
                catch (Exception ex)
                {
                    errorMessage = $"Windows XInput nicht verfügbar: {ex.Message}";
                    return false;
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private async Task PollLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    int connected = 0;
                    for (uint i = 0; i < 4; i++)
                    {
                        uint res = _useLegacyDll
                            ? XInputGetState910(i, out var state)
                            : XInputGetState14(i, out state);

                        if (res == ErrorSuccess)
                        {
                            connected++;
                            ushort current = (ushort)(state.Gamepad.wButtons & BuzzButtonMask);
                            ushort risingEdge = (ushort)(current & ~_prevButtons[i]);
                            _prevButtons[i] = current;

                            if (risingEdge != 0)
                            {
                                long ticks = Stopwatch.GetTimestamp();
                                int? teamId = _mapControllerIndexToTeamId((int)i);
                                if (teamId.HasValue && teamId.Value > 0)
                                {
                                    BuzzTriggered?.Invoke(teamId.Value, $"Controller {i + 1}", ticks);
                                }
                            }
                        }
                        else
                        {
                            _prevButtons[i] = 0;
                        }
                    }

                    ConnectedControllersCount = connected;
                    await Task.Delay(connected > 0 ? 16 : 250, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("XInputBuzzer", "Fehler beim Abfragen der Gamepads.", ex);
                    try { await Task.Delay(500, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                }
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
