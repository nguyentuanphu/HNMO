using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Integrity;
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
    string? ErrorKey = null);

internal sealed record CloudflaredStartRequest(string? Mode, string? Token, string? PublicUrl);

/// <summary>
/// Manages an optional <c>cloudflared</c> outbound tunnel so residential or single-VPS hosts can publish
/// HNMO Web + WebSocket <c>/relay</c> over HTTPS/WSS without router HTTP port-forwarding (Profile B / A5).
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

    private readonly string _contentRoot;
    private readonly ILogger _logger;
    private readonly Func<bool>? _isAutoTunnelAllowed;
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

    public CloudflaredTunnelService(string contentRoot, ILogger logger, Func<bool>? isAutoTunnelAllowed = null, Func<string, bool>? isHostFunctionAllowed = null)
    {
        this._isHostFunctionAllowed = isHostFunctionAllowed ?? (key => SavedHostRules.IsAllowed(key, Path.Combine(contentRoot, "save")));
        this._contentRoot = contentRoot;
        this._logger = logger;
        this._isAutoTunnelAllowed = isAutoTunnelAllowed;
    }

    internal bool IsAutoTunnelAllowed()
        => this._isAutoTunnelAllowed is not null
            ? this._isAutoTunnelAllowed()
            : BridgeRuntimeFeaturePolicy.IsFeatureAllowed(AutoTunnelFeatureId, Path.Combine(this._contentRoot, "save"));

    /// <summary>Whether this host may have such an address: any public one, or for "named" its own domain.</summary>
    private bool IsHostFunctionAllowed(string? mode)
        => this._isHostFunctionAllowed(mode == "named" ? HostFeatureKeys.OwnDomain : HostFeatureKeys.PublicWebAddress);

    private (string Text, string Key) DescribeRefusal(string? mode)
        => this.IsHostFunctionAllowed(mode) ? (AutoTunnelDisabledText, AutoTunnelDisabledKey) : (NeedsGoogleAccountText, NeedsGoogleAccountKey);

    public CloudflaredTunnelStatus GetStatus()
    {
        var binary = FindBinaryPath(this._contentRoot);
        var mode = this._mode;
        var allowed = this.IsAutoTunnelAllowed() && this.IsHostFunctionAllowed(mode);
        var (refusalText, refusalKey) = allowed ? (AutoTunnelDisabledText, AutoTunnelDisabledKey) : this.DescribeRefusal(mode);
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
                ErrorKey: !allowed ? (this._error is null ? refusalKey : this._errorKey) : this._errorKey);
        }

        if (disallowedProcess is not null)
        {
            TerminateProcess(disallowedProcess);
        }

        return status;
    }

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
            var trimmedToken = token?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedToken))
            {
                messageKey = TunnelTokenRequiredKey;
                return "A Cloudflare Tunnel token is required for named tunnel mode.";
            }

            if (trimmedToken.Length > 2048 || trimmedToken.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\''))
            {
                messageKey = TunnelTokenInvalidKey;
                return "Cloudflare Tunnel token contains invalid characters.";
            }

            if (!string.IsNullOrWhiteSpace(publicUrl))
            {
                var raw = publicUrl.Trim();
                if (!raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    raw = "https://" + raw;
                }

                if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || !string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(uri.Host))
                {
                    messageKey = TunnelInvalidPublicUrlKey;
                    return "Public tunnel hostname/URL must be a valid HTTPS domain.";
                }

                normalizedUrl = uri.GetLeftPart(UriPartial.Authority);
            }
        }

        return null;
    }

    internal static string[] BuildArguments(int webPort, string mode, string? token)
    {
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
        var explicitPath = overridePath ?? Environment.GetEnvironmentVariable("HNMO_CLOUDFLARED_PATH");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var trimmed = explicitPath.Trim();
            if (exists(trimmed))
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

    public async Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status, string? MessageKey)> StartAsync(
        int webPort,
        string? mode,
        string? token,
        string? publicUrl,
        CancellationToken cancellationToken)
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

        var binary = FindBinaryPath(this._contentRoot);
        if (binary is null)
        {
            return (
                false,
                StatusCodes.Status409Conflict,
                "cloudflared is not installed. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.",
                this.GetStatus(),
                CloudflaredNotInstalledKey);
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
                        this._error = $"cloudflared exited with code {proc.ExitCode}.";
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

            if (this._recent.Count >= MaxLogLines)
            {
                this._recent.Dequeue();
            }

            this._recent.Enqueue(sanitized);

            if (this._mode == "quick" && this._publicUrl is null && TryExtractQuickTunnelUrl(sanitized) is { } url)
            {
                this._publicUrl = url;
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
