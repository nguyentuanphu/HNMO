// <copyright file="ServerIncidentTelemetry.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

/// <summary>
/// Canonical incident categories accepted by Hub <c>POST /api/telemetry/incident</c>.
/// </summary>
public static class ServerIncidentCategory
{
    /// <summary>Unhandled exceptions and fatal process crashes.</summary>
    public const string Crash = "crash";

    /// <summary>Network or protocol anomalies such as <c>f3 03</c> select-character timeouts.</summary>
    public const string NetworkProtocol = "network_protocol";

    /// <summary>Gameplay invariant violations such as alive <c>HP &lt;= 0</c> or tick stalls &gt; 2s.</summary>
    public const string GameplayBug = "gameplay_bug";

    /// <summary>Security anomalies such as integrity tamper, packet floods, or economy spikes.</summary>
    public const string SecurityAnomaly = "security_anomaly";
}

/// <summary>
/// Redacted, zero-PII incident payload sent to Hub <c>POST /api/telemetry/incident</c>.
/// Uses explicit <see cref="JsonPropertyNameAttribute"/> and a parameterless constructor for Obfuscar compatibility.
/// </summary>
public sealed class ServerIncidentPayload
{
    /// <summary>Gets or sets the payload schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the anonymous 16-hex installation identifier.</summary>
    [JsonPropertyName("installId")]
    public string InstallId { get; set; } = string.Empty;

    /// <summary>Gets or sets the incident category (<see cref="ServerIncidentCategory"/>).</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    /// <summary>Gets or sets the severity (<c>P0</c>, <c>P1</c>, or <c>P2</c>).</summary>
    [JsonPropertyName("severity")]
    public string Severity { get; set; } = "P1";

    /// <summary>Gets or sets the reporting component (<c>server</c>).</summary>
    [JsonPropertyName("component")]
    public string Component { get; set; } = "server";

    /// <summary>Gets or sets the server version.</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = "unknown";

    /// <summary>Gets or sets the release channel (<c>canary</c>, <c>rc</c>, <c>beta</c>, or <c>stable</c>).</summary>
    [JsonPropertyName("channel")]
    public string Channel { get; set; } = "stable";

    /// <summary>Gets or sets the active season key.</summary>
    [JsonPropertyName("season")]
    public string Season { get; set; } = "s6";

    /// <summary>Gets or sets the OS/architecture platform string.</summary>
    [JsonPropertyName("platform")]
    public string Platform { get; set; } = string.Empty;

    /// <summary>Gets or sets the normalized incident code.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets or sets the deterministic 64-char lowercase SHA-256 hex fingerprint.</summary>
    [JsonPropertyName("errorFingerprint")]
    public string ErrorFingerprint { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC ISO-8601 timestamp.</summary>
    [JsonPropertyName("occurredAtUtc")]
    public string OccurredAtUtc { get; set; } = string.Empty;

    /// <summary>Gets or sets the redacted summary text.</summary>
    [JsonPropertyName("summaryRedacted")]
    public string SummaryRedacted { get; set; } = string.Empty;

    /// <summary>Gets or sets the redacted, allow-listed context key-value pairs.</summary>
    [JsonPropertyName("contextRedacted")]
    public Dictionary<string, string> ContextRedacted { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Non-blocking, rate-limited, redacted server auto-incident reporter sending to Hub <c>POST /api/telemetry/incident</c>.
/// On by default (<see cref="MaintenanceSettings.AutoIncidentReportEnabled"/>, read again for every
/// report, so the switch acts at once). <c>Telemetry:AutoIncidentReport=false</c>, <c>HNMO_TELEMETRY_AUTO_REPORT=0</c> and
/// <c>HNMO_DEVELOPER_HUB=off</c> forbid it whatever the switch says; nothing but the switch turns it on.
/// </summary>
public sealed partial class ServerIncidentTelemetry : IHostedService, IDisposable
{
    /// <summary>Maximum payload size in UTF-8 bytes (<c>64 KB</c>).</summary>
    public const int MaxPayloadBytes = 65_536;

    /// <summary>Maximum HTTP delivery timeout (<c>4,000 ms</c>).</summary>
    public static readonly TimeSpan DefaultHttpTimeout = TimeSpan.FromMilliseconds(4_000);

    private const int QueueCapacity = 64;

    // The hub refuses a longer summary.
    private const int MaxSummaryLength = 512;
    private const int DefaultMaxPerMinute = 10;
    private const int DefaultMaxPerHour = 100;
    private static readonly TimeSpan DefaultFingerprintCooldown = TimeSpan.FromSeconds(60);

    private static readonly string[] ForbiddenContextTokens =
    [
        "password", "pwd", "token", "ticket", "cookie", "session", "secret",
        "apikey", "api_key", "email", "ip", "account", "chat", "connection",
        "giftcode", "referral", "cashshop", "cash_shop", "revenue", "path",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    private static readonly Lazy<string> DefaultInstallId = new(CreateAnonymousInstallId);
    private static ServerIncidentTelemetry? _defaultInstance;

    private readonly Channel<ServerIncidentPayload> _queue;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IConfiguration? _configuration;
    private readonly Func<bool>? _autoReportSettingProvider;
    private readonly Func<string> _hubUrlProvider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeSpan _fingerprintCooldown;
    private readonly int _maxPerMinute;
    private readonly int _maxPerHour;

    private readonly Lock _rateLock = new();
    private readonly Queue<DateTimeOffset> _minuteWindow = new();
    private readonly Queue<DateTimeOffset> _hourWindow = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _recentFingerprints = new(StringComparer.Ordinal);
    private readonly Lock _workerLock = new();

    private CancellationTokenSource? _workerCts;
    private Task? _workerTask;
    private int _disposed;
    private int _pending;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerIncidentTelemetry"/> class.
    /// </summary>
    /// <param name="configuration">Optional configuration for <c>Telemetry:AutoIncidentReport</c>.</param>
    /// <param name="httpClient">Optional HTTP client (for testing; defaults to a 4s-timeout client).</param>
    /// <param name="hubUrlProvider">Optional Hub base URL provider (defaults to <see cref="DeveloperHubAddress.Url"/>).</param>
    /// <param name="utcNow">Optional clock provider for deterministic tests.</param>
    /// <param name="fingerprintCooldown">Optional per-fingerprint dedupe cooldown.</param>
    /// <param name="maxPerMinute">Optional per-minute rate limit.</param>
    /// <param name="maxPerHour">Optional per-hour rate limit.</param>
    /// <param name="autoReportSettingProvider">The host's switch; without one, nothing is ever sent.</param>
    public ServerIncidentTelemetry(
        IConfiguration? configuration = null,
        HttpClient? httpClient = null,
        Func<string>? hubUrlProvider = null,
        Func<DateTimeOffset>? utcNow = null,
        TimeSpan? fingerprintCooldown = null,
        int maxPerMinute = DefaultMaxPerMinute,
        int maxPerHour = DefaultMaxPerHour,
        Func<bool>? autoReportSettingProvider = null)
    {
        this._configuration = configuration;
        this._autoReportSettingProvider = autoReportSettingProvider;
        this._ownsHttpClient = httpClient is null;
        this._httpClient = httpClient ?? CreateDefaultHttpClient();
        this._hubUrlProvider = hubUrlProvider ?? (() => DeveloperHubAddress.Url);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._fingerprintCooldown = fingerprintCooldown ?? DefaultFingerprintCooldown;
        this._maxPerMinute = Math.Max(1, maxPerMinute);
        this._maxPerHour = Math.Max(this._maxPerMinute, maxPerHour);
        this._queue = Channel.CreateBounded<ServerIncidentPayload>(new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // TryWrite then says when a report didn't fit
            SingleReader = true,
            SingleWriter = false,
        });
    }

    /// <summary>Gets the process-wide default reporter instance.</summary>
    public static ServerIncidentTelemetry Default
    {
        get
        {
            if (_defaultInstance is not null)
            {
                return _defaultInstance;
            }

            var created = new ServerIncidentTelemetry(autoReportSettingProvider: HostSwitch());
            return Interlocked.CompareExchange(ref _defaultInstance, created, null) ?? _defaultInstance;
        }
    }

    /// <summary>Gets a value indicating whether automatic incident reporting is currently enabled.</summary>
    public bool IsEnabled
        => Volatile.Read(ref this._disposed) == 0 && !this.IsForbidden && this.ReadSwitch();

    /// <summary>
    /// Gets a value indicating whether the start settings of this server forbid the reports, so that the host's switch
    /// can't turn them on.
    /// </summary>
    public bool IsForbidden
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this._hubUrlProvider()))
            {
                return true;
            }

            var envOptOut = Environment.GetEnvironmentVariable("HNMO_TELEMETRY_AUTO_REPORT");
            if (!string.IsNullOrWhiteSpace(envOptOut))
            {
                var trimmed = envOptOut.Trim();
                if (trimmed.Equals("0", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("false", StringComparison.OrdinalIgnoreCase)
                    || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (this._configuration is not null)
            {
                var raw = this._configuration["Telemetry:AutoIncidentReport"];
                if (!string.IsNullOrWhiteSpace(raw) && bool.TryParse(raw.Trim(), out var configured) && !configured)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Creates a reader of the host's switch in the save folder that all seasons of a server share. The file is only read
    /// again after it changed. A switch which can't be read counts as off.
    /// </summary>
    /// <param name="saveDirectory">The save folder; <see langword="null"/> for the folder of the host settings.</param>
    /// <returns>The reader, for the constructor.</returns>
    public static Func<bool> HostSwitch(string? saveDirectory = null)
    {
        var directory = saveDirectory
            ?? Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))
            ?? AppContext.BaseDirectory;
        var file = Path.Combine(directory, "host-settings.json");
        Tuple<DateTime, long, bool>? last = null;
        return () =>
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return true;
            }

            var known = Volatile.Read(ref last);
            if (known is not null && known.Item1 == info.LastWriteTimeUtc && known.Item2 == info.Length)
            {
                return known.Item3;
            }

            var isOn = MaintenanceSettings.Load(directory, out var readFailed).AutoIncidentReportEnabled;
            if (readFailed)
            {
                return known?.Item3 ?? false;
            }

            // A file that was just being written is not cached yet; only a settled one is kept.
            if (DateTime.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromSeconds(2))
            {
                Volatile.Write(ref last, Tuple.Create(info.LastWriteTimeUtc, info.Length, isOn));
            }

            return isOn;
        };
    }

    /// <summary>
    /// Configures the process-wide <see cref="Default"/> instance (used by DI startup).
    /// </summary>
    /// <param name="instance">The configured reporter instance.</param>
    public static void ConfigureDefault(ServerIncidentTelemetry instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Interlocked.Exchange(ref _defaultInstance, instance);
    }

    /// <summary>
    /// Redacts sensitive secrets, credentials, emails, raw IPs, local paths, and excluded business terms.
    /// </summary>
    /// <param name="rawText">Raw input text.</param>
    /// <returns>Redacted text safe for telemetry transmission.</returns>
    public static string RedactSensitiveText(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return string.Empty;
        }

        var text = HostDiagnosticsBundleBuilder.RedactSensitiveText(rawText);
        text = IpV6AddressRegex().Replace(text, "[REDACTED_IP]");
        text = WindowsProfilePathRegex().Replace(text, "[REDACTED_PATH]");
        text = WindowsPathRegex().Replace(text, "[REDACTED_PATH]");
        text = UncPathRegex().Replace(text, "[REDACTED_PATH]");
        text = UnixHomePathRegex().Replace(text, "[REDACTED_PATH]");
        text = InlineKeySecretRegex().Replace(text, "$1=[REDACTED]");
        return text;
    }

    /// <summary>
    /// Computes the deterministic 64-character lowercase SHA-256 hex fingerprint.
    /// </summary>
    /// <param name="category">Incident category.</param>
    /// <param name="component">Reporting component.</param>
    /// <param name="code">Incident code.</param>
    /// <param name="topFrameOrRule">Top stack frame or rule identifier.</param>
    /// <returns>64-character lowercase SHA-256 hex string.</returns>
    public static string ComputeFingerprint(string category, string component, string code, string? topFrameOrRule)
    {
        var normalized = string.Concat(
            (category ?? string.Empty).Trim().ToLowerInvariant(),
            "|",
            (component ?? string.Empty).Trim().ToLowerInvariant(),
            "|",
            (code ?? string.Empty).Trim().ToUpperInvariant(),
            "|",
            (topFrameOrRule ?? string.Empty).Trim());
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Serializes a payload to UTF-8 JSON while enforcing the strict <see cref="MaxPayloadBytes"/> (64 KB) cap.
    /// </summary>
    /// <param name="payload">The payload to serialize.</param>
    /// <returns>UTF-8 JSON bytes guaranteed to be <c>&lt;= 65,536</c> bytes.</returns>
    public static byte[] SerializeBounded(ServerIncidentPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        if (bytes.Length <= MaxPayloadBytes)
        {
            return bytes;
        }

        var trimmed = new ServerIncidentPayload
        {
            SchemaVersion = payload.SchemaVersion,
            InstallId = payload.InstallId,
            Category = payload.Category,
            Severity = payload.Severity,
            Component = payload.Component,
            Version = payload.Version,
            Channel = payload.Channel,
            Season = payload.Season,
            Platform = payload.Platform,
            Code = payload.Code,
            ErrorFingerprint = payload.ErrorFingerprint,
            OccurredAtUtc = payload.OccurredAtUtc,
            SummaryRedacted = payload.SummaryRedacted.Length > 2048
                ? payload.SummaryRedacted[..2048]
                : payload.SummaryRedacted,
            ContextRedacted = new Dictionary<string, string>(StringComparer.Ordinal),
        };

        bytes = JsonSerializer.SerializeToUtf8Bytes(trimmed, JsonOptions);
        if (bytes.Length <= MaxPayloadBytes)
        {
            return bytes;
        }

        trimmed.SummaryRedacted = trimmed.SummaryRedacted.Length > 256 ? trimmed.SummaryRedacted[..256] : string.Empty;
        return JsonSerializer.SerializeToUtf8Bytes(trimmed, JsonOptions);
    }

    /// <summary>Reports an unhandled exception (<c>crash</c>).</summary>
    /// <param name="exception">The exception, if available.</param>
    /// <param name="code">Normalized crash code.</param>
    /// <param name="isTerminating">Whether the process is terminating.</param>
    /// <returns><c>true</c> if queued; <c>false</c> if disabled, rate-limited, or queue full.</returns>
    public bool ReportCrash(Exception? exception, string code = "UNHANDLED_EXCEPTION", bool isTerminating = false)
    {
        // The wrapper of a task is the same for every fault; what happened is inside.
        exception = exception is AggregateException wrapper ? wrapper.Flatten().InnerExceptions.FirstOrDefault() ?? exception : exception;
        var exType = exception?.GetType().Name ?? "UnknownException";
        var topFrame = ExtractTopFrame(exception) ?? exType;

        // The message isn't sent: it can hold names of accounts, characters and files.
        var rawSummary = exception is null
            ? $"Unhandled exception ({code})."
            : $"{exType} {topFrame}";
        var context = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["exceptionType"] = exType,
            ["terminating"] = isTerminating ? "true" : "false",
        };
        return this.TryReport(ServerIncidentCategory.Crash, "P0", code, rawSummary, topFrame, context);
    }

    /// <summary>Reports a network/protocol incident (<c>network_protocol</c>).</summary>
    /// <param name="code">Normalized protocol code.</param>
    /// <param name="summary">Incident summary.</param>
    /// <param name="context">Optional context attributes.</param>
    /// <returns><c>true</c> if queued.</returns>
    public bool ReportNetworkProtocol(string code, string summary, IReadOnlyDictionary<string, string>? context = null)
        => this.TryReport(ServerIncidentCategory.NetworkProtocol, "P1", code, summary, code, context);

    /// <summary>Reports a gameplay invariant trip (<c>gameplay_bug</c>).</summary>
    /// <param name="code">Normalized gameplay bug code.</param>
    /// <param name="summary">Incident summary.</param>
    /// <param name="context">Optional context attributes.</param>
    /// <returns><c>true</c> if queued.</returns>
    public bool ReportGameplayBug(string code, string summary, IReadOnlyDictionary<string, string>? context = null)
        => this.TryReport(ServerIncidentCategory.GameplayBug, "P1", code, summary, code, context);

    /// <summary>Reports a security/tamper/flood/economy anomaly (<c>security_anomaly</c>).</summary>
    /// <param name="code">Normalized security anomaly code.</param>
    /// <param name="summary">Incident summary.</param>
    /// <param name="context">Optional context attributes.</param>
    /// <param name="severity">Severity (<c>P0</c> or <c>P1</c>).</param>
    /// <returns><c>true</c> if queued.</returns>
    public bool ReportSecurityAnomaly(string code, string summary, IReadOnlyDictionary<string, string>? context = null, string severity = "P0")
        => this.TryReport(ServerIncidentCategory.SecurityAnomaly, severity, code, summary, code, context);

    /// <summary>Optional callback suppressing telemetry reports for Hub-signed developer machines.</summary>
    public static Func<bool>? SuppressForDeveloperMachine { get; set; }

    /// <summary>
    /// Enqueues a redacted incident report without blocking the caller.
    /// </summary>
    /// <param name="category">One of <see cref="ServerIncidentCategory"/>.</param>
    /// <param name="severity">Severity (<c>P0</c>, <c>P1</c>, <c>P2</c>).</param>
    /// <param name="code">Normalized incident code.</param>
    /// <param name="summary">Raw summary text (automatically redacted).</param>
    /// <param name="topFrameOrRule">Top stack frame or rule key for fingerprinting.</param>
    /// <param name="context">Optional context dictionary (forbidden keys stripped, values redacted).</param>
    /// <returns><c>true</c> if accepted into the bounded queue; <c>false</c> otherwise.</returns>
    public bool TryReport(
        string category,
        string severity,
        string code,
        string summary,
        string? topFrameOrRule = null,
        IReadOnlyDictionary<string, string>? context = null)
    {
        if (!this.IsEnabled || !IsValidCategory(category) || SuppressForDeveloperMachine?.Invoke() == true)
        {
            return false;
        }

        var normalizedCode = string.IsNullOrWhiteSpace(code) ? "UNKNOWN" : code.Trim();
        var fingerprint = ComputeFingerprint(category, "server", normalizedCode, topFrameOrRule ?? normalizedCode);
        var now = this._utcNow();

        if (!this.TryAcquireBudget(fingerprint, now))
        {
            return false;
        }

        var version = ResolveAssemblyVersion();
        var payload = new ServerIncidentPayload
        {
            SchemaVersion = 1,
            InstallId = DefaultInstallId.Value,
            Category = category,
            Severity = string.IsNullOrWhiteSpace(severity) ? "P1" : severity.Trim(),
            Component = "server",
            Version = version,
            Channel = ResolveChannel(version),
            Season = ResolveSeason(),
            Platform = ResolvePlatform(),
            Code = normalizedCode,
            ErrorFingerprint = fingerprint,
            OccurredAtUtc = now.ToString("O"),
            SummaryRedacted = Shorten(RedactSensitiveText(summary)),
            ContextRedacted = SanitizeContext(context),
        };

        this.EnsureWorkerStarted();
        Interlocked.Increment(ref this._pending);
        if (this._queue.Writer.TryWrite(payload))
        {
            return true;
        }

        Interlocked.Decrement(ref this._pending);
        return false;
    }

    /// <summary>
    /// Drains all currently queued incidents (primarily for deterministic tests). Never throws.
    /// </summary>
    /// <param name="timeout">Maximum time to wait for queued items to be sent.</param>
    /// <returns>A task representing the flush operation.</returns>
    public async Task FlushAsync(TimeSpan timeout)
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (Volatile.Read(ref this._pending) > 0 && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(15).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        this.EnsureWorkerStarted();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        this._queue.Writer.TryComplete();
        CancellationTokenSource? cts;
        Task? worker;
        lock (this._workerLock)
        {
            cts = this._workerCts;
            worker = this._workerTask;
        }

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        if (worker is not null)
        {
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Never block or throw on shutdown.
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._queue.Writer.TryComplete();
        lock (this._workerLock)
        {
            this._workerCts?.Cancel();
            this._workerCts?.Dispose();
            this._workerCts = null;
        }

        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }
    }

    private static HttpClient CreateDefaultHttpClient()
        => new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = DefaultHttpTimeout,
        };

    private static bool IsValidCategory(string category)
        => category is ServerIncidentCategory.Crash
            or ServerIncidentCategory.NetworkProtocol
            or ServerIncidentCategory.GameplayBug
            or ServerIncidentCategory.SecurityAnomaly;

    private static Dictionary<string, string> SanitizeContext(IReadOnlyDictionary<string, string>? context)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (context is null || context.Count == 0)
        {
            return result;
        }

        foreach (var (key, value) in context)
        {
            if (string.IsNullOrWhiteSpace(key) || IsForbiddenContextKey(key))
            {
                continue;
            }

            result[key] = RedactSensitiveText(value);
            if (result.Count >= 24)
            {
                break;
            }
        }

        return result;
    }

    private static bool IsForbiddenContextKey(string key)
    {
        foreach (var token in ForbiddenContextTokens)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtractTopFrame(Exception? exception)
    {
        var stack = exception?.StackTrace;
        if (string.IsNullOrWhiteSpace(stack))
        {
            return null;
        }

        var newline = stack.IndexOfAny(['\r', '\n']);
        var firstLine = newline >= 0 ? stack[..newline] : stack;
        var file = firstLine.LastIndexOf(" in ", StringComparison.Ordinal);
        return RedactSensitiveText((file > 0 ? firstLine[..file] : firstLine).Trim());
    }

    private static string Shorten(string text) => text.Length <= MaxSummaryLength ? text : text[..MaxSummaryLength];

    private static string CreateAnonymousInstallId()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexStringLower(bytes);
    }

    private static string ResolveAssemblyVersion()
    {
        var info = typeof(ServerIncidentTelemetry).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            return info.Split('+')[0];
        }

        return typeof(ServerIncidentTelemetry).Assembly.GetName().Version?.ToString() ?? "unknown";
    }

    private static string ResolveChannel(string version)
    {
        if (version.Contains("-canary", StringComparison.OrdinalIgnoreCase))
        {
            return "canary";
        }

        if (version.Contains("-rc", StringComparison.OrdinalIgnoreCase))
        {
            return "rc";
        }

        if (version.Contains("-beta", StringComparison.OrdinalIgnoreCase))
        {
            return "beta";
        }

        return "stable";
    }

    private static string ResolveSeason()
    {
        var season = Environment.GetEnvironmentVariable("HNMO_SEASON");
        return string.IsNullOrWhiteSpace(season) ? "s6" : season.Trim().ToLowerInvariant();
    }

    private static string ResolvePlatform()
    {
        var os = OperatingSystem.IsWindows() ? "windows"
            : OperatingSystem.IsMacOS() ? "macos"
            : OperatingSystem.IsLinux() ? "linux"
            : "unknown";
        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "other",
        };
        return $"{os}-{arch}";
    }

    private bool ReadSwitch()
    {
        try
        {
            return this._autoReportSettingProvider?.Invoke() == true;
        }
        catch (Exception)
        {
            return false; // a switch that can't be read is off
        }
    }

    private bool TryAcquireBudget(string fingerprint, DateTimeOffset now)
    {
        if (this._fingerprintCooldown > TimeSpan.Zero
            && this._recentFingerprints.TryGetValue(fingerprint, out var lastSeen)
            && now - lastSeen < this._fingerprintCooldown)
        {
            return false;
        }

        lock (this._rateLock)
        {
            var oneMinuteAgo = now - TimeSpan.FromMinutes(1);
            while (this._minuteWindow.Count > 0 && this._minuteWindow.Peek() <= oneMinuteAgo)
            {
                this._minuteWindow.Dequeue();
            }

            var oneHourAgo = now - TimeSpan.FromHours(1);
            while (this._hourWindow.Count > 0 && this._hourWindow.Peek() <= oneHourAgo)
            {
                this._hourWindow.Dequeue();
            }

            if (this._minuteWindow.Count >= this._maxPerMinute || this._hourWindow.Count >= this._maxPerHour)
            {
                return false;
            }

            this._minuteWindow.Enqueue(now);
            this._hourWindow.Enqueue(now);
        }

        if (this._fingerprintCooldown > TimeSpan.Zero)
        {
            this._recentFingerprints[fingerprint] = now;
            if (this._recentFingerprints.Count > 256)
            {
                var cutoff = now - this._fingerprintCooldown;
                foreach (var entry in this._recentFingerprints)
                {
                    if (entry.Value < cutoff)
                    {
                        this._recentFingerprints.TryRemove(entry.Key, out _);
                    }
                }
            }
        }

        return true;
    }

    private void EnsureWorkerStarted()
    {
        if (Volatile.Read(ref this._disposed) != 0)
        {
            return;
        }

        lock (this._workerLock)
        {
            if (this._workerTask is not null || Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            this._workerCts = new CancellationTokenSource();
            var token = this._workerCts.Token;
            this._workerTask = Task.Run(() => this.DrainLoopAsync(token), CancellationToken.None);
        }
    }

    private async Task DrainLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var payload in this._queue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await this.SendSingleAsync(payload, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref this._pending);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        catch
        {
            // Never crash background telemetry worker.
        }
    }

    private async Task SendSingleAsync(ServerIncidentPayload payload, CancellationToken cancellationToken)
    {
        try
        {
            // The host may have turned the reports off while this one waited.
            if (!this.IsEnabled)
            {
                return;
            }

            var baseUrl = this._hubUrlProvider().TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl))
            {
                return;
            }

            var endpoint = baseUrl + "/api/telemetry/incident";
            var jsonBytes = SerializeBounded(payload);
            using var content = new ByteArrayContent(jsonBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(DefaultHttpTimeout);
            using var response = await this._httpClient.PostAsync(endpoint, content, timeoutCts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Fail silently: offline/unreachable Hub must never crash or stall the server.
        }
    }

    // Folder names may hold spaces: everything up to the last separator belongs to the path.
    [GeneratedRegex(@"(?<![A-Za-z])[A-Za-z]:[\\/]+(?:[^\\/:*?""<>|\r\n]+[\\/]+)*[^\s""'<>|:]*", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPathRegex();

    // The name of the user is the last part here, so a space doesn't end it.
    [GeneratedRegex(@"(?i)(?<![A-Z])[A-Z]:[\\/]+Users[\\/]+[^\\/:*?""<>|\r\n]+(?:[\\/]+[^\\/:*?""<>|\r\n]+(?=[\\/]))*(?:[\\/]+[^\s""'<>|:]*)?", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsProfilePathRegex();

    // "::" or six groups and more; two colons alone are a time of the day.
    [GeneratedRegex(@"(?<![\w:])(?=[0-9A-Fa-f:]*[0-9A-Fa-f])(?:(?=[0-9A-Fa-f:]*::)[0-9A-Fa-f:]{3,}|(?:[0-9A-Fa-f]{1,4}:){5,7}[0-9A-Fa-f]{1,4})(?:%\w+)?(?![\w:])", RegexOptions.CultureInvariant)]
    private static partial Regex IpV6AddressRegex();

    [GeneratedRegex(@"\\\\[^\s""'<>|]+", RegexOptions.CultureInvariant)]
    private static partial Regex UncPathRegex();

    [GeneratedRegex(@"/(?:Users|home|var|etc|opt|srv|root|tmp)/[^\s""'<>|]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixHomePathRegex();

    [GeneratedRegex(@"(?i)\b(id|pw|password|pwd|ticket|cookie|session|token|secret|api[_-]?key|giftcode|referral|cashshop|revenue)\s*[:=]\s*[^\s;,&""']+", RegexOptions.CultureInvariant)]
    private static partial Regex InlineKeySecretRegex();
}
