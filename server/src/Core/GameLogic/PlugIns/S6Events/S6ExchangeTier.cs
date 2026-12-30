// <copyright file="S6ExchangeTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;

/// <summary>Exchange tier for Cherry Blossom or Lucky Coin.</summary>
public sealed class S6ExchangeTier
{
    /// <summary>Gets or sets the required item count.</summary>
    public int RequiredCount { get; set; } = 10;

    /// <summary>Gets or sets the Zen reward.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets the coin reward.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the item reward options (<c>group:number</c>).</summary>
    [JsonConverter(typeof(PreservedCollectionJsonConverter))]
    public List<string> RewardItems { get; set; } = [];
}
