// <copyright file="MarketBoundHold.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Item set aside for host review when it became bound without a recorded original holder.</summary>
public sealed class MarketBoundHold
{
    /// <summary>Gets or sets the unique hold reference identifier.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the originating listing identifier.</summary>
    public string OriginalListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the captured item snapshot.</summary>
    public MarketItemSnapshot? ItemSnapshot { get; set; }

    /// <summary>Gets or sets the reason the item was set aside.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
