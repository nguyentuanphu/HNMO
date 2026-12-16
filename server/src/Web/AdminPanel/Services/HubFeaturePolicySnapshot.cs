// <copyright file="HubFeaturePolicySnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.GameLogic;

/// <summary>Snapshot of Hub-owned feature policy combined with optional host-side local pauses.</summary>
internal sealed class HubFeaturePolicySnapshot
{
    /// <summary>Gets a value indicating whether Hub feature gates are enforced.</summary>
    public bool EnforceFeatureGates { get; init; }

    /// <summary>Gets features globally killed by the Hub.</summary>
    public IReadOnlyList<string> HubGlobalDisable { get; init; } = [];

    /// <summary>Gets features disabled for this host by Hub policy.</summary>
    public IReadOnlyList<string> HubHostDisabledFeatures { get; init; } = [];

    /// <summary>Gets features enabled by Hub policy.</summary>
    public IReadOnlyList<string> HubEnabledFeatures { get; init; } = [];

    /// <summary>Gets features paused locally by the host admin (disable-only).</summary>
    public IReadOnlyList<string> HostPausedFeatures { get; init; } = [];

    /// <summary>Gets package IDs linked to a gated feature.</summary>
    public IReadOnlySet<string> FeatureLinkedAddOnIds { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the feature key associated with each feature-linked add-on package ID.</summary>
    public IReadOnlyDictionary<string, string> AddOnFeatureKeys { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    internal static bool IsDisabledInSet(string featureId, IReadOnlyList<string> disabled)
    {
        if (disabled.Count == 0)
        {
            return false;
        }

        if (disabled.Contains(featureId, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        var sep = featureId.IndexOf(':');
        return sep > 0 && disabled.Contains(featureId[..sep], StringComparer.OrdinalIgnoreCase);
    }

    internal bool IsFeatureLinkedAddon(HubLicencePackage package)
    {
        if (this.FeatureLinkedAddOnIds.Contains(package.Id))
        {
            return true;
        }

        return string.Equals(package.Addon, "feature", StringComparison.OrdinalIgnoreCase)
            || package.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase);
    }

    internal bool ShouldShowAddon(HubLicencePackage package)
    {
        if (!this.IsFeatureLinkedAddon(package))
        {
            return true;
        }

        if (!this.EnforceFeatureGates)
        {
            return false;
        }

        var key = this.GetFeatureKey(package);
        if (!string.IsNullOrWhiteSpace(key) && IsDisabledInSet(key, this.HubGlobalDisable))
        {
            return false;
        }

        return true;
    }

    private string? GetFeatureKey(HubLicencePackage package)
    {
        if (this.AddOnFeatureKeys.TryGetValue(package.Id, out var key) && !string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        return package.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase)
            ? package.Addon["feature:".Length..].Trim()
            : null;
    }
}
