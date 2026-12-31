// <copyright file="EventInventoryFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.EventInventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Localized Admin Panel settings for <see cref="EventInventoryFeaturePlugIn"/>.
/// Defaults to OFF and Season 9 only.
/// </summary>
public sealed class EventInventorySettings
{
    /// <summary>Gets or sets a value indicating whether the 32-slot Event Inventory is enabled (default <see langword="false"/>).</summary>
    [Display(Name = nameof(PlugInResources.EventInventorySettings_Enabled_Name), Description = nameof(PlugInResources.EventInventorySettings_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = false;

    /// <summary>Gets or sets a value indicating whether the Event Inventory is restricted to Season 9 (default <see langword="true"/>).</summary>
    [Display(Name = nameof(PlugInResources.EventInventorySettings_SeasonNineOnly_Name), Description = nameof(PlugInResources.EventInventorySettings_SeasonNineOnly_Description), ResourceType = typeof(PlugInResources))]
    public bool SeasonNineOnly { get; set; } = true;
}

/// <summary>
/// Feature plugin controlling the 32-slot Event Inventory bag (OFF by default, Season 9 only).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EventInventoryFeaturePlugIn_Name), Description = nameof(PlugInResources.EventInventoryFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E4A91B20-6C3D-4F82-8A15-9D2E7B4C1F32")]
public sealed class EventInventoryFeaturePlugIn
    : IFeaturePlugIn,
      ISupportCustomConfiguration<EventInventorySettings>,
      ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public EventInventorySettings? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new EventInventorySettings();
}
