// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace QuizEngine.Services.Buzzer
{
    // E3: Serieller Hardware-Buzzer (Arduino / ESP32 / USB-TTL über COM-Port, ohne externe NuGet-Pakete).
    // Unterstützt einfache Textzeilen-Protokolle: "BUZZ:1", "BUZZ:2:Max", "TEAM:3", "B1", "T4" oder einfach "1".."12".
    public sealed class SerialBuzzerSource : IBuzzerSource
    {
        private const uint GenericRead = 0x80000000;
        private const uint OpenExisting = 3;

        private readonly Func<int, int?> _teamIndexToTeamId;
        private readonly object _sync = new();
        private CancellationTokenSource? _cts;
        private Thread? _readerThread;
        private SafeFileHandle? _portHandle;
        private bool _isActive;
        private bool _disposed;

        public string PortName { get; set; } = "COM3";
        public int BaudRate { get; set; } = 9600;

        public string Name => $"Serial ({PortName})";
        public bool IsActive { get { lock (_sync) return _isActive; } }

        public event Action<int, string, long>? BuzzTriggered;

        public SerialBuzzerSource(Func<int, int?> teamIndexToTeamId, string portName = "COM3", int baudRate = 9600)
        {
            _teamIndexToTeamId = teamIndexToTeamId ?? throw new ArgumentNullException(nameof(teamIndexToTeamId));
            PortName = string.IsNullOrWhiteSpace(portName) ? "COM3" : portName.Trim().ToUpperInvariant();
            BaudRate = baudRate > 0 ? baudRate : 9600;
        }

        public static IReadOnlyList<string> GetAvailablePortNames()
        {
            var ports = new List<string>();
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                if (key != null)
                {
                    foreach (string valueName in key.GetValueNames())
                    {
                        if (key.GetValue(valueName) is string com && !string.IsNullOrWhiteSpace(com))
                            ports.Add(com.Trim().ToUpperInvariant());
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("SerialBuzzer", $"COM-Ports konnten nicht aus der Registry gelesen werden: {ex.Message}");
            }

            ports.Sort(StringComparer.OrdinalIgnoreCase);
            return ports;
        }

        // Deterministischer Zeilen-Parser für Arduino / ESP32 / DIY-Buzzer-Sketches
        public static bool TryParseBuzzLine(string? line, out int teamIndexZeroBased, out string playerLabel)
        {
            teamIndexZeroBased = -1;
            playerLabel = string.Empty;
            if (string.IsNullOrWhiteSpace(line)) return false;

            string trimmed = line.Trim();
            if (trimmed.Length > 96) trimmed = trimmed[..96];

            // Format 1: "BUZZ:1" / "BUZZ:2:Max" / "TEAM:3:Lisa" / "BTN:1"
            string[] parts = trimmed.Split([':', ',', ';', '|'], StringSplitOptions.None);
            if (parts.Length >= 2)
            {
                string prefix = parts[0].Trim().ToUpperInvariant();
                if (prefix is "BUZZ" or "TEAM" or "BTN" or "BUTTON" or "P" or "T" or "B")
                {
                    if (int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int teamNum) &&
                        teamNum is >= 1 and <= 12)
                    {
                        teamIndexZeroBased = teamNum - 1;
                        playerLabel = parts.Length >= 3 ? parts[2].Trim() : string.Empty;
                        return true;
                    }
                }
            }

            // Format 2: "B1" / "T2" / "P3"
            if (trimmed.Length is >= 2 and <= 3 &&
                (trimmed[0] is 'B' or 'b' or 'T' or 't' or 'P' or 'p') &&
                int.TryParse(trimmed[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int shortNum) &&
                shortNum is >= 1 and <= 12)
            {
                teamIndexZeroBased = shortNum - 1;
                return true;
            }

            // Format 3: Reine Team-Nummer "1".."12"
            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bareNum) &&
                bareNum is >= 1 and <= 12)
            {
                teamIndexZeroBased = bareNum - 1;
                return true;
            }

            return false;
        }

        // Löst bei gültiger Zeile das BuzzTriggered-Event aus (auch für Headless-Tests & Diagnose direkt aufrufbar)
        public bool ProcessIncomingLine(string? line, long? timestampTicks = null)
        {
            if (!TryParseBuzzLine(line, out int teamIdx, out string playerLabel))
                return false;

            int? teamId = _teamIndexToTeamId(teamIdx);
            if (!teamId.HasValue)
                return false;

            string label = string.IsNullOrWhiteSpace(playerLabel)
                ? $"Serial {PortName} #{teamIdx + 1}"
                : playerLabel;

            BuzzTriggered?.Invoke(teamId.Value, label, timestampTicks ?? Stopwatch.GetTimestamp());
            return true;
        }

        public bool Start(out string errorMessage)
        {
            errorMessage = string.Empty;
            lock (_sync)
            {
                if (_disposed)
                {
                    errorMessage = "Serielle Buzzer-Quelle wurde bereits freigegeben.";
                    return false;
                }
                if (_isActive) return true;

                string port = PortName?.Trim().ToUpperInvariant() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(port) || !port.StartsWith("COM", StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = "Ungültiger COM-Port (z. B. COM3).";
                    return false;
                }

                string devicePath = @"\\.\" + port;
                SafeFileHandle handle = NativeMethods.CreateFileW(
                    devicePath,
                    GenericRead,
                    0,
                    IntPtr.Zero,
                    OpenExisting,
                    0,
                    IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    int win32Err = Marshal.GetLastWin32Error();
                    handle.Dispose();
                    errorMessage = LocalizationService.T(
                        $"COM-Port {port} konnte nicht geöffnet werden (Win32-Fehler {win32Err}). Ist der Arduino/USB-Adapter angeschlossen?",
                        $"Could not open COM port {port} (Win32 error {win32Err}). Is the Arduino/USB adapter connected?");
                    return false;
                }

                try
                {
                    var dcb = new NativeMethods.DCB { DCBlength = (uint)Marshal.SizeOf<NativeMethods.DCB>() };
                    if (NativeMethods.GetCommState(handle, ref dcb))
                    {
                        dcb.BaudRate = (uint)Math.Clamp(BaudRate, 1200, 115200);
                        dcb.ByteSize = 8;
                        dcb.Parity = 0;
                        dcb.StopBits = 0;
                        NativeMethods.SetCommState(handle, ref dcb);
                    }

                    var timeouts = new NativeMethods.COMMTIMEOUTS
                    {
                        ReadIntervalTimeout = 40,
                        ReadTotalTimeoutMultiplier = 0,
                        ReadTotalTimeoutConstant = 120,
                        WriteTotalTimeoutMultiplier = 0,
                        WriteTotalTimeoutConstant = 120
                    };
                    NativeMethods.SetCommTimeouts(handle, ref timeouts);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("SerialBuzzer", $"COM-Port-Konfiguration für {port} mit Standardwerten fortgesetzt: {ex.Message}");
                }

                _portHandle = handle;
                _cts = new CancellationTokenSource();
                _isActive = true;

                var ct = _cts.Token;
                _readerThread = new Thread(() => ReadLoop(handle, ct))
                {
                    IsBackground = true,
                    Name = $"QuizEngine-SerialBuzzer-{port}"
                };
                _readerThread.Start();
                AppLog.Info("SerialBuzzer", $"Serieller Buzzer gestartet auf {port} ({BaudRate} Baud).");
                return true;
            }
        }

        private void ReadLoop(SafeFileHandle handle, CancellationToken ct)
        {
            byte[] buffer = new byte[256];
            var lineBuffer = new StringBuilder(128);

            while (!ct.IsCancellationRequested && !handle.IsInvalid && !handle.IsClosed)
            {
                try
                {
                    if (!NativeMethods.ReadFile(handle, buffer, (uint)buffer.Length, out uint bytesRead, IntPtr.Zero))
                    {
                        Thread.Sleep(80);
                        continue;
                    }

                    if (bytesRead == 0) continue;

                    for (int i = 0; i < bytesRead; i++)
                    {
                        char ch = (char)buffer[i];
                        if (ch is '\r' or '\n')
                        {
                            if (lineBuffer.Length > 0)
                            {
                                string line = lineBuffer.ToString();
                                lineBuffer.Clear();
                                ProcessIncomingLine(line);
                            }
                        }
                        else if (lineBuffer.Length < 128)
                        {
                            lineBuffer.Append(ch);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    AppLog.Warn("SerialBuzzer", $"Lesefehler auf {PortName}: {ex.Message}");
                    Thread.Sleep(150);
                }
            }
        }

        public void Stop()
        {
            lock (_sync)
            {
                if (!_isActive) return;
                _isActive = false;
                try { _cts?.Cancel(); } catch (ObjectDisposedException) { /* shutdown */ }
                try { _portHandle?.Dispose(); } catch (Exception ex) { AppLog.Warn("SerialBuzzer", $"Port-Handle schließen: {ex.Message}"); }
                _portHandle = null;
                try { _cts?.Dispose(); } catch (ObjectDisposedException) { /* shutdown */ }
                _cts = null;
                _readerThread = null;
                AppLog.Info("SerialBuzzer", $"Serieller Buzzer auf {PortName} gestoppt.");
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
            }
            Stop();
        }

        private static class NativeMethods
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct DCB
            {
                public uint DCBlength;
                public uint BaudRate;
                public uint Flags;
                public ushort wReserved;
                public ushort XonLim;
                public ushort XoffLim;
                public byte ByteSize;
                public byte Parity;
                public byte StopBits;
                public sbyte XonChar;
                public sbyte XoffChar;
                public sbyte ErrorChar;
                public sbyte EofChar;
                public sbyte EvtChar;
                public ushort wReserved1;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct COMMTIMEOUTS
            {
                public uint ReadIntervalTimeout;
                public uint ReadTotalTimeoutMultiplier;
                public uint ReadTotalTimeoutConstant;
                public uint WriteTotalTimeoutMultiplier;
                public uint WriteTotalTimeoutConstant;
            }

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeFileHandle CreateFileW(
                string lpFileName,
                uint dwDesiredAccess,
                uint dwShareMode,
                IntPtr lpSecurityAttributes,
                uint dwCreationDisposition,
                uint dwFlagsAndAttributes,
                IntPtr hTemplateFile);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool GetCommState(SafeFileHandle hFile, ref DCB lpDCB);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetCommState(SafeFileHandle hFile, [In] ref DCB lpDCB);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetCommTimeouts(SafeFileHandle hFile, [In] ref COMMTIMEOUTS lpCommTimeouts);

            [DllImport("kernel32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool ReadFile(
                SafeFileHandle hFile,
                [Out] byte[] lpBuffer,
                uint nNumberOfBytesToRead,
                out uint lpNumberOfBytesRead,
                IntPtr lpOverlapped);
        }
    }
}
