// <copyright file="HostFeaturePauseSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Host-side disable-only pause settings.</summary>
internal sealed class HostFeaturePauseSettings
{
    /// <summary>Gets or sets the host-wide catalog feature IDs paused locally across all realms.</summary>
    public List<string> PauseFeatures { get; set; } = [];

    /// <summary>Gets or sets realm-specific paused catalog feature IDs keyed by <c>s6</c>, <c>s9</c>, <c>classic</c>, or <c>arena</c>.</summary>
    public Dictionary<string, List<string>>? PauseFeaturesByRealm { get; set; }
}
