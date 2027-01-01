// <copyright file="EngagementRecipientDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Individual payout delivery tracking entry inside a snapshot.</summary>
public sealed class EngagementRecipientDelivery
{
    /// <summary>Gets or sets the idempotent delivery reference key.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>Gets or sets the winner rank.</summary>
    public int Rank { get; set; }

    /// <summary>Gets or sets the recipient hashed account identifier.</summary>
    public string AccountHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the internal recipient account login key.</summary>
    public string DeliveryAccountKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the Zen portion delivered.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the coin portion delivered.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin type name.</summary>
    public string CoinType { get; set; } = "GoblinPoints";

    /// <summary>Gets or sets the item pieces delivered.</summary>
    public int Pieces { get; set; }

    /// <summary>Gets or sets a value indicating whether delivery succeeded and must not be re-sent.</summary>
    public bool Delivered { get; set; }

    /// <summary>Gets or sets the UTC timestamp when delivery completed.</summary>
    public DateTime? DeliveredAtUtc { get; set; }
}
