// <copyright file="HostFeaturePauseSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>Host-side disable-only pause settings.</summary>
internal sealed class HostFeaturePauseSettings
{
    /// <summary>Gets or sets the catalog feature IDs paused locally on this host.</summary>
    public List<string> PauseFeatures { get; set; } = [];
}
