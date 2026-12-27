using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

internal sealed record CloudflaredTunnelStatus(
    bool Installed,
    string? BinaryPath,
    bool Running,
    string? Mode,
    string? PublicUrl,
    string? Error,
    DateTimeOffset? StartedAtUtc,
    IReadOnlyList<string> RecentLines,
    string? ErrorKey = null,
    bool BinaryVerified = false,
    string? BinarySha256 = null,
    string? BinaryVerificationError = null);

internal sealed record CloudflaredStartRequest(string? Mode, string? Token, string? PublicUrl);

internal sealed record CloudflaredDomainCheckItem(
    string Key,
    string TitleEn,
    string TitleVi,
    string Status,
    int? HttpStatus,
    string DetailEn,
    string DetailVi,
    string? RemediationEn,
    string? RemediationVi);

internal sealed record CloudflaredDomainCheckReport(
    bool AllPassed,
    string? PublicDomainUrl,
    DateTimeOffset CheckedAtUtc,
    IReadOnlyList<CloudflaredDomainCheckItem> Checks);

/// <summary>
/// Manages an optional <c>cloudflared</c> outbound tunnel so residential or single-VPS hosts can publish
/// HNMO Web + WebSocket <c>/relay</c> over HTTPS/WSS without router HTTP port-forwarding (Profile B / A5 / 1.0.9).
/// Enforces fail-closed SHA-256 (and OS code signature where supported) verification before every start.
/// </summary>
internal sealed class CloudflaredTunnelService : IDisposable
{
    /// <summary>Message keys the admin maps to EN/VI text. <see cref="CloudflaredTunnelStatus.Error"/> stays English for old clients.</summary>
    internal const string AutoTunnelDisabledKey = "autoTunnelDisabled";
    internal const string NeedsGoogleAccountKey = "tunnelNeedsGoogleAccount";
    internal const string CloudflaredNotInstalledKey = "cloudflaredNotInstalled";
    internal const string TunnelStartFailedKey = "tunnelStartFailed";
    internal const string TunnelExitedKey = "tunnelExited";
    internal const string TunnelInvalidModeKey = "tunnelInvalidMode";
    internal const string TunnelTokenRequiredKey = "tunnelTokenRequired";
    internal const string TunnelTokenInvalidKey = "tunnelTokenInvalid";
    internal const string TunnelInvalidPublicUrlKey = "tunnelInvalidPublicUrl";

    /// <summary>User-facing English text for a paused auto-tunnel. Never names the internal feature id.</summary>
    internal const string NeedsGoogleAccountText = "A public web address needs a Google account. Sign in with Google on the Host profile page.";
    internal const string AutoTunnelDisabledText = "Auto-tunnel is paused on this server. Turn it back on under Paused features in Host settings.";

    private const string AutoTunnelFeatureId = "whitelabel-classic:auto-tunnel";
    private const int MaxLogLines = 30;
    private static readonly Regex QuickTunnelUrlRegex = new(
        @"https://[a-z0-9-]+\.trycloudflare\.com",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Base64JsonTokenRegex = new(
        @"\beyJ[A-Za-z0-9_-]{16,}\b",
        RegexOptions.Compiled);

    /// <summary>
    /// Official pinned Cloudflare <c>cloudflared</c> release binary SHA-256 checksums per OS platform.
    /// Operators using newer official releases or custom builds can pin <see cref="HostSettings.CloudflaredExpectedSha256"/>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> PinnedOfficialSha256ByPlatform =
        new ReadOnlyDictionary<string, IReadOnlySet<string>>(
            new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["windows"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "d0e5ea55d46d0d28e5b55029f5a960b08751594634eb75e43652aeeb0082bcba", // 2026.12.0 windows-amd64
                    "341deda3db5ec498a0482254d6c38c0b7cf01a30c37bb5dd95d2216d08955e35", // 2025.11.1 windows-amd64
                },
                ["linux"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "55a73f40dfac9bee4a3bde83d8e8ff9364ba35816c4921adca949dc4fb9ba3ef", // 2026.12.0 linux-amd64
                    "1f99fb518b83dec2ba8d870a7cc991d82a77e6196295a3d2754ba17ab9f91872", // 2026.10.7 linux-amd64
                    "e1bc0cf084fd9e590554fe769a86b1db46701c3f847a43d902f7b974a4e16298", // 2026.10.5 linux-amd64
                },
                ["macos"] = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            });

    private readonly string _contentRoot;
    private readonly ILogger _logger;
    private readonly Func<bool>? _isAutoTunnelAllowed;
    private readonly string _saveDir;
    private readonly Func<HostSettings?>? _settingsProvider;
    private readonly Func<string, string?, (bool Ok, string ActualSha256, string? Error)>? _binaryVerifier;
    private readonly object _gate = new();
    private readonly Queue<string> _recent = new();
    private Process? _process;
    private readonly Func<string, bool> _isHostFunctionAllowed;
    private string? _mode;
    private string? _publicUrl;
    private string? _error;
    private string? _errorKey;
    private string? _activeToken;
    private DateTimeOffset? _startedAtUtc;
    private bool _intentionalStop;
    private bool _disposed;

    public CloudflaredTunnelService(
        string contentRoot,
        ILogger logger,
        Func<bool>? isAutoTunnelAllowed,
        Func<string, bool>? isHostFunctionAllowed)
        : this(
            contentRoot,
            logger,
            isAutoTunnelAllowed,
            saveDir: null,
            settingsProvider: null,
            binaryVerifier: null,
            isHostFunctionAllowed: isHostFunctionAllowed)
    {
    }

    public CloudflaredTunnelService(
        string contentRoot,
        ILogger logger,
        Func<bool>? isAutoTunnelAllowed = null,
        string? saveDir = null,
        Func<HostSettings?>? settingsProvider = null,
        Func<string, string?, (bool Ok, string ActualSha256, string? Error)>? binaryVerifier = null,
        Func<string, bool>? isHostFunctionAllowed = null)
    {
        this._contentRoot = contentRoot;
        this._logger = logger;
        this._isAutoTunnelAllowed = isAutoTunnelAllowed;
        this._saveDir = string.IsNullOrWhiteSpace(saveDir) ? Path.Combine(contentRoot, "save") : saveDir;
        this._settingsProvider = settingsProvider;
        this._binaryVerifier = binaryVerifier;
        this._isHostFunctionAllowed = isHostFunctionAllowed ?? (key => SavedHostRules.IsAllowed(key, this._saveDir));
    }

    /// <summary>Gets a value indicating whether HNMO's own <c>cloudflared</c> process is currently running.</summary>
    public bool IsRunning
    {
        get
        {
            lock (this._gate)
            {
                return this._process is { HasExited: false };
            }
        }
    }

    /// <summary>Gets or sets an optional expected SHA-256 override used by isolated tests when running stub binaries.</summary>
    internal string? ExpectedSha256Override { get; set; }

    internal bool IsAutoTunnelAllowed()
        => this._isAutoTunnelAllowed is not null
            ? this._isAutoTunnelAllowed()
            : BridgeRuntimeFeaturePolicy.IsFeatureAllowed(AutoTunnelFeatureId, this._saveDir);

    /// <summary>Whether this host may have such an address: any public one, or for "named" its own domain.</summary>
    private bool IsHostFunctionAllowed(string? mode)
        => this._isHostFunctionAllowed(mode == "named" ? HostFeatureKeys.OwnDomain : HostFeatureKeys.PublicWebAddress);

    private (string Text, string Key) DescribeRefusal(string? mode)
        => this.IsHostFunctionAllowed(mode) ? (AutoTunnelDisabledText, AutoTunnelDisabledKey) : (NeedsGoogleAccountText, NeedsGoogleAccountKey);

    public CloudflaredTunnelStatus GetStatus()
    {
        var liveSettings = this._settingsProvider?.Invoke();
        var binary = FindBinaryPath(this._contentRoot, overridePath: liveSettings?.CloudflaredBinaryPath);
        var mode = this._mode;
        var allowed = this.IsAutoTunnelAllowed() && this.IsHostFunctionAllowed(mode);
        var (refusalText, refusalKey) = allowed ? (AutoTunnelDisabledText, AutoTunnelDisabledKey) : this.DescribeRefusal(mode);
        var expectedSha256 = !string.IsNullOrWhiteSpace(this.ExpectedSha256Override)
            ? this.ExpectedSha256Override
            : liveSettings?.CloudflaredExpectedSha256;

        var binaryVerified = false;
        string? binarySha256 = null;
        string? binaryVerificationError = null;
        if (binary is not null)
        {
            var verify = this.VerifyBinaryWithOverride(binary, expectedSha256);
            binaryVerified = verify.Ok;
            binarySha256 = verify.ActualSha256;
            binaryVerificationError = verify.Error;
        }

        Process? disallowedProcess = null;
        CloudflaredTunnelStatus status;
        lock (this._gate)
        {
            if (!allowed && this._process is { HasExited: false })
            {
                this._intentionalStop = true;
                disallowedProcess = this._process;
                this._process = null;
                this._publicUrl = null;
                this._activeToken = null;
                this._startedAtUtc = null;
                this._error = refusalText;
                this._errorKey = refusalKey;
            }

            var running = allowed && this._process is { HasExited: false };
            status = new CloudflaredTunnelStatus(
                Installed: binary is not null,
                BinaryPath: binary,
                Running: running,
                Mode: this._mode,
                PublicUrl: this._publicUrl,
                Error: !allowed ? (this._error ?? refusalText) : this._error,
                StartedAtUtc: running ? this._startedAtUtc : null,
                RecentLines: [.. this._recent],
                ErrorKey: !allowed ? (this._error is null ? refusalKey : this._errorKey) : this._errorKey,
                BinaryVerified: binaryVerified,
                BinarySha256: binarySha256,
                BinaryVerificationError: binaryVerificationError);
        }

        if (disallowedProcess is not null)
        {
            TerminateProcess(disallowedProcess);
        }

        return status;
    }

    internal static string CurrentPlatformKey()
        => OperatingSystem.IsWindows() ? "windows"
            : OperatingSystem.IsLinux() ? "linux"
            : OperatingSystem.IsMacOS() ? "macos"
            : "other";

    internal static (bool Ok, string ActualSha256, string? Error) VerifyBinary(
        string binaryPath,
        string? expectedSha256 = null,
        Func<string, (bool Ok, string? Error)>? osSignatureVerifier = null,
        string? platformOverride = null)
    {
        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
        {
            return (false, string.Empty, "cloudflared binary was not found on disk.");
        }

        string actualSha256;
        try
        {
            using var fs = new FileStream(binaryPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            actualSha256 = Convert.ToHexStringLower(SHA256.HashData(fs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, string.Empty, $"Cannot read cloudflared binary for SHA-256 verification: {ex.Message}");
        }

        var trimmedExpected = expectedSha256?.Trim() ?? string.Empty;
        if (trimmedExpected.Length > 0)
        {
            if (trimmedExpected.Length != 64 || !trimmedExpected.All(Uri.IsHexDigit))
            {
                return (false, actualSha256, "Configured CloudflaredExpectedSha256 must be a 64-character hexadecimal SHA-256 digest.");
            }

            var expectedLower = trimmedExpected.ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(actualSha256),
                    Encoding.ASCII.GetBytes(expectedLower)))
            {
                return (false, actualSha256, $"cloudflared binary SHA-256 verification failed (expected {expectedLower}, got {actualSha256}). Refusing to start.");
            }

            if (osSignatureVerifier is not null)
            {
                var sig = osSignatureVerifier(binaryPath);
                if (!sig.Ok)
                {
                    return (false, actualSha256, sig.Error ?? "cloudflared binary OS signature verification failed.");
                }
            }

            return (true, actualSha256, null);
        }

        var platform = (platformOverride ?? CurrentPlatformKey()).Trim().ToLowerInvariant();
        if (!PinnedOfficialSha256ByPlatform.TryGetValue(platform, out var pinnedHashes)
            || !pinnedHashes.Contains(actualSha256))
        {
            return (
                false,
                actualSha256,
                $"cloudflared binary SHA-256 ({actualSha256}) is not in the pinned official {platform} checksum table. "
                + "Install an official pinned release or configure CloudflaredExpectedSha256 after verifying the hash.");
        }

        var verifier = osSignatureVerifier ?? VerifyOsSignature;
        var signatureResult = verifier(binaryPath);
        if (!signatureResult.Ok)
        {
            return (false, actualSha256, signatureResult.Error ?? "cloudflared binary OS code signature verification failed.");
        }

        return (true, actualSha256, null);
    }

    internal static (bool Ok, string? Error) VerifyOsSignature(string binaryPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return VerifyWindowsAuthenticode(binaryPath);
        }

        if (OperatingSystem.IsMacOS())
        {
            return VerifyMacOsCodesign(binaryPath);
        }

        return (true, null);
    }

    [SupportedOSPlatform("windows")]
    private static (bool Ok, string? Error) VerifyWindowsAuthenticode(string binaryPath)
    {
        try
        {
            var status = WinVerifyTrustFile(binaryPath);
            if (status != 0)
            {
                return (false, $"Windows Authenticode verification failed (0x{status:X8}).");
            }

#pragma warning disable SYSLIB0057 // CreateFromSignedFile extracts embedded PE Authenticode certificate for signer subject verification
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(binaryPath));
#pragma warning restore SYSLIB0057
            if (!cert.Subject.Contains("Cloudflare", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "cloudflared Authenticode signer is not Cloudflare.");
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is CryptographicException or System.ComponentModel.Win32Exception or IOException)
        {
            return (false, $"Windows Authenticode signature check failed: {ex.Message}");
        }
    }

    [SupportedOSPlatform("macos")]
    private static (bool Ok, string? Error) VerifyMacOsCodesign(string binaryPath)
    {
        try
        {
            var verifyInfo = new ProcessStartInfo("/usr/bin/codesign")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            verifyInfo.ArgumentList.Add("--verify");
            verifyInfo.ArgumentList.Add("--strict");
            verifyInfo.ArgumentList.Add(binaryPath);
            using var proc = Process.Start(verifyInfo);
            if (proc is null)
            {
                return (false, "Could not launch codesign.");
            }

            var err = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, "codesign timed out.");
            }

            if (proc.ExitCode != 0)
            {
                return (false, $"macOS codesign verification failed: {err.Trim()}");
            }

            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return (false, $"macOS codesign verification failed: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static int WinVerifyTrustFile(string filePath)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(filePath),
            hFile = IntPtr.Zero,
            pgKnownSubject = IntPtr.Zero,
        };
        var pFileInfo = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
        var trustData = new WinTrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
            pPolicyCallbackData = IntPtr.Zero,
            pSIPClientData = IntPtr.Zero,
            dwUIChoice = 2, // WTD_UI_NONE
            fdwRevocationChecks = 0, // WTD_REVOKE_NONE
            dwUnionChoice = 1, // WTD_CHOICE_FILE
            pFile = pFileInfo,
            dwStateAction = 1, // WTD_STATEACTION_VERIFY
            hWVTStateData = IntPtr.Zero,
            pwszURLReference = IntPtr.Zero,
            dwProvFlags = 0x00000080, // WTD_CACHE_ONLY_URL_RETRIEVAL
            dwUIContext = 0,
        };
        var pTrustData = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustData>());
        try
        {
            Marshal.StructureToPtr(fileInfo, pFileInfo, false);
            Marshal.StructureToPtr(trustData, pTrustData, false);
            var result = WinVerifyTrust(IntPtr.Zero, action, pTrustData);
            var closeData = Marshal.PtrToStructure<WinTrustData>(pTrustData);
            closeData.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(closeData, pTrustData, false);
            _ = WinVerifyTrust(IntPtr.Zero, action, pTrustData);
            return result;
        }
        finally
        {
            Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
            Marshal.FreeCoTaskMem(pFileInfo);
            Marshal.FreeCoTaskMem(pTrustData);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }

    private (bool Ok, string ActualSha256, string? Error) VerifyBinaryWithOverride(string binaryPath, string? expectedSha256)
        => this._binaryVerifier is not null
            ? this._binaryVerifier(binaryPath, expectedSha256)
            : VerifyBinary(binaryPath, expectedSha256);

    internal static string? ValidateStartRequest(string mode, string? token, string? publicUrl, out string? normalizedUrl)
        => ValidateStartRequest(mode, token, publicUrl, out normalizedUrl, out _);

    internal static string? ValidateStartRequest(string mode, string? token, string? publicUrl, out string? normalizedUrl, out string? messageKey)
    {
        normalizedUrl = null;
        messageKey = null;
        if (mode is not ("quick" or "named"))
        {
            messageKey = TunnelInvalidModeKey;
            return "Tunnel mode must be 'quick' or 'named'.";
        }

        if (mode == "named")
        {
            if (!CloudflaredTokenStore.IsValidTokenFormat(token))
            {
                messageKey = string.IsNullOrWhiteSpace(token) ? TunnelTokenRequiredKey : TunnelTokenInvalidKey;
                return string.IsNullOrWhiteSpace(token)
                    ? "A Cloudflare Tunnel token is required for named tunnel mode."
                    : "Cloudflare Tunnel token contains invalid characters.";
            }

            if (!string.IsNullOrWhiteSpace(publicUrl))
            {
                var normalized = HostSettings.NormalizePublicDomainUrl(publicUrl);
                if (normalized.Length == 0)
                {
                    messageKey = TunnelInvalidPublicUrlKey;
                    return "Public tunnel hostname/URL must be a valid HTTPS domain.";
                }

                normalizedUrl = normalized;
            }
        }

        return null;
    }

    internal static string[] BuildArguments(int webPort, string mode, string? token)
    {
        _ = token;
        return mode == "named"
            ? ["tunnel", "--no-autoupdate", "run"]
            : ["tunnel", "--no-autoupdate", "--url", $"http://127.0.0.1:{webPort}"];
    }

    internal static ProcessStartInfo BuildStartInfo(string binaryPath, int webPort, string mode, string? token)
    {
        var startInfo = new ProcessStartInfo(binaryPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in BuildArguments(webPort, mode, token))
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (mode == "named" && !string.IsNullOrWhiteSpace(token))
        {
            startInfo.Environment["TUNNEL_TOKEN"] = token.Trim();
        }
        else
        {
            startInfo.Environment.Remove("TUNNEL_TOKEN");
        }

        return startInfo;
    }

    internal static string? TryExtractQuickTunnelUrl(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var match = QuickTunnelUrlRegex.Match(line);
        return match.Success ? match.Value : null;
    }

    internal static string? FindBinaryPath(string contentRoot, Func<string, bool>? fileExists = null, string? pathEnv = null, string? overridePath = null)
    {
        var exists = fileExists ?? File.Exists;
        var explicitPath = !string.IsNullOrWhiteSpace(overridePath)
            ? overridePath
            : Environment.GetEnvironmentVariable("HNMO_CLOUDFLARED_PATH");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var trimmed = explicitPath.Trim();
            if (HostSettingsValidator.IsValidCloudflaredBinaryPath(trimmed) && exists(trimmed))
            {
                return trimmed;
            }
        }

        var exeName = OperatingSystem.IsWindows() ? "cloudflared.exe" : "cloudflared";
        string[] bundledCandidates =
        [
            Path.Combine(contentRoot, exeName),
            Path.Combine(contentRoot, "tools", exeName),
            Path.GetFullPath(Path.Combine(contentRoot, "..", exeName)),
            Path.GetFullPath(Path.Combine(contentRoot, "..", "tools", exeName)),
        ];
        foreach (var candidate in bundledCandidates)
        {
            if (exists(candidate))
            {
                return candidate;
            }
        }

        var envPath = pathEnv ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var segment in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(segment, exeName);
                if (exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    public async Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status)> StartConfiguredAsync(
        int webPort,
        HostSettings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var mode = string.IsNullOrWhiteSpace(settings.CloudflaredMode)
            ? "named"
            : settings.CloudflaredMode.Trim().ToLowerInvariant();
        if (!this.IsAutoTunnelAllowed() || !this.IsHostFunctionAllowed(mode))
        {
            var (refusalText, _) = this.DescribeRefusal(mode);
            await this.StopAsync().ConfigureAwait(false);
            return (false, StatusCodes.Status403Forbidden, refusalText, this.GetStatus());
        }

        string? token = null;
        if (mode == "named" && !CloudflaredTokenStore.TryReadToken(this._saveDir, out token))
        {
            lock (this._gate)
            {
                this._error = "No Cloudflare Tunnel token is saved. Paste a token first.";
            }

            return (
                false,
                StatusCodes.Status409Conflict,
                "No Cloudflare Tunnel token is saved. Paste a token first.",
                this.GetStatus());
        }

        return await this.StartAsync(
            webPort,
            mode,
            token,
            settings.PublicDomainUrl,
            cancellationToken,
            settings.CloudflaredExpectedSha256,
            settings.CloudflaredBinaryPath).ConfigureAwait(false);
    }

    public Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status, string? MessageKey)> StartAsync(
        int webPort,
        string? mode,
        string? token,
        string? publicUrl,
        CancellationToken cancellationToken)
    {
        var live = this._settingsProvider?.Invoke();
        return this.StartCoreAsync(
            webPort,
            mode,
            token,
            publicUrl,
            cancellationToken,
            live?.CloudflaredExpectedSha256,
            live?.CloudflaredBinaryPath);
    }

    public async Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status)> StartAsync(
        int webPort,
        string? mode,
        string? token,
        string? publicUrl,
        CancellationToken cancellationToken,
        string? expectedSha256,
        string? binaryPathOverride)
    {
        var result = await this.StartCoreAsync(
            webPort,
            mode,
            token,
            publicUrl,
            cancellationToken,
            expectedSha256,
            binaryPathOverride).ConfigureAwait(false);
        return (result.Ok, result.StatusCode, result.Error, result.Status);
    }

    private async Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status, string? MessageKey)> StartCoreAsync(
        int webPort,
        string? mode,
        string? token,
        string? publicUrl,
        CancellationToken cancellationToken,
        string? expectedSha256,
        string? binaryPathOverride)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "quick" : mode.Trim().ToLowerInvariant();
        if (!this.IsAutoTunnelAllowed() || !this.IsHostFunctionAllowed(normalizedMode))
        {
            var (refusalText, refusalKey) = this.DescribeRefusal(normalizedMode);
            await this.StopAsync().ConfigureAwait(false);
            this._logger.LogInformation("Cloudflare tunnel start refused: feature {FeatureId} is paused or not allowed.", AutoTunnelFeatureId);
            return (
                false,
                StatusCodes.Status403Forbidden,
                refusalText,
                this.GetStatus(),
                refusalKey);
        }

        var validationError = ValidateStartRequest(normalizedMode, token, publicUrl, out var normalizedUrl, out var validationKey);
        if (validationError is not null)
        {
            return (false, StatusCodes.Status400BadRequest, validationError, this.GetStatus(), validationKey);
        }

        var binary = FindBinaryPath(this._contentRoot, overridePath: binaryPathOverride);
        if (binary is null)
        {
            return (
                false,
                StatusCodes.Status409Conflict,
                "cloudflared is not installed. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.",
                this.GetStatus(),
                CloudflaredNotInstalledKey);
        }

        var effectiveExpectedSha = !string.IsNullOrWhiteSpace(this.ExpectedSha256Override)
            ? this.ExpectedSha256Override
            : expectedSha256;
        var verify = this.VerifyBinaryWithOverride(binary, effectiveExpectedSha);
        if (!verify.Ok)
        {
            lock (this._gate)
            {
                this._error = verify.Error;
                this._errorKey = TunnelStartFailedKey;
            }

            this._logger.LogError("Refused to start cloudflared at {Path}: {Reason}", binary, verify.Error);
            return (
                false,
                StatusCodes.Status403Forbidden,
                verify.Error ?? "cloudflared binary SHA-256 verification failed.",
                this.GetStatus(),
                TunnelStartFailedKey);
        }

        await this.StopAsync().ConfigureAwait(false);

        var startInfo = BuildStartInfo(binary, webPort, normalizedMode, token);

        Process proc;
        lock (this._gate)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
            this._recent.Clear();
            this._error = null;
            this._errorKey = null;
            this._mode = normalizedMode;
            this._publicUrl = normalizedUrl;
            this._activeToken = normalizedMode == "named" ? token?.Trim() : null;
            this._intentionalStop = false;
            this._startedAtUtc = DateTimeOffset.UtcNow;

            proc = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) => this.ObserveLine(e.Data);
            proc.ErrorDataReceived += (_, e) => this.ObserveLine(e.Data);
            proc.Exited += (_, _) =>
            {
                lock (this._gate)
                {
                    if (!ReferenceEquals(this._process, proc))
                    {
                        return;
                    }

                    if (!this._intentionalStop && proc.ExitCode != 0 && this._error is null)
                    {
                        this._error = DetectProcessErrorSummary(this._recent, proc.ExitCode);
                        this._errorKey = TunnelExitedKey;
                    }
                }
            };

            if (!proc.Start())
            {
                proc.Dispose();
                this._error = "Could not start cloudflared.";
                this._errorKey = TunnelStartFailedKey;
                return (false, StatusCodes.Status500InternalServerError, this._error, this.GetStatus(), TunnelStartFailedKey);
            }

            this._process = proc;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
        }

        this._logger.LogInformation("Cloudflare tunnel starting in {Mode} mode targeting local port {WebPort}.", normalizedMode, webPort);

        if (normalizedMode == "quick")
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
            while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
            {
                var status = this.GetStatus();
                if (!status.Running || status.PublicUrl is not null)
                {
                    break;
                }

                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            // Poll briefly so immediate invalid-token exits + async stderr flush are surfaced directly.
            var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(1500);
            while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
            {
                if (proc.HasExited)
                {
                    proc.WaitForExit();
                    lock (this._gate)
                    {
                        if (ReferenceEquals(this._process, proc) && !this._intentionalStop && proc.ExitCode != 0)
                        {
                            this._error = DetectProcessErrorSummary(this._recent, proc.ExitCode);
                        }
                    }

                    break;
                }

                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }
        }

        var current = this.GetStatus();
        if (!current.Running && current.Error is not null)
        {
            return (false, StatusCodes.Status502BadGateway, current.Error, current, current.ErrorKey ?? TunnelStartFailedKey);
        }

        return (true, StatusCodes.Status200OK, null, current, null);
    }

    public Task<CloudflaredTunnelStatus> StopAsync()
    {
        Process? toStop;
        lock (this._gate)
        {
            this._intentionalStop = true;
            toStop = this._process;
            this._process = null;
            this._publicUrl = null;
            this._activeToken = null;
            this._startedAtUtc = null;
        }

        if (toStop is not null)
        {
            TerminateProcess(toStop);
            this._logger.LogInformation("Cloudflare tunnel stopped.");
        }

        return Task.FromResult(this.GetStatus());
    }

    public async Task<CloudflaredDomainCheckReport> CheckDomainAsync(
        HostSettings settings,
        string saveDir,
        CancellationToken cancellationToken,
        Func<HttpMessageHandler>? httpHandlerFactory = null,
        Func<Uri, string, CancellationToken, Task<(bool Ok, string? Error)>>? webSocketProbe = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var checks = new List<CloudflaredDomainCheckItem>();
        var normalizedDomain = HostSettings.NormalizePublicDomainUrl(settings.PublicDomainUrl);
        var tunnelStatus = this.GetStatus();
        var hasToken = CloudflaredTokenStore.HasToken(saveDir);

        // 1. Tunnel connection check
        checks.Add(EvaluateTunnelCheck(tunnelStatus, hasToken, settings));

        if (normalizedDomain.Length == 0)
        {
            checks.Add(new CloudflaredDomainCheckItem(
                "httpsRoot",
                "HTTPS Website (/)",
                "Website HTTPS (/)",
                "fail",
                null,
                "Public domain URL is not configured.",
                "Chưa nhập địa chỉ tên miền HTTPS công khai.",
                "Enter your HTTPS domain (for example https://mu.example.com) and save.",
                "Nhập tên miền HTTPS của bạn (ví dụ https://mu.example.com) rồi lưu."));
            return new CloudflaredDomainCheckReport(false, null, DateTimeOffset.UtcNow, checks);
        }

        var baseUri = new Uri(normalizedDomain + "/");

        using var noRedirectHandler = httpHandlerFactory is not null
            ? null
            : new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(6) };
        using var noRedirectClient = new HttpClient(httpHandlerFactory?.Invoke() ?? noRedirectHandler!, disposeHandler: httpHandlerFactory is not null)
        {
            Timeout = TimeSpan.FromSeconds(8),
        };

        // 2. HTTPS Website (/) check (follows up to 5 same-origin/relative redirects to /home.html)
        checks.Add(await ProbeHttpGetFollowAsync(
            noRedirectClient,
            baseUri,
            "/",
            "httpsRoot",
            "HTTPS Website (/)",
            "Website HTTPS (/)",
            cancellationToken).ConfigureAwait(false));

        // 3. /data/seasons.json strict 200 JSON without 3xx redirect
        checks.Add(await ProbeSeasonsJsonStrictAsync(
            noRedirectClient,
            baseUri,
            cancellationToken).ConfigureAwait(false));

        // 4. WebSocket /relay WSS handshake check
        var connectPort = settings.GetPrimaryConnectServerPort();
        var wssUri = new UriBuilder(baseUri)
        {
            Scheme = "wss",
            Path = "/relay",
            Query = $"host=127.0.0.1&port={connectPort}&encrypted=0",
        }.Uri;
        checks.Add(await ProbeWssRelayAsync(
            wssUri,
            normalizedDomain,
            webSocketProbe,
            cancellationToken).ConfigureAwait(false));

        // 5. All 4 realms' web paths: /, /s9/, /arena/, /classic/
        var arenaActive = settings.ArenaEnabled && HnmoSeasonInstance.HasArenaDependencies(settings);
        var realms = new[]
        {
            ("realm_s6", "Season 6.3 (/)", "Season 6.3 (/)", "/", settings.SeasonSixEnabled),
            ("realm_s9", "Season 9 (/s9/)", "Season 9 (/s9/)", "/s9/", settings.SeasonNineEnabled),
            ("realm_arena", "Arena (/arena/)", "Đấu trường (/arena/)", "/arena/", arenaActive),
            ("realm_classic", "Classic 0.97d (/classic/)", "Classic 0.97d (/classic/)", "/classic/", settings.ClassicEnabled),
        };
        foreach (var (key, titleEn, titleVi, path, enabled) in realms)
        {
            if (!enabled)
            {
                checks.Add(new CloudflaredDomainCheckItem(
                    key,
                    titleEn,
                    titleVi,
                    "disabled",
                    null,
                    "Realm is turned off in host settings.",
                    "Cụm máy chủ này đang tắt trong cài đặt host.",
                    null,
                    null));
                continue;
            }

            checks.Add(await ProbeHttpGetFollowAsync(
                noRedirectClient,
                baseUri,
                path,
                key,
                titleEn,
                titleVi,
                cancellationToken).ConfigureAwait(false));
        }

        var allPassed = checks.Where(c => c.Status != "disabled").All(c => c.Status == "pass");
        return new CloudflaredDomainCheckReport(allPassed, normalizedDomain, DateTimeOffset.UtcNow, checks);
    }

    private static CloudflaredDomainCheckItem EvaluateTunnelCheck(
        CloudflaredTunnelStatus status,
        bool hasToken,
        HostSettings settings)
    {
        var recentJoined = string.Join('\n', status.RecentLines);
        var looksWrongToken = ContainsAny(recentJoined, "unauthorized", "invalid tunnel token", "provided tunnel token is not valid", "failed to decode", "bad credentials")
            || ContainsAny(status.Error, "unauthorized", "invalid tunnel token", "token");
        var looksOffline = ContainsAny(recentJoined, "unable to reach", "no such host", "network is unreachable", "connection refused", "context deadline exceeded", "i/o timeout")
            || ContainsAny(status.Error, "unreachable", "offline", "timed out");

        if (!status.Installed)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                "cloudflared is not installed.",
                "Chưa tìm thấy tệp cloudflared.",
                "Install official cloudflared or place it next to HNMO, then try again.",
                "Hãy cài cloudflared chính thức hoặc đặt cạnh thư mục HNMO rồi thử lại.");
        }

        if (!status.BinaryVerified)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                status.BinaryVerificationError ?? "cloudflared binary SHA-256 verification failed.",
                "Xác minh SHA-256 của cloudflared thất bại.",
                "Replace with a verified official cloudflared binary or update the pinned SHA-256.",
                "Hãy thay bằng tệp cloudflared chính thức đã xác minh hoặc cập nhật mã SHA-256.");
        }

        var mode = string.IsNullOrWhiteSpace(settings.CloudflaredMode) ? "named" : settings.CloudflaredMode.Trim().ToLowerInvariant();
        if (mode == "named" && !hasToken)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                "No tunnel token is saved.",
                "Chưa lưu tunnel token.",
                "Paste your Cloudflare Tunnel token in Step 3 and click Save.",
                "Dán Cloudflare Tunnel token ở Bước 3 và bấm Lưu.");
        }

        if (looksWrongToken)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                "Cloudflare rejected the tunnel token.",
                "Cloudflare đã từ chối tunnel token.",
                "Generate or copy a fresh tunnel token from Cloudflare Zero Trust and replace it in Step 3.",
                "Hãy lấy lại token mới từ Cloudflare Zero Trust và thay ở Bước 3.");
        }

        if (looksOffline)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                "Tunnel cannot reach Cloudflare edge (offline or blocked outbound connection).",
                "Tunnel không kết nối được tới máy chủ Cloudflare (mất mạng hoặc bị chặn kết nối ra).",
                "Check Internet access and allow outbound HTTPS/QUIC (UDP/TCP 7844) for cloudflared.",
                "Kiểm tra kết nối Internet và cho phép cloudflared kết nối ra ngoài (cổng 7844 / HTTPS).");
        }

        if (!status.Running)
        {
            return new CloudflaredDomainCheckItem(
                "tunnel",
                "Cloudflare Tunnel",
                "Kết nối Cloudflare Tunnel",
                "fail",
                null,
                status.Error ?? "Tunnel is stopped.",
                status.Error is null ? "Tunnel đang dừng." : $"Tunnel đang dừng ({status.Error}).",
                "Turn on the Cloudflare Tunnel before running Check.",
                "Hãy bật Cloudflare Tunnel trước khi bấm Kiểm tra.");
        }

        return new CloudflaredDomainCheckItem(
            "tunnel",
            "Cloudflare Tunnel",
            "Kết nối Cloudflare Tunnel",
            "pass",
            null,
            "cloudflared is running and SHA-256 verified.",
            "cloudflared đang chạy và đã xác minh SHA-256.",
            null,
            null);
    }

    private static async Task<CloudflaredDomainCheckItem> ProbeHttpGetFollowAsync(
        HttpClient client,
        Uri baseUri,
        string relativePath,
        string key,
        string titleEn,
        string titleVi,
        CancellationToken cancellationToken)
    {
        try
        {
            var currentUri = new Uri(baseUri, relativePath.TrimStart('/'));
            HttpResponseMessage? response = null;
            for (var hop = 0; hop < 5; hop++)
            {
                response?.Dispose();
                using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
                response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and <= 399 && response.Headers.Location is { } location)
                {
                    var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (!string.Equals(nextUri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        var code = (int)response.StatusCode;
                        response.Dispose();
                        return new CloudflaredDomainCheckItem(
                            key,
                            titleEn,
                            titleVi,
                            "fail",
                            code,
                            $"Redirected off-domain to {nextUri.Host}.",
                            $"Bị chuyển hướng sang tên miền khác ({nextUri.Host}).",
                            "Ensure Cloudflare Public Hostname points directly to http://localhost:<WebPort> without external redirects.",
                            "Đảm bảo Public Hostname trên Cloudflare trỏ thẳng về http://localhost:<WebPort> không chuyển hướng ra ngoài.");
                    }

                    currentUri = nextUri;
                    continue;
                }

                break;
            }

            if (response is null)
            {
                return new CloudflaredDomainCheckItem(key, titleEn, titleVi, "fail", null, "No HTTP response received.", "Không nhận được phản hồi HTTP.", null, null);
            }

            using (response)
            {
                var statusCode = (int)response.StatusCode;
                if (statusCode == StatusCodes.Status200OK)
                {
                    return new CloudflaredDomainCheckItem(
                        key,
                        titleEn,
                        titleVi,
                        "pass",
                        statusCode,
                        $"HTTP 200 OK ({relativePath}).",
                        $"HTTP 200 OK ({relativePath}).",
                        null,
                        null);
                }

                return new CloudflaredDomainCheckItem(
                    key,
                    titleEn,
                    titleVi,
                    "fail",
                    statusCode,
                    $"Returned HTTP {statusCode} for {relativePath}.",
                    $"Trả về HTTP {statusCode} tại {relativePath}.",
                    "Check Cloudflare Public Hostname points to http://localhost:<WebPort> and the HNMO bridge is running.",
                    "Kiểm tra Public Hostname trên Cloudflare trỏ về http://localhost:<WebPort> và bridge HNMO đang chạy.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException or AuthenticationException)
        {
            var (detailEn, detailVi, remEn, remVi) = DescribeNetworkException(ex);
            return new CloudflaredDomainCheckItem(key, titleEn, titleVi, "fail", null, detailEn, detailVi, remEn, remVi);
        }
    }

    private static async Task<CloudflaredDomainCheckItem> ProbeSeasonsJsonStrictAsync(
        HttpClient client,
        Uri baseUri,
        CancellationToken cancellationToken)
    {
        const string key = "seasonsJson";
        const string titleEn = "Realm list (/data/seasons.json)";
        const string titleVi = "Danh sách season (/data/seasons.json)";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "data/seasons.json"));
            using var resp = await client.SendAsync(req, cancellationToken).ConfigureAwait(false);
            var statusCode = (int)resp.StatusCode;
            if (statusCode is >= 300 and <= 399)
            {
                return new CloudflaredDomainCheckItem(
                    key,
                    titleEn,
                    titleVi,
                    "fail",
                    statusCode,
                    $"/data/seasons.json returned HTTP {statusCode} redirect (C++ desktop client disables redirects and requires HTTP 200 JSON without 3xx apex/www hops).",
                    $"/data/seasons.json trả về chuyển hướng HTTP {statusCode} (client desktop không theo chuyển hướng 3xx; cần HTTP 200 JSON trực tiếp, không qua apex/www).",
                    "In Cloudflare SSL/TLS set mode to Full and remove apex/www Page or Redirect Rules affecting /data/seasons.json.",
                    "Trong Cloudflare SSL/TLS, đặt chế độ Full và tắt mọi quy tắc chuyển hướng apex/www ảnh hưởng tới /data/seasons.json.");
            }

            if (statusCode != StatusCodes.Status200OK)
            {
                return new CloudflaredDomainCheckItem(
                    key,
                    titleEn,
                    titleVi,
                    "fail",
                    statusCode,
                    $"/data/seasons.json returned HTTP {statusCode}.",
                    $"/data/seasons.json trả về HTTP {statusCode}.",
                    "Verify the Cloudflare tunnel origin service is http://localhost:<WebPort>.",
                    "Kiểm tra dịch vụ nguồn của tunnel là http://localhost:<WebPort>.");
            }

            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new JsonException("Expected JSON object.");
                }
            }
            catch (JsonException)
            {
                return new CloudflaredDomainCheckItem(
                    key,
                    titleEn,
                    titleVi,
                    "fail",
                    statusCode,
                    "/data/seasons.json did not return valid JSON.",
                    "/data/seasons.json không trả về JSON hợp lệ.",
                    "Check Cloudflare Access or Firewall is not serving an HTML login/challenge page on /data/seasons.json.",
                    "Kiểm tra Cloudflare Access hoặc Firewall không chặn /data/seasons.json bằng trang HTML.");
            }

            return new CloudflaredDomainCheckItem(
                key,
                titleEn,
                titleVi,
                "pass",
                statusCode,
                "HTTP 200 JSON (no 3xx redirect).",
                "HTTP 200 JSON (không chuyển hướng 3xx).",
                null,
                null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException or AuthenticationException)
        {
            var (detailEn, detailVi, remEn, remVi) = DescribeNetworkException(ex);
            return new CloudflaredDomainCheckItem(key, titleEn, titleVi, "fail", null, detailEn, detailVi, remEn, remVi);
        }
    }

    private static async Task<CloudflaredDomainCheckItem> ProbeWssRelayAsync(
        Uri wssUri,
        string origin,
        Func<Uri, string, CancellationToken, Task<(bool Ok, string? Error)>>? webSocketProbe,
        CancellationToken cancellationToken)
    {
        const string key = "wssRelay";
        const string titleEn = "WebSocket Relay (wss://.../relay)";
        const string titleVi = "Kết nối WebSocket (wss://.../relay)";
        try
        {
            if (webSocketProbe is not null)
            {
                var (ok, err) = await webSocketProbe(wssUri, origin, cancellationToken).ConfigureAwait(false);
                return ok
                    ? new CloudflaredDomainCheckItem(key, titleEn, titleVi, "pass", StatusCodes.Status101SwitchingProtocols, "WSS /relay upgrade succeeded.", "Kết nối WSS /relay thành công.", null, null)
                    : new CloudflaredDomainCheckItem(
                        key,
                        titleEn,
                        titleVi,
                        "fail",
                        null,
                        err ?? "WSS /relay handshake failed.",
                        err ?? "Kết nối WSS /relay thất bại.",
                        "Enable WebSockets in Cloudflare Dashboard -> Network -> WebSockets.",
                        "Hãy bật WebSockets trong Cloudflare Dashboard -> Network -> WebSockets.");
            }

            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Origin", origin);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            await ws.ConnectAsync(wssUri, timeoutCts.Token).ConfigureAwait(false);
            try
            {
                if (ws.State == WebSocketState.Open)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "check", CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
            }

            return new CloudflaredDomainCheckItem(
                key,
                titleEn,
                titleVi,
                "pass",
                StatusCodes.Status101SwitchingProtocols,
                "WSS /relay upgrade succeeded.",
                "Kết nối WSS /relay thành công.",
                null,
                null);
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or TaskCanceledException or OperationCanceledException or SocketException or AuthenticationException)
        {
            var (detailEn, detailVi, _, _) = DescribeNetworkException(ex);
            return new CloudflaredDomainCheckItem(
                key,
                titleEn,
                titleVi,
                "fail",
                null,
                detailEn,
                detailVi,
                "Enable WebSockets in Cloudflare Dashboard -> Network -> WebSockets and verify the tunnel routes /relay.",
                "Hãy bật WebSockets trong Cloudflare Dashboard -> Network -> WebSockets và kiểm tra tunnel chuyển tiếp /relay.");
        }
    }

    private static (string DetailEn, string DetailVi, string RemEn, string RemVi) DescribeNetworkException(Exception ex)
    {
        if (ex is TaskCanceledException or OperationCanceledException)
        {
            return (
                "Request timed out (offline or tunnel unreachable).",
                "Hết thời gian chờ kết nối (mất mạng hoặc không tới được tunnel).",
                "Check Internet connection, DNS record in Cloudflare, and make sure the tunnel is running.",
                "Kiểm tra kết nối Internet, bản ghi DNS trên Cloudflare và đảm bảo tunnel đang chạy.");
        }

        if (ex is AuthenticationException)
        {
            return (
                "HTTPS/TLS certificate check failed.",
                "Kiểm tra chứng chỉ HTTPS/TLS thất bại.",
                "Wait a minute for Cloudflare Universal SSL to activate on your domain.",
                "Đợi 1–2 phút để chứng chỉ Universal SSL của Cloudflare kích hoạt cho tên miền.");
        }

        return (
            $"Connection failed ({ex.Message}).",
            $"Kết nối thất bại ({ex.Message}).",
            "Verify DNS points to Cloudflare Tunnel, Internet is online, and cloudflared is connected.",
            "Kiểm tra DNS đã trỏ vào Cloudflare Tunnel, có mạng Internet và cloudflared đang kết nối.");
    }

    private static bool ContainsAny(string? text, params string[] needles)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string DetectProcessErrorSummary(IEnumerable<string> lines, int exitCode)
    {
        var joined = string.Join('\n', lines);
        if (ContainsAny(joined, "unauthorized", "invalid tunnel token", "provided tunnel token is not valid", "failed to decode"))
        {
            return "cloudflared rejected the tunnel token (unauthorized).";
        }

        if (ContainsAny(joined, "unable to reach", "no such host", "network is unreachable", "context deadline exceeded"))
        {
            return "cloudflared could not reach Cloudflare (offline or network unreachable).";
        }

        return $"cloudflared exited with code {exitCode}.";
    }

    private static void TerminateProcess(Process toStop)
    {
        try
        {
            if (!toStop.HasExited)
            {
                toStop.Kill(entireProcessTree: true);
                toStop.WaitForExit(3000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
        finally
        {
            toStop.Dispose();
        }
    }

    private void ObserveLine(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var sanitized = raw.Trim();
        lock (this._gate)
        {
            if (sanitized.Contains("--token", StringComparison.OrdinalIgnoreCase)
                || sanitized.Contains("TUNNEL_TOKEN", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(this._activeToken) && sanitized.Contains(this._activeToken, StringComparison.Ordinal)))
            {
                sanitized = "[redacted tunnel token]";
            }
            else if (Base64JsonTokenRegex.IsMatch(sanitized))
            {
                sanitized = Base64JsonTokenRegex.Replace(sanitized, "[redacted]");
            }

            if (this._recent.Count >= MaxLogLines)
            {
                this._recent.Dequeue();
            }

            this._recent.Enqueue(sanitized);

            if (this._mode == "quick" && this._publicUrl is null && TryExtractQuickTunnelUrl(sanitized) is { } url)
            {
                this._publicUrl = url;
            }

            if (!this._intentionalStop && this._process is { HasExited: true } exitedProc && exitedProc.ExitCode != 0)
            {
                this._error = DetectProcessErrorSummary(this._recent, exitedProc.ExitCode);
            }
        }
    }

    public void Dispose()
    {
        if (this._disposed)
        {
            return;
        }

        this._disposed = true;
        try
        {
            this.StopAsync().GetAwaiter().GetResult();
        }
        catch
        {
        }
    }
}
