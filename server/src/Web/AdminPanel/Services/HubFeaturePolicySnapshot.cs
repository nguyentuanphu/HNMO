// <copyright file="HubFeaturePolicySnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic;
using HNMO.Security.Core;

/// <summary>Snapshot of Hub-owned feature policy combined with optional host-side local pauses.</summary>
internal sealed class HubFeaturePolicySnapshot
{
    /// <summary>Gets a value indicating whether Hub feature gates are enforced.</summary>
    public bool EnforceFeatureGates { get; init; }

    /// <summary>Gets a value indicating whether the snapshot reflects a currently verified Hub-signed policy.</summary>
    public bool IsVerifiedPolicy { get; init; }

    /// <summary>Gets features globally killed by the Hub.</summary>
    public IReadOnlyList<string> HubGlobalDisable { get; init; } = [];

    /// <summary>Gets features disabled for this host by Hub policy.</summary>
    public IReadOnlyList<string> HubHostDisabledFeatures { get; init; } = [];

    /// <summary>Gets a value indicating whether any feature is disabled by the Hub (globally or for this host).</summary>
    public bool HasHubDisabledFeatures => this.HubGlobalDisable.Count > 0 || this.HubHostDisabledFeatures.Count > 0;

    /// <summary>Gets a value indicating whether any feature is paused locally by the host.</summary>
    public bool HasHostPausedFeatures => this.HostPausedFeatures.Count > 0;

    /// <summary>Creates a classification snapshot from a runtime <see cref="IHubFeatureGate"/>.</summary>
    /// <param name="gate">The runtime feature gate.</param>
    /// <returns>A snapshot reflecting effective Hub disables and host-side pauses.</returns>
    public static HubFeaturePolicySnapshot FromGate(IHubFeatureGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        var policy = gate.CurrentPolicy;
        return new HubFeaturePolicySnapshot
        {
            EnforceFeatureGates = policy.EnforceFeatureGates,
            IsVerifiedPolicy = policy.IsVerified,
            HubGlobalDisable = policy.GlobalDisable,
            HubHostDisabledFeatures = policy.DisabledFeatures,
            HubEnabledFeatures = policy.EnabledFeatures,
            HostPausedFeatures = gate.GetHostPausedFeatures(),
        };
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="featureId"/> (or its parent group) is disabled by the Hub.</summary>
    /// <param name="featureId">Feature or sub-feature identifier.</param>
    /// <returns><see langword="true"/> if disabled by the Hub.</returns>
    internal bool IsHubDisabled(string? featureId) =>
        !string.IsNullOrWhiteSpace(featureId)
        && (IsDisabledInSet(featureId, this.HubGlobalDisable)
            || IsDisabledInSet(featureId, this.HubHostDisabledFeatures));

    /// <summary>Returns <see langword="true"/> when <paramref name="featureId"/> (or its parent group) is paused locally by the host and not disabled by the Hub.</summary>
    /// <param name="featureId">Feature or sub-feature identifier.</param>
    /// <returns><see langword="true"/> if paused locally only.</returns>
    internal bool IsHostPaused(string? featureId) =>
        !string.IsNullOrWhiteSpace(featureId)
        && !this.IsHubDisabled(featureId)
        && IsDisabledInSet(featureId, this.HostPausedFeatures);

    /// <summary>Gets features enabled by Hub policy.</summary>
    public IReadOnlyList<string> HubEnabledFeatures { get; init; } = [];

    /// <summary>Gets features paused locally by the host admin (disable-only).</summary>
    public IReadOnlyList<string> HostPausedFeatures { get; init; } = [];

    /// <summary>Gets package IDs linked to a gated feature.</summary>
    public IReadOnlySet<string> FeatureLinkedAddOnIds { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the feature key associated with each feature-linked add-on package ID.</summary>
    public IReadOnlyDictionary<string, string> AddOnFeatureKeys { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets all feature keys associated with each feature-linked add-on package ID.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> AddOnFeatureKeyLists { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks whether a feature ID (or its parent feature prefix before <c>:</c>) is in a disabled list, canonicalizing aliases.</summary>
    /// <param name="featureId">The feature or sub-feature identifier.</param>
    /// <param name="disabled">The list of disabled feature IDs.</param>
    /// <returns><see langword="true"/> if disabled; otherwise <see langword="false"/>.</returns>
    internal static bool IsDisabledInSet(string featureId, IReadOnlyList<string> disabled)
    {
        if (disabled.Count == 0)
        {
            return false;
        }

        var canonical = FeatureGateCatalog.NormalizeFeatureId(featureId) ?? featureId.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(canonical))
        {
            return false;
        }

        FeatureGateCatalog.TryGetGroupId(canonical, out var groupId);
        for (int i = 0; i < disabled.Count; i++)
        {
            var entry = FeatureGateCatalog.NormalizeFeatureId(disabled[i]) ?? disabled[i].Trim().ToLowerInvariant();
            if (string.Equals(entry, canonical, StringComparison.Ordinal)
                || (groupId.Length > 0 && string.Equals(entry, groupId, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether <paramref name="featureId"/> is permitted under Hub kills, Hub gates, and host pauses.</summary>
    /// <param name="featureId">Feature or sub-feature identifier (aliases supported).</param>
    /// <returns><see langword="true"/> if allowed; otherwise <see langword="false"/>.</returns>
    internal bool IsFeatureAllowed(string? featureId)
    {
        var canonical = FeatureGateCatalog.NormalizeFeatureId(featureId);
        if (canonical is null)
        {
            return false;
        }

        if (IsDisabledInSet(canonical, this.HubGlobalDisable)
            || IsDisabledInSet(canonical, this.HubHostDisabledFeatures)
            || IsDisabledInSet(canonical, this.HostPausedFeatures))
        {
            return false;
        }

        if (FeatureGateCatalog.IsPaidAddOnFeature(canonical))
        {
            return this.IsVerifiedPolicy && IsDisabledInSet(canonical, this.HubEnabledFeatures);
        }

        if (FeatureGateCatalog.IsAlwaysOnPlayerProtectionFeature(canonical))
        {
            return true;
        }

        return !this.EnforceFeatureGates || IsDisabledInSet(canonical, this.HubEnabledFeatures);
    }

    /// <summary>Determines whether a package is linked to one or more gated Hub features.</summary>
    /// <param name="package">The catalogue package.</param>
    /// <returns><see langword="true"/> when feature-linked; otherwise <see langword="false"/>.</returns>
    internal bool IsFeatureLinkedAddon(HubLicencePackage package)
    {
        if (this.FeatureLinkedAddOnIds.Contains(package.Id))
        {
            return true;
        }

        return string.Equals(package.Addon, "feature", StringComparison.OrdinalIgnoreCase)
            || package.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Determines whether a shop add-on package should be visible under the current Hub feature policy.</summary>
    /// <param name="package">The catalogue package.</param>
    /// <returns><see langword="true"/> if allowed by policy; otherwise <see langword="false"/>.</returns>
    internal bool ShouldShowAddon(HubLicencePackage package)
    {
        if (package.IsFeatureDisabled)
        {
            return false;
        }

        if (!this.IsFeatureLinkedAddon(package))
        {
            return !package.IsFeatureDisabled;
        }

        if (!this.EnforceFeatureGates)
        {
            return false;
        }

        var keys = this.GetFeatureKeys(package);
        if (keys.Count == 0)
        {
            return false;
        }

        foreach (var key in keys)
        {
            if (IsDisabledInSet(key, this.HubGlobalDisable)
                || IsDisabledInSet(key, this.HubHostDisabledFeatures))
            {
                return false;
            }
        }

        return true;
    }

    private IReadOnlyList<string> GetFeatureKeys(HubLicencePackage package)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            var canonical = FeatureGateCatalog.NormalizeFeatureId(raw) ?? raw.Trim().ToLowerInvariant();
            if (canonical.Length > 0 && seen.Add(canonical))
            {
                keys.Add(canonical);
            }
        }

        if (package.Features is not null)
        {
            foreach (var entry in package.Features)
            {
                AddKey(entry);
            }
        }

        if (package.Features is { Count: > 0 })
        {
            foreach (var entry in package.Features)
            {
                AddKey(entry);
            }
        }

        if (this.AddOnFeatureKeyLists.TryGetValue(package.Id, out var list))
        {
            foreach (var entry in list)
            {
                AddKey(entry);
            }
        }

        if (this.AddOnFeatureKeys.TryGetValue(package.Id, out var single))
        {
            AddKey(single);
        }

        if (package.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase))
        {
            AddKey(package.Addon["feature:".Length..]);
        }

        return keys;
    }
}
