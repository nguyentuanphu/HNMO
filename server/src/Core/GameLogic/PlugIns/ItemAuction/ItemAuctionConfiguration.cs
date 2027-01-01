// <copyright file="ItemAuctionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using System.ComponentModel.DataAnnotations;

/// <summary>Host configuration for the player-to-player Item Auction system.</summary>
public sealed class ItemAuctionConfiguration
{
    /// <summary>Gets or sets a value indicating whether item auctions are enabled. Disabled by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Zen auctions are allowed. Enabled by default.</summary>
    public bool AllowZen { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether WCoinC auctions are allowed. Enabled by default.</summary>
    public bool AllowWCoinC { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether WCoinP auctions are allowed. Disabled by default.</summary>
    public bool AllowWCoinP { get; set; }

    /// <summary>Gets or sets a value indicating whether Goblin Points auctions are allowed. Disabled by default.</summary>
    public bool AllowGoblinPoints { get; set; }

    /// <summary>Gets or sets the sale fee percentage (<c>0..50</c>, default <c>5</c>).</summary>
    [Range(0, 50)]
    public double SaleFeePercent { get; set; } = 5.0;

    /// <summary>Gets or sets the flat Zen listing fee (<c>0..100,000,000</c>, default <c>10,000</c>).</summary>
    [Range(0, 100_000_000)]
    public long ListingZenFee { get; set; } = 10_000;

    /// <summary>Gets or sets the maximum number of active auctions per account (<c>1..50</c>, default <c>5</c>).</summary>
    [Range(1, 50)]
    public int MaxActiveAuctionsPerAccount { get; set; } = 5;

    /// <summary>Gets or sets the minimum auction duration in hours within <c>1..720</c> (default <c>1</c>).</summary>
    [Range(1, 720)]
    public int MinDurationHours { get; set; } = 1;

    /// <summary>Gets or sets the maximum auction duration in hours within <c>1..720</c> (default <c>168</c>).</summary>
    [Range(1, 720)]
    public int MaxDurationHours { get; set; } = 168;

    /// <summary>Gets or sets the default auction duration in hours (default <c>24</c>).</summary>
    [Range(1, 720)]
    public int DefaultDurationHours { get; set; } = 24;

    /// <summary>Gets or sets the minimum percentage bid increment (<c>1..100</c>, default <c>5</c>).</summary>
    [Range(1, 100)]
    public double MinBidIncrementPercent { get; set; } = 5.0;

    /// <summary>Gets or sets the minimum absolute bid increment (<c>1..1,000,000</c>, default <c>100</c>).</summary>
    [Range(1, 1_000_000)]
    public long MinBidIncrementAbsolute { get; set; } = 100;

    /// <summary>Gets or sets the last-minute anti-snipe extension window in seconds (<c>0..600</c>, default <c>120</c>).</summary>
    [Range(0, 600)]
    public int AntiSnipeExtensionSeconds { get; set; } = 120;

    /// <summary>Gets or sets a value indicating whether creating auctions and bidding require being in a safe zone. Enabled by default.</summary>
    public bool SafeZoneOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether seller names are shown publicly on auction listings.</summary>
    public bool ShowSellerName { get; set; }

    /// <summary>Gets or sets a value indicating whether the auction house is closing (blocks new listings and bids while allowing settlement and claims).</summary>
    public bool IsClosing { get; set; }

    /// <summary>Gets or sets a value indicating whether community pages are enabled on the public web host.</summary>
    public bool CommunityPagesEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the public auction listing page is enabled.</summary>
    public bool PublicPageEnabled { get; set; }

    /// <summary>Gets or sets banned item keys formatted as <c>group:number</c>.</summary>
    public List<string> BannedItems { get; set; } = [];

    /// <summary>Gets or sets the state store file name.</summary>
    [MaxLength(260)]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;

    /// <summary>Gets or sets the maximum number of retained activity log entries.</summary>
    public int MaxActivityEntries { get; set; } = 500;

    /// <summary>Clamps <paramref name="requestedHours"/> (or <see cref="DefaultDurationHours"/>) to the configured <c>1..720</c> hour bounds.</summary>
    /// <param name="requestedHours">Optional requested duration in hours.</param>
    /// <returns>The clamped duration in hours.</returns>
    public int ClampDurationHours(int? requestedHours)
    {
        var min = Math.Clamp(this.MinDurationHours, 1, 720);
        var max = Math.Clamp(Math.Max(min, this.MaxDurationHours), 1, 720);
        var target = requestedHours ?? this.DefaultDurationHours;
        return Math.Clamp(target, min, max);
    }

    /// <summary>Computes the minimum valid next bid using the larger of the percentage step and the absolute step.</summary>
    /// <param name="currentBid">Current leading bid amount.</param>
    /// <param name="startingPrice">Starting auction price.</param>
    /// <param name="bidCount">Number of bids placed so far.</param>
    /// <returns>The minimum valid next bid, or <c>null</c> on overflow.</returns>
    public long? ComputeMinimumNextBid(long currentBid, long startingPrice, int bidCount)
    {
        if (bidCount <= 0)
        {
            return startingPrice;
        }

        var pct = Math.Clamp(this.MinBidIncrementPercent, 1.0, 100.0);
        var abs = Math.Clamp(this.MinBidIncrementAbsolute, 1L, 1_000_000L);
        var pctStep = (long)Math.Ceiling(currentBid * (pct / 100.0));
        var step = Math.Max(abs, pctStep);
        if (step <= 0 || currentBid > long.MaxValue - step)
        {
            return null;
        }

        return currentBid + step;
    }

    /// <summary>Computes the net seller proceeds after applying <see cref="SaleFeePercent"/> clamped to <c>0..50</c>.</summary>
    /// <param name="winningBid">The winning bid amount.</param>
    /// <returns>The fee and net seller payout.</returns>
    public (long Fee, long NetProceeds) ComputeSaleFee(long winningBid)
    {
        var pct = Math.Clamp(this.SaleFeePercent, 0.0, 50.0);
        var fee = (long)Math.Round(winningBid * (pct / 100.0), MidpointRounding.AwayFromZero);
        fee = Math.Clamp(fee, 0L, winningBid);
        return (fee, winningBid - fee);
    }
}
