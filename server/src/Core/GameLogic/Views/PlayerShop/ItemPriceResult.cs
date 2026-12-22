// <copyright file="ItemPriceResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// The results of setting a price in the own shop.
/// </summary>
public enum ItemPriceResult
{
    /// <summary>It failed.</summary>
    Failed,

    /// <summary>The price was set.</summary>
    Success,

    /// <summary>There is no such slot.</summary>
    ItemSlotOutOfRange,

    /// <summary>There is no item in the slot.</summary>
    ItemNotFound,

    /// <summary>The price is below zero.</summary>
    PriceNegative,

    /// <summary>The item is blocked.</summary>
    ItemIsBlocked,

    /// <summary>The level of the character is too low.</summary>
    CharacterLevelTooLow,
}
