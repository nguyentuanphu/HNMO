// <copyright file="PetStorageLocation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

/// <summary>Where a pet is about which the client asks.</summary>
/// <remarks>Unconfirmed: the order of the values.</remarks>
public enum PetStorageLocation
{
    /// <summary>What the character wears and its bag.</summary>
    Inventory,

    /// <summary>The vault.</summary>
    Vault,

    /// <summary>What the player offers in a trade.</summary>
    TradeOwn,

    /// <summary>What the other player offers in a trade.</summary>
    TradeOther,

    /// <summary>The window of an NPC who works on items.</summary>
    Crafting,

    /// <summary>The store of another player.</summary>
    PersonalShop,

    /// <summary>The goods of a merchant.</summary>
    NpcShop,

    /// <summary>The place where a pet is worn.</summary>
    InventoryPetSlot,
}
