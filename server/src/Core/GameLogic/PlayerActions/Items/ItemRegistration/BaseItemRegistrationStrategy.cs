// <copyright file="BaseItemRegistrationStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items.ItemRegistration;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;

/// <summary>Takes items one by one, counts them in the values of the character, and gives the reward when there are enough.</summary>
/// <remarks>
/// Only items of the bag count, a stack loses one piece, and locked items stay. The old server took the whole stack (OQ-06, to be fixed now).
/// Unconfirmed: nothing is taken if the player couldn't hold the money; and an item which doesn't fit into the bag falls to the ground.
/// </remarks>
public abstract class BaseItemRegistrationStrategy : IItemRegistrationStrategy
{
    private readonly DropGeneratorSource _generators = new();

    /// <inheritdoc />
    public short Key => this.NpcNumber;

    /// <summary>Gets the number of the NPC.</summary>
    public abstract short NpcNumber { get; }

    /// <summary>Gets the value which counts the items since the last reward.</summary>
    public abstract AttributeDefinition? TargetStat { get; }

    /// <summary>Gets the value which counts all items.</summary>
    public abstract AttributeDefinition? TargetTotalStat { get; }

    /// <inheritdoc />
    public abstract ValueTask OpenDialogAsync(Player player);

    /// <inheritdoc />
    public virtual async ValueTask RegisterAsync(Player player, NpcItemRegistrationRule rule)
    {
        if (player.Inventory is not { } inventory || player.SelectedCharacter is not { } character)
        {
            return;
        }

        var item = inventory.Items
            .Where(x => !inventory.EquippedItems.Contains(x) && x.Definition is { } kind && kind.Group == rule.AcceptedItemGroup && kind.Number == rule.AcceptedItemNumber)
            .MinBy(x => x.ItemSlot);
        if (item is null)
        {
            player.Show<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(this.NpcNumber, ItemRegistrationOperation.MissingItem));
            return;
        }

        var restrictions = player.GameContext.Restrictions;
        var count = GetCounter(player, character, this.TargetStat);
        var isComplete = (count?.Value ?? 0) + 1 >= rule.RequiredItemsCount;
        var money = isComplete ? Math.Max(0, rule.RewardZen) : 0;
        if (await restrictions.RefuseLockedAsync(player, RestrictedAction.Sell, item).ConfigureAwait(false) || (money > 0 && !player.TryAddMoney(money)))
        {
            return;
        }

        var isBound = restrictions.IsBound(item);
        await TakeOneAsync(player, inventory, item).ConfigureAwait(false);
        if (count is not null)
        {
            count.Value = isComplete ? 0 : count.Value + 1;
        }

        if (GetCounter(player, character, this.TargetTotalStat) is { } total)
        {
            total.Value++;
        }

        if (isComplete && rule.RewardDropItemGroup is { } group)
        {
            var catalog = player.GameContext.DropCatalog;
            foreach (var reward in this._generators.Get(catalog).GenerateItemDrop([catalog.GetGroup(group)]).Items)
            {
                await GiveAsync(player, inventory, catalog.CreateItem(reward), isBound).ConfigureAwait(false);
            }
        }

        player.Show<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(this.NpcNumber, ItemRegistrationOperation.RegistrationCompleted));
    }

    /// <summary>Gets a counter of the character. The first item makes it.</summary>
    private static StatAttribute? GetCounter(Player player, Character character, AttributeDefinition? stat)
    {
        if (stat is null)
        {
            return null;
        }

        if (character.Attributes.FirstOrDefault(x => x.Definition == stat) is { } known)
        {
            return known;
        }

        var definition = player.GameContext.Configuration.Attributes.FirstOrDefault(x => x == stat) ?? stat;
        var counter = player.PersistenceContext.CreateNew<StatAttribute>(definition, 0f);
        character.Attributes.Add(counter);
        return counter;
    }

    private static async ValueTask TakeOneAsync(Player player, IInventoryStorage inventory, Item item)
    {
        if (item.IsStackable() && item.Durability > 1)
        {
            lock (inventory.ItemStorage)
            {
                item.Durability--;
            }

            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, false));
            return;
        }

        var slot = item.ItemSlot;
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
    }

    private static async ValueTask GiveAsync(Player player, IInventoryStorage inventory, TemporaryItem values, bool isBound)
    {
        if (inventory.CheckInvSpace(values) is not null)
        {
            var item = player.CreateStoredItem(values);
            if (isBound)
            {
                player.GameContext.Restrictions.Bind(item);
            }

            await inventory.AddItemAsync(item).ConfigureAwait(false);
            player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        }
        else if (player.CurrentMap is { } map)
        {
            if (isBound)
            {
                player.GameContext.Restrictions.Bind(values);
            }

            var context = player.GameContext;
            await map.TryAddDropAsync(new DroppedItem(values, player.Position, map, context.Configuration.ItemDropDuration, [player], context.Clock)).ConfigureAwait(false);
        }
        else
        {
            // The player is just leaving. There is no place left for the item.
        }
    }
}
