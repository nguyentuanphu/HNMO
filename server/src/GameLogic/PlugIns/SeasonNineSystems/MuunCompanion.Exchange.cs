// <copyright file="MuunCompanion.Exchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>The Wizardry Stone exchange of the Muuns (client table <c>MuunExchange.bmd</c>).</summary>
public sealed partial class MuunCompanion
{
    /// <summary>The Wizardry Stone.</summary>
    internal const short WizardryStoneNumber = 240;

    /// <summary>
    /// Exchanges Wizardry Stones of the bag for a Muun (and Evolution Stones): the stones are taken, the Muun and the
    /// Evolution Stones come, and the receipt is written, all in one save. Nothing changes when anything fails.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="option">The row of <see cref="SeasonNineSystemsCatalog.MuunExchanges"/>.</param>
    /// <returns>A task.</returns>
    public ValueTask ExchangeAsync(Player player, byte option) => this.ExchangeAsync(player, option, operationId: null);

    /// <summary>
    /// Exchanges Wizardry Stones of the bag for a Muun with an optional deterministic <paramref name="operationId"/>.
    /// Two requests of one player run one after the other (the player's persistence lock), so the stones can't be spent twice.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="option">The row of <see cref="SeasonNineSystemsCatalog.MuunExchanges"/>.</param>
    /// <param name="operationId">Optional idempotent asset operation id.</param>
    /// <returns>A task.</returns>
    internal async ValueTask ExchangeAsync(Player player, byte option, Guid? operationId)
    {
        if (!await this.EnsureOnAsync(player).ConfigureAwait(false))
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(() => this.ExchangeLockedAsync(player, option, operationId)).ConfigureAwait(false);
    }

    private IReadOnlyList<object> ExchangeOffers()
    {
        var count = Math.Max(1, this.Configuration.MuunExchangeEvolutionStones);
        return SeasonNineSystemsCatalog.MuunExchanges
            .Select(e => (object)new { index = e.Index, name = e.Name, stones = e.WizardryStones, evolutionStones = count })
            .ToList();
    }

    private static ItemDefinition? DefinitionOf(Player player, byte group, short number) =>
        player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == group && d.Number == number);

    private async ValueTask ExchangeLockedAsync(Player player, byte option, Guid? operationId)
    {
        if (!this.Configuration.MuunExchangeEnabled)
        {
            await this.SendStateAsync(player, true, "ExchangeOff", "The Muun exchange is off on this server.", "Server này đang tắt đổi Muun.").ConfigureAwait(false);
            return;
        }

        var exchange = SeasonNineSystemsCatalog.MuunExchanges.FirstOrDefault(e => e.Index == option);
        var wizardry = DefinitionOf(player, MuunGroup, WizardryStoneNumber);
        var result = exchange.Name is null ? null : DefinitionOf(player, exchange.ResultGroup, exchange.ResultNumber);
        var reward = exchange.Name is null ? null : DefinitionOf(player, exchange.RewardGroup, exchange.RewardNumber);
        if (exchange.Name is null || wizardry is null || result is null || reward is null || player.Inventory is not { } inventory)
        {
            await this.SendStateAsync(player, true, "InvalidExchange", "This exchange isn't available.", "Không có lựa chọn đổi này.").ConfigureAwait(false);
            return;
        }

        if (CountBag(player, WizardryStoneNumber) < exchange.WizardryStones)
        {
            await this.SendStateAsync(player, true, "NotEnoughStones", $"{exchange.WizardryStones} Wizardry Stones are needed in your bag.", $"Cần {exchange.WizardryStones} Đá Pháp Thuật trong túi đồ.").ConfigureAwait(false);
            return;
        }

        var rewardCount = (byte)Math.Clamp(this.Configuration.MuunExchangeEvolutionStones, 1, byte.MaxValue);
        var undo = new List<Func<ValueTask>>();

        // Takes the stones: stack by stack, from the first slot on.
        var remaining = exchange.WizardryStones;
        var stacks = inventory.Items
            .Where(i => IsBagSlot(i.ItemSlot) && i.Definition is { Group: MuunGroup } d && d.Number == WizardryStoneNumber)
            .OrderBy(i => i.ItemSlot)
            .ToList();
        foreach (var stack in stacks)
        {
            if (remaining <= 0)
            {
                break;
            }

            var (stackSlot, stackCount) = (stack.ItemSlot, Math.Max(1, (int)stack.Durability));
            var take = Math.Min(remaining, stackCount);
            remaining -= take;
            if (take >= stackCount)
            {
                await RemoveAsync(player, stack).ConfigureAwait(false);
                undo.Add(async () => await RestoreStackAsync(player, wizardry, stackSlot, (byte)stackCount).ConfigureAwait(false));
            }
            else
            {
                stack.Durability = (byte)(stackCount - take);
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(stack, false)).ConfigureAwait(false);
                undo.Add(async () =>
                {
                    stack.Durability = (byte)stackCount;
                    await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(stack, false)).ConfigureAwait(false);
                });
            }
        }

        // The Muun and the Evolution Stones; without room for them everything goes back.
        var muun = await AddToFreeSlotAsync(player, result, level: 1, count: 1).ConfigureAwait(false);
        if (muun is not null)
        {
            undo.Add(async () => await RemoveAsync(player, muun).ConfigureAwait(false));
        }

        Item? rewardItem = null;
        var merged = false;
        if (muun is not null)
        {
            var existing = inventory.Items
                .Where(i => IsBagSlot(i.ItemSlot) && i.Definition == reward && i.Durability + rewardCount <= Math.Max((int)reward.Durability, 1))
                .OrderBy(i => i.ItemSlot)
                .FirstOrDefault();
            if (existing is not null)
            {
                existing.Durability += rewardCount;
                merged = true;
                rewardItem = existing;
                await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(existing, false)).ConfigureAwait(false);
                undo.Add(async () =>
                {
                    existing.Durability -= rewardCount;
                    await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(existing, false)).ConfigureAwait(false);
                });
            }
            else
            {
                rewardItem = await AddToFreeSlotAsync(player, reward, level: 0, count: rewardCount).ConfigureAwait(false);
                if (rewardItem is not null)
                {
                    var added = rewardItem;
                    undo.Add(async () => await RemoveAsync(player, added).ConfigureAwait(false));
                }
            }
        }

        if (muun is null || rewardItem is null)
        {
            await RollBackAsync(undo).ConfigureAwait(false);
            await this.SendStateAsync(player, true, "NoSpace", "Your bag needs free room for the Muun and the Evolution Stones.", "Túi đồ cần chỗ trống cho Muun và Đá Tiến Hóa.").ConfigureAwait(false);
            return;
        }

        var state = this.LoadState(player);
        var characterId = player.SelectedCharacter!.GetId();
        var committed = await this.CommitStateAndSaveAsync(
            player,
            state,
            operationId,
            "muun-exchange",
            $"{characterId:N}|{muun.GetId():N}|{exchange.Index}|{exchange.WizardryStones}|{rewardCount}",
            $"muun-exchange option={exchange.Index} stones={exchange.WizardryStones} muun={exchange.ResultGroup}:{exchange.ResultNumber} evolutionStones={rewardCount}").ConfigureAwait(false);
        if (!committed)
        {
            await RollBackAsync(undo).ConfigureAwait(false);
            await this.SendStateAsync(player, true, "SaveFailed", "The exchange couldn't be saved; nothing changed. Please try again.", "Không lưu được lần đổi, chưa có gì thay đổi. Vui lòng thử lại.").ConfigureAwait(false);
            return;
        }

        _ = merged;
        player.Logger.LogInformation("Muun exchange of {Player}: {Stones} Wizardry Stones for {Muun} and {Reward} Evolution Stone(s).", player.Name, exchange.WizardryStones, exchange.Name, rewardCount);
        await this.SendStateAsync(player, true, "Exchanged", $"{exchange.WizardryStones} Wizardry Stones became {exchange.Name}.", $"{exchange.WizardryStones} Đá Pháp Thuật đã đổi thành {exchange.Name}.").ConfigureAwait(false);
    }

    // Undoes what was done, last first.
    private static async ValueTask RollBackAsync(List<Func<ValueTask>> undo)
    {
        for (var i = undo.Count - 1; i >= 0; i--)
        {
            await undo[i]().ConfigureAwait(false);
        }
    }

    // Puts a taken stack back into its slot (or any free slot).
    private static async ValueTask RestoreStackAsync(Player player, ItemDefinition definition, byte slot, byte count)
    {
        var item = await AddAsync(player, definition, 0, slot).ConfigureAwait(false);
        if (item is not null && count > 1)
        {
            item.Durability = count;
            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
        }
    }

    // Creates an item in any free slot of the inventory; null when there's no room.
    private static async ValueTask<Item?> AddToFreeSlotAsync(Player player, ItemDefinition definition, byte level, byte count)
    {
        if (player.Inventory is not { } inventory)
        {
            return null;
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.Durability = count;
        if (inventory.CheckInvSpace(item) is not { } slot || !await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            return null;
        }

        await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
        return item;
    }
}
