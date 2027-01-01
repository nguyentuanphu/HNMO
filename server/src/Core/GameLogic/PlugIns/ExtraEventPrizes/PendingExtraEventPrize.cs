// <copyright file="PendingExtraEventPrize.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

using HNMO.DataModel.Configuration;

/// <summary>Persistent record of an extra event prize queued when the player's bag or Zen is full or saving fails.</summary>
public sealed class PendingExtraEventPrize
{
    /// <summary>Gets or sets the unique idempotent grant reference.</summary>
    public string GrantReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient character identifier.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the recipient account login name.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the originating event category.</summary>
    public ExtraEventPrizeKind Kind { get; set; }

    /// <summary>Gets or sets the pending Zen amount.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the pending coin amount.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the pending coin currency type.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets a value indicating whether coins for this mixed prize were already granted so retries deliver remaining Zen/items only.</summary>
    public bool CoinsAlreadyGranted { get; set; }

    /// <summary>Gets or sets the pending item reward entries.</summary>
    public List<HnmoRewardItemConfig> Items { get; set; } = [];

    /// <summary>Gets or sets the human-readable reason for the grant.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the prize was queued.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
