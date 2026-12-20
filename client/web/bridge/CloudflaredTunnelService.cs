using System.Diagnostics;
using System.Text.RegularExpressions;
using HNMO.Integrity;

internal sealed record CloudflaredTunnelStatus(
    bool Installed,
    string? BinaryPath,
    bool Running,
    string? Mode,
    string? PublicUrl,
    string? Error,
    DateTimeOffset? StartedAtUtc,
    IReadOnlyList<string> RecentLines);

internal sealed record CloudflaredStartRequest(string? Mode, string? Token, string? PublicUrl);

/// <summary>
/// Manages an optional <c>cloudflared</c> outbound tunnel so residential or single-VPS hosts can publish
/// HNMO Web + WebSocket <c>/relay</c> over HTTPS/WSS without router HTTP port-forwarding (Profile B / A5).
/// </summary>
internal sealed class CloudflaredTunnelService : IDisposable
{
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
    private string? _mode;
    private string? _publicUrl;
    private string? _error;
    private string? _activeToken;
    private DateTimeOffset? _startedAtUtc;
    private bool _intentionalStop;
    private bool _disposed;

    public CloudflaredTunnelService(string contentRoot, ILogger logger, Func<bool>? isAutoTunnelAllowed = null)
    {
        this._contentRoot = contentRoot;
        this._logger = logger;
        this._isAutoTunnelAllowed = isAutoTunnelAllowed;
    }

    internal bool IsAutoTunnelAllowed()
        => this._isAutoTunnelAllowed is not null
            ? this._isAutoTunnelAllowed()
            : BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:auto-tunnel", Path.Combine(this._contentRoot, "save"));

    public CloudflaredTunnelStatus GetStatus()
    {
        var binary = FindBinaryPath(this._contentRoot);
        var allowed = this.IsAutoTunnelAllowed();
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
                this._error = "Auto-tunnel (whitelabel-classic:auto-tunnel) is disabled by Hub feature policy or host pause.";
            }

            var running = allowed && this._process is { HasExited: false };
            status = new CloudflaredTunnelStatus(
                Installed: binary is not null,
                BinaryPath: binary,
                Running: running,
                Mode: this._mode,
                PublicUrl: this._publicUrl,
                Error: !allowed ? (this._error ?? "Auto-tunnel (whitelabel-classic:auto-tunnel) is disabled by Hub feature policy or host pause.") : this._error,
                StartedAtUtc: running ? this._startedAtUtc : null,
                RecentLines: [.. this._recent]);
        }

        if (disallowedProcess is not null)
        {
            TerminateProcess(disallowedProcess);
        }

        return status;
    }

    internal static string? ValidateStartRequest(string mode, string? token, string? publicUrl, out string? normalizedUrl)
    {
        normalizedUrl = null;
        if (mode is not ("quick" or "named"))
        {
            return "Tunnel mode must be 'quick' or 'named'.";
        }

        if (mode == "named")
        {
            var trimmedToken = token?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedToken))
            {
                return "A Cloudflare Tunnel token is required for named tunnel mode.";
            }

            if (trimmedToken.Length > 2048 || trimmedToken.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\''))
            {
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

    public async Task<(bool Ok, int StatusCode, string? Error, CloudflaredTunnelStatus Status)> StartAsync(
        int webPort,
        string? mode,
        string? token,
        string? publicUrl,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(this._disposed, this);

        if (!this.IsAutoTunnelAllowed())
        {
            await this.StopAsync().ConfigureAwait(false);
            return (
                false,
                StatusCodes.Status403Forbidden,
                "Auto-tunnel (whitelabel-classic:auto-tunnel) is disabled by Hub feature policy or host pause.",
                this.GetStatus());
        }

        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "quick" : mode.Trim().ToLowerInvariant();
        var validationError = ValidateStartRequest(normalizedMode, token, publicUrl, out var normalizedUrl);
        if (validationError is not null)
        {
            return (false, StatusCodes.Status400BadRequest, validationError, this.GetStatus());
        }

        var binary = FindBinaryPath(this._contentRoot);
        if (binary is null)
        {
            return (
                false,
                StatusCodes.Status409Conflict,
                "cloudflared is not installed. Install Cloudflare Tunnel (cloudflared) or place it next to HNMO, then try again.",
                this.GetStatus());
        }

        await this.StopAsync().ConfigureAwait(false);

        var startInfo = BuildStartInfo(binary, webPort, normalizedMode, token);

        Process proc;
        lock (this._gate)
        {
            ObjectDisposedException.ThrowIf(this._disposed, this);
            this._recent.Clear();
            this._error = null;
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
                    }
                }
            };

            if (!proc.Start())
            {
                proc.Dispose();
                this._error = "Could not start cloudflared.";
                return (false, StatusCodes.Status500InternalServerError, this._error, this.GetStatus());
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
            return (false, StatusCodes.Status502BadGateway, current.Error, current);
        }

        return (true, StatusCodes.Status200OK, null, current);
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
