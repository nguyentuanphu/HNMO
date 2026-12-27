// <copyright file="MossGambleConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MossMerchant;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="MossGamblePlugIn"/>.</summary>
public sealed class MossGambleConfiguration
{
    /// <summary>Gets or sets a value indicating whether Moss the Merchant gamble vouchers are active.</summary>
    [Display(Name = nameof(PlugInResources.MossGambleConfiguration_Enabled_Name), Description = nameof(PlugInResources.MossGambleConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the Zen price charged per voucher.</summary>
    [Range(0, 2_000_000_000)]
    [Display(Name = nameof(PlugInResources.MossGambleConfiguration_PriceZen_Name), Description = nameof(PlugInResources.MossGambleConfiguration_PriceZen_Description), ResourceType = typeof(PlugInResources))]
    public int PriceZen { get; set; } = 2_000_000;

    /// <summary>Gets or sets a value indicating whether weighted excellent option count selection (10/20/20/20/20/10%) is used.</summary>
    [Display(Name = nameof(PlugInResources.MossGambleConfiguration_UseWeightedExcellentSelection_Name), Description = nameof(PlugInResources.MossGambleConfiguration_UseWeightedExcellentSelection_Description), ResourceType = typeof(PlugInResources))]
    public bool UseWeightedExcellentSelection { get; set; }
}
