// <copyright file="IPlayerRestrictions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;

/// <summary>What a player may not do because of the realm, the account or the origin of an item.</summary>
public interface IPlayerRestrictions
{
    /// <summary>Checks whether the realm forbids something. Then the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">What the player wants to do.</param>
    /// <param name="showFailure">Is called before the player is told why, but only if it's forbidden.</param>
    /// <returns><c>true</c> if it's forbidden.</returns>
    ValueTask<bool> RefuseInRealmAsync(Player player, RestrictedAction action, Action? showFailure = null);

    /// <summary>Checks whether the player has locked something. Then the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">What the player wants to do.</param>
    /// <param name="item">The item with which it's done, if any.</param>
    /// <param name="showFailure">Is called before the player is told why, but only if it's locked.</param>
    /// <returns><c>true</c> if it's locked.</returns>
    ValueTask<bool> RefuseLockedAsync(Player player, RestrictedAction action, Item? item, Action? showFailure = null);

    /// <summary>Checks whether an item always stays with its account.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it's bound.</returns>
    bool IsBound(Item item);

    /// <summary>Lets an item always stay with its account, because it was made of one which does.</summary>
    /// <param name="item">The item.</param>
    void Bind(Item item);

    /// <summary>Checks whether a realm has a recipe.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="crafting">The recipe.</param>
    /// <returns><c>false</c> if it doesn't.</returns>
    bool IsCraftingAllowed(RealmKind realm, ItemCrafting crafting);

    /// <summary>Checks whether the account of a player is locked for something, without telling anybody.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">What it's about.</param>
    /// <returns><c>true</c> if the player has to unlock it first.</returns>
    bool IsLocked(Player player, RestrictedAction action);

    /// <summary>Checks whether an account is only there for tests.</summary>
    /// <param name="account">The account.</param>
    /// <returns><c>true</c> if it is.</returns>
    bool IsTestAccount(Account? account);

    /// <summary>Checks whether the sale of an item isn't finished yet.</summary>
    /// <param name="player">The seller.</param>
    /// <param name="slot">The slot in the personal store.</param>
    /// <returns><c>true</c> if nothing may change there.</returns>
    bool IsSalePending(Player player, byte slot);

    /// <summary>Checks whether a character still gets something for a sale.</summary>
    /// <param name="character">The character, which nobody plays now.</param>
    /// <returns><c>true</c> if it can't be deleted yet.</returns>
    bool HasPendingSale(Character character);

    /// <summary>Checks whether a window of an NPC exists in the realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="window">The window.</param>
    /// <returns><c>false</c> if it doesn't.</returns>
    bool IsWindowAllowed(RealmKind realm, NpcWindow window);

    /// <summary>Settles what others have bought from a player meanwhile.</summary>
    /// <param name="player">The player, who is in the world and in no dialog.</param>
    /// <returns>The task.</returns>
    ValueTask SettlePendingSalesAsync(Player player);
}
