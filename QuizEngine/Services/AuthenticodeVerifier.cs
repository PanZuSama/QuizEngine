// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QuizEngine.Services
{
    public enum AuthenticodeStatus
    {
        NotSigned,
        TrustedSigned,
        UntrustedPublisher,
        InvalidOrTampered,
        Error
    }

    public sealed record AuthenticodeVerificationResult(
        AuthenticodeStatus Status,
        string Subject,
        string Thumbprint,
        uint NativeErrorCode,
        string Summary);

    public sealed record AuthenticodePolicyDecision(
        bool IsAllowed,
        string Reason);

    // K4 / S4: Native Windows Authenticode-Signaturprüfung (WinVerifyTrust + Zertifikats-Metadaten + Anti-Downgrade-Policy)
    public static class AuthenticodeVerifier
    {
        private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        private const uint WtdUiNone = 2;
        private const uint WtdRevokeNone = 0;
        private const uint WtdChoiceFile = 1;
        private const uint WtdStateActionVerify = 1;
        private const uint WtdStateActionClose = 2;
        private const uint WtdCacheOnlyUrlRetrieval = 0x00001000;
        private const uint WtdUiContextExecute = 0;

        private const uint TrustENoSignature = 0x800B0100;
        private const uint TrustESubjectFormUnknown = 0x800B0003;
        private const uint TrustESubjectNotTrusted = 0x800B0004;
        private const uint TrustEExplicitDistrust = 0x800B0111;
        private const uint CertEExpired = 0x800B0101;
        private const uint CertEUntrustedRoot = 0x800B0109;
        private const uint CertEChaining = 0x800B010A;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustFileInfo
        {
            public uint CbStruct;
            public IntPtr PcwszFilePath;
            public IntPtr HFile;
            public IntPtr PgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustData
        {
            public uint CbStruct;
            public IntPtr PPolicyCallbackData;
            public IntPtr PSipClientData;
            public uint DwUIChoice;
            public uint FdwRevocationChecks;
            public uint DwUnionChoice;
            public IntPtr PFile;
            public uint DwStateAction;
            public IntPtr HWvtStateData;
            public IntPtr PwszURLReference;
            public uint DwProvFlags;
            public uint DwUIContext;
            public IntPtr PSignatureSettings;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [In] ref Guid pgActionID, ref WinTrustData pWvtData);

        public static AuthenticodeVerificationResult VerifyFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.Error,
                    string.Empty,
                    string.Empty,
                    0,
                    "Datei nicht gefunden.");
            }

            if (!OperatingSystem.IsWindows())
            {
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.NotSigned,
                    string.Empty,
                    string.Empty,
                    0,
                    "Authenticode-Prüfung nur unter Windows verfügbar.");
            }

            IntPtr filePathPtr = IntPtr.Zero;
            IntPtr fileInfoPtr = IntPtr.Zero;
            uint resultCode;

            try
            {
                filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
                var fileInfo = new WinTrustFileInfo
                {
                    CbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                    PcwszFilePath = filePathPtr,
                    HFile = IntPtr.Zero,
                    PgKnownSubject = IntPtr.Zero
                };

                fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                var trustData = new WinTrustData
                {
                    CbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                    PPolicyCallbackData = IntPtr.Zero,
                    PSipClientData = IntPtr.Zero,
                    DwUIChoice = WtdUiNone,
                    FdwRevocationChecks = WtdRevokeNone,
                    DwUnionChoice = WtdChoiceFile,
                    PFile = fileInfoPtr,
                    DwStateAction = WtdStateActionVerify,
                    HWvtStateData = IntPtr.Zero,
                    PwszURLReference = IntPtr.Zero,
                    DwProvFlags = WtdCacheOnlyUrlRetrieval,
                    DwUIContext = WtdUiContextExecute,
                    PSignatureSettings = IntPtr.Zero
                };

                Guid action = WinTrustActionGenericVerifyV2;
                resultCode = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);

                // Zustandshandle immer sauber schließen
                trustData.DwStateAction = WtdStateActionClose;
                _ = WinVerifyTrust(IntPtr.Zero, ref action, ref trustData);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Authenticode", $"WinVerifyTrust fehlgeschlagen für '{filePath}'.", ex);
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.Error,
                    string.Empty,
                    string.Empty,
                    0,
                    ex.Message);
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
                if (filePathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(filePathPtr);
            }

            (string subject, string thumbprint) = TryReadSignerMetadata(filePath);

            if (resultCode == 0)
            {
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.TrustedSigned,
                    subject,
                    thumbprint,
                    0,
                    string.IsNullOrWhiteSpace(subject)
                        ? "Gültige vertrauenswürdige Authenticode-Signatur."
                        : $"Signiert von: {subject}");
            }

            if (resultCode is TrustENoSignature or TrustESubjectFormUnknown)
            {
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.NotSigned,
                    string.Empty,
                    string.Empty,
                    resultCode,
                    "Keine Authenticode-Signatur vorhanden (Integrität über SHA-256 geprüft).");
            }

            if (resultCode is CertEUntrustedRoot or CertEChaining or CertEExpired or TrustEExplicitDistrust or TrustESubjectNotTrusted)
            {
                return new AuthenticodeVerificationResult(
                    AuthenticodeStatus.UntrustedPublisher,
                    subject,
                    thumbprint,
                    resultCode,
                    string.Create(CultureInfo.InvariantCulture, $"Authenticode-Zertifikat nicht vertrauenswürdig oder abgelaufen (0x{resultCode:X8})."));
            }

            return new AuthenticodeVerificationResult(
                AuthenticodeStatus.InvalidOrTampered,
                subject,
                thumbprint,
                resultCode,
                string.Create(CultureInfo.InvariantCulture, $"Authenticode-Signatur ungültig oder manipuliert (0x{resultCode:X8})."));
        }

        // Bewertet die Update-Sicherheit inkl. Manipulations- und Anti-Downgrade-Schutz:
        // - Manipulierte oder nicht vertrauenswürdige Signaturen werden IMMER blockiert.
        // - Läuft bereits eine gültig signierte QuizEngine.exe, muss das Update ebenfalls gültig vom selben Herausgeber signiert sein.
        // - Läuft noch eine unsignierte Indie-Version, darf ein SHA-256-verifiziertes unsigniertes oder neu signiertes Update installiert werden.
        public static AuthenticodePolicyDecision EvaluateUpdatePolicy(
            AuthenticodeVerificationResult currentApp,
            AuthenticodeVerificationResult candidate)
        {
            ArgumentNullException.ThrowIfNull(currentApp);
            ArgumentNullException.ThrowIfNull(candidate);

            if (candidate.Status == AuthenticodeStatus.InvalidOrTampered)
            {
                return new AuthenticodePolicyDecision(
                    false,
                    $"Sicherheitswarnung: Die digitale Authenticode-Signatur der Update-Datei ist ungültig oder manipuliert ({candidate.Summary}).");
            }

            if (candidate.Status == AuthenticodeStatus.UntrustedPublisher)
            {
                return new AuthenticodePolicyDecision(
                    false,
                    $"Sicherheitswarnung: Das Code-Signing-Zertifikat der Update-Datei ist nicht vertrauenswürdig ({candidate.Summary}).");
            }

            if (currentApp.Status == AuthenticodeStatus.TrustedSigned)
            {
                if (candidate.Status != AuthenticodeStatus.TrustedSigned)
                {
                    return new AuthenticodePolicyDecision(
                        false,
                        "Anti-Downgrade-Schutz: Diese QuizEngine-Installation ist digital signiert – ein unsigniertes Update wird aus Sicherheitsgründen blockiert.");
                }

                bool sameThumbprint = !string.IsNullOrWhiteSpace(currentApp.Thumbprint) &&
                                      string.Equals(currentApp.Thumbprint, candidate.Thumbprint, StringComparison.OrdinalIgnoreCase);
                bool sameSubject = !string.IsNullOrWhiteSpace(currentApp.Subject) &&
                                   string.Equals(currentApp.Subject, candidate.Subject, StringComparison.OrdinalIgnoreCase);

                if (!sameThumbprint && !sameSubject)
                {
                    return new AuthenticodePolicyDecision(
                        false,
                        $"Anti-Downgrade-Schutz: Der Update-Herausgeber („{candidate.Subject}“) stimmt nicht mit dem bisherigen Herausgeber („{currentApp.Subject}“) überein.");
                }

                return new AuthenticodePolicyDecision(true, $"Authenticode-Signatur verifiziert ({candidate.Subject}).");
            }

            if (candidate.Status == AuthenticodeStatus.TrustedSigned)
            {
                return new AuthenticodePolicyDecision(true, $"Signiertes Update verifiziert ({candidate.Subject}).");
            }

            return new AuthenticodePolicyDecision(true, "Unsigniertes Release über SHA-256-Prüfsumme verifiziert.");
        }

        private static (string Subject, string Thumbprint) TryReadSignerMetadata(string filePath)
        {
            try
            {
                using var baseCert = X509Certificate.CreateFromSignedFile(filePath);
                using var cert2 = new X509Certificate2(baseCert);
                return (cert2.Subject ?? string.Empty, cert2.Thumbprint ?? string.Empty);
            }
            catch (CryptographicException)
            {
                return (string.Empty, string.Empty);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Authenticode", $"Zertifikats-Metadaten für '{filePath}' nicht lesbar.", ex);
                return (string.Empty, string.Empty);
            }
        }
    }
}
