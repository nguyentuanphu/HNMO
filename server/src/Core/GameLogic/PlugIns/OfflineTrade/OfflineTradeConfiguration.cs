// <copyright file="OfflineTradeConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="OfflineTradePlugIn"/> (<c>/offtrade</c>).</summary>
public class OfflineTradeConfiguration
{
    /// <summary>Gets or sets a value indicating whether players must stand inside a safezone to start <c>/offtrade</c>.</summary>
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_SafeZoneOnly_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_SafeZoneOnly_Description), ResourceType = typeof(PlugInResources))]
    public bool SafeZoneOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether stores priced in coins or jewels are allowed.</summary>
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_AllowCoinCurrencies_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_AllowCoinCurrencies_Description), ResourceType = typeof(PlugInResources))]
    public bool AllowCoinCurrencies { get; set; } = true;

    /// <summary>Gets or sets the maximum duration in hours (<c>0</c> = unlimited).</summary>
    [Range(0, 720)]
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_MaxDurationHours_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_MaxDurationHours_Description), ResourceType = typeof(PlugInResources))]
    public int MaxDurationHours { get; set; } = 48;

    /// <summary>Gets or sets the Zen fee charged when opening an offline store (<c>0</c> = free).</summary>
    [Range(0, 2_000_000_000)]
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_OpenFeeZen_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_OpenFeeZen_Description), ResourceType = typeof(PlugInResources))]
    public int OpenFeeZen { get; set; }

    /// <summary>Gets or sets a value indicating whether the offline session ends automatically when all store items are sold.</summary>
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_StopWhenSoldOut_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_StopWhenSoldOut_Description), ResourceType = typeof(PlugInResources))]
    public bool StopWhenSoldOut { get; set; } = true;

    /// <summary>Gets or sets the minimum character level required to start <c>/offtrade</c> (minimum effective value <c>1</c>).</summary>
    [Range(1, 1000)]
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_MinimumLevel_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_MinimumLevel_Description), ResourceType = typeof(PlugInResources))]
    public int MinimumLevel { get; set; } = 6;

    /// <summary>Gets or sets the map numbers where <c>/offtrade</c> is permitted (empty allows all maps).</summary>
    [Display(Name = nameof(PlugInResources.OfflineTradeConfiguration_AllowedMapNumbers_Caption), Description = nameof(PlugInResources.OfflineTradeConfiguration_AllowedMapNumbers_Description), ResourceType = typeof(PlugInResources))]
    public List<short> AllowedMapNumbers { get; set; } = [];
}
