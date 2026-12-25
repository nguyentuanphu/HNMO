// <copyright file="ItemStackAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Action to stack items.
/// </summary>
public class ItemStackAction
{
    private const int CombineFeePerTen = 500_000;
    private const int DismantleFee = 1_000_000;

    /// <summary>
    /// Stacks several items to one stacked item.
    /// </summary>
    /// <param name="player">The player that is stacking.</param>
    /// <param name="stackId">The id of the stacking.</param>
    /// <param name="stackSize">The size of the requested stack.</param>
    public async ValueTask StackItemsAsync(Player player, byte stackId, byte stackSize)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (!this.IsCorrectNpcOpened(player))
        {
            return;
        }

        if (stackSize is not (10 or 20 or 30))
        {
            player.Logger.LogWarning("Invalid jewel stack size [{stackSize}], Player Name: [{characterName}], Account Name: [{accountName}]", stackSize, player.SelectedCharacter?.Name, player.Account?.LoginName);
            return;
        }

        var mix = this.GetJewelMix(stackId, player);
        if (mix is null)
        {
            return;
        }

        if (player.Inventory is null)
        {
            return;
        }

        bool IsJewel(Item item) => item.Definition == mix.SingleJewel;
        if (ItemCosts.PickFromBag(player, IsJewel, stackSize) is { } cost)
        {
            // A bundle takes the place of a jewel item which is used up. If all of them are only reduced, it needs a free one.
            if (cost.All(c => c.Pieces < ItemCosts.PiecesOf(c.Item))
                && mix.MixedJewel is { } bundle
                && player.Inventory.CheckInvSpace(new TemporaryItem { Definition = bundle }) is null)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
                return;
            }

            var jewels = cost.Select(c => c.Item).ToList();
            var fee = GetCombineFee(stackSize);
            if (!player.TryRemoveMoney(fee))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoney)).ConfigureAwait(false);
                return;
            }

            var boundSource = BoundItemInheritance.FindBound(jewels);
            var parents = jewels.Select(j => j.EnsureSerial()).ToList();
            foreach (var (jewel, _) in cost.Where(c => c.Pieces >= ItemCosts.PiecesOf(c.Item)))
            {
                ItemTraceHelper.RecordMove(jewel, HNMO.Interfaces.ItemMoveKinds.Delete, player, details: "Stacked into a jewel bundle");
            }

            await ItemCosts.TakeAsync(player, cost).ConfigureAwait(false);

            var stacked = player.PersistenceContext.CreateNew<Item>();
            stacked.Definition = mix.MixedJewel;
            stacked.Level = (byte)((stackSize / 10) - 1);
            stacked.Durability = 1;
            BoundItemInheritance.BindResults(boundSource, [stacked], "JewelStack");
            await player.Inventory.AddItemAsync(stacked).ConfigureAwait(false);
            ItemTraceHelper.RecordOrigin(stacked, HNMO.Interfaces.ItemOriginKinds.Stack, $"Jewel bundle stacked from {string.Join(", ", parents.Select(s => s.ToString("N")))}", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(stacked)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }
        else
        {
            await ItemCosts.TellLockedAsync(player, IsJewel).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.YouLackOfJewels)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Unstack the stacked item from the specified slot.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="stackId">The stack identifier.</param>
    /// <param name="slot">The slot.</param>
    public async ValueTask UnstackItemsAsync(Player player, byte stackId, byte slot)
    {
        if (!this.IsCorrectNpcOpened(player))
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        var mix = this.GetJewelMix(stackId, player);
        if (mix is null)
        {
            return;
        }

        var stacked = player.Inventory?.GetItem(slot);
        if (stacked is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.StackedJewelNotFound)).ConfigureAwait(false);
            return;
        }

        if (stacked.Definition != mix.MixedJewel)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SelectedItemIsNotStackedJewel)).ConfigureAwait(false);
            return;
        }

        byte pieces = (byte)((stacked.Level + 1) * 10);

        var freeSlots = player.Inventory!.FreeSlots.Take(pieces).ToList();
        if (freeSlots.Count < pieces)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
            return;
        }

        if (!player.TryRemoveMoney(DismantleFee))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoney)).ConfigureAwait(false);
            return;
        }

        var boundSource = BoundItemInheritance.FindBound([stacked]);
        var parentSerial = stacked.EnsureSerial();
        ItemTraceHelper.RecordMove(stacked, HNMO.Interfaces.ItemMoveKinds.Delete, player, details: "Unstacked into single jewels");
        await player.Inventory.RemoveItemAsync(stacked).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(stacked).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
        foreach (var freeSlot in freeSlots)
        {
            var jewel = player.PersistenceContext.CreateNew<Item>();
            jewel.Definition = mix.SingleJewel;
            jewel.Durability = 1;
            jewel.ItemSlot = freeSlot;
            BoundItemInheritance.BindResults(boundSource, [jewel], "JewelUnstack");
            await player.Inventory.AddItemAsync(freeSlot, jewel).ConfigureAwait(false);
            ItemTraceHelper.RecordOrigin(jewel, HNMO.Interfaces.ItemOriginKinds.Split, $"Unstacked from jewel bundle {parentSerial:N}", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(jewel)).ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
    }

    private static int GetCombineFee(byte stackSize) => (stackSize / 10) * CombineFeePerTen;

    private bool IsCorrectNpcOpened(Player player)
    {
        if (player.OpenedNpc is null || player.OpenedNpc.Definition.NpcWindow != NpcWindow.Lahap)
        {
            player.Logger.LogWarning("Probably Hacker tried to Combine/Dismantle Jewels without talking to Lahap. Dupe Method. Acc: [{accountName}] Character: [{characterName}]", player.Account?.LoginName, player.SelectedCharacter?.Name);
            return false;
        }

        return true;
    }

    private JewelMix? GetJewelMix(byte mixId, Player player)
    {
        var mix = player.GameContext.Configuration.JewelMixes.FirstOrDefault(m => m.Number == mixId);
        if (mix is null)
        {
            player.Logger.LogWarning("Unknown mix type [{mixType}], Player Name: [{characterName}], Account Name: [{accountName}]", mixId, player.SelectedCharacter?.Name, player.Account?.LoginName);
        }

        return mix;
    }
}