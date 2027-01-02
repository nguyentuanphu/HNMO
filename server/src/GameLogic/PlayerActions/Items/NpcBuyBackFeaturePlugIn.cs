// <copyright file="NpcBuyBackFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Localized Admin Panel settings for <see cref="NpcBuyBackFeaturePlugIn"/>.
/// </summary>
public sealed class NpcBuyBackSettings
{
    /// <summary>Gets or sets a value indicating whether NPC Buy-Back is enabled (default <see langword="false"/> in all realms).</summary>
    [Display(Name = nameof(PlugInResources.NpcBuyBackConfig_Enabled_Name), Description = nameof(PlugInResources.NpcBuyBackConfig_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = false;

    /// <summary>Gets or sets a value indicating whether Classic 0.97d opts in (default <see langword="false"/>).</summary>
    [Display(Name = nameof(PlugInResources.NpcBuyBackConfig_ClassicOptIn_Name), Description = nameof(PlugInResources.NpcBuyBackConfig_ClassicOptIn_Description), ResourceType = typeof(PlugInResources))]
    public bool ClassicOptIn { get; set; } = false;

    /// <summary>Gets or sets maximum recently sold items retained per character.</summary>
    [Range(1, 50)]
    [Display(Name = nameof(PlugInResources.NpcBuyBackConfig_MaxRetainedEntries_Name), Description = nameof(PlugInResources.NpcBuyBackConfig_MaxRetainedEntries_Description), ResourceType = typeof(PlugInResources))]
    public int MaxRetainedEntries { get; set; } = 10;

    /// <summary>Gets or sets retention TTL in seconds before sold items expire from buy-back.</summary>
    [Range(10, 86400)]
    [Display(Name = nameof(PlugInResources.NpcBuyBackConfig_RetentionSeconds_Name), Description = nameof(PlugInResources.NpcBuyBackConfig_RetentionSeconds_Description), ResourceType = typeof(PlugInResources))]
    public int RetentionSeconds { get; set; } = 600;

    /// <summary>Gets or sets multiplier applied to original NPC sale payout to compute buy-back Zen price.</summary>
    [Range(1.0, 10.0)]
    [Display(Name = nameof(PlugInResources.NpcBuyBackConfig_PriceMultiplier_Name), Description = nameof(PlugInResources.NpcBuyBackConfig_PriceMultiplier_Description), ResourceType = typeof(PlugInResources))]
    public double PriceMultiplier { get; set; } = 1.0;

    /// <summary>Converts these localized settings into <see cref="NpcBuyBackConfig"/>.</summary>
    /// <returns>The runtime <see cref="NpcBuyBackConfig"/>.</returns>
    public NpcBuyBackConfig ToConfig() => new()
    {
        Enabled = this.Enabled,
        ClassicOptIn = this.ClassicOptIn,
        MaxRetainedEntries = this.MaxRetainedEntries,
        RetentionSeconds = this.RetentionSeconds,
        PriceMultiplier = this.PriceMultiplier,
    };
}

/// <summary>
/// Admin-panel configurable feature plugin for NPC Buy-Back (on/off, max retained items, retention TTL, price multiplier).
/// Read live by <see cref="NpcBuyBackService"/> without requiring a server restart.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.NpcBuyBackFeaturePlugIn_Name), Description = nameof(PlugInResources.NpcBuyBackFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D7B4E210-8A5C-4F19-9E23-6B1D4A7C0F82")]
public sealed class NpcBuyBackFeaturePlugIn
    : IFeaturePlugIn,
      ISupportCustomConfiguration<NpcBuyBackSettings>,
      ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public NpcBuyBackSettings? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new NpcBuyBackSettings();
}
