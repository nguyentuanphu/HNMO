// <copyright file="MarketPendingDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Durable pending item delivery waiting in market holding storage.</summary>
public sealed class MarketPendingDelivery
{
    /// <summary>Gets or sets the unique delivery reference identifier.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login name.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the original holder account login name (for redirecting non-purchased bound items).</summary>
    public string? OriginalHolderLogin { get; set; }

    /// <summary>Gets or sets the originating listing identifier.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the source reason (<c>purchase</c>, <c>cancel</c>, <c>expire</c>, or <c>bound</c>).</summary>
    public string Source { get; set; } = "purchase";

    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the persisted item identifier, if any.</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the item serial, if any.</summary>
    public Guid? Serial { get; set; }

    /// <summary>Gets or sets the captured item snapshot.</summary>
    public MarketItemSnapshot? ItemSnapshot { get; set; }

    /// <summary>Gets or sets a value indicating whether an immediate give attempt was marked before delivery completed.</summary>
    public bool GiveAttempted { get; set; }

    /// <summary>Gets or sets a value indicating whether delivery is frozen pending host settlement because a purchased item became bound.</summary>
    public bool BoundFrozen { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
