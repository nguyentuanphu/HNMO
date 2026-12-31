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
using HNMO.DataModel.Configuration;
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
        : this(policyProvider: null, hubBaseUrlProvider: null, httpMessageHandler: null, requestTimeout: null)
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

    /// <summary>Preset entry returned by Hub <c>GET /api/presets</c>.</summary>
    public sealed record HubPresetEntry(
        string PresetId,
        string Slug,
        string TitleEn,
        string TitleVi,
        string DescriptionEn,
        string DescriptionVi,
        string Realm,
        IReadOnlyDictionary<string, double> NumericPatch,
        IReadOnlyDictionary<string, bool> BoolPatch);

    /// <summary>Snapshot of previous <see cref="GameConfiguration"/> values captured before applying a preset.</summary>
    public sealed class HubPresetRollbackSnapshot
    {
        public string PresetSlug { get; init; } = string.Empty;
        public string TitleEn { get; init; } = string.Empty;
        public string TitleVi { get; init; } = string.Empty;
        public float? ExperienceRate { get; init; }
        public float? MasterExperienceRate { get; init; }
        public short? MaximumLevel { get; init; }
        public short? MaximumMasterLevel { get; init; }
        public byte? ExcellentItemDropLevelDelta { get; init; }
        public byte? ExcellentDropLevelBonus { get; init; }
        public byte? AncientDropLevelBonus { get; init; }
        public bool? ShouldDropMoney { get; init; }
        public TimeSpan? ItemDropDuration { get; init; }
        public TimeSpan? MoneyDropDuration { get; init; }
        public byte? MaximumItemOptionLevelDrop { get; init; }
    }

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

    /// <summary>Fetches and parses Hub presets from <c>GET /api/presets</c> when <c>hub-brain:preset-library</c> is enabled; <see langword="null"/> on disabled/error/timeout.</summary>
    public async Task<IReadOnlyList<HubPresetEntry>?> FetchPresetsAsync(CancellationToken cancellationToken = default)
    {
        if (this._policyProvider is not null)
        {
            this.RefreshSwitchesFromPolicy();
        }

        IReadOnlyList<HubPresetEntry>? parsed = null;
        bool ok = await this.SyncPackAsync(
            HubBrainPackKind.PresetPack,
            async ct =>
            {
                if (!this.TryBuildHubUri("/api/presets", out var uri))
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

                    await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                    parsed = ParsePresetsDocument(doc.RootElement);
                    return true;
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

        return ok ? parsed : null;
    }

    /// <summary>Snapshots affected fields of <paramref name="config"/> and applies <paramref name="preset"/>.</summary>
    public static HubPresetRollbackSnapshot ApplyPresetToConfiguration(GameConfiguration config, HubPresetEntry preset)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(preset);

        var snapshot = new HubPresetRollbackSnapshot
        {
            PresetSlug = preset.Slug,
            TitleEn = preset.TitleEn,
            TitleVi = preset.TitleVi,
            ExperienceRate = preset.NumericPatch.ContainsKey("rates.exp_multiplier") ? config.ExperienceRate : null,
            MasterExperienceRate = preset.NumericPatch.ContainsKey("rates.master_exp_multiplier") ? config.MasterExperienceRate : null,
            MaximumLevel = preset.NumericPatch.ContainsKey("rates.maximum_level") ? config.MaximumLevel : null,
            MaximumMasterLevel = preset.NumericPatch.ContainsKey("rates.maximum_master_level") ? config.MaximumMasterLevel : null,
            ExcellentItemDropLevelDelta = preset.NumericPatch.ContainsKey("drops.excellent_item_drop_level_delta") ? config.ExcellentItemDropLevelDelta : null,
            ExcellentDropLevelBonus = preset.NumericPatch.ContainsKey("drops.excellent_drop_level_bonus") ? config.ExcellentDropLevelBonus : null,
            AncientDropLevelBonus = preset.NumericPatch.ContainsKey("drops.ancient_drop_level_bonus") ? config.AncientDropLevelBonus : null,
            ShouldDropMoney = preset.BoolPatch.ContainsKey("drops.should_drop_money") ? config.ShouldDropMoney : null,
            ItemDropDuration = preset.NumericPatch.ContainsKey("drops.item_drop_duration_seconds") ? config.ItemDropDuration : null,
            MoneyDropDuration = preset.NumericPatch.ContainsKey("drops.money_drop_duration_seconds") ? config.MoneyDropDuration : null,
            MaximumItemOptionLevelDrop = preset.NumericPatch.ContainsKey("drops.maximum_item_option_level_drop") ? config.MaximumItemOptionLevelDrop : null,
        };

        if (preset.NumericPatch.TryGetValue("rates.exp_multiplier", out var exp))
        {
            config.ExperienceRate = (float)Math.Clamp(exp, 0.1, 10000.0);
        }

        if (preset.NumericPatch.TryGetValue("rates.master_exp_multiplier", out var mexp))
        {
            config.MasterExperienceRate = (float)Math.Clamp(mexp, 0.1, 10000.0);
        }

        if (preset.NumericPatch.TryGetValue("rates.maximum_level", out var maxLvl))
        {
            config.MaximumLevel = (short)Math.Clamp(Math.Round(maxLvl), 1, 400);
        }

        if (preset.NumericPatch.TryGetValue("rates.maximum_master_level", out var maxMaster))
        {
            config.MaximumMasterLevel = (short)Math.Clamp(Math.Round(maxMaster), 0, 400);
        }

        if (preset.NumericPatch.TryGetValue("drops.excellent_item_drop_level_delta", out var excDelta))
        {
            config.ExcellentItemDropLevelDelta = (byte)Math.Clamp(Math.Round(excDelta), 0, 100);
        }

        if (preset.NumericPatch.TryGetValue("drops.excellent_drop_level_bonus", out var excBonus))
        {
            config.ExcellentDropLevelBonus = (byte)Math.Clamp(Math.Round(excBonus), 0, 200);
        }

        if (preset.NumericPatch.TryGetValue("drops.ancient_drop_level_bonus", out var ancBonus))
        {
            config.AncientDropLevelBonus = (byte)Math.Clamp(Math.Round(ancBonus), 0, 200);
        }

        if (preset.BoolPatch.TryGetValue("drops.should_drop_money", out var dropMoney))
        {
            config.ShouldDropMoney = dropMoney;
        }

        if (preset.NumericPatch.TryGetValue("drops.item_drop_duration_seconds", out var itemDur))
        {
            config.ItemDropDuration = TimeSpan.FromSeconds(Math.Clamp(Math.Round(itemDur), 5, 600));
        }

        if (preset.NumericPatch.TryGetValue("drops.money_drop_duration_seconds", out var moneyDur))
        {
            config.MoneyDropDuration = TimeSpan.FromSeconds(Math.Clamp(Math.Round(moneyDur), 5, 600));
        }

        if (preset.NumericPatch.TryGetValue("drops.maximum_item_option_level_drop", out var maxOpt))
        {
            config.MaximumItemOptionLevelDrop = (byte)Math.Clamp(Math.Round(maxOpt), 0, 7);
        }

        return snapshot;
    }

    /// <summary>Restores <paramref name="config"/> back to the values captured in <paramref name="snapshot"/>.</summary>
    public static void RollbackPresetOnConfiguration(GameConfiguration config, HubPresetRollbackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.ExperienceRate is { } exp) config.ExperienceRate = exp;
        if (snapshot.MasterExperienceRate is { } mexp) config.MasterExperienceRate = mexp;
        if (snapshot.MaximumLevel is { } maxLvl) config.MaximumLevel = maxLvl;
        if (snapshot.MaximumMasterLevel is { } maxMaster) config.MaximumMasterLevel = maxMaster;
        if (snapshot.ExcellentItemDropLevelDelta is { } excDelta) config.ExcellentItemDropLevelDelta = excDelta;
        if (snapshot.ExcellentDropLevelBonus is { } excBonus) config.ExcellentDropLevelBonus = excBonus;
        if (snapshot.AncientDropLevelBonus is { } ancBonus) config.AncientDropLevelBonus = ancBonus;
        if (snapshot.ShouldDropMoney is { } dropMoney) config.ShouldDropMoney = dropMoney;
        if (snapshot.ItemDropDuration is { } itemDur) config.ItemDropDuration = itemDur;
        if (snapshot.MoneyDropDuration is { } moneyDur) config.MoneyDropDuration = moneyDur;
        if (snapshot.MaximumItemOptionLevelDrop is { } maxOpt) config.MaximumItemOptionLevelDrop = maxOpt;
    }

    private static IReadOnlyList<HubPresetEntry> ParsePresetsDocument(JsonElement root)
    {
        var list = new List<HubPresetEntry>();
        if (!root.TryGetProperty("presets", out var presetsEl) || presetsEl.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in presetsEl.EnumerateArray())
        {
            var presetId = item.TryGetProperty("presetId", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
            var slug = item.TryGetProperty("slug", out var slugEl) ? slugEl.GetString() ?? string.Empty : string.Empty;
            var realm = item.TryGetProperty("realm", out var realmEl) ? realmEl.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(slug))
            {
                continue;
            }

            var (titleEn, titleVi) = ReadLocalized(item, "title", slug);
            var (descEn, descVi) = ReadLocalized(item, "description", string.Empty);

            var numericPatch = new Dictionary<string, double>(StringComparer.Ordinal);
            var boolPatch = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (item.TryGetProperty("settingsPatch", out var patchEl) && patchEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in patchEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var num))
                    {
                        numericPatch[prop.Name] = num;
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.True || prop.Value.ValueKind == JsonValueKind.False)
                    {
                        boolPatch[prop.Name] = prop.Value.GetBoolean();
                    }
                }
            }

            list.Add(new HubPresetEntry(presetId, slug, titleEn, titleVi, descEn, descVi, realm, numericPatch, boolPatch));
        }

        return list;
    }

    private static (string En, string Vi) ReadLocalized(JsonElement parent, string propertyName, string fallback)
    {
        if (parent.TryGetProperty(propertyName, out var obj) && obj.ValueKind == JsonValueKind.Object)
        {
            var en = obj.TryGetProperty("en", out var enEl) ? enEl.GetString() ?? fallback : fallback;
            var vi = obj.TryGetProperty("vi", out var viEl) ? viEl.GetString() ?? en : en;
            return (en, vi);
        }

        return (fallback, fallback);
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
