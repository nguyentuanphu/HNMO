// <copyright file="MarketConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="MarketPlugIn"/>.</summary>
public sealed class MarketConfiguration
{
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.MarketConfiguration_FileName_Name), Description = nameof(PlugInResources.MarketConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    public bool AllowWebsite { get; set; } = true;
    public bool AllowZen { get; set; } = true;
    public bool AllowWCoinC { get; set; } = true;
    public bool AllowWCoinP { get; set; }
    public bool AllowGoblinPoints { get; set; } = true;
    public int AccessFee { get; set; } = 1_000;
    public int BuyerAccessFee { get; set; } = 200;
    public CashShopCoinType AccessFeeCoinType { get; set; } = CashShopCoinType.WCoinC;
    public double FeePercent { get; set; } = 5.0;
    public long ListingZenFee { get; set; } = 10_000;
    public int MaxListingsPerAccount { get; set; } = 10;
    public int ExpiryHours { get; set; } = 168;
    public short MarketNpcNumber { get; set; } = 547;
    public bool SafeZoneOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the market is closing (refuses new listings, buys, and access fees while allowing cancels and claims).</summary>
    public bool IsClosing { get; set; }

    public List<string> BannedItems { get; set; } = [];
    public int MaxAuditEntries { get; set; } = 500;
}
