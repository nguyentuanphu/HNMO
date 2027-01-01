// <copyright file="HubBrainSyncClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Integrity;
using HNMO.Security.Core;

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
    public const string PresetPackDomain = "HNMO-PRESET-PACK-V1";

    private static readonly byte[] PresetPackDomainPrefix = Encoding.UTF8.GetBytes("HNMO-PRESET-PACK-V1\n");

    /// <summary>Optional SPKI Ed25519 public key PEM override for tests; production always uses pinned <see cref="SecurityKeys.Documents"/>.</summary>
    public static string? PresetPackPublicKeyPem { get; set; }

    /// <summary>Optional expected <c>keyId</c> override matching <see cref="PresetPackPublicKeyPem"/> for tests.</summary>
    public static string? PresetPackExpectedKeyId { get; set; }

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

    /// <summary>Snapshot of a single mini-game event's active flag and timing durations.</summary>
    public sealed record HubPresetEventTimeEntry(
        string Type,
        byte GameLevel,
        bool IsActive,
        int EnterDurationSeconds,
        int GameDurationSeconds,
        int ExitDurationSeconds);

    /// <summary>Preset entry returned by Hub <c>GET /api/presets</c> or saved locally as a named template.</summary>
    public sealed record HubPresetEntry(
        string PresetId,
        string Slug,
        string TitleEn,
        string TitleVi,
        string DescriptionEn,
        string DescriptionVi,
        string Realm,
        IReadOnlyDictionary<string, double> NumericPatch,
        IReadOnlyDictionary<string, bool> BoolPatch,
        IReadOnlyList<string> UnknownOrInvalidKeys,
        IReadOnlyList<HubPresetEventTimeEntry>? EventTimes = null);

    /// <summary>Single setting diff shown before applying a preset.</summary>
    public sealed record HubPresetDiffRow(
        string Key,
        string LabelEn,
        string LabelVi,
        string OldValue,
        string NewValue,
        string? OldValueVi = null,
        string? NewValueVi = null);

    /// <summary>Result of validating and applying a Hub preset.</summary>
    public sealed record HubPresetApplyResult(
        bool Applied,
        string Code,
        string MessageEn,
        string MessageVi,
        HubPresetRollbackSnapshot? Snapshot = null);

    /// <summary>Result of rolling back a previously applied Hub preset.</summary>
    public sealed record HubPresetRollbackResult(
        bool RolledBack,
        IReadOnlyList<string> RestoredKeys,
        IReadOnlyList<string> SkippedModifiedKeys,
        string MessageEn,
        string MessageVi);

    /// <summary>Snapshot of previous and applied <see cref="GameConfiguration"/> values persisted per realm.</summary>
    public sealed class HubPresetRollbackSnapshot
    {
        public string PresetSlug { get; init; } = string.Empty;
        public string Realm { get; init; } = string.Empty;
        public string TitleEn { get; init; } = string.Empty;
        public string TitleVi { get; init; } = string.Empty;
        public float? ExperienceRateOld { get; init; }
        public float? ExperienceRateApplied { get; init; }
        public float? MasterExperienceRateOld { get; init; }
        public float? MasterExperienceRateApplied { get; init; }
        public short? MaximumLevelOld { get; init; }
        public short? MaximumLevelApplied { get; init; }
        public short? MaximumMasterLevelOld { get; init; }
        public short? MaximumMasterLevelApplied { get; init; }
        public byte? ExcellentItemDropLevelDeltaOld { get; init; }
        public byte? ExcellentItemDropLevelDeltaApplied { get; init; }
        public byte? ExcellentDropLevelBonusOld { get; init; }
        public byte? ExcellentDropLevelBonusApplied { get; init; }
        public byte? AncientDropLevelBonusOld { get; init; }
        public byte? AncientDropLevelBonusApplied { get; init; }
        public bool? ShouldDropMoneyOld { get; init; }
        public bool? ShouldDropMoneyApplied { get; init; }
        public TimeSpan? ItemDropDurationOld { get; init; }
        public TimeSpan? ItemDropDurationApplied { get; init; }
        public TimeSpan? MoneyDropDurationOld { get; init; }
        public TimeSpan? MoneyDropDurationApplied { get; init; }
        public byte? MaximumItemOptionLevelDropOld { get; init; }
        public byte? MaximumItemOptionLevelDropApplied { get; init; }
        public List<HubPresetEventTimeEntry>? EventTimesOld { get; init; }
        public List<HubPresetEventTimeEntry>? EventTimesApplied { get; init; }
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
                    // Fail closed: require a valid signedEnvelope verified against pinned Hub key(s),
                    // and parse ONLY signedEnvelope.payload (never the unsigned sibling `presets` field).
                    if (!doc.RootElement.TryGetProperty("signedEnvelope", out var envEl)
                        || !VerifySignedPresetEnvelope(envEl, PresetPackPublicKeyPem, DateTimeOffset.UtcNow, out var verifiedPayload, PresetPackExpectedKeyId))
                    {
                        return false;
                    }

                    parsed = ParsePresetsDocument(verifiedPayload);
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

    /// <summary>
    /// Verifies a Hub <c>HNMO-PRESET-PACK-V1</c> Ed25519 envelope, covering <c>domain</c>, <c>keyId</c>,
    /// <c>issuedAtUtc</c>, <c>expiresAtUtc</c>, and <c>payload</c>. Fails closed on any mismatch, unknown keyId, or expiry.
    /// </summary>
    public static bool VerifySignedPresetEnvelope(
        JsonElement envelope,
        string? overridePublicKeyPem,
        DateTimeOffset nowUtc,
        out JsonElement verifiedPayload,
        string? overrideExpectedKeyId = null)
    {
        verifiedPayload = default;
        if (envelope.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!envelope.TryGetProperty("domain", out var domainEl)
            || !string.Equals(domainEl.GetString(), PresetPackDomain, StringComparison.Ordinal)
            || !envelope.TryGetProperty("keyId", out var keyIdEl)
            || keyIdEl.GetString() is not { Length: > 0 } keyId
            || !envelope.TryGetProperty("issuedAtUtc", out var issuedEl)
            || !envelope.TryGetProperty("expiresAtUtc", out var expiresEl)
            || !envelope.TryGetProperty("signatureBase64Url", out var sigEl)
            || !envelope.TryGetProperty("payload", out var payloadEl)
            || payloadEl.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var issuedStr = issuedEl.GetString();
        var expiresStr = expiresEl.GetString();
        if (!DateTimeOffset.TryParse(issuedStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var issuedUtc)
            || !DateTimeOffset.TryParse(expiresStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var expiresUtc)
            || expiresUtc <= nowUtc
            || issuedUtc > expiresUtc)
        {
            return false;
        }

        var sigStr = sigEl.GetString();
        if (string.IsNullOrWhiteSpace(sigStr) || !TryDecodeBase64Url(sigStr, out var sigBytes) || sigBytes.Length != Ed25519Verifier.SignatureSize)
        {
            return false;
        }

        // Resolve the trusted Hub key matching envelope.keyId (pinned SecurityKeys.Documents in production).
        byte[]? matchedKeyPem = null;
        if (!string.IsNullOrWhiteSpace(overridePublicKeyPem))
        {
            if (!string.IsNullOrWhiteSpace(overrideExpectedKeyId)
                && !string.Equals(keyId, overrideExpectedKeyId, StringComparison.Ordinal))
            {
                return false;
            }

            matchedKeyPem = Encoding.UTF8.GetBytes(overridePublicKeyPem);
        }
        else
        {
            Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
            foreach (var docKey in SecurityKeys.Documents)
            {
                if (Ed25519Verifier.TryParsePemPublicKey(docKey, rawKey, out var kid)
                    && string.Equals(kid, keyId, StringComparison.Ordinal))
                {
                    matchedKeyPem = docKey;
                    break;
                }
            }
        }

        if (matchedKeyPem is null)
        {
            return false;
        }

        var relaxedOptions = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var canonical = $"{{\"domain\":\"{PresetPackDomain}\",\"keyId\":{JsonSerializer.Serialize(keyId, relaxedOptions)},\"issuedAtUtc\":{JsonSerializer.Serialize(issuedStr, relaxedOptions)},\"expiresAtUtc\":{JsonSerializer.Serialize(expiresStr, relaxedOptions)},\"payload\":{payloadEl.GetRawText()}}}";
        var canonicalBytes = Encoding.UTF8.GetBytes(canonical);
        if (!Ed25519Verifier.VerifyDomainSeparatedPem(PresetPackDomainPrefix, canonicalBytes, sigBytes, matchedKeyPem))
        {
            return false;
        }

        verifiedPayload = payloadEl;
        return true;
    }

    /// <summary>Convenience overload for verifying an envelope without reading out the payload.</summary>
    public static bool VerifySignedPresetEnvelope(JsonElement envelope, string? overridePublicKeyPem, DateTimeOffset nowUtc)
        => VerifySignedPresetEnvelope(envelope, overridePublicKeyPem, nowUtc, out _, overrideExpectedKeyId: null);

    private static bool TryDecodeBase64Url(string input, out byte[] bytes)
    {
        try
        {
            var s = input.Replace('-', '+').Replace('_', '/');
            s = (s.Length % 4) switch
            {
                2 => s + "==",
                3 => s + "=",
                _ => s,
            };
            bytes = Convert.FromBase64String(s);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    /// <summary>Normalizes a season identifier (<c>s6</c>/<c>s6.3</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>); returns empty for unknown.</summary>
    public static string NormalizeRealmKey(string? realm)
    {
        var trimmed = (realm ?? string.Empty).Trim().ToLowerInvariant();
        return trimmed switch
        {
            "s6" or "s6.3" or "season6" or "season6.3" => "s6.3",
            "s9" or "season9" => "s9",
            "arena" => "arena",
            "classic" => "classic",
            _ => string.Empty,
        };
    }

    /// <summary>Returns plain-word EN/VI display names for a preset setting key.</summary>
    public static (string En, string Vi) GetSettingDisplayName(string key) => key switch
    {
        "rates.exp_multiplier" => ("Experience rate", "Tỷ lệ kinh nghiệm (EXP)"),
        "rates.master_exp_multiplier" => ("Master experience rate", "Tỷ lệ kinh nghiệm Master"),
        "rates.maximum_level" => ("Maximum level", "Cấp tối đa"),
        "rates.maximum_master_level" => ("Maximum master level", "Cấp Master tối đa"),
        "drops.excellent_item_drop_level_delta" => ("Excellent drop level gap", "Chênh lệch cấp rơi đồ Hoàn Hảo"),
        "drops.excellent_drop_level_bonus" => ("Excellent level bonus", "Cấp cộng đồ Hoàn Hảo"),
        "drops.ancient_drop_level_bonus" => ("Ancient level bonus", "Cấp cộng đồ Thần"),
        "drops.should_drop_money" => ("Drop Zen", "Rơi Zen"),
        "drops.item_drop_duration_seconds" => ("Item ground duration (s)", "Thời gian vật phẩm trên đất (giây)"),
        "drops.money_drop_duration_seconds" => ("Zen ground duration (s)", "Thời gian Zen trên đất (giây)"),
        "drops.maximum_item_option_level_drop" => ("Max item option level", "Cấp dòng tối đa khi rơi"),
        _ => (key, key),
    };

    /// <summary>Builds a side-by-side preview of old and new values before applying <paramref name="preset"/>.</summary>
    public static IReadOnlyList<HubPresetDiffRow> PreviewPresetDiff(GameConfiguration config, HubPresetEntry preset)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(preset);

        var rows = new List<HubPresetDiffRow>();
        void AddRow(string key, string oldVal, string newVal)
        {
            var (en, vi) = GetSettingDisplayName(key);
            rows.Add(new(key, en, vi, oldVal, newVal));
        }

        if (preset.NumericPatch.TryGetValue("rates.exp_multiplier", out var exp))
            AddRow("rates.exp_multiplier", config.ExperienceRate.ToString(CultureInfo.InvariantCulture), exp.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("rates.master_exp_multiplier", out var mexp))
            AddRow("rates.master_exp_multiplier", config.MasterExperienceRate.ToString(CultureInfo.InvariantCulture), mexp.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("rates.maximum_level", out var maxLvl))
            AddRow("rates.maximum_level", config.MaximumLevel.ToString(CultureInfo.InvariantCulture), maxLvl.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("rates.maximum_master_level", out var maxMaster))
            AddRow("rates.maximum_master_level", config.MaximumMasterLevel.ToString(CultureInfo.InvariantCulture), maxMaster.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("drops.excellent_item_drop_level_delta", out var excDelta))
            AddRow("drops.excellent_item_drop_level_delta", config.ExcellentItemDropLevelDelta.ToString(CultureInfo.InvariantCulture), excDelta.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("drops.excellent_drop_level_bonus", out var excBonus))
            AddRow("drops.excellent_drop_level_bonus", config.ExcellentDropLevelBonus.ToString(CultureInfo.InvariantCulture), excBonus.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("drops.ancient_drop_level_bonus", out var ancBonus))
            AddRow("drops.ancient_drop_level_bonus", config.AncientDropLevelBonus.ToString(CultureInfo.InvariantCulture), ancBonus.ToString(CultureInfo.InvariantCulture));
        if (preset.BoolPatch.TryGetValue("drops.should_drop_money", out var dropMoney))
            AddRow("drops.should_drop_money", config.ShouldDropMoney.ToString(), dropMoney.ToString());
        if (preset.NumericPatch.TryGetValue("drops.item_drop_duration_seconds", out var itemDur))
            AddRow("drops.item_drop_duration_seconds", ((int)config.ItemDropDuration.TotalSeconds).ToString(CultureInfo.InvariantCulture), itemDur.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("drops.money_drop_duration_seconds", out var moneyDur))
            AddRow("drops.money_drop_duration_seconds", ((int)config.MoneyDropDuration.TotalSeconds).ToString(CultureInfo.InvariantCulture), moneyDur.ToString(CultureInfo.InvariantCulture));
        if (preset.NumericPatch.TryGetValue("drops.maximum_item_option_level_drop", out var maxOpt))
            AddRow("drops.maximum_item_option_level_drop", config.MaximumItemOptionLevelDrop.ToString(CultureInfo.InvariantCulture), maxOpt.ToString(CultureInfo.InvariantCulture));
        if (preset.EventTimes is { Count: > 0 } && config.MiniGameDefinitions is not null)
        {
            foreach (var et in preset.EventTimes)
            {
                var def = config.MiniGameDefinitions.FirstOrDefault(m =>
                    string.Equals(m.Type.ToString(), et.Type, StringComparison.OrdinalIgnoreCase)
                    && m.GameLevel == et.GameLevel);
                if (def is null)
                {
                    continue;
                }

                var oldEn = FormatEventTime(def.IsActive, (int)def.EnterDuration.TotalSeconds, (int)def.GameDuration.TotalSeconds, (int)def.ExitDuration.TotalSeconds);
                var newEn = FormatEventTime(et.IsActive, et.EnterDurationSeconds, et.GameDurationSeconds, et.ExitDurationSeconds);
                if (!string.Equals(oldEn, newEn, StringComparison.Ordinal))
                {
                    var oldVi = FormatEventTimeVi(def.IsActive, (int)def.EnterDuration.TotalSeconds, (int)def.GameDuration.TotalSeconds, (int)def.ExitDuration.TotalSeconds);
                    var newVi = FormatEventTimeVi(et.IsActive, et.EnterDurationSeconds, et.GameDurationSeconds, et.ExitDurationSeconds);
                    var key = $"event.{et.Type}.{et.GameLevel}";
                    rows.Add(new(key, $"Event {et.Type} Lv.{et.GameLevel}", $"Sự kiện {GetEventTypeDisplayNameVi(et.Type)} cấp {et.GameLevel}", oldEn, newEn, oldVi, newVi));
                }
            }
        }

        return rows;
    }

    private static string FormatEventTime(bool isActive, int enterSec, int gameSec, int exitSec)
        => $"{(isActive ? "on" : "off")} (enter {enterSec}s / play {gameSec}s / exit {exitSec}s)";

    private static string FormatEventTimeVi(bool isActive, int enterSec, int gameSec, int exitSec)
        => $"{(isActive ? "bật" : "tắt")} (vào {enterSec}s / chơi {gameSec}s / thoát {exitSec}s)";

    private static string GetEventTypeDisplayNameVi(string type) => type switch
    {
        "BloodCastle" => "Lâu Đài Máu",
        "DevilSquare" => "Quảng Trường Quỷ",
        "ChaosCastle" => "Lâu Đài Hỗn Loạn",
        "IllusionTemple" => "Đền Ảo Ảnh",
        "WhiteWizard" => "Phù Thủy Trắng",
        "GoldenInvasion" => "Quái Vàng",
        "RedDragon" => "Rồng Đỏ",
        "Kanturu" => "Kanturu",
        "Crywolf" => "Pháo Đài Sói",
        _ => type,
    };

    /// <summary>Validates season, keys, and strict bounds before mutating <paramref name="config"/>; refuses the whole preset on any violation.</summary>
    public static HubPresetApplyResult ValidateAndApplyPresetToConfiguration(
        GameConfiguration config,
        HubPresetEntry preset,
        string expectedRealm)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(preset);

        var normalizedExpected = NormalizeRealmKey(expectedRealm);
        var normalizedPresetRealm = NormalizeRealmKey(preset.Realm);
        if (string.IsNullOrEmpty(normalizedExpected) || !string.Equals(normalizedExpected, normalizedPresetRealm, StringComparison.Ordinal))
        {
            return new HubPresetApplyResult(
                false,
                "season_mismatch",
                $"Preset '{preset.Slug}' is for season '{preset.Realm}', not this server's season '{expectedRealm}'.",
                $"Preset '{preset.Slug}' dành cho season '{preset.Realm}', không khớp season '{expectedRealm}' của server này.");
        }

        if (preset.UnknownOrInvalidKeys.Count > 0)
        {
            var bad = string.Join(", ", preset.UnknownOrInvalidKeys);
            return new HubPresetApplyResult(
                false,
                "unknown_or_invalid_key",
                $"Preset '{preset.Slug}' contains unsupported or invalid setting keys: {bad}.",
                $"Preset '{preset.Slug}' chứa khóa cài đặt không hợp lệ hoặc chưa được hỗ trợ: {bad}.");
        }

        // Validate every single key strictly against normal settings bounds before mutating anything.
        if (!ValidatePresetBounds(preset, out var invalidKey))
        {
            return new HubPresetApplyResult(
                false,
                "out_of_range",
                $"Preset '{preset.Slug}' has an out-of-range value for '{invalidKey}'.",
                $"Preset '{preset.Slug}' có giá trị vượt giới hạn cho phép ở '{invalidKey}'.");
        }

        float? expOld = null, expApplied = null;
        float? mexpOld = null, mexpApplied = null;
        short? maxLvlOld = null, maxLvlApplied = null;
        short? maxMasterOld = null, maxMasterApplied = null;
        byte? excDeltaOld = null, excDeltaApplied = null;
        byte? excBonusOld = null, excBonusApplied = null;
        byte? ancBonusOld = null, ancBonusApplied = null;
        bool? dropMoneyOld = null, dropMoneyApplied = null;
        TimeSpan? itemDurOld = null, itemDurApplied = null;
        TimeSpan? moneyDurOld = null, moneyDurApplied = null;
        byte? maxOptOld = null, maxOptApplied = null;

        if (preset.NumericPatch.TryGetValue("rates.exp_multiplier", out var exp))
        {
            expOld = config.ExperienceRate;
            expApplied = (float)exp;
            config.ExperienceRate = expApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("rates.master_exp_multiplier", out var mexp))
        {
            mexpOld = config.MasterExperienceRate;
            mexpApplied = (float)mexp;
            config.MasterExperienceRate = mexpApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("rates.maximum_level", out var maxLvl))
        {
            maxLvlOld = config.MaximumLevel;
            maxLvlApplied = (short)Math.Round(maxLvl);
            config.MaximumLevel = maxLvlApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("rates.maximum_master_level", out var maxMaster))
        {
            maxMasterOld = config.MaximumMasterLevel;
            maxMasterApplied = (short)Math.Round(maxMaster);
            config.MaximumMasterLevel = maxMasterApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.excellent_item_drop_level_delta", out var excDelta))
        {
            excDeltaOld = config.ExcellentItemDropLevelDelta;
            excDeltaApplied = (byte)Math.Round(excDelta);
            config.ExcellentItemDropLevelDelta = excDeltaApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.excellent_drop_level_bonus", out var excBonus))
        {
            excBonusOld = config.ExcellentDropLevelBonus;
            excBonusApplied = (byte)Math.Round(excBonus);
            config.ExcellentDropLevelBonus = excBonusApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.ancient_drop_level_bonus", out var ancBonus))
        {
            ancBonusOld = config.AncientDropLevelBonus;
            ancBonusApplied = (byte)Math.Round(ancBonus);
            config.AncientDropLevelBonus = ancBonusApplied.Value;
        }

        if (preset.BoolPatch.TryGetValue("drops.should_drop_money", out var dropMoney))
        {
            dropMoneyOld = config.ShouldDropMoney;
            dropMoneyApplied = dropMoney;
            config.ShouldDropMoney = dropMoneyApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.item_drop_duration_seconds", out var itemDur))
        {
            itemDurOld = config.ItemDropDuration;
            itemDurApplied = TimeSpan.FromSeconds(Math.Round(itemDur));
            config.ItemDropDuration = itemDurApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.money_drop_duration_seconds", out var moneyDur))
        {
            moneyDurOld = config.MoneyDropDuration;
            moneyDurApplied = TimeSpan.FromSeconds(Math.Round(moneyDur));
            config.MoneyDropDuration = moneyDurApplied.Value;
        }

        if (preset.NumericPatch.TryGetValue("drops.maximum_item_option_level_drop", out var maxOpt))
        {
            maxOptOld = config.MaximumItemOptionLevelDrop;
            maxOptApplied = (byte)Math.Round(maxOpt);
            config.MaximumItemOptionLevelDrop = maxOptApplied.Value;
        }

        List<HubPresetEventTimeEntry>? eventTimesOld = null;
        List<HubPresetEventTimeEntry>? eventTimesApplied = null;
        if (preset.EventTimes is { Count: > 0 })
        {
            foreach (var et in preset.EventTimes)
            {
                if (et.EnterDurationSeconds is < 0 or > 86400
                    || et.GameDurationSeconds is < 0 or > 86400
                    || et.ExitDurationSeconds is < 0 or > 86400)
                {
                    return new HubPresetApplyResult(
                        false,
                        "out_of_bounds",
                        $"Event timing for '{et.Type} Lv.{et.GameLevel}' is out of allowed range (0-86400s).",
                        $"Thời gian sự kiện '{et.Type} cấp {et.GameLevel}' nằm ngoài giới hạn cho phép (0-86400 giây).");
                }
            }

            if (config.MiniGameDefinitions is not null)
            {
                eventTimesOld = [];
                eventTimesApplied = [];
                foreach (var et in preset.EventTimes)
                {
                    var def = config.MiniGameDefinitions.FirstOrDefault(m =>
                        string.Equals(m.Type.ToString(), et.Type, StringComparison.OrdinalIgnoreCase)
                        && m.GameLevel == et.GameLevel);
                    if (def is null)
                    {
                        continue;
                    }

                    eventTimesOld.Add(new HubPresetEventTimeEntry(
                        def.Type.ToString(),
                        def.GameLevel,
                        def.IsActive,
                        (int)def.EnterDuration.TotalSeconds,
                        (int)def.GameDuration.TotalSeconds,
                        (int)def.ExitDuration.TotalSeconds));
                    def.IsActive = et.IsActive;
                    def.EnterDuration = TimeSpan.FromSeconds(et.EnterDurationSeconds);
                    def.GameDuration = TimeSpan.FromSeconds(et.GameDurationSeconds);
                    def.ExitDuration = TimeSpan.FromSeconds(et.ExitDurationSeconds);
                    eventTimesApplied.Add(new HubPresetEventTimeEntry(
                        def.Type.ToString(),
                        def.GameLevel,
                        def.IsActive,
                        (int)def.EnterDuration.TotalSeconds,
                        (int)def.GameDuration.TotalSeconds,
                        (int)def.ExitDuration.TotalSeconds));
                }
            }
        }

        var snapshot = new HubPresetRollbackSnapshot
        {
            PresetSlug = preset.Slug,
            Realm = normalizedExpected,
            TitleEn = preset.TitleEn,
            TitleVi = preset.TitleVi,
            ExperienceRateOld = expOld,
            ExperienceRateApplied = expApplied,
            MasterExperienceRateOld = mexpOld,
            MasterExperienceRateApplied = mexpApplied,
            MaximumLevelOld = maxLvlOld,
            MaximumLevelApplied = maxLvlApplied,
            MaximumMasterLevelOld = maxMasterOld,
            MaximumMasterLevelApplied = maxMasterApplied,
            ExcellentItemDropLevelDeltaOld = excDeltaOld,
            ExcellentItemDropLevelDeltaApplied = excDeltaApplied,
            ExcellentDropLevelBonusOld = excBonusOld,
            ExcellentDropLevelBonusApplied = excBonusApplied,
            AncientDropLevelBonusOld = ancBonusOld,
            AncientDropLevelBonusApplied = ancBonusApplied,
            ShouldDropMoneyOld = dropMoneyOld,
            ShouldDropMoneyApplied = dropMoneyApplied,
            ItemDropDurationOld = itemDurOld,
            ItemDropDurationApplied = itemDurApplied,
            MoneyDropDurationOld = moneyDurOld,
            MoneyDropDurationApplied = moneyDurApplied,
            MaximumItemOptionLevelDropOld = maxOptOld,
            MaximumItemOptionLevelDropApplied = maxOptApplied,
            EventTimesOld = eventTimesOld,
            EventTimesApplied = eventTimesApplied,
        };

        return new HubPresetApplyResult(
            true,
            "applied",
            $"Applied preset '{preset.TitleEn}'. Changes take effect immediately without a server restart; you can go back to restore your previous settings.",
            $"Đã áp dụng preset '{preset.TitleVi}'. Thay đổi có hiệu lực ngay lập tức không cần khởi động lại server; bạn có thể bấm Quay lại để khôi phục cài đặt cũ.",
            snapshot);
    }

    /// <summary>
    /// Merges <paramref name="next"/> into <paramref name="existing"/> when multiple presets are applied
    /// sequentially, preserving the earliest <c>Old</c> values and updating <c>Applied</c> to the latest values.
    /// </summary>
    public static HubPresetRollbackSnapshot MergeRollbackSnapshots(
        HubPresetRollbackSnapshot? existing,
        HubPresetRollbackSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (existing is null)
        {
            return next;
        }

        return new HubPresetRollbackSnapshot
        {
            PresetSlug = next.PresetSlug,
            Realm = next.Realm,
            TitleEn = next.TitleEn,
            TitleVi = next.TitleVi,
            ExperienceRateOld = PickMergedOld(existing.ExperienceRateApplied, existing.ExperienceRateOld, next.ExperienceRateOld, (a, b) => Math.Abs(a - b) < 0.0001f),
            ExperienceRateApplied = next.ExperienceRateApplied ?? existing.ExperienceRateApplied,
            MasterExperienceRateOld = PickMergedOld(existing.MasterExperienceRateApplied, existing.MasterExperienceRateOld, next.MasterExperienceRateOld, (a, b) => Math.Abs(a - b) < 0.0001f),
            MasterExperienceRateApplied = next.MasterExperienceRateApplied ?? existing.MasterExperienceRateApplied,
            MaximumLevelOld = PickMergedOld(existing.MaximumLevelApplied, existing.MaximumLevelOld, next.MaximumLevelOld, (a, b) => a == b),
            MaximumLevelApplied = next.MaximumLevelApplied ?? existing.MaximumLevelApplied,
            MaximumMasterLevelOld = PickMergedOld(existing.MaximumMasterLevelApplied, existing.MaximumMasterLevelOld, next.MaximumMasterLevelOld, (a, b) => a == b),
            MaximumMasterLevelApplied = next.MaximumMasterLevelApplied ?? existing.MaximumMasterLevelApplied,
            ExcellentItemDropLevelDeltaOld = PickMergedOld(existing.ExcellentItemDropLevelDeltaApplied, existing.ExcellentItemDropLevelDeltaOld, next.ExcellentItemDropLevelDeltaOld, (a, b) => a == b),
            ExcellentItemDropLevelDeltaApplied = next.ExcellentItemDropLevelDeltaApplied ?? existing.ExcellentItemDropLevelDeltaApplied,
            ExcellentDropLevelBonusOld = PickMergedOld(existing.ExcellentDropLevelBonusApplied, existing.ExcellentDropLevelBonusOld, next.ExcellentDropLevelBonusOld, (a, b) => a == b),
            ExcellentDropLevelBonusApplied = next.ExcellentDropLevelBonusApplied ?? existing.ExcellentDropLevelBonusApplied,
            AncientDropLevelBonusOld = PickMergedOld(existing.AncientDropLevelBonusApplied, existing.AncientDropLevelBonusOld, next.AncientDropLevelBonusOld, (a, b) => a == b),
            AncientDropLevelBonusApplied = next.AncientDropLevelBonusApplied ?? existing.AncientDropLevelBonusApplied,
            ShouldDropMoneyOld = PickMergedOld(existing.ShouldDropMoneyApplied, existing.ShouldDropMoneyOld, next.ShouldDropMoneyOld, (a, b) => a == b),
            ShouldDropMoneyApplied = next.ShouldDropMoneyApplied ?? existing.ShouldDropMoneyApplied,
            ItemDropDurationOld = PickMergedOld(existing.ItemDropDurationApplied, existing.ItemDropDurationOld, next.ItemDropDurationOld, (a, b) => a == b),
            ItemDropDurationApplied = next.ItemDropDurationApplied ?? existing.ItemDropDurationApplied,
            MoneyDropDurationOld = PickMergedOld(existing.MoneyDropDurationApplied, existing.MoneyDropDurationOld, next.MoneyDropDurationOld, (a, b) => a == b),
            MoneyDropDurationApplied = next.MoneyDropDurationApplied ?? existing.MoneyDropDurationApplied,
            MaximumItemOptionLevelDropOld = PickMergedOld(existing.MaximumItemOptionLevelDropApplied, existing.MaximumItemOptionLevelDropOld, next.MaximumItemOptionLevelDropOld, (a, b) => a == b),
            MaximumItemOptionLevelDropApplied = next.MaximumItemOptionLevelDropApplied ?? existing.MaximumItemOptionLevelDropApplied,
            EventTimesOld = MergeEventTimeOld(existing.EventTimesApplied, existing.EventTimesOld, next.EventTimesOld),
            EventTimesApplied = MergeEventTimeApplied(existing.EventTimesApplied, next.EventTimesApplied),
        };
    }

    private static T? PickMergedOld<T>(T? prevApplied, T? prevOld, T? nextOld, Func<T, T, bool> equals)
        where T : struct
    {
        if (prevApplied is { } pa && nextOld is { } no && !equals(pa, no))
        {
            return no;
        }

        return prevOld ?? nextOld;
    }

    private static bool SameEventKey(HubPresetEventTimeEntry a, HubPresetEventTimeEntry b)
        => string.Equals(a.Type, b.Type, StringComparison.OrdinalIgnoreCase) && a.GameLevel == b.GameLevel;

    private static List<HubPresetEventTimeEntry>? MergeEventTimeOld(
        List<HubPresetEventTimeEntry>? prevApplied,
        List<HubPresetEventTimeEntry>? prevOld,
        List<HubPresetEventTimeEntry>? nextOld)
    {
        if (nextOld is null || nextOld.Count == 0)
        {
            return prevOld;
        }

        if (prevOld is null || prevOld.Count == 0)
        {
            return new List<HubPresetEventTimeEntry>(nextOld);
        }

        var merged = new List<HubPresetEventTimeEntry>(prevOld);
        foreach (var no in nextOld)
        {
            var existingIdx = merged.FindIndex(e => SameEventKey(e, no));
            var pa = prevApplied?.FirstOrDefault(e => SameEventKey(e, no));
            var po = existingIdx >= 0 ? merged[existingIdx] : null;
            var chosen = pa is not null && pa == no && po is not null ? po : no;
            if (existingIdx >= 0)
            {
                merged[existingIdx] = chosen;
            }
            else
            {
                merged.Add(chosen);
            }
        }

        return merged;
    }

    private static List<HubPresetEventTimeEntry>? MergeEventTimeApplied(
        List<HubPresetEventTimeEntry>? prevApplied,
        List<HubPresetEventTimeEntry>? nextApplied)
    {
        if (nextApplied is null || nextApplied.Count == 0)
        {
            return prevApplied;
        }

        if (prevApplied is null || prevApplied.Count == 0)
        {
            return new List<HubPresetEventTimeEntry>(nextApplied);
        }

        var merged = new List<HubPresetEventTimeEntry>(prevApplied);
        foreach (var na in nextApplied)
        {
            var existingIdx = merged.FindIndex(e => SameEventKey(e, na));
            if (existingIdx >= 0)
            {
                merged[existingIdx] = na;
            }
            else
            {
                merged.Add(na);
            }
        }

        return merged;
    }
    /// <summary>
    /// Restores untouched fields from <paramref name="snapshot"/> without silently overwriting
    /// any setting that the host modified manually after applying the preset.
    /// </summary>
    public static HubPresetRollbackResult RollbackPresetOnConfiguration(GameConfiguration config, HubPresetRollbackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(snapshot);

        var restored = new List<string>();
        var skipped = new List<string>();

        if (snapshot.ExperienceRateOld is { } expOld && snapshot.ExperienceRateApplied is { } expApp)
        {
            if (Math.Abs(config.ExperienceRate - expApp) < 0.0001f) { config.ExperienceRate = expOld; restored.Add("rates.exp_multiplier"); }
            else { skipped.Add("rates.exp_multiplier"); }
        }

        if (snapshot.MasterExperienceRateOld is { } mexpOld && snapshot.MasterExperienceRateApplied is { } mexpApp)
        {
            if (Math.Abs(config.MasterExperienceRate - mexpApp) < 0.0001f) { config.MasterExperienceRate = mexpOld; restored.Add("rates.master_exp_multiplier"); }
            else { skipped.Add("rates.master_exp_multiplier"); }
        }

        if (snapshot.MaximumLevelOld is { } maxLvlOld && snapshot.MaximumLevelApplied is { } maxLvlApp)
        {
            if (config.MaximumLevel == maxLvlApp) { config.MaximumLevel = maxLvlOld; restored.Add("rates.maximum_level"); }
            else { skipped.Add("rates.maximum_level"); }
        }

        if (snapshot.MaximumMasterLevelOld is { } maxMasterOld && snapshot.MaximumMasterLevelApplied is { } maxMasterApp)
        {
            if (config.MaximumMasterLevel == maxMasterApp) { config.MaximumMasterLevel = maxMasterOld; restored.Add("rates.maximum_master_level"); }
            else { skipped.Add("rates.maximum_master_level"); }
        }

        if (snapshot.ExcellentItemDropLevelDeltaOld is { } excDeltaOld && snapshot.ExcellentItemDropLevelDeltaApplied is { } excDeltaApp)
        {
            if (config.ExcellentItemDropLevelDelta == excDeltaApp) { config.ExcellentItemDropLevelDelta = excDeltaOld; restored.Add("drops.excellent_item_drop_level_delta"); }
            else { skipped.Add("drops.excellent_item_drop_level_delta"); }
        }

        if (snapshot.ExcellentDropLevelBonusOld is { } excBonusOld && snapshot.ExcellentDropLevelBonusApplied is { } excBonusApp)
        {
            if (config.ExcellentDropLevelBonus == excBonusApp) { config.ExcellentDropLevelBonus = excBonusOld; restored.Add("drops.excellent_drop_level_bonus"); }
            else { skipped.Add("drops.excellent_drop_level_bonus"); }
        }

        if (snapshot.AncientDropLevelBonusOld is { } ancBonusOld && snapshot.AncientDropLevelBonusApplied is { } ancBonusApp)
        {
            if (config.AncientDropLevelBonus == ancBonusApp) { config.AncientDropLevelBonus = ancBonusOld; restored.Add("drops.ancient_drop_level_bonus"); }
            else { skipped.Add("drops.ancient_drop_level_bonus"); }
        }

        if (snapshot.ShouldDropMoneyOld is { } dropMoneyOld && snapshot.ShouldDropMoneyApplied is { } dropMoneyApp)
        {
            if (config.ShouldDropMoney == dropMoneyApp) { config.ShouldDropMoney = dropMoneyOld; restored.Add("drops.should_drop_money"); }
            else { skipped.Add("drops.should_drop_money"); }
        }

        if (snapshot.ItemDropDurationOld is { } itemDurOld && snapshot.ItemDropDurationApplied is { } itemDurApp)
        {
            if (config.ItemDropDuration == itemDurApp) { config.ItemDropDuration = itemDurOld; restored.Add("drops.item_drop_duration_seconds"); }
            else { skipped.Add("drops.item_drop_duration_seconds"); }
        }

        if (snapshot.MoneyDropDurationOld is { } moneyDurOld && snapshot.MoneyDropDurationApplied is { } moneyDurApp)
        {
            if (config.MoneyDropDuration == moneyDurApp) { config.MoneyDropDuration = moneyDurOld; restored.Add("drops.money_drop_duration_seconds"); }
            else { skipped.Add("drops.money_drop_duration_seconds"); }
        }

        if (snapshot.MaximumItemOptionLevelDropOld is { } maxOptOld && snapshot.MaximumItemOptionLevelDropApplied is { } maxOptApp)
        {
            if (config.MaximumItemOptionLevelDrop == maxOptApp) { config.MaximumItemOptionLevelDrop = maxOptOld; restored.Add("drops.maximum_item_option_level_drop"); }
            else { skipped.Add("drops.maximum_item_option_level_drop"); }
        }

        if (snapshot.EventTimesOld is { Count: > 0 } oldEvents && snapshot.EventTimesApplied is { Count: > 0 } appEvents && config.MiniGameDefinitions is not null)
        {
            foreach (var oldEt in oldEvents)
            {
                var appEt = appEvents.FirstOrDefault(a =>
                    string.Equals(a.Type, oldEt.Type, StringComparison.OrdinalIgnoreCase) && a.GameLevel == oldEt.GameLevel);
                var def = config.MiniGameDefinitions.FirstOrDefault(m =>
                    string.Equals(m.Type.ToString(), oldEt.Type, StringComparison.OrdinalIgnoreCase) && m.GameLevel == oldEt.GameLevel);
                if (appEt is null || def is null)
                {
                    continue;
                }

                var key = $"event.{oldEt.Type}.{oldEt.GameLevel}";
                var matchesApplied = def.IsActive == appEt.IsActive
                    && (int)def.EnterDuration.TotalSeconds == appEt.EnterDurationSeconds
                    && (int)def.GameDuration.TotalSeconds == appEt.GameDurationSeconds
                    && (int)def.ExitDuration.TotalSeconds == appEt.ExitDurationSeconds;
                if (matchesApplied)
                {
                    def.IsActive = oldEt.IsActive;
                    def.EnterDuration = TimeSpan.FromSeconds(oldEt.EnterDurationSeconds);
                    def.GameDuration = TimeSpan.FromSeconds(oldEt.GameDurationSeconds);
                    def.ExitDuration = TimeSpan.FromSeconds(oldEt.ExitDurationSeconds);
                    restored.Add(key);
                }
                else
                {
                    skipped.Add(key);
                }
            }
        }

        if (skipped.Count > 0)
        {
            var skippedEn = string.Join(", ", skipped.Select(k => GetSettingDisplayName(k).En));
            var skippedVi = string.Join(", ", skipped.Select(k => GetSettingDisplayName(k).Vi));
            return new HubPresetRollbackResult(
                restored.Count > 0,
                restored,
                skipped,
                $"Kept manually edited settings ({skippedEn}) without overwriting them; restored {restored.Count} unchanged setting(s) immediately (no restart needed).",
                $"Đã giữ nguyên các mục bạn tự chỉnh sau khi áp dụng ({skippedVi}) và khôi phục ngay {restored.Count} mục còn lại (không cần khởi động lại).");
        }

        return new HubPresetRollbackResult(
            true,
            restored,
            skipped,
            "Restored previous settings. Changes take effect immediately without a server restart.",
            "Đã khôi phục cài đặt cũ. Thay đổi có hiệu lực ngay lập tức, không cần khởi động lại server.");
    }

    public static string GetRollbackFilePath(string directoryPath, string realmKey)
        => Path.Combine(directoryPath, $"hub-preset-rollback-{NormalizeRealmKey(realmKey)}.json");

    public static void SaveRollbackSnapshot(string directoryPath, HubPresetRollbackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Directory.CreateDirectory(directoryPath);
        var path = GetRollbackFilePath(directoryPath, snapshot.Realm);
        var tempPath = $"{path}.tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(snapshot));
        File.Move(tempPath, path, overwrite: true);
    }

    public static HubPresetRollbackSnapshot? LoadRollbackSnapshot(string directoryPath, string realmKey)
    {
        var path = GetRollbackFilePath(directoryPath, realmKey);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HubPresetRollbackSnapshot>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    public static void DeleteRollbackSnapshot(string directoryPath, string realmKey)
    {
        var path = GetRollbackFilePath(directoryPath, realmKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public const int MaxCustomTemplatesPerRealm = 50;

    /// <summary>Sanitizes a host-supplied template display name into a safe lowercase slug.</summary>
    public static string BuildTemplateSlug(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "custom-template";
        }

        var sb = new System.Text.StringBuilder(40);
        var lastDash = false;
        foreach (var ch in rawName.Trim().ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= 40)
            {
                break;
            }
        }

        var slug = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(slug) ? "custom-template" : slug;
    }

    /// <summary>
    /// Captures the host's current <see cref="GameConfiguration"/> rates and drop settings into a reusable
    /// <see cref="HubPresetEntry"/> so it can be previewed, applied, and rolled back through the exact same pipeline.
    /// </summary>
    public static HubPresetEntry CaptureCurrentSettingsAsTemplate(
        GameConfiguration config,
        string name,
        string realmKey)
    {
        ArgumentNullException.ThrowIfNull(config);
        var normalizedRealm = NormalizeRealmKey(realmKey);
        if (string.IsNullOrEmpty(normalizedRealm))
        {
            throw new ArgumentException("The season of a template must be a known season.", nameof(realmKey));
        }

        var trimmedName = string.IsNullOrWhiteSpace(name) ? "Custom template" : name.Trim();
        if (trimmedName.Length > 60)
        {
            trimmedName = trimmedName[..60];
        }

        var slug = BuildTemplateSlug(trimmedName);
        var numeric = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["rates.exp_multiplier"] = config.ExperienceRate,
            ["rates.master_exp_multiplier"] = config.MasterExperienceRate,
            ["rates.maximum_level"] = config.MaximumLevel,
            ["rates.maximum_master_level"] = config.MaximumMasterLevel,
            ["drops.excellent_item_drop_level_delta"] = config.ExcellentItemDropLevelDelta,
            ["drops.excellent_drop_level_bonus"] = config.ExcellentDropLevelBonus,
            ["drops.ancient_drop_level_bonus"] = config.AncientDropLevelBonus,
            ["drops.item_drop_duration_seconds"] = (int)config.ItemDropDuration.TotalSeconds,
            ["drops.money_drop_duration_seconds"] = (int)config.MoneyDropDuration.TotalSeconds,
            ["drops.maximum_item_option_level_drop"] = config.MaximumItemOptionLevelDrop,
        };
        var bools = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["drops.should_drop_money"] = config.ShouldDropMoney,
        };

        var eventTimes = config.MiniGameDefinitions is null
            ? []
            : config.MiniGameDefinitions
                .OrderBy(m => m.Type.ToString(), StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.GameLevel)
                .Select(m => new HubPresetEventTimeEntry(
                    m.Type.ToString(),
                    m.GameLevel,
                    m.IsActive,
                    (int)m.EnterDuration.TotalSeconds,
                    (int)m.GameDuration.TotalSeconds,
                    (int)m.ExitDuration.TotalSeconds))
                .ToList();

        return new HubPresetEntry(
            PresetId: $"custom:{normalizedRealm}:{slug}",
            Slug: slug,
            TitleEn: trimmedName,
            TitleVi: trimmedName,
            DescriptionEn: "Saved from current server settings.",
            DescriptionVi: "Đã lưu từ cài đặt hiện tại của server.",
            Realm: normalizedRealm,
            NumericPatch: numeric,
            BoolPatch: bools,
            UnknownOrInvalidKeys: [],
            EventTimes: eventTimes);
    }

    public static string GetCustomTemplatesFilePath(string directoryPath, string realmKey)
        => Path.Combine(directoryPath, $"hub-custom-templates-{NormalizeRealmKey(realmKey)}.json");

    public static IReadOnlyList<HubPresetEntry> LoadCustomTemplates(string directoryPath, string realmKey)
    {
        var path = GetCustomTemplatesFilePath(directoryPath, realmKey);
        if (!File.Exists(path))
        {
            return [];
        }

        List<HubPresetEntry>? list;
        try
        {
            list = JsonSerializer.Deserialize<List<HubPresetEntry>>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Saved templates file is damaged and will not be overwritten: {Path.GetFileName(path)}", ex);
        }

        return list ?? throw new InvalidDataException($"Saved templates file is damaged and will not be overwritten: {Path.GetFileName(path)}");
    }

    public static IReadOnlyList<HubPresetEntry> SaveCustomTemplate(string directoryPath, HubPresetEntry template)
    {
        ArgumentNullException.ThrowIfNull(template);
        Directory.CreateDirectory(directoryPath);
        var normalizedRealm = NormalizeRealmKey(template.Realm);
        var list = LoadCustomTemplates(directoryPath, normalizedRealm)
            .Where(t => !string.Equals(t.Slug, template.Slug, StringComparison.Ordinal))
            .ToList();
        list.Insert(0, template);
        if (list.Count > MaxCustomTemplatesPerRealm)
        {
            list = list.Take(MaxCustomTemplatesPerRealm).ToList();
        }

        var path = GetCustomTemplatesFilePath(directoryPath, normalizedRealm);
        var tmpPath = $"{path}.tmp";
        File.WriteAllText(tmpPath, JsonSerializer.Serialize(list));
        File.Move(tmpPath, path, overwrite: true);
        return list;
    }

    public static IReadOnlyList<HubPresetEntry> DeleteCustomTemplate(string directoryPath, string realmKey, string slug)
    {
        var normalizedRealm = NormalizeRealmKey(realmKey);
        var list = LoadCustomTemplates(directoryPath, normalizedRealm)
            .Where(t => !string.Equals(t.Slug, slug, StringComparison.Ordinal))
            .ToList();
        var path = GetCustomTemplatesFilePath(directoryPath, normalizedRealm);
        Directory.CreateDirectory(directoryPath);
        var tmpPath = $"{path}.tmp";
        File.WriteAllText(tmpPath, JsonSerializer.Serialize(list));
        File.Move(tmpPath, path, overwrite: true);
        return list;
    }

    private static bool ValidatePresetBounds(HubPresetEntry preset, out string invalidKey)
    {
        foreach (var (key, val) in preset.NumericPatch)
        {
            bool valid = key switch
            {
                "rates.exp_multiplier" => !double.IsNaN(val) && val >= 0.1 && val <= 10000.0,
                "rates.master_exp_multiplier" => !double.IsNaN(val) && val >= 0.1 && val <= 10000.0,
                "rates.maximum_level" => IsWholeNumberInRange(val, 1, 400),
                "rates.maximum_master_level" => IsWholeNumberInRange(val, 0, 400),
                "drops.excellent_item_drop_level_delta" => IsWholeNumberInRange(val, 0, 100),
                "drops.excellent_drop_level_bonus" => IsWholeNumberInRange(val, 0, 200),
                "drops.ancient_drop_level_bonus" => IsWholeNumberInRange(val, 0, 200),
                "drops.item_drop_duration_seconds" => IsWholeNumberInRange(val, 5, 600),
                "drops.money_drop_duration_seconds" => IsWholeNumberInRange(val, 5, 600),
                "drops.maximum_item_option_level_drop" => IsWholeNumberInRange(val, 0, 7),
                _ => false,
            };

            if (!valid)
            {
                invalidKey = key;
                return false;
            }
        }

        foreach (var key in preset.BoolPatch.Keys)
        {
            if (key != "drops.should_drop_money")
            {
                invalidKey = key;
                return false;
            }
        }

        invalidKey = string.Empty;
        return true;
    }

    private static bool IsWholeNumberInRange(double value, int min, int max)
        => !double.IsNaN(value) && !double.IsInfinity(value) && Math.Abs(value - Math.Round(value)) < 0.0001 && value >= min && value <= max;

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
            var unknownOrInvalid = new List<string>();
            if (item.TryGetProperty("settingsPatch", out var patchEl) && patchEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in patchEl.EnumerateObject())
                {
                    if (prop.Name == "drops.should_drop_money")
                    {
                        if (prop.Value.ValueKind == JsonValueKind.True || prop.Value.ValueKind == JsonValueKind.False)
                        {
                            boolPatch[prop.Name] = prop.Value.GetBoolean();
                        }
                        else
                        {
                            unknownOrInvalid.Add(prop.Name);
                        }
                    }
                    else if (IsKnownNumericPresetKey(prop.Name))
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out var num))
                        {
                            numericPatch[prop.Name] = num;
                        }
                        else
                        {
                            unknownOrInvalid.Add(prop.Name);
                        }
                    }
                    else
                    {
                        unknownOrInvalid.Add(prop.Name);
                    }
                }
            }

            list.Add(new HubPresetEntry(presetId, slug, titleEn, titleVi, descEn, descVi, realm, numericPatch, boolPatch, unknownOrInvalid));
        }

        return list;
    }

    private static bool IsKnownNumericPresetKey(string key) => key is
        "rates.exp_multiplier"
        or "rates.master_exp_multiplier"
        or "rates.maximum_level"
        or "rates.maximum_master_level"
        or "drops.excellent_item_drop_level_delta"
        or "drops.excellent_drop_level_bonus"
        or "drops.ancient_drop_level_bonus"
        or "drops.item_drop_duration_seconds"
        or "drops.money_drop_duration_seconds"
        or "drops.maximum_item_option_level_drop";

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
