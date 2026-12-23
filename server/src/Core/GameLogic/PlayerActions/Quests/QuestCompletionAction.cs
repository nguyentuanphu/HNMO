// <copyright file="QuestCompletionAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using System.Globalization;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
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

        foreach (var item in items)
        {
            var slot = item.ItemSlot;
            await inventory.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }

        // It's finished before the rewards come. So nobody gets them twice, even if one of them fails.
        await state.ClearAsync(player.PersistenceContext).ConfigureAwait(false);
        state.LastFinishedQuest = quest;
        await QuestRewards.GiveAsync(player, quest).ConfigureAwait(false);
        player.Show<IQuestCompletionResponsePlugIn>(x => x.QuestCompletedAsync(quest));
    });

    /// <summary>Finds what the quest needs. No item counts twice.</summary>
    /// <remarks>Unconfirmed: worn items don't count, and each item counts as one, also if it's a stack.</remarks>
    private static IReadOnlyList<Item>? FindItems(Player player, IInventoryStorage inventory, QuestDefinition quest)
    {
        var result = new List<Item>();
        foreach (var requirement in quest.RequiredItems)
        {
            var found = inventory.Items
                .Where(x => !result.Contains(x) && !inventory.EquippedItems.Contains(x) && player.GameContext.QuestItemMatcher.IsMatch(requirement, x))
                .OrderBy(x => x.ItemSlot)
                .Take(requirement.MinimumNumber)
                .ToList();
            if (found.Count < requirement.MinimumNumber)
            {
                return null;
            }

            result.AddRange(found);
        }

        return result;
    }

    /// <summary>Checks whether the player can carry the rewards. The items which the quest takes still need their place.</summary>
    private static bool HasSpace(Player player, IInventoryStorage inventory, QuestDefinition quest)
    {
        if (!((Storage)inventory).HasSpaceFor(quest.Rewards.SelectMany(x => x.GetItems())))
        {
            player.ShowMessage(PlayerMessage.InventoryFull);
            return false;
        }

        var money = quest.Rewards.Where(x => x.RewardType == QuestRewardType.Money).Sum(x => (long)x.Value);
        if (player.Money + money > player.MaximumMoney)
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.AwardMoneyFailByFullInventory, money));
            return false;
        }

        return true;
    }
}
