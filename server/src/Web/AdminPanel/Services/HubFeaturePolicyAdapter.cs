// <copyright file="HubFeaturePolicyAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Read-only adapter over Hub-controlled feature policy state plus optional host-side local pause (disable-only).
/// Hub owns <c>enforceFeatureGates</c>, <c>globalDisable</c>, and per-host overrides; host code can never bypass Hub gates.
/// </summary>
internal static class HubFeaturePolicyAdapter
{
    /// <summary>State store section name for host-side disable-only pauses.</summary>
    internal const string HostPauseSection = "hostFeaturePauses";

    /// <summary>Canonical Hub feature catalog identifiers.</summary>
    internal static IReadOnlyList<string> CatalogFeatureIds => FeatureGateCatalog.AllGroupIds;

    /// <summary>Reads Hub feature policy state from verified <see cref="DeveloperHub.EvaluateFeaturePolicy"/>, cached packages JSON, and host-side pauses.</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON from <see cref="DeveloperHub.ReadState"/>.</param>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot Read(string? packagesJson, string? hostPauseStatePath = null)
        => Read(packagesJson, hostPauseStatePath, evaluatedPolicyProvider: null);

    /// <summary>Reads Hub feature policy state using an optional explicit <see cref="EffectiveFeaturePolicyState"/> override alongside cached packages metadata and local host pauses.</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON from <see cref="DeveloperHub.ReadState"/>.</param>
    /// <param name="effectivePolicy">Optional evaluated policy override (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot Read(string? packagesJson, EffectiveFeaturePolicyState? effectivePolicy, string? hostPauseStatePath = null)
        => Read(packagesJson, hostPauseStatePath, effectivePolicy is null ? null : () => effectivePolicy);

    /// <summary>Reads Hub feature policy state using verified/evaluated policy state (falling back to cached JSON only when unlinked/missing).</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON.</param>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <param name="evaluatedPolicyProvider">Optional evaluated policy override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot Read(
        string? packagesJson,
        string? hostPauseStatePath,
        Func<EffectiveFeaturePolicyState>? evaluatedPolicyProvider)
        => ReadForRealm(packagesJson, hostPauseStatePath, realm: null, evaluatedPolicyProvider);

    /// <summary>Reads Hub feature policy state scoped to a specific <paramref name="realm"/> (<c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>).</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON.</param>
    /// <param name="hostPauseStatePath">Optional base state file override (tests only).</param>
    /// <param name="realm">Target realm identifier, or <c>null</c> for active season.</param>
    /// <param name="evaluatedPolicyProvider">Optional evaluated policy override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot ReadForRealm(
        string? packagesJson,
        string? hostPauseStatePath,
        string? realm,
        Func<EffectiveFeaturePolicyState>? evaluatedPolicyProvider = null)
    {
        var enforceGates = false;
        var globalDisable = new List<string>();
        var hubDisabled = new List<string>();
        var hubEnabled = new List<string>();
        var featureLinkedAddOnIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var addOnFeatureKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addOnFeatureKeyLists = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        var evaluated = (evaluatedPolicyProvider ?? (() => DeveloperHub.EvaluateFeaturePolicy()))();
        var hasEvaluatedPolicy = evaluated.Status != FeaturePolicyStatus.Missing
            || evaluated.IsVerified
            || evaluated.EnforceFeatureGates
            || evaluated.GlobalDisable.Count > 0
            || evaluated.DisabledFeatures.Count > 0
            || evaluated.EnabledFeatures.Count > 0;

        if (hasEvaluatedPolicy)
        {
            enforceGates = evaluated.EnforceFeatureGates;
            AddNormalizedRange(evaluated.GlobalDisable, globalDisable);
            AddNormalizedRange(evaluated.DisabledFeatures, hubDisabled);
            AddNormalizedRange(evaluated.EnabledFeatures, hubEnabled);
        }

        if (!string.IsNullOrWhiteSpace(packagesJson))
        {
            try
            {
                if (JsonNode.Parse(packagesJson) is JsonObject root)
                {
                    if (!hasEvaluatedPolicy && root.TryGetPropertyValue("featurePolicy", out var fpNode) && fpNode is not null)
                    {
                        if (fpNode is JsonObject policyObj
                            && !policyObj.ContainsKey("payload")
                            && !policyObj.ContainsKey("signature"))
                        {
                            if (policyObj["enforceFeatureGates"] is JsonValue enforcedVal && enforcedVal.TryGetValue<bool>(out var enforced))
                            {
                                enforceGates = enforced;
                            }

                            ReadStringArray(policyObj["globalDisable"], globalDisable);
                            ReadStringArray(policyObj["disabledFeatures"], hubDisabled);
                            ReadStringArray(policyObj["enabledFeatures"], hubEnabled);
                        }
                    }
                    else if (!hasEvaluatedPolicy)
                    {
                        if (root["enforceFeatureGates"] is JsonValue rootEnforcedVal && rootEnforcedVal.TryGetValue<bool>(out var rootEnforced))
                        {
                            enforceGates = rootEnforced;
                        }

                        ReadStringArray(root["globalDisable"], globalDisable);
                        ReadStringArray(root["disabledFeatures"], hubDisabled);
                        ReadStringArray(root["enabledFeatures"], hubEnabled);
                    }

                    if (root["packages"] is JsonArray arr)
                    {
                        foreach (var item in arr.OfType<JsonObject>())
                        {
                            var id = ReadTrimmedString(item["id"]);
                            var addon = ReadTrimmedString(item["addon"]);
                            var features = new List<string>();
                            ReadRawFeatureList(item["features"], features);

                            var featureKey = ReadTrimmedString(item["featureKey"]) ?? ReadTrimmedString(item["featureGate"]);
                            AddUniqueRawFeatureKey(features, featureKey);

                            if (addon is not null && addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase))
                            {
                                AddUniqueRawFeatureKey(features, addon["feature:".Length..]);
                            }

                            var isFeatureLinked = features.Count > 0
                                || item.ContainsKey("features")
                                || item.ContainsKey("featureKey")
                                || item.ContainsKey("featureGate")
                                || string.Equals(addon, "feature", StringComparison.OrdinalIgnoreCase)
                                || (addon?.StartsWith("feature:", StringComparison.OrdinalIgnoreCase) ?? false);
                            if (!string.IsNullOrWhiteSpace(id) && isFeatureLinked)
                            {
                                featureLinkedAddOnIds.Add(id);
                                if (features.Count > 0)
                                {
                                    addOnFeatureKeys[id] = features[0];
                                    addOnFeatureKeyLists[id] = features;
                                }
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Treat malformed or legacy catalogue JSON as enforceFeatureGates = false.
            }
        }

        var paused = LoadHostPauses(hostPauseStatePath, realm);
        return new HubFeaturePolicySnapshot
        {
            EnforceFeatureGates = enforceGates,
            HubGlobalDisable = globalDisable,
            HubHostDisabledFeatures = hubDisabled,
            HubEnabledFeatures = hubEnabled,
            HostPausedFeatures = NormalizeList(paused.PauseFeatures),
            FeatureLinkedAddOnIds = featureLinkedAddOnIds,
            AddOnFeatureKeys = addOnFeatureKeys,
            AddOnFeatureKeyLists = addOnFeatureKeyLists,
        };
    }

    /// <summary>Saves optional host-side local feature pauses (disable-only; never overrides Hub kills or gates).</summary>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <param name="rawKeys">Comma/newline separated or enumerated feature IDs to pause locally.</param>
    /// <returns>The persisted pause settings.</returns>
    internal static HostFeaturePauseSettings SaveHostPauses(string? hostPauseStatePath, IEnumerable<string> rawKeys)
    {
        var normalized = HubFeatureGate.NormalizeFeatureList(rawKeys).ToList();
        var path = ResolvePath(hostPauseStatePath);
        var sharedStore = HnmoStateStore.OpenShared(path);
        HostFeaturePauseSettings result = new() { PauseFeatures = normalized };
        if (sharedStore is not null)
        {
            lock (sharedStore.SyncRoot)
            {
                var existing = sharedStore.ReadSection<HostFeaturePauseSettings>(HostPauseSection, JsonSerializerOptions.Default)
                    ?? new HostFeaturePauseSettings();
                existing.PauseFeatures = normalized;
                sharedStore.WriteSection(HostPauseSection, existing, JsonSerializerOptions.Default);
                result = existing;
            }
        }

        HubFeatureGate.Default.NotifyChanged();
        return result;
    }

    /// <summary>Saves realm-scoped disable-only local pauses for <paramref name="realm"/> without affecting sibling realms.</summary>
    /// <param name="hostPauseStatePath">Optional base state file override (tests only).</param>
    /// <param name="realm">Target realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>, <c>arena</c>).</param>
    /// <param name="rawKeys">Feature identifiers to pause only in <paramref name="realm"/>.</param>
    /// <returns>The persisted pause settings.</returns>
    internal static HostFeaturePauseSettings SaveHostPausesForRealm(string? hostPauseStatePath, string? realm, IEnumerable<string> rawKeys)
    {
        var normalized = HubFeatureGate.NormalizeFeatureList(rawKeys).ToList();
        var normalizedRealm = HnmoStateStore.NormalizeRealmKey(realm);
        var path = ResolvePath(hostPauseStatePath);
        var sharedStore = HnmoStateStore.OpenShared(path);
        HostFeaturePauseSettings result = new();
        if (sharedStore is not null)
        {
            lock (sharedStore.SyncRoot)
            {
                var existing = sharedStore.ReadSection<HostFeaturePauseSettings>(HostPauseSection, JsonSerializerOptions.Default)
                    ?? new HostFeaturePauseSettings();
                existing.PauseFeaturesByRealm ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                if (normalized.Count == 0)
                {
                    existing.PauseFeaturesByRealm.Remove(normalizedRealm);
                }
                else
                {
                    existing.PauseFeaturesByRealm[normalizedRealm] = normalized;
                }

                sharedStore.WriteSection(HostPauseSection, existing, JsonSerializerOptions.Default);
                result = existing;
            }
        }

        HubFeatureGate.Default.NotifyChanged();
        return result;
    }

    private static List<string> NormalizeList(IEnumerable<string>? items)
        => HubFeatureGate.NormalizeFeatureList(items).ToList();

    private static HostFeaturePauseSettings LoadHostPauses(string? hostPauseStatePath, string? realm = null)
    {
        try
        {
            var path = ResolvePath(hostPauseStatePath);
            var normalizedRealm = HnmoStateStore.NormalizeRealmKey(realm);
            var sharedPath = HnmoStateStore.ResolveSharedStateFilePath(path);
            var realmPath = HnmoStateStore.ResolveRealmStateFilePath(path, normalizedRealm);

            var merged = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void AddKey(string? raw)
            {
                var key = CanonicalizeKey(raw);
                if (key.Length > 0 && seen.Add(key))
                {
                    merged.Add(key);
                }
            }

            var sharedSettings = HnmoStateStore.OpenShared(path)?.ReadSection<HostFeaturePauseSettings>(HostPauseSection, JsonSerializerOptions.Default);
            if (sharedSettings is not null)
            {
                foreach (var entry in sharedSettings.PauseFeatures)
                {
                    AddKey(entry);
                }

                if (sharedSettings.PauseFeaturesByRealm is not null)
                {
                    foreach (var (entryRealm, list) in sharedSettings.PauseFeaturesByRealm)
                    {
                        if (string.Equals(HnmoStateStore.NormalizeRealmKey(entryRealm), normalizedRealm, StringComparison.Ordinal))
                        {
                            foreach (var entry in list)
                            {
                                AddKey(entry);
                            }
                        }
                    }
                }
            }

            if (!string.Equals(sharedPath, realmPath, StringComparison.OrdinalIgnoreCase))
            {
                var realmSettings = HnmoStateStore.OpenForRealm(path, normalizedRealm)?.ReadSection<HostFeaturePauseSettings>(HostPauseSection, JsonSerializerOptions.Default);
                if (realmSettings is not null)
                {
                    foreach (var entry in realmSettings.PauseFeatures)
                    {
                        AddKey(entry);
                    }
                }
            }

            return new HostFeaturePauseSettings
            {
                PauseFeatures = merged,
                PauseFeaturesByRealm = sharedSettings?.PauseFeaturesByRealm,
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            return new HostFeaturePauseSettings();
        }
    }

    private static string CanonicalizeKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return FeatureGateCatalog.NormalizeFeatureId(raw) ?? raw.Trim().ToLowerInvariant();
    }

    private static void AddNormalizedRange(IReadOnlyList<string> source, List<string> target)
    {
        for (int i = 0; i < source.Count; i++)
        {
            AddUniqueFeatureKey(target, source[i]);
        }
    }

    private static string ResolvePath(string? overridePath) =>
        string.IsNullOrWhiteSpace(overridePath)
            ? Path.Combine(AppContext.BaseDirectory, "save", HnmoStateStore.StateFileName)
            : overridePath;

    private static void ReadStringArray(JsonNode? node, List<string> target)
    {
        if (node is not JsonArray array)
        {
            return;
        }

        foreach (var entry in array)
        {
            if (entry is JsonValue val && val.TryGetValue<string>(out var text))
            {
                AddUniqueFeatureKey(target, text);
            }
        }
    }

    private static void ReadRawFeatureList(JsonNode? node, List<string> target)
    {
        if (node is not JsonArray array)
        {
            return;
        }

        foreach (var entry in array)
        {
            AddUniqueRawFeatureKey(target, ReadTrimmedString(entry));
        }
    }

    private static string? ReadTrimmedString(JsonNode? node) =>
        node is JsonValue val && val.TryGetValue<string>(out var text) ? text.Trim() : null;

    private static void AddUniqueFeatureKey(List<string> target, string? rawKey)
        => AddUniqueRawFeatureKey(target, rawKey);

    private static void AddUniqueRawFeatureKey(List<string> target, string? rawKey)
    {
        var canonical = CanonicalizeKey(rawKey);
        if (canonical.Length > 0 && !target.Contains(canonical, StringComparer.OrdinalIgnoreCase))
        {
            target.Add(canonical);
        }
    }
}
