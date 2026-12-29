// <copyright file="ItemStackAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using Microsoft.Extensions.Logging;

/// <summary>Lets Lahap make bundles of jewels, and open them.</summary>
public class ItemStackAction
{
    /// <summary>Makes a bundle of jewels.</summary>
    /// <param name="player">The player.</param>
    /// <param name="stackId">The number of the kind of jewel.</param>
    /// <param name="stackSize">The number of jewels: 10, 20 or 30.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: bound jewels aren't used, the first ones of the bag are taken, and the order of what the client is told.</remarks>
    public ValueTask StackItemsAsync(Player player, byte stackId, byte stackSize) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (JewelBundle.Create(stackSize) is not var (level, price)
            || !IsAtLahap(player)
            || FindKinds(player, stackId) is not { SingleJewel: { } single, MixedJewel: { } mixed }
            || player.Inventory is not { } inventory)
        {
            player.Logger.LogWarning("Jewels of the kind {StackId} can't be put together to {StackSize}.", stackId, stackSize);
            return;
        }

        var parts = new List<(Item Item, int Amount)>();
        var missing = (int)stackSize;
        foreach (var jewel in FindJewels(player, inventory, single))
        {
            var amount = Math.Min(missing, GetAmount(jewel));
            if (amount > 0)
            {
                parts.Add((jewel, amount));
                missing -= amount;
            }
        }

        if (missing > 0)
        {
            player.ShowMessage(() => PlayerMessage.YouLackOfJewels);
            return;
        }

        var bundle = new TemporaryItem { Definition = mixed, Level = level, Durability = 1 };
        if (inventory.CheckInvSpace(bundle) is null
            && !parts.Exists(x => x.Amount == GetAmount(x.Item) && single.Width >= mixed.Width && single.Height >= mixed.Height))
        {
            player.ShowMessage(() => PlayerMessage.InventoryFull);
            return;
        }

        if (!player.TryRemoveMoney(price))
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughMoney);
            return;
        }

        foreach (var (jewel, amount) in parts)
        {
            if (amount < GetAmount(jewel))
            {
                jewel.Durability -= amount;
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(jewel, false));
            }
            else
            {
                await RemoveAsync(player, inventory, jewel).ConfigureAwait(false);
            }
        }

        await AddAsync(player, inventory, bundle).ConfigureAwait(false);
    });

    /// <summary>Opens a bundle of jewels.</summary>
    /// <param name="player">The player.</param>
    /// <param name="stackId">The number of the kind of jewel.</param>
    /// <param name="slot">The slot of the bundle.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Whoever tries it away from the right NPC is disconnected. Unconfirmed: the place of the bundle itself doesn't count as free, and a
    /// bound bundle stays closed.
    /// </remarks>
    public ValueTask UnstackItemsAsync(Player player, byte stackId, byte slot) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (!IsAtLahap(player)
            || FindKinds(player, stackId) is not { SingleJewel: { } single, MixedJewel: { } mixed }
            || player.Inventory is not Storage inventory)
        {
            player.Logger.LogWarning("Jewels of the kind {StackId} can't be taken apart.", stackId);
            if (player.OpenedNpc?.Definition.NpcWindow != NpcWindow.Lahap)
            {
                await player.DisconnectAsync().ConfigureAwait(false);
            }

            return;
        }

        if (inventory.GetItem(slot) is not { } bundle)
        {
            player.ShowMessage(() => PlayerMessage.StackedJewelNotFound);
            return;
        }

        if (bundle.Definition != mixed || JewelBundle.GetSize(bundle.Level) is not { } size || player.GameContext.Restrictions.IsBound(bundle))
        {
            player.ShowMessage(() => PlayerMessage.SelectedItemIsNotStackedJewel);
            return;
        }

        var jewel = new TemporaryItem { Definition = single, Durability = 1 };
        if (!inventory.HasSpaceFor(jewel, size))
        {
            player.ShowMessage(() => PlayerMessage.InventoryNotEnoughSpace);
            return;
        }

        if (!player.TryRemoveMoney(JewelBundle.OpeningPrice))
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughMoney);
            return;
        }

        await RemoveAsync(player, inventory, bundle).ConfigureAwait(false);
        for (var i = 0; i < size; i++)
        {
            await AddAsync(player, inventory, jewel).ConfigureAwait(false);
        }
    });

    private static bool IsAtLahap(Player player)
        => player.IsAlive && player.PlayerState.CurrentState == PlayerState.NpcDialogOpened && player.OpenedNpc?.Definition.NpcWindow == NpcWindow.Lahap;

    private static JewelMix? FindKinds(Player player, byte stackId) => player.GameContext.Configuration.JewelMixes.FirstOrDefault(x => x.Number == stackId);

    private static IEnumerable<Item> FindJewels(Player player, IStorage inventory, ItemDefinition definition)
        => inventory.FindItemsByDefinition(definition)
            .Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && !player.GameContext.Restrictions.IsBound(x))
            .OrderBy(x => x.ItemSlot)
            .ToList();

    private static int GetAmount(Item jewel) => jewel.IsStackable() ? (int)jewel.Durability : 1;

    private static async ValueTask RemoveAsync(Player player, IStorage inventory, Item item)
    {
        var slot = item.ItemSlot;
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
    }

    /// <summary>Puts a new item into the bag. Only the one who has the turn does that, so the space is still there.</summary>
    private static async ValueTask AddAsync(Player player, IStorage inventory, Item values)
    {
        var item = player.CreateStoredItem(values);
        if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The free space is gone.");
        }

        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        ItemExpirySender.QueueItemExpiry(player, item);
    }
}
