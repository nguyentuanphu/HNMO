// <copyright file="CraftingResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

/// <summary>
/// The results of combining items.
/// </summary>
public enum CraftingResult
{
    /// <summary>It failed.</summary>
    Failed,

    /// <summary>It succeeded.</summary>
    Success,

    /// <summary>There is too little money.</summary>
    NotEnoughMoney,

    /// <summary>There are too many items, or there is no space for the result.</summary>
    TooManyItems,

    /// <summary>The level of the character is too low.</summary>
    CharacterLevelTooLow,

    /// <summary>Items are missing.</summary>
    LackingMixItems,

    /// <summary>The items don't fit.</summary>
    IncorrectMixItems,

    /// <summary>An item has the wrong level.</summary>
    InvalidItemLevel,

    /// <summary>The class of the character is too low.</summary>
    CharacterClassTooLow,

    /// <summary>The items for the blood castle don't fit.</summary>
    IncorrectBloodCastleItems,

    /// <summary>There is too little money for the blood castle.</summary>
    NotEnoughMoneyForBloodCastle,
}
