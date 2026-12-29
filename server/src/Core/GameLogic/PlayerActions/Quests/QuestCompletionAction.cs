// <copyright file="QuestCompletionAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Quest;

/// <summary>Finishes a quest.</summary>
public class QuestCompletionAction
{
    /// <summary>Finishes an active quest at its NPC, if everything was done. The items for it are taken, and the player gets the rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="group">The group of the quest.</param>
    /// <param name="number">The number.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: nothing is shown if something is still to be done.</remarks>
    public ValueTask CompleteQuestAsync(Player player, short group, short number) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.GetQuestState(group, number) is not { ActiveQuest: { } quest } state
            || player.GetQuest(group, number) != quest
            || quest.EvolvesIntoInactiveClass(player)
            || (quest.RequiresClientAction && !state.ClientActionPerformed)
            || quest.RequiredMonsterKills.Any(x => state.GetKills(x) < x.MinimumNumber)
            || player.Inventory is not { } inventory
            || player.BackupInventory is not null
            || FindItems(player, inventory, quest) is not { } items
            || !HasSpace(player, inventory, quest))
        {
            return;
        }

        var usedBoundItem = false;
        foreach (var (item, count) in items)
        {
            if (player.GameContext.Restrictions.IsBound(item))
            {
                usedBoundItem = true;
            }

            var slot = item.ItemSlot;
            var available = GetPieces(item);
            if (item.IsStackable() && count < available)
            {
                await player.TryUseUpAsync(item, count).ConfigureAwait(false);
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
            }
            else
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }
        }

        // It's finished before the rewards come. So nobody gets them twice, even if one of them fails.
        await state.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
        state.LastFinishedQuest = quest;
        QuestRules.SetPendingBoundReward(player, usedBoundItem);
        try
        {
            await QuestRewards.GiveAsync(player, quest).ConfigureAwait(false);
        }
        finally
        {
            QuestRules.SetPendingBoundReward(player, false);
        }

        player.Show<IQuestCompletionResponsePlugIn>(x => x.QuestCompletedAsync(quest));
        if (quest.Rewards.Any(x => x.RewardType == QuestRewardType.CharacterEvolutionSecondToThird))
        {
            await new LogoutAction().LogoutAsync(player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
        }
    });

    private static int GetPieces(Item item) => item.IsStackable() ? Math.Max(1, (int)item.Durability()) : 1;

    /// <summary>Finds what the quest needs, counting stack pieces and excluding equipped and locked items.</summary>
    private static IReadOnlyList<(Item Item, int Count)>? FindItems(Player player, IInventoryStorage inventory, QuestDefinition quest)
    {
        var safety = AccountSafetyPlugIn.Find(player.GameContext);
        var remainingByItem = new Dictionary<Item, int>();
        var result = new List<(Item Item, int Count)>();

        foreach (var requirement in quest.RequiredItems)
        {
            var needed = requirement.MinimumNumber;
            if (needed <= 0)
            {
                continue;
            }

            var candidates = inventory.Items
                .Where(x => !inventory.EquippedItems.Contains(x)
                    && (safety is null || !safety.IsItemLocked(player, x))
                    && player.GameContext.QuestItemMatcher.IsMatch(requirement, x))
                .OrderBy(x => x.ItemSlot)
                .ToList();

            foreach (var candidate in candidates)
            {
                if (needed <= 0)
                {
                    break;
                }

                if (!remainingByItem.TryGetValue(candidate, out var left))
                {
                    left = GetPieces(candidate);
                }

                if (left <= 0)
                {
                    continue;
                }

                var take = Math.Min(needed, left);
                remainingByItem[candidate] = left - take;
                result.Add((candidate, take));
                needed -= take;
            }

            if (needed > 0)
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>Checks whether the player can carry the rewards. The items which the quest takes still need their place.</summary>
    private static bool HasSpace(Player player, IInventoryStorage inventory, QuestDefinition quest)
    {
        if (!((Storage)inventory).HasSpaceFor(quest.Rewards.SelectMany(x => x.GetItems())))
        {
            player.ShowMessage(() => PlayerMessage.InventoryFull);
            return false;
        }

        var money = quest.Rewards.Where(x => x.RewardType == QuestRewardType.Money).Sum(x => (long)x.Value);
        if (player.Money + money > player.MaximumMoney)
        {
            player.ShowMessage(() => PlayerMessage.AwardMoneyFailByFullInventory);
            return false;
        }

        return true;
    }
}
