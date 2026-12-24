// <copyright file="RestrictedAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What a realm or a lock of the account can forbid.</summary>
public enum RestrictedAction
{
    /// <summary>A trade with another player.</summary>
    Trade,

    /// <summary>The personal store.</summary>
    Store,

    /// <summary>The vault.</summary>
    Vault,

    /// <summary>Something is dropped on the ground.</summary>
    Drop,

    /// <summary>Something is picked up.</summary>
    PickUp,

    /// <summary>Something is sold to a merchant.</summary>
    Sell,

    /// <summary>Items are changed by an NPC.</summary>
    Craft,

    /// <summary>A jewel or a stone is used on an item.</summary>
    Upgrade,

    /// <summary>A character is deleted.</summary>
    DeleteCharacter,

    /// <summary>Going to another map.</summary>
    Warp,

    /// <summary>A command in the chat.</summary>
    Command,

    /// <summary>The cash shop.</summary>
    CashShop,
}
