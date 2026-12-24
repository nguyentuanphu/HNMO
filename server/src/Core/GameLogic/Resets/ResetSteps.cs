// <copyright file="ResetSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.NPC;

/// <summary>What the reset of a character and that of its stats have in common.</summary>
internal static class ResetSteps
{
    /// <summary>Checks whether nothing else is going on.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if a window is open, or if the player is dead.</returns>
    public static bool IsFree(Player player)
        => player.PlayerState.CurrentState == PlayerState.EnteredWorld && player is { IsAlive: true, BackupInventory: null, ShopStorage: not { StoreOpen: true } };

    /// <summary>Selects items in the bag. What the character wears isn't taken, and a stack counts by its pieces.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of item.</param>
    /// <param name="amount">How many pieces are needed.</param>
    /// <returns>The items; <c>null</c> if there aren't enough.</returns>
    public static List<Item>? SelectItems(Player player, ItemDefinition? definition, int amount)
    {
        var result = new List<Item>();
        if (definition is null || amount <= 0)
        {
            return result;
        }

        foreach (var item in player.Inventory!.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && x.Definition == definition).OrderBy(x => x.ItemSlot))
        {
            result.Add(item);
            amount -= GetPieces(item);
            if (amount <= 0)
            {
                return result;
            }
        }

        return null;
    }

    /// <summary>Checks whether the player has locked one of the items. Then the player is told.</summary>
    /// <param name="player">The player.</param>
    /// <param name="items">The items.</param>
    /// <returns><c>true</c> if one is locked.</returns>
    public static async ValueTask<bool> RefuseLockedAsync(Player player, IEnumerable<Item> items)
    {
        foreach (var item in items)
        {
            if (await player.GameContext.Restrictions.RefuseLockedAsync(player, RestrictedAction.Sell, item).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Takes pieces out of selected items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="items">The items.</param>
    /// <param name="amount">How many pieces are taken.</param>
    /// <returns>The task.</returns>
    public static async ValueTask TakeAsync(Player player, IEnumerable<Item> items, int amount)
    {
        var inventory = player.Inventory!;
        foreach (var item in items)
        {
            var pieces = GetPieces(item);
            if (pieces > amount)
            {
                lock (inventory.ItemStorage)
                {
                    item.Durability -= amount;
                }

                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false));
                return;
            }

            amount -= pieces;
            var slot = item.ItemSlot;
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }
    }

    /// <summary>Gives all stats which a player can raise the values of a new character.</summary>
    /// <param name="character">The character.</param>
    /// <param name="attributes">Its attributes.</param>
    /// <returns>The points which were spent on them.</returns>
    public static long ResetStats(Character character, ItemAwareAttributeSystem attributes)
    {
        var points = 0L;
        foreach (var stat in character.CharacterClass!.StatAttributes.Where(x => x is { IncreasableByPlayer: true, Attribute: not null }))
        {
            points += Math.Max(0, (long)(attributes[stat.Attribute!] - stat.BaseValue));
            attributes[stat.Attribute!] = stat.BaseValue;
        }

        return points;
    }

    /// <summary>Changes the number of resets.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <param name="count">The new number.</param>
    public static void SetCount(Player player, Character character, int count)
    {
        var definition = player.GameContext.Configuration.Attributes.FirstOrDefault(x => x == Stats.Resets) ?? Stats.Resets;
        QuestRewards.Raise(player, character, definition, count - (int)player.Attributes![Stats.Resets]);
    }

    /// <summary>Tells the player something.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC who says it; <c>null</c> without one.</param>
    /// <param name="getText">Gets the text in the language of the player.</param>
    public static void Tell(Player player, NonPlayerCharacter? npc, Func<string> getText)
    {
        if (npc is null)
        {
            player.ShowMessage(getText);
        }
        else
        {
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(getText(), npc));
        }
    }

    /// <summary>Lets the player go where the settings say.</summary>
    /// <param name="player">The player.</param>
    /// <param name="moveHome">If set to <c>true</c>, the character goes home.</param>
    /// <param name="logOut">If set to <c>true</c>, the player goes back to its characters.</param>
    /// <returns>The task.</returns>
    public static async ValueTask FinishAsync(Player player, bool moveHome, bool logOut)
    {
        if (moveHome)
        {
            await player.WarpHomeAsync().ConfigureAwait(false);
        }

        if (logOut)
        {
            await new LogoutAction().LogoutAsync(player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        }
    }

    private static int GetPieces(Item item) => item.IsStackable() ? Math.Max(1, (int)item.Durability) : 1;
}
