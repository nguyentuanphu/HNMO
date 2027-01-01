// <copyright file="BridgeRuntimeFeaturePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// Lightweight runtime feature policy evaluator for components that reference <c>HNMO.Integrity</c> directly
/// (such as the web bridge, tunnel host, rate limiters, and Classic realm checks), reusing
/// <see cref="SignedFeaturePolicyEvaluator"/> and <c>save/hnmo-state.json</c> <c>hostFeaturePauses</c>.
/// </summary>
public static class BridgeRuntimeFeaturePolicy
{
    private const string HostPauseSection = "hostFeaturePauses";

    private static readonly ConcurrentDictionary<string, EffectiveFeaturePolicyState> LastValidPolicyByFile =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Optional test hook overriding runtime feature allowance without touching disk.</summary>
    internal static Func<string, bool>? OverrideIsFeatureAllowedForTests { get; set; }

    /// <summary>Determines whether <paramref name="featureId"/> is permitted under persisted Hub policy and local host pauses.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <param name="saveDirectory">Save folder containing <c>developer-hub.json</c> and <c>hnmo-state.json</c>; defaults to <c>AppContext.BaseDirectory/save</c>.</param>
    /// <param name="realm">Optional realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>) for per-realm pause lookup.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <param name="machineId">Optional machine ID override.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID override.</param>
    /// <param name="overridePublicKeyPem">Optional SPKI Ed25519 public key PEM override for tests.</param>
    /// <returns><see langword="true"/> when permitted; otherwise <see langword="false"/>.</returns>
    public static bool IsFeatureAllowed(
        string? featureId,
        string? saveDirectory = null,
        string? realm = null,
        DateTimeOffset? nowUtc = null,
        string? machineId = null,
        string? legacyMachineId = null,
        byte[]? overridePublicKeyPem = null)
    {
        var canonical = CanonicalizeFeatureId(featureId);
        if (canonical is null)
        {
            return false;
        }

        if (OverrideIsFeatureAllowedForTests is { } testOverride)
        {
            return testOverride(canonical);
        }

        var dir = string.IsNullOrWhiteSpace(saveDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "save")
            : Path.GetFullPath(saveDirectory);

        var hubStatePath = Path.Combine(dir, HubFolderLimits.StateFileName);
        var policy = EvaluatePersistedPolicy(
            hubStatePath,
            nowUtc ?? DateTimeOffset.UtcNow,
            machineId ?? HostMachineIdentity.MachineId,
            legacyMachineId ?? HostMachineIdentity.LegacyMachineId,
            overridePublicKeyPem);

        if (!policy.IsFeatureAllowed(canonical))
        {
            return false;
        }

        if (HostFeatureIds.Keys.TryGetValue(canonical, out var hostFunction) && !SavedHostRules.IsAllowed(hostFunction, dir, nowUtc))
        {
            return false;
        }

        return !IsPausedInStateFiles(dir, canonical, realm);
    }

    /// <summary>Returns the representative <see cref="SeasonSwitchEntry"/> when a validly signed Hub policy places all four seasons under emergency stop.</summary>
    public static SeasonSwitchEntry? GetActiveHostBlock(
        string? saveDirectory = null,
        DateTimeOffset? nowUtc = null,
        string? machineId = null,
        string? legacyMachineId = null,
        byte[]? overridePublicKeyPem = null)
    {
        var dir = string.IsNullOrWhiteSpace(saveDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "save")
            : Path.GetFullPath(saveDirectory);
        var hubStatePath = Path.Combine(dir, HubFolderLimits.StateFileName);
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var resolvedMachine = machineId ?? HostMachineIdentity.MachineId;
        var resolvedLegacy = legacyMachineId ?? HostMachineIdentity.LegacyMachineId;
        var policy = EvaluatePersistedPolicy(
            hubStatePath,
            now,
            resolvedMachine,
            resolvedLegacy,
            overridePublicKeyPem);
        return SeasonSwitchEvaluator.IsAllSeasonsEmergencyStop(policy, now, resolvedMachine, resolvedLegacy, out var rep)
            ? rep
            : null;
    }

    /// <summary>Returns <see langword="true"/> when a validly signed Hub host block is active.</summary>
    public static bool IsHostBlocked(
        string? saveDirectory = null,
        DateTimeOffset? nowUtc = null,
        string? machineId = null,
        string? legacyMachineId = null,
        byte[]? overridePublicKeyPem = null)
        => GetActiveHostBlock(saveDirectory, nowUtc, machineId, legacyMachineId, overridePublicKeyPem) is not null;

    /// <summary>Determines whether <paramref name="realm"/> is allowed (enforcing <c>whitelabel-classic:classic</c> on Classic realms).</summary>
    /// <param name="realm">Target realm (<c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>).</param>
    /// <param name="saveDirectory">Save folder path.</param>
    /// <param name="nowUtc">Optional UTC timestamp override.</param>
    /// <param name="machineId">Optional machine ID override.</param>
    /// <param name="legacyMachineId">Optional legacy machine ID override.</param>
    /// <param name="overridePublicKeyPem">Optional public key PEM override for tests.</param>
    /// <returns><see langword="true"/> when the realm is enabled; otherwise <see langword="false"/>.</returns>
    public static bool IsRealmAllowed(
        string? realm,
        string? saveDirectory = null,
        DateTimeOffset? nowUtc = null,
        string? machineId = null,
        string? legacyMachineId = null,
        byte[]? overridePublicKeyPem = null)
    {
        var normalizedRealm = NormalizeRealm(realm);
        if (!string.Equals(normalizedRealm, "classic", StringComparison.Ordinal))
        {
            return true;
        }

        return IsFeatureAllowed(
            "whitelabel-classic:classic",
            saveDirectory,
            normalizedRealm,
            nowUtc,
            machineId,
            legacyMachineId,
            overridePublicKeyPem);
    }

    /// <summary>Evaluates persisted <c>developer-hub.json</c> with transient I/O retention (retains last valid policy rather than clearing on lock errors).</summary>
    /// <param name="hubStatePath">Path to <c>developer-hub.json</c>.</param>
    /// <param name="nowUtc">Evaluation UTC timestamp.</param>
    /// <param name="machineId">Machine identifier.</param>
    /// <param name="legacyMachineId">Legacy machine identifier.</param>
    /// <param name="overridePublicKeyPem">Optional SPKI Ed25519 PEM key override.</param>
    /// <returns>The effective policy state.</returns>
    public static EffectiveFeaturePolicyState EvaluatePersistedPolicy(
        string hubStatePath,
        DateTimeOffset nowUtc,
        string machineId,
        string legacyMachineId,
        byte[]? overridePublicKeyPem = null)
    {
        var fullPath = Path.GetFullPath(hubStatePath);
        var clockHwPath = fullPath + ".clock-hw.json";
        var storedClockHw = MonotonicClockHighWaterStore.Read(clockHwPath);

        if (!File.Exists(fullPath))
        {
            if (LastValidPolicyByFile.TryGetValue(fullPath, out var cachedOnMissing))
            {
                return cachedOnMissing with { FolderLimitEnforced = null, DeveloperMachine = null };
            }

            return SignedFeaturePolicyEvaluator.EvaluateEffective(
                policyNode: null,
                machineId: machineId,
                nowUtc: nowUtc,
                persistedClockHighWaterUtc: storedClockHw,
                legacyMachineId: legacyMachineId,
                overridePublicKeyPem: overridePublicKeyPem);
        }

        IReadOnlyList<SeasonSwitchEntry>? cachedSwitches = LastValidPolicyByFile.TryGetValue(fullPath, out var priorValid)
            ? priorValid.SeasonSwitches
            : null;

        JsonObject? root;
        try
        {
            var raw = File.ReadAllText(fullPath);
            root = JsonNode.Parse(raw) as JsonObject;
            if (root is null)
            {
                return SignedFeaturePolicyEvaluator.EvaluateEffective(
                    null,
                    machineId,
                    nowUtc,
                    storedClockHw,
                    legacyMachineId,
                    overridePublicKeyPem,
                    0,
                    null,
                    null,
                    stateCorrupt: true,
                    lastVerifiedSeasonSwitches: cachedSwitches);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (LastValidPolicyByFile.TryGetValue(fullPath, out var retained))
            {
                return retained with { FolderLimitEnforced = null, DeveloperMachine = null };
            }

            return new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Missing,
                IsVerified: false,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: [],
                DisabledFeatures: [],
                Revision: 0,
                IssuedAt: null,
                ExpiresAt: null,
                Message: "Hub policy store temporarily unreadable; defaulting open until first verified policy loads.");
        }
        catch (JsonException)
        {
            IReadOnlyList<string> prevGlobal = [];
            IReadOnlyList<string> prevDisabled = [];
            long prevRev = 0;
            if (LastValidPolicyByFile.TryGetValue(fullPath, out var retained))
            {
                prevGlobal = retained.GlobalDisable;
                prevDisabled = retained.DisabledFeatures;
                prevRev = retained.Revision;
            }

            return SignedFeaturePolicyEvaluator.EvaluateEffective(
                null,
                machineId,
                nowUtc,
                storedClockHw,
                legacyMachineId,
                overridePublicKeyPem,
                prevRev,
                prevGlobal,
                prevDisabled,
                stateCorrupt: true,
                lastVerifiedSeasonSwitches: cachedSwitches);
        }

        var policyNode = root["FeaturePolicy"] ?? root["featurePolicy"];
        var rev = ReadLong(root["FeaturePolicyRevision"] ?? root["featurePolicyRevision"]);
        var jsonClockHw = TryParseIsoUtc((root["FeaturePolicyClockHighWaterUtc"] ?? root["featurePolicyClockHighWaterUtc"])?.GetValue<string?>());
        var clockHw = (jsonClockHw, storedClockHw) switch
        {
            ({ } j, { } s) => j >= s ? j : s,
            ({ } j, null) => j,
            (null, { } s) => s,
            _ => (DateTimeOffset?)null,
        };
        var lastGlobal = ReadStringArray(root["LastVerifiedGlobalDisable"] ?? root["lastVerifiedGlobalDisable"]);
        var lastDisabled = ReadStringArray(root["LastVerifiedDisabledFeatures"] ?? root["lastVerifiedDisabledFeatures"]);
        var persistedSwitches = ReadSeasonSwitches(root["LastVerifiedSeasonSwitches"] ?? root["lastVerifiedSeasonSwitches"]);
        var mergedSwitches = MergeSeasonSwitches(cachedSwitches, persistedSwitches);

        var evaluated = SignedFeaturePolicyEvaluator.EvaluateEffective(
            policyNode,
            machineId,
            nowUtc,
            clockHw,
            legacyMachineId,
            overridePublicKeyPem,
            rev,
            lastGlobal,
            lastDisabled,
            stateCorrupt: false,
            lastVerifiedSeasonSwitches: mergedSwitches);

        if (evaluated.IsVerified || evaluated.Status == FeaturePolicyStatus.Expired)
        {
            LastValidPolicyByFile[fullPath] = evaluated;
            if (evaluated.IsVerified)
            {
                MonotonicClockHighWaterStore.AdvanceAndPersist(clockHwPath, nowUtc);
            }
        }

        return evaluated;
    }

    internal static void ClearCachedPoliciesForTests()
    {
        LastValidPolicyByFile.Clear();
        MonotonicClockHighWaterStore.ClearCacheForTests();
    }

    private static bool IsPausedInStateFiles(string saveDir, string canonicalFeatureId, string? realm)
    {
        var normalizedRealm = NormalizeRealm(realm);
        var sharedStatePath = Path.Combine(saveDir, "hnmo-state.json");
        if (IsPausedInSingleFile(sharedStatePath, canonicalFeatureId, normalizedRealm))
        {
            return true;
        }

        if (!string.Equals(normalizedRealm, HnmoSeasonInstance.SeasonSix, StringComparison.Ordinal))
        {
            var realmStatePath = Path.Combine(saveDir, normalizedRealm, "hnmo-state.json");
            if (IsPausedInSingleFile(realmStatePath, canonicalFeatureId, normalizedRealm))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPausedInSingleFile(string path, string canonicalFeatureId, string normalizedRealm)
    {
        try
        {
            if (LastGoodStateSection.Read(path, HostPauseSection) is not { ValueKind: JsonValueKind.Object } pauseSection)
            {
                return false;
            }

            var sep = canonicalFeatureId.IndexOf(':');
            var parentId = sep > 0 ? canonicalFeatureId[..sep] : null;
            bool MatchesList(JsonElement arrayEl)
            {
                foreach (var item in arrayEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var normalized = CanonicalizeFeatureId(item.GetString());
                    if (normalized is null)
                    {
                        continue;
                    }

                    if (string.Equals(normalized, canonicalFeatureId, StringComparison.Ordinal)
                        || (parentId is not null && string.Equals(normalized, parentId, StringComparison.Ordinal)))
                    {
                        return true;
                    }
                }

                return false;
            }

            foreach (var prop in pauseSection.EnumerateObject())
            {
                if (string.Equals(prop.Name, "PauseFeatures", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Array
                    && MatchesList(prop.Value))
                {
                    return true;
                }

                if (string.Equals(prop.Name, "PauseFeaturesByRealm", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var realmEntry in prop.Value.EnumerateObject())
                    {
                        if (string.Equals(NormalizeRealm(realmEntry.Name), normalizedRealm, StringComparison.Ordinal)
                            && realmEntry.Value.ValueKind == JsonValueKind.Array
                            && MatchesList(realmEntry.Value))
                        {
                            return true;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }

        return false;
    }

    private static string? CanonicalizeFeatureId(string? raw)
    {
        var normalized = SecurityLicenseParser.NormalizeFeatureId(raw);
        if (string.Equals(normalized, "ultimate-autoplay:boss-alerts", StringComparison.Ordinal))
        {
            return "ultimate-autoplay:boss-focus";
        }

        return normalized;
    }

    private static string NormalizeRealm(string? realm)
    {
        var trimmed = realm?.Trim().ToLowerInvariant();
        return trimmed switch
        {
            "s6" or "seasonsix" or "season6" => HnmoSeasonInstance.SeasonSix,
            "s9" or "seasonnine" or "season9" => HnmoSeasonInstance.SeasonNine,
            "arena" => HnmoSeasonInstance.Arena,
            "classic" or "0.97d" or "097d" => "classic",
            _ => HnmoSeasonInstance.Current,
        };
    }

    private static long ReadLong(JsonNode? node)
        => node is JsonValue v && v.TryGetValue<long>(out var value) ? value : 0L;

    private static DateTimeOffset? TryParseIsoUtc(string? text)
        => DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;

    private static List<string> ReadStringArray(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return [];
        }

        var result = new List<string>(array.Count);
        foreach (var entry in array)
        {
            if (entry is JsonValue v && v.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
            {
                result.Add(text.Trim());
            }
        }

        return result;
    }

    private static IReadOnlyList<SeasonSwitchEntry> ReadSeasonSwitches(JsonNode? node)
    {
        if (node is not JsonArray array || array.Count == 0)
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<SeasonSwitchEntry>>(
                array.ToJsonString(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<SeasonSwitchEntry> MergeSeasonSwitches(
        IReadOnlyList<SeasonSwitchEntry>? preferred,
        IReadOnlyList<SeasonSwitchEntry>? fallback)
    {
        if ((preferred is null || preferred.Count == 0) && (fallback is null || fallback.Count == 0))
        {
            return [];
        }

        var bySeason = new Dictionary<string, SeasonSwitchEntry>(StringComparer.OrdinalIgnoreCase);
        if (fallback is not null)
        {
            foreach (var entry in fallback)
            {
                if (entry is not null && !string.IsNullOrWhiteSpace(entry.Season))
                {
                    bySeason[entry.Season] = entry;
                }
            }
        }

        if (preferred is not null)
        {
            foreach (var entry in preferred)
            {
                if (entry is not null && !string.IsNullOrWhiteSpace(entry.Season))
                {
                    bySeason[entry.Season] = entry;
                }
            }
        }

        var ordered = new List<SeasonSwitchEntry>(bySeason.Count);
        foreach (var season in SeasonSwitchEntry.CanonicalSeasons)
        {
            if (bySeason.TryGetValue(season, out var entry))
            {
                ordered.Add(entry);
            }
        }

        return ordered;
    }
}
