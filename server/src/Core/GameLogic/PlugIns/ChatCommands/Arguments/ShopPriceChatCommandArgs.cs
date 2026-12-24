// <copyright file="ShopPriceChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The price of an item in the own store.</summary>
public class ShopPriceChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the place in the store, from 1. Without it, the prices are listed.</summary>
    [Argument("slot", false)]
    public int? Slot { get; set; }

    /// <summary>Gets or sets the amount; 0 for no price.</summary>
    [Argument("amount", false)]
    public int? Amount { get; set; }

    /// <summary>Gets or sets the short name of the currency; without it, it's money.</summary>
    [Argument("currency", false)]
    public string? Currency { get; set; }
}
