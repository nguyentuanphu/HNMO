// <copyright file="MapRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>What is different on a map.</summary>
/// <remarks>Unconfirmed: a new rule changes nothing until something is set.</remarks>
public class MapRule
{
    private const double LowestFactor = 0.1;

    /// <summary>Gets or sets the number of the map.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_MapNumber_Caption), Description = nameof(PlugInResources.MapRule_MapNumber_Description), ResourceType = typeof(PlugInResources))]
    public short MapNumber { get; set; }

    /// <summary>Gets or sets a value indicating whether players can hit each other.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_PvpEnabled_Caption), Description = nameof(PlugInResources.MapRule_PvpEnabled_Description), ResourceType = typeof(PlugInResources))]
    public bool PvpEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether killing a player has a penalty.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_PkPenaltyEnabled_Caption), Description = nameof(PlugInResources.MapRule_PkPenaltyEnabled_Description), ResourceType = typeof(PlugInResources))]
    public bool PkPenaltyEnabled { get; set; } = true;

    /// <summary>Gets or sets how much more experience a kill brings, in percent.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_ExpBonusPercent_Caption), Description = nameof(PlugInResources.MapRule_ExpBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ExpBonusPercent { get; set; }

    /// <summary>Gets or sets how many more items are dropped, in percent.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_ItemDropBonusPercent_Caption), Description = nameof(PlugInResources.MapRule_ItemDropBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ItemDropBonusPercent { get; set; }

    /// <summary>Gets or sets how much more money is dropped, in percent.</summary>
    [Display(Name = nameof(PlugInResources.MapRule_ZenDropBonusPercent_Caption), Description = nameof(PlugInResources.MapRule_ZenDropBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ZenDropBonusPercent { get; set; }

    /// <summary>Gets the factor of a bonus.</summary>
    /// <param name="percent">The bonus in percent. It can be negative.</param>
    /// <returns>The factor.</returns>
    internal static double GetFactor(int percent) => Math.Max(LowestFactor, (100d + percent) / 100);
}
