// <copyright file="HubBrainSyncClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Integrity;

/// <summary>Supported Hub Brain sync pack kinds (all <c>DEFAULT OFF</c>).</summary>
public enum HubBrainPackKind
{
    PresetPack,
    BrandPack,
    ReputationFeed,
    HolidayPack,
}

/// <summary>Outbound Mobile Host Remote Dashboard command (<c>i514</c> relay, &lt;= 5m restart TTL).</summary>
public sealed record MobileDashboardRelayCommand(
    string CommandId,
    string Action,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string? NoticeMessage = null);

/// <summary>Result of validating and executing a Mobile Host Remote Dashboard relay command.</summary>
public sealed record MobileDashboardRelayOutcome(
    bool Executed,
    string Code,
    string MessageEn,
    string MessageVi,
    int? RestartCountdownSeconds = null);

/// <summary>
/// Outbound-only HTTPS sync for Hub Brain packs (<c>preset-pack</c>, <c>brand-pack</c>,
/// <c>reputation-feed</c>, <c>holiday-pack</c>; zero polling, <c>DEFAULT OFF</c>) and
/// Mobile Host Remote Dashboard relay handler (<c>&lt;= 5m</c> restart TTL).
/// </summary>
public sealed partial class HubBrainSyncClient
{
    public const int MaxRestartCommandTtlSeconds = 300;
    public const int MaxBroadcastNoticeChars = 160;
    public const int RestartCountdownSeconds = 10;

    public const string PresetLibraryFeatureId = "hub-brain:preset-library";
    public const string HolidaySchedulerFeatureId = "hub-brain:holiday-scheduler";
    public const string SmartDiagnosticsFeatureId = "hub-brain:smart-diagnostics";

    private static readonly JsonSerializerOptions HubJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Func<EffectiveFeaturePolicyState?>? _policyProvider;
    private readonly Func<string>? _hubBaseUrlProvider;
    private readonly HttpClient _httpClient;

    private readonly Dictionary<HubBrainPackKind, bool> _enabledSwitches = new()
    {
        [HubBrainPackKind.PresetPack] = false,
        [HubBrainPackKind.BrandPack] = false,
        [HubBrainPackKind.ReputationFeed] = false,
        [HubBrainPackKind.HolidayPack] = false,
    };

    /// <summary>Initializes a new instance of the <see cref="HubBrainSyncClient"/> class.</summary>
    public HubBrainSyncClient()
        : this(policyProvider: null, hubBaseUrlProvider: null, httpMessageHandler: null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HubBrainSyncClient"/> class wired to Hub policy and endpoints.</summary>
    public HubBrainSyncClient(
        Func<EffectiveFeaturePolicyState?>? policyProvider,
        Func<string>? hubBaseUrlProvider,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? requestTimeout = null)
    {
        this._policyProvider = policyProvider;
        this._hubBaseUrlProvider = hubBaseUrlProvider;
        var timeout = requestTimeout ?? TimeSpan.FromSeconds(10);
        this._httpClient = httpMessageHandler is null
            ? new HttpClient { Timeout = timeout }
            : new HttpClient(httpMessageHandler, disposeHandler: false) { Timeout = timeout };
    }

    /// <summary>Result returned by Hub <c>POST /api/smart-diagnostics</c>.</summary>
    public sealed record SmartDiagnosticHubResponse(
        int HealthScore,
        DateTimeOffset CheckedAtUtc,
        IReadOnlyList<HubBrainLaunchpadService.DiagnosticFinding> Findings);

    /// <summary>Returns the Hub API path for <paramref name="kind"/>, or <see langword="null"/> when no Hub endpoint exists.</summary>
    public static string? GetHubEndpointPath(HubBrainPackKind kind) => kind switch
    {
        HubBrainPackKind.PresetPack => "/api/presets",
        HubBrainPackKind.HolidayPack => "/api/seasonal-packs",
        HubBrainPackKind.BrandPack => null,
        HubBrainPackKind.ReputationFeed => null,
        _ => null,
    };

    /// <summary>Refreshes <see cref="HubBrainPackKind"/> switches from verified Hub feature policy (fail-closed <c>DEFAULT OFF</c>).</summary>
    public void RefreshSwitchesFromPolicy()
    {
        var policy = this._policyProvider?.Invoke();
        this.ApplyFeaturePolicySwitch(HubBrainPackKind.PresetPack, IsHubBrainFeatureEnabled(policy, PresetLibraryFeatureId));
        this.ApplyFeaturePolicySwitch(HubBrainPackKind.HolidayPack, IsHubBrainFeatureEnabled(policy, HolidaySchedulerFeatureId));
        this.ApplyFeaturePolicySwitch(HubBrainPackKind.BrandPack, false);
        this.ApplyFeaturePolicySwitch(HubBrainPackKind.ReputationFeed, false);
    }

    /// <summary>Returns whether <c>hub-brain:smart-diagnostics</c> is explicitly enabled in verified Hub policy.</summary>
    public bool IsSmartDiagnosticsHubEnabled()
        => IsHubBrainFeatureEnabled(this._policyProvider?.Invoke(), SmartDiagnosticsFeatureId);

    /// <summary>Fetches a Hub pack JSON payload when enabled by Hub policy and backed by a Hub endpoint; otherwise <see langword="null"/>.</summary>
    public async Task<string?> FetchPackJsonAsync(HubBrainPackKind kind, CancellationToken cancellationToken = default)
    {
        if (this._policyProvider is not null)
        {
            this.RefreshSwitchesFromPolicy();
        }

        var path = GetHubEndpointPath(kind);
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        string? result = null;
        bool fetched = await this.SyncPackAsync(
            kind,
            async ct =>
            {
                if (!this.TryBuildHubUri(path, out var uri))
                {
                    return false;
                }

                try
                {
                    using var response = await this._httpClient.GetAsync(uri, ct).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        return false;
                    }

                    result = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    return !string.IsNullOrWhiteSpace(result);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return false;
                }
            },
            cancellationToken).ConfigureAwait(false);

        return fetched ? result : null;
    }

    /// <summary>
    /// Submits the exact redacted diagnostic payload shown on the page to Hub <c>POST /api/smart-diagnostics</c>
    /// when <c>hub-brain:smart-diagnostics</c> is enabled in verified Hub policy. Fail-closed otherwise.
    /// </summary>
    public async Task<SmartDiagnosticHubResponse?> SubmitSmartDiagnosticsAsync(
        string redactedPayloadJson,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsSmartDiagnosticsHubEnabled() || string.IsNullOrWhiteSpace(redactedPayloadJson))
        {
            return null;
        }

        if (Encoding.UTF8.GetByteCount(redactedPayloadJson) > DiagnosticRedactor.MaxPayloadBytes)
        {
            return null;
        }

        if (DiagnosticRedactor.ScrubAndCap(redactedPayloadJson).RedactionCount > 0)
        {
            return null;
        }

        if (!this.TryBuildHubUri("/api/smart-diagnostics", out var uri))
        {
            return null;
        }

        try
        {
            using var content = new StringContent(redactedPayloadJson, Encoding.UTF8, "application/json");
            using var response = await this._httpClient.PostAsync(uri, content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!root.TryGetProperty("healthScore", out var scoreEl) || !scoreEl.TryGetInt32(out var score))
            {
                return null;
            }

            var checkedAt = root.TryGetProperty("checkedAtUtc", out var tsEl) && tsEl.TryGetDateTimeOffset(out var parsedTs)
                ? parsedTs
                : DateTimeOffset.UtcNow;

            var findings = new List<HubBrainLaunchpadService.DiagnosticFinding>();
            if (root.TryGetProperty("findings", out var findingsEl) && findingsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in findingsEl.EnumerateArray())
                {
                    var code = item.TryGetProperty("findingCode", out var codeEl) ? codeEl.GetString() ?? string.Empty : string.Empty;
                    var severity = item.TryGetProperty("severity", out var sevEl) ? sevEl.GetString() ?? "info" : "info";
                    var guideId = item.TryGetProperty("videoGuideId", out var gEl) ? gEl.GetString() ?? "g01" : "g01";
                    var summaryEn = string.Empty;
                    var summaryVi = string.Empty;
                    if (item.TryGetProperty("summary", out var sumEl) && sumEl.ValueKind == JsonValueKind.Object)
                    {
                        summaryEn = sumEl.TryGetProperty("en", out var enEl) ? enEl.GetString() ?? string.Empty : string.Empty;
                        summaryVi = sumEl.TryGetProperty("vi", out var viEl) ? viEl.GetString() ?? string.Empty : string.Empty;
                    }

                    findings.Add(new HubBrainLaunchpadService.DiagnosticFinding
                    {
                        FindingCode = code,
                        Severity = severity,
                        SummaryEn = summaryEn,
                        SummaryVi = summaryVi,
                        VideoGuideId = guideId,
                    });
                }
            }

            return new SmartDiagnosticHubResponse(Math.Clamp(score, 0, 100), checkedAt, findings);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsHubBrainFeatureEnabled(EffectiveFeaturePolicyState? policy, string featureId)
    {
        if (policy is null || !policy.IsVerified || !policy.IsFeatureAllowed(featureId))
        {
            return false;
        }

        for (int i = 0; i < policy.EnabledFeatures.Count; i++)
        {
            if (string.Equals(policy.EnabledFeatures[i], featureId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryBuildHubUri(string relativePath, out Uri? uri)
    {
        uri = null;
        var baseUrl = this._hubBaseUrlProvider?.Invoke();
        if (string.IsNullOrWhiteSpace(baseUrl)
            || !Uri.TryCreate(baseUrl.TrimEnd('/') + relativePath, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttps && !(parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>Gets whether a Hub Brain pack kind is enabled (always defaults to <c>false</c>).</summary>
    public bool IsEnabled(HubBrainPackKind kind)
        => this._enabledSwitches.TryGetValue(kind, out bool enabled) && enabled;

    /// <summary>Updates a switch from verified Hub <c>B1</c> policy.</summary>
    public void ApplyFeaturePolicySwitch(HubBrainPackKind kind, bool enabled)
        => this._enabledSwitches[kind] = enabled;

    /// <summary>Performs an explicit outbound sync when enabled; returns <c>false</c> fail-closed when OFF.</summary>
    public async Task<bool> SyncPackAsync(
        HubBrainPackKind kind,
        Func<CancellationToken, Task<bool>> fetchAndApplyAsync,
        CancellationToken cancellationToken = default)
    {
        if (!this.IsEnabled(kind))
        {
            return false;
        }

        return await fetchAndApplyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates and executes a Mobile Host Remote Dashboard outbound relay command, enforcing
    /// kill-switch (<c>mobileDashboardEnabled</c>), <c>&lt;= 5m</c> TTL, and sanitized notice copy.
    /// </summary>
    public static async Task<MobileDashboardRelayOutcome> HandleMobileDashboardRelayAsync(
        bool mobileDashboardEnabled,
        MobileDashboardRelayCommand command,
        DateTimeOffset nowUtc,
        Func<string, string?, CancellationToken, Task<bool>> dispatchAsync,
        CancellationToken cancellationToken = default)
    {
        if (!mobileDashboardEnabled)
        {
            return new MobileDashboardRelayOutcome(
                Executed: false,
                "dashboard_disabled",
                "Mobile Host Remote Dashboard is disabled by Hub policy.",
                "Bảng điều khiển từ xa trên điện thoại đang tắt theo cấu hình Hub.");
        }

        if (command.ExpiresAtUtc <= nowUtc
            || (command.ExpiresAtUtc - command.IssuedAtUtc).TotalSeconds > MaxRestartCommandTtlSeconds)
        {
            return new MobileDashboardRelayOutcome(
                Executed: false,
                "command_expired",
                "Remote command expired or exceeded the 5-minute TTL window.",
                "Lệnh từ xa đã hết hạn hoặc vượt quá thời hạn 5 phút.");
        }

        if (string.Equals(command.Action, "restart_season", StringComparison.OrdinalIgnoreCase))
        {
            bool ok = await dispatchAsync("restart_season", null, cancellationToken).ConfigureAwait(false);
            return new MobileDashboardRelayOutcome(
                ok,
                ok ? "restarting" : "dispatch_failed",
                ok ? "Season restart scheduled with a 10-second in-game countdown." : "Could not dispatch restart.",
                ok ? "Đã lên lịch khởi động lại season với đếm ngược 10 giây." : "Không thể gửi lệnh khởi động lại.",
                ok ? RestartCountdownSeconds : null);
        }

        if (string.Equals(command.Action, "broadcast_notice", StringComparison.OrdinalIgnoreCase))
        {
            string? sanitized = SanitizeNotice(command.NoticeMessage);
            if (sanitized is null)
            {
                return new MobileDashboardRelayOutcome(
                    Executed: false,
                    "invalid_notice",
                    "Broadcast notice must be a clean single line (<= 160 chars, no links).",
                    "Thông báo phải là một dòng hợp lệ (<= 160 ký tự, không chứa liên kết).");
            }

            bool ok = await dispatchAsync("broadcast_notice", sanitized, cancellationToken).ConfigureAwait(false);
            return new MobileDashboardRelayOutcome(
                ok,
                ok ? "broadcast_sent" : "dispatch_failed",
                ok ? "Broadcast notice sent." : "Could not send broadcast notice.",
                ok ? "Đã gửi thông báo trong game." : "Không thể gửi thông báo.");
        }

        return new MobileDashboardRelayOutcome(
            Executed: false,
            "unsupported_action",
            "Unsupported remote dashboard action.",
            "Thao tác điều khiển từ xa không được hỗ trợ.");
    }

    private static string? SanitizeNotice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string singleLine = Regex.Replace(raw.Trim(), @"[\r\n]+", " ");
        if (singleLine.Length > MaxBroadcastNoticeChars
            || singleLine.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || singleLine.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return singleLine;
    }
}
