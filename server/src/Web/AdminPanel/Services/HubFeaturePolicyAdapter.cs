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
    internal static readonly IReadOnlyList<string> CatalogFeatureIds =
    [
        "payments-vip",
        "ultimate-autoplay",
        "studio-content",
        "scale-bots",
        "enterprise-security",
        "whitelabel-classic",
        "directory",
    ];

    /// <summary>Reads Hub feature policy state from verified <see cref="DeveloperHub.EvaluateFeaturePolicy"/> (when linked/verified/tampered) or cached packages JSON, combined with optional host-side pause settings.</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON from <see cref="DeveloperHub.ReadState"/>.</param>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot Read(string? packagesJson, string? hostPauseStatePath = null)
        => Read(packagesJson, effectivePolicy: null, hostPauseStatePath);

    /// <summary>Reads Hub feature policy state using an optional explicit <see cref="EffectiveFeaturePolicyState"/> override alongside cached packages metadata and local host pauses.</summary>
    /// <param name="packagesJson">Cached Hub packages/policy JSON from <see cref="DeveloperHub.ReadState"/>.</param>
    /// <param name="effectivePolicy">Optional evaluated policy override (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <param name="hostPauseStatePath">Optional state file override (tests only).</param>
    /// <returns>The normalized read-only policy snapshot.</returns>
    internal static HubFeaturePolicySnapshot Read(string? packagesJson, EffectiveFeaturePolicyState? effectivePolicy, string? hostPauseStatePath = null)
    {
        var enforceGates = false;
        var globalDisable = new List<string>();
        var hubDisabled = new List<string>();
        var hubEnabled = new List<string>();
        var featureLinkedAddOnIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var addOnFeatureKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addOnFeatureKeyLists = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(packagesJson))
        {
            try
            {
                if (JsonNode.Parse(packagesJson) is JsonObject root)
                {
                    // Legacy/inline metadata read is only consulted when DeveloperHub has no persisted signed policy history;
                    // unsigned/opaque featurePolicy objects fail closed.
                    if (root.TryGetPropertyValue("featurePolicy", out var fpNode) && fpNode is not null)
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
                    else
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

        // Authoritative Layer 1 evaluated policy overrides inline/cached packagesJson whenever Hub has linked,
        // expired-verified, or tampered policy state (never allowing cached JSON to bypass Hub kills/gates).
        var evaluated = effectivePolicy ?? DeveloperHub.EvaluateFeaturePolicy();
        var hasAuthoritativePolicy = evaluated.Status != FeaturePolicyStatus.Missing
            || evaluated.IsVerified
            || evaluated.EnforceFeatureGates
            || evaluated.GlobalDisable.Count > 0
            || evaluated.DisabledFeatures.Count > 0;
        if (hasAuthoritativePolicy)
        {
            enforceGates = evaluated.EnforceFeatureGates;
            globalDisable = NormalizeList(evaluated.GlobalDisable);
            hubDisabled = NormalizeList(evaluated.DisabledFeatures);
            hubEnabled = NormalizeList(evaluated.EnabledFeatures);
        }

        var paused = LoadHostPauses(hostPauseStatePath);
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
        var settings = new HostFeaturePauseSettings { PauseFeatures = normalized };
        var path = ResolvePath(hostPauseStatePath);
        HnmoStateStore.Open(path)?.WriteSection(HostPauseSection, settings, JsonSerializerOptions.Default);
        HubFeatureGate.Default.NotifyChanged();
        return settings;
    }

    private static List<string> NormalizeList(IEnumerable<string>? items)
        => HubFeatureGate.NormalizeFeatureList(items).ToList();

    private static HostFeaturePauseSettings LoadHostPauses(string? hostPauseStatePath)
    {
        try
        {
            var path = ResolvePath(hostPauseStatePath);
            return HnmoStateStore.Open(path)?.ReadSection<HostFeaturePauseSettings>(HostPauseSection, JsonSerializerOptions.Default)
                ?? new HostFeaturePauseSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            return new HostFeaturePauseSettings();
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

        var seen = new HashSet<string>(target, StringComparer.Ordinal);
        foreach (var entry in array)
        {
            if (entry is JsonValue val && val.TryGetValue<string>(out var text))
            {
                var normalized = SecurityLicenseParser.NormalizeFeatureId(text);
                if (normalized is not null && seen.Add(normalized))
                {
                    target.Add(normalized);
                }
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

    private static void AddUniqueRawFeatureKey(List<string> target, string? rawKey)
    {
        if (!string.IsNullOrWhiteSpace(rawKey))
        {
            var trimmed = rawKey.Trim();
            if (!target.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(trimmed);
            }
        }
    }
}
