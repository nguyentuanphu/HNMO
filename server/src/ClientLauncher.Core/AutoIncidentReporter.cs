// <copyright file="AutoIncidentReporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Supported automatic incident telemetry categories.
/// </summary>
public enum IncidentCategory
{
    /// <summary>Unhandled crashes and exit codes.</summary>
    Crash,

    /// <summary>Network or protocol framing failures.</summary>
    NetworkProtocol,

    /// <summary>Runtime gameplay invariant violations.</summary>
    GameplayBug,

    /// <summary>Integrity, copyright seal, or security anomalies.</summary>
    SecurityAnomaly,
}

/// <summary>
/// Non-blocking automatic incident reporter (<c>POST /api/telemetry/incident</c>) with strict
/// PII/secret redaction, <c>&lt;= 64 KB</c> payload cap, <c>&lt;= 4,000 ms</c> timeout, and ON by default unless the
/// player or environment turned it off (<c>HNMO_TELEMETRY_AUTO_REPORT=0</c>, <c>HNMO_DEVELOPER_HUB=off</c>).
/// </summary>
public sealed partial class AutoIncidentReporter
{
    /// <summary>Default Hub incident telemetry endpoint.</summary>
    public const string DefaultEndpointUrl = "https://hnmo.au/api/telemetry/incident";

    /// <summary>Maximum serialized UTF-8 payload size (64 KB).</summary>
    public const int MaxPayloadBytes = 65_536;

    /// <summary>Hard HTTP timeout for non-blocking fire-and-forget reporting.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(4000);

    /// <summary>Maximum time launcher shutdown/early-exit waits for background handoff spool uploads.</summary>
    public static readonly TimeSpan StartupFlushWaitBudget = TimeSpan.FromSeconds(3);

    private static readonly string[] ForbiddenContextKeys =
    [
        "password",
        "token",
        "ticket",
        "cookie",
        "email",
        "giftcode",
        "referral",
        "cashshop",
        "revenue",
        "connectionstring",
    ];

    // The hub refuses a longer summary.
    private const int MaxSummaryLength = 512;

    private readonly HttpClient _httpClient;
    private readonly string _endpointUrl;
    private readonly string _installId;
    private readonly string _version;
    private readonly bool _enabled;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutoIncidentReporter"/> class.
    /// </summary>
    /// <param name="httpClient">HTTP client used for reporting.</param>
    /// <param name="installId">Anonymous 16..32-hex install identifier.</param>
    /// <param name="version">Launcher version string.</param>
    /// <param name="explicitSetting">Optional <c>Telemetry:AutoIncidentReport</c> setting.</param>
    /// <param name="endpointUrl">Optional endpoint override.</param>
    /// <param name="timeout">Optional timeout (clamped to <c>&lt;= 4000ms</c>).</param>
    /// <param name="getEnvironmentVariable">Optional env lookup for tests.</param>
    public AutoIncidentReporter(
        HttpClient httpClient,
        string installId,
        string version,
        bool? explicitSetting = null,
        string? endpointUrl = null,
        TimeSpan? timeout = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        this._httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this._installId = string.IsNullOrWhiteSpace(installId) ? "0000000000000000" : installId.Trim();
        this._version = string.IsNullOrWhiteSpace(version) ? "unknown" : version.Trim();
        this._enabled = IsAutoReportEnabled(this._version, explicitSetting, getEnvironmentVariable);
        this._endpointUrl = string.IsNullOrWhiteSpace(endpointUrl) ? DefaultEndpointUrl : endpointUrl.Trim();
        this._timeout = timeout is { } t && t > TimeSpan.Zero && t <= DefaultTimeout ? t : DefaultTimeout;
    }

    /// <summary>Gets a value indicating whether automatic incident reporting is enabled.</summary>
    public bool IsEnabled => this._enabledProvider?.Invoke() ?? this._enabled;

    private Func<bool>? _enabledProvider;

    /// <summary>
    /// Creates a default <see cref="AutoIncidentReporter"/> using the current assembly version
    /// and a random 16-hex <c>installId</c>, which says nothing about the computer or its user.
    /// Reads <see cref="AutoReportPreference.IsEnabled"/> live unless <paramref name="explicitSetting"/> is supplied.
    /// </summary>
    public static AutoIncidentReporter CreateDefault(
        HttpClient? httpClient = null,
        string? version = null,
        bool? explicitSetting = null,
        string? endpointUrl = null,
        Func<bool>? enabledProvider = null)
    {
        var resolvedVersion = string.IsNullOrWhiteSpace(version)
            ? ServerCatalog.GetAssemblyVersion(typeof(AutoIncidentReporter).Assembly)
            : version.Trim();
        var installId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var reporter = new AutoIncidentReporter(
            httpClient ?? new HttpClient { Timeout = DefaultTimeout },
            installId,
            resolvedVersion,
            explicitSetting ?? enabledProvider?.Invoke(),
            endpointUrl: endpointUrl);
        if (enabledProvider is not null)
        {
            reporter._enabledProvider = () => IsAutoReportEnabled(resolvedVersion, enabledProvider());
        }

        return reporter;
    }

    /// <summary>
    /// Registers <see cref="AppDomain.UnhandledException"/> and <see cref="TaskScheduler.UnobservedTaskException"/>
    /// hooks to enqueue redacted crash telemetry without blocking shutdown.
    /// </summary>
    public void RegisterUnhandledExceptionHooks()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // The process ends right after this handler, and the report with it, if it isn't waited for.
            this.ReportCrashAsync(args.ExceptionObject as Exception, "P0").Wait(DefaultTimeout);
        };

        TaskScheduler.UnobservedTaskException += (_, args) => _ = this.ReportCrashAsync(args.Exception, "P1");
    }

    /// <summary>
    /// Reports a fault with its type and place. The message isn't sent: it can hold names of accounts, computers and files.
    /// </summary>
    /// <param name="exception">The fault.</param>
    /// <param name="severity">Severity (<c>P0</c> or <c>P1</c>).</param>
    /// <returns><see langword="true"/> when the hub took it.</returns>
    public Task<bool> ReportCrashAsync(Exception? exception, string severity)
    {
        // The wrapper of a task is the same for every fault; what happened is inside.
        var fault = exception is AggregateException wrapper ? wrapper.Flatten().InnerExceptions.FirstOrDefault() ?? exception : exception;
        var type = fault?.GetType().Name ?? "UNHANDLED_EXCEPTION";
        var method = fault is null ? null : new System.Diagnostics.StackTrace(fault, false).GetFrame(0)?.GetMethod();
        var place = method is null ? string.Empty : $" {method.DeclaringType?.FullName}.{method.Name}";
        return Task.Run(() => this.ReportAsync(IncidentCategory.Crash, severity, "desktop-launcher", type, type + place));
    }

    /// <summary>
    /// Evaluates whether automatic error reports are on: ON by default when nothing is stored, and always OFF with
    /// <c>explicitSetting: false</c>, <c>HNMO_DEVELOPER_HUB=off</c>, or <c>HNMO_TELEMETRY_AUTO_REPORT=0</c>.
    /// </summary>
    public static bool IsAutoReportEnabled(
        string? version,
        bool? explicitSetting = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        var env = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var hubMode = env("HNMO_DEVELOPER_HUB");
        if (string.Equals(hubMode?.Trim(), "off", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(hubMode?.Trim(), "0", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var envTelemetry = env("HNMO_TELEMETRY_AUTO_REPORT");
        if (!string.IsNullOrWhiteSpace(envTelemetry))
        {
            var trimmed = envTelemetry.Trim();
            if (trimmed is "0" ||
                string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (trimmed is "1" ||
                string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return explicitSetting ?? true;
    }

    /// <summary>Computes the deterministic lowercase 64-hex SHA-256 deduplication fingerprint.</summary>
    public static string ComputeErrorFingerprint(
        IncidentCategory category,
        string component,
        string code,
        string? topFrameOrRule = null)
    {
        var raw = $"{ToWireCategory(category)}|{component.Trim().ToLowerInvariant()}|{code.Trim().ToUpperInvariant()}|{topFrameOrRule?.Trim() ?? string.Empty}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    /// <summary>Maps <see cref="IncidentCategory"/> to the Hub API enum string.</summary>
    public static string ToWireCategory(IncidentCategory category) => category switch
    {
        IncidentCategory.Crash => "crash",
        IncidentCategory.NetworkProtocol => "network_protocol",
        IncidentCategory.GameplayBug => "gameplay_bug",
        IncidentCategory.SecurityAnomaly => "security_anomaly",
        _ => "crash",
    };

    /// <summary>
    /// Builds a redacted JSON payload (&lt;= 64 KB) stripping secrets, PII, local paths,
    /// giftcode/referral data, and cash shop/revenue data.
    /// </summary>
    public static byte[] BuildRedactedPayloadJson(
        string installId,
        IncidentCategory category,
        string severity,
        string component,
        string version,
        string code,
        string summary,
        IReadOnlyDictionary<string, object?>? context = null,
        DateTimeOffset? occurredAtUtc = null)
    {
        var sanitizedSummary = Redact(summary);
        if (sanitizedSummary.Length > MaxSummaryLength)
        {
            sanitizedSummary = sanitizedSummary[..MaxSummaryLength];
        }

        var sanitizedContext = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (context is not null)
        {
            foreach (var kv in context)
            {
                if (IsForbiddenKey(kv.Key))
                {
                    continue;
                }

                sanitizedContext[kv.Key] = kv.Value is string s
                    ? Redact(s)
                    : kv.Value;
            }
        }

        var wireCategory = ToWireCategory(category);
        var channel = IsPreReleaseChannel(version) ? "canary" : "stable";
        var payload = new
        {
            schemaVersion = 1,
            installId,
            category = wireCategory,
            severity = string.IsNullOrWhiteSpace(severity) ? "P1" : severity.Trim(),
            component = string.IsNullOrWhiteSpace(component) ? "desktop-launcher" : component.Trim(),
            version,
            channel,
            code,
            errorFingerprint = ComputeErrorFingerprint(category, component, code, sanitizedSummary),
            occurredAtUtc = (occurredAtUtc ?? DateTimeOffset.UtcNow).ToString("O"),
            summaryRedacted = sanitizedSummary,
            contextRedacted = sanitizedContext,
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        if (bytes.Length > MaxPayloadBytes)
        {
            throw new InvalidOperationException("Incident payload exceeds 64 KB limit.");
        }

        return bytes;
    }

    /// <summary>Removes secrets, mail and IP addresses and the folders of the computer from a text of a report.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text without them.</returns>
    public static string Redact(string? text)
    {
        var result = ProblemReporter.RedactSensitiveText(text);
        result = EmailRegex().Replace(result, "[REDACTED_EMAIL]");
        result = IpV4Regex().Replace(result, "[REDACTED_IP]");
        result = IpV6Regex().Replace(result, "[REDACTED_IP]");
        result = ProfilePathRegex().Replace(result, "[REDACTED_PATH]");
        result = WindowsPathRegex().Replace(result, "[REDACTED_PATH]");
        result = NetworkPathRegex().Replace(result, "[REDACTED_PATH]");
        return UnixPathRegex().Replace(result, "[REDACTED_PATH]");
    }

    /// <summary>Fires a non-blocking incident report without throwing.</summary>
    public void TryEnqueue(
        IncidentCategory category,
        string severity,
        string component,
        string code,
        string summary,
        IReadOnlyDictionary<string, object?>? context = null)
    {
        if (!this.IsEnabled)
        {
            return;
        }

        _ = this.ReportAsync(category, severity, component, code, summary, context);
    }

    /// <summary>Sends a redacted incident report if enabled, swallowing network failures silently.</summary>
    public async Task<bool> ReportAsync(
        IncidentCategory category,
        string severity,
        string component,
        string code,
        string summary,
        IReadOnlyDictionary<string, object?>? context = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsEnabled)
        {
            return false;
        }

        try
        {
            var bodyBytes = BuildRedactedPayloadJson(
                this._installId,
                category,
                severity,
                component,
                this._version,
                code,
                summary,
                context);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(this._timeout);
            using var content = new ByteArrayContent(bodyBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var response = await this._httpClient.PostAsync(this._endpointUrl, content, cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Gets the client telemetry handoff spool directory for a log root.</summary>
    public static string GetTelemetryHandoffDirectory(string? logDirectory = null)
    {
        var root = string.IsNullOrWhiteSpace(logDirectory)
            ? ProblemReporter.GetDefaultClientLogDirectory()
            : Path.GetFullPath(logDirectory);
        return Path.Combine(root, "telemetry-handoff");
    }

    /// <summary>
    /// Starts flushing spooled <c>telemetry-handoff/*.json</c> files on a background task using a dedicated
    /// <see cref="HttpClient"/> and guarantees no exception escapes.
    /// </summary>
    /// <param name="logDirectory">Optional explicit client log directory (for tests).</param>
    /// <returns>The background flush task.</returns>
    public Task<int> StartHandoffSpoolFlush(string? logDirectory = null)
    {
        if (!this.IsEnabled)
        {
            return Task.FromResult(0);
        }

        return Task.Run(async () =>
        {
            try
            {
                using var dedicatedHttp = new HttpClient { Timeout = this._timeout };
                var dedicatedReporter = new AutoIncidentReporter(
                    dedicatedHttp,
                    this._installId,
                    this._version,
                    explicitSetting: true,
                    endpointUrl: this._endpointUrl,
                    timeout: this._timeout);
                return await dedicatedReporter.FlushHandoffSpoolAsync(logDirectory).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return 0;
            }
        });
    }

    /// <summary>
    /// Waits briefly for a background handoff flush task before launcher exit so early exits do not cut
    /// off pending uploads while never holding up startup.
    /// </summary>
    /// <param name="flushTask">Task returned by <see cref="StartHandoffSpoolFlush"/>.</param>
    /// <param name="maxWait">Maximum time to wait (defaults to <see cref="StartupFlushWaitBudget"/>).</param>
    public static void WaitForHandoffFlushBestEffort(Task? flushTask, TimeSpan? maxWait = null)
    {
        if (flushTask is null || flushTask.IsCompleted)
        {
            return;
        }

        var budget = maxWait is { } wait && wait >= TimeSpan.Zero ? wait : StartupFlushWaitBudget;
        try
        {
            flushTask.Wait(budget);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Reads spooled <c>telemetry-handoff/*.json</c> files written by the native client, forwards
    /// re-redacted incident payloads when reporting is enabled, and removes sent or invalid files.
    /// </summary>
    public async Task<int> FlushHandoffSpoolAsync(
        string? logDirectory = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsEnabled)
        {
            return 0;
        }

        var sentCount = 0;
        try
        {
            var candidateDirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(logDirectory))
            {
                candidateDirs.Add(GetTelemetryHandoffDirectory(logDirectory));
            }
            else
            {
                candidateDirs.Add(GetTelemetryHandoffDirectory(null));
                candidateDirs.Add(GetTelemetryHandoffDirectory(AppContext.BaseDirectory));
                candidateDirs.Add(GetTelemetryHandoffDirectory(Path.Combine(AppContext.BaseDirectory, "game")));
            }

            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const int maxFilesPerStartup = 16;

            foreach (var handoffDir in candidateDirs)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (!seenDirs.Add(handoffDir) || !Directory.Exists(handoffDir))
                {
                    continue;
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(handoffDir, "*.json", SearchOption.TopDirectoryOnly)
                        .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
                        .Take(maxFilesPerStartup);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (var filePath in files)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    try
                    {
                        var info = new FileInfo(filePath);
                        if (!info.Exists || info.Length == 0 || info.Length > MaxPayloadBytes)
                        {
                            TryDeleteFile(filePath);
                            continue;
                        }

                        var rawJson = await File.ReadAllTextAsync(filePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                        if (!TryParseHandoffPayload(rawJson, out var category, out var severity, out var component, out var code, out var summary, out var context))
                        {
                            TryDeleteFile(filePath);
                            continue;
                        }

                        if (await this.ReportAsync(category, severity, component, code, summary, context, cancellationToken).ConfigureAwait(false))
                        {
                            TryDeleteFile(filePath);
                            sentCount++;
                        }
                    }
                    catch (JsonException)
                    {
                        TryDeleteFile(filePath);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }
        catch (Exception)
        {
        }

        return sentCount;
    }

    [GeneratedRegex(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d\d?)\.){3}(?:25[0-5]|2[0-4]\d|1?\d\d?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex IpV4Regex();

    // "::" or six groups and more; two colons alone are a time of the day.
    [GeneratedRegex(@"(?<![\w:])(?=[0-9A-Fa-f:]*[0-9A-Fa-f])(?:(?=[0-9A-Fa-f:]*::)[0-9A-Fa-f:]{3,}|(?:[0-9A-Fa-f]{1,4}:){5,7}[0-9A-Fa-f]{1,4})(?:%\w+)?(?![\w:])", RegexOptions.CultureInvariant)]
    private static partial Regex IpV6Regex();

    // The name of the user is the last part here, so a space doesn't end it.
    [GeneratedRegex(@"(?i)(?<![A-Z])[A-Z]:[\\/]+Users[\\/]+[^\\/:*?""<>|\r\n]+(?:[\\/]+[^\\/:*?""<>|\r\n]+(?=[\\/]))*(?:[\\/]+[^\s""'<>|:]*)?", RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePathRegex();

    // Folder names may hold spaces: everything up to the last separator belongs to the path.
    [GeneratedRegex(@"(?<![A-Za-z])[A-Za-z]:[\\/]+(?:[^\\/:*?""<>|\r\n]+[\\/]+)*[^\s""'<>|:]*", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPathRegex();

    [GeneratedRegex(@"\\\\[^\s""'<>|]+", RegexOptions.CultureInvariant)]
    private static partial Regex NetworkPathRegex();

    [GeneratedRegex(@"/(?:Users|home|var|etc|opt|srv|root|tmp)/[^\s""'<>|]+", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPathRegex();

    private static bool TryParseHandoffPayload(
        string rawJson,
        out IncidentCategory category,
        out string severity,
        out string component,
        out string code,
        out string summary,
        out Dictionary<string, object?> context)
    {
        category = IncidentCategory.Crash;
        severity = "P1";
        component = "desktop-client";
        code = string.Empty;
        summary = string.Empty;
        context = new Dictionary<string, object?>(StringComparer.Ordinal);

        using var doc = JsonDocument.Parse(rawJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var root = doc.RootElement;
        var rawCategory = root.TryGetProperty("category", out var catProp) && catProp.ValueKind == JsonValueKind.String
            ? catProp.GetString()
            : null;
        category = rawCategory switch
        {
            "crash" => IncidentCategory.Crash,
            "network_protocol" => IncidentCategory.NetworkProtocol,
            "gameplay_bug" => IncidentCategory.GameplayBug,
            "security_anomaly" => IncidentCategory.SecurityAnomaly,
            _ => IncidentCategory.Crash,
        };

        if (root.TryGetProperty("severity", out var sevProp) && sevProp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(sevProp.GetString()))
        {
            severity = sevProp.GetString()!.Trim();
        }

        if (root.TryGetProperty("component", out var compProp) && compProp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(compProp.GetString()))
        {
            component = compProp.GetString()!.Trim();
        }

        code = root.TryGetProperty("code", out var codeProp) && codeProp.ValueKind == JsonValueKind.String
            ? codeProp.GetString()?.Trim() ?? string.Empty
            : string.Empty;
        summary = root.TryGetProperty("summaryRedacted", out var sumProp) && sumProp.ValueKind == JsonValueKind.String
            ? sumProp.GetString() ?? string.Empty
            : string.Empty;

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(summary))
        {
            return false;
        }

        if (root.TryGetProperty("season", out var seasonProp) && seasonProp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(seasonProp.GetString()))
        {
            context["season"] = seasonProp.GetString()!.Trim();
        }

        if (root.TryGetProperty("platform", out var platProp) && platProp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(platProp.GetString()))
        {
            context["platform"] = platProp.GetString()!.Trim();
        }

        if (root.TryGetProperty("contextRedacted", out var ctxProp) && ctxProp.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in ctxProp.EnumerateObject())
            {
                context[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                    JsonValueKind.Number => prop.Value.GetDouble(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => prop.Value.ToString(),
                };
            }
        }

        return true;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool IsPreReleaseChannel(string? version) =>
        !string.IsNullOrWhiteSpace(version) &&
        (version.Contains("-rc", StringComparison.OrdinalIgnoreCase) ||
         version.Contains("-beta", StringComparison.OrdinalIgnoreCase) ||
         version.Contains("-canary", StringComparison.OrdinalIgnoreCase));

    private static bool IsForbiddenKey(string key)
    {
        foreach (var forbidden in ForbiddenContextKeys)
        {
            if (key.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
