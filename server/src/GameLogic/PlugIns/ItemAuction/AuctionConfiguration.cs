// <copyright file="AuctionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>
/// Configuration for <see cref="ItemAuctionPlugIn"/>.
/// </summary>
public sealed class AuctionConfiguration
{
    /// <summary>Gets or sets a value indicating whether Zen bids are allowed.</summary>
    public bool AllowZen { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether WCoinC bids are allowed.</summary>
    public bool AllowWCoinC { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether WCoinP bids are allowed.</summary>
    public bool AllowWCoinP { get; set; }

    /// <summary>Gets or sets a value indicating whether Goblin Points bids are allowed.</summary>
    public bool AllowGoblinPoints { get; set; }

    /// <summary>Gets or sets the sale fee percentage deducted from the winning seller proceeds.</summary>
    [Range(0d, 50d)]
    public double FeePercent { get; set; } = 5d;

    /// <summary>Gets or sets the Zen listing fee charged when creating an auction.</summary>
    [Range(0, 100_000_000)]
    public int ListingZenFee { get; set; } = 10_000;

    /// <summary>Gets or sets the maximum simultaneous active auctions per seller account.</summary>
    [Range(1, 50)]
    public int MaxAuctionsPerAccount { get; set; } = 5;

    /// <summary>Gets or sets the default auction duration in hours.</summary>
    [Range(1, 720)]
    public int DefaultDurationHours { get; set; } = 24;

    /// <summary>Gets or sets the minimum auction duration in hours.</summary>
    [Range(1, 72)]
    public int MinDurationHours { get; set; } = 1;

    /// <summary>Gets or sets the maximum auction duration in hours.</summary>
    [Range(1, 720)]
    public int MaxDurationHours { get; set; } = 168;

    /// <summary>Gets or sets the minimum bid step percentage above the current highest bid.</summary>
    [Range(1, 100)]
    public int MinBidStepPercent { get; set; } = 5;

    /// <summary>Gets or sets the minimum absolute bid step above the current highest bid.</summary>
    [Range(1, 1_000_000)]
    public int MinBidStepAbsolute { get; set; } = 100;

    /// <summary>Gets or sets how many seconds before the end a new bid extends the auction deadline.</summary>
    [Range(0, 600)]
    public int LastMinuteExtensionSeconds { get; set; } = 120;

    /// <summary>Gets or sets a value indicating whether creating/bidding/claiming requires a safe zone.</summary>
    public bool SafeZoneOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the public website shows seller character names.</summary>
    public bool ShowSellerOnWebsite { get; set; }

    /// <summary>
    /// Gets or sets how many days a won item waited in the Gremory Case. It has no effect any more: without room in the bag,
    /// the item stays in the auction's own list without an end. Kept for saved settings.
    /// </summary>
    [Range(1, 365)]
    [Browsable(false)]
    public int GremoryExpiryDays { get; set; } = 7;

    /// <summary>Gets or sets banned item keys in <c>group:number</c> form (e.g. <c>13:37</c>).</summary>
    public List<string> BannedItems { get; set; } = [];

    /// <summary>Checks whether <paramref name="currency"/> is enabled in this configuration.</summary>
    /// <param name="currency">The currency.</param>
    /// <returns><see langword="true"/> if enabled.</returns>
    public bool IsCurrencyAllowed(MarketCurrency currency) => currency switch
    {
        MarketCurrency.Zen => this.AllowZen,
        MarketCurrency.WCoinC => this.AllowWCoinC,
        MarketCurrency.WCoinP => this.AllowWCoinP,
        MarketCurrency.GoblinPoints => this.AllowGoblinPoints,
        _ => false,
    };

    /// <summary>Checks whether an item key (<c>group:number</c>) is banned from auctions.</summary>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <returns><see langword="true"/> if banned.</returns>
    public bool IsItemBanned(int group, int number)
    {
        var key = $"{group}:{number}";
        return this.BannedItems.Any(b => string.Equals(b?.Trim(), key, StringComparison.Ordinal));
    }
}
