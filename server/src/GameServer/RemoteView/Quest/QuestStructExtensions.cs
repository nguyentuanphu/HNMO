// <copyright file="QuestStructExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.Network;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using QuestReward = HNMO.DataModel.Configuration.Quests.QuestReward;

/// <summary>
/// Extensions for quest message structs.
/// </summary>
public static class QuestStructExtensions
{
    /// <summary>
    /// Sends the quest states of the legacy quest system.
    /// </summary>
    /// <param name="questState">State of the quest.</param>
    /// <param name="player">The player.</param>
    internal static async ValueTask SendLegacyQuestStateAsync(this CharacterQuestState? questState, RemotePlayer player)
    {
        var connection = player.Connection;
        if (connection is null)
        {
            return;
        }

        var questCount = 7;
        int Write()
        {
            var size = LegacyQuestStateListRef.GetRequiredSize(questCount);
            var span = connection.Output.GetSpan(size)[..size];
            var message = new LegacyQuestStateListRef(span)
            {
                QuestCount = (byte)questCount,
            };

            if (questState?.LastFinishedQuest != null)
            {
                for (int i = 0; i <= questState.LastFinishedQuest.Number; i++)
                {
                    message[i] = LegacyQuestState.Complete;
                }
            }

            if (questState?.ActiveQuest != null)
            {
                message[questState.ActiveQuest.Number] = LegacyQuestState.Active;
            }

            if (player.SelectedCharacter?.CharacterClass?.GetBaseClass(player.GameContext.Configuration).Number != (byte)CharacterClassNumber.DarkKnight)
            {
                message.SecretOfDarkStoneState = LegacyQuestState.Undefined;
            }

            return size;
        }

        await connection.SendAsync(Write).ConfigureAwait(false);
    }

    /// <summary>
    /// Assigns the <paramref name="questState"/> to this <paramref name="message"/>.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="questState">State of the quest.</param>
    /// <param name="player">The player.</param>
    internal static void AssignActiveQuestData(this QuestStateRef message, CharacterQuestState? questState, RemotePlayer player)
    {
        var activeQuest = questState?.ActiveQuest;
        if (activeQuest is null)
        {
            return;
        }

        message.QuestNumber = (ushort)activeQuest.Number;

        var itemSerializer = player.ItemSerializer;
        var i = 0;
        foreach (var (requiredItem, requiredKill) in GetCappedConditions(activeQuest))
        {
            var condition = message.GetQuestCondition(i++);
            if (requiredItem is not null)
            {
                requiredItem.AssignTo(condition, player);
            }
            else
            {
                requiredKill!.AssignTo(condition, questState!);
            }
        }

        message.ConditionCount = (byte)i;

        var r = 0;
        foreach (var (reward, wireType) in GetWireRewards(activeQuest))
        {
            reward.AssignTo(message.GetQuestReward(r++), wireType, itemSerializer);
        }

        message.RewardCount = (byte)r;
    }

    /// <summary>
    /// Assigns the <paramref name="questState"/> to this <paramref name="message"/>.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="questState">State of the quest.</param>
    /// <param name="player">The player.</param>
    internal static void AssignActiveQuestData(this QuestStateExtendedRef message, CharacterQuestState? questState, RemotePlayer player)
    {
        var activeQuest = questState?.ActiveQuest;
        if (activeQuest is null)
        {
            return;
        }

        message.QuestNumber = (ushort)activeQuest.Number;

        var itemSerializer = player.ItemSerializer;
        var i = 0;
        foreach (var (requiredItem, requiredKill) in GetCappedConditions(activeQuest))
        {
            var condition = message.GetQuestConditionExtended(i++);
            if (requiredItem is not null)
            {
                requiredItem.AssignTo(condition, player);
            }
            else
            {
                requiredKill!.AssignTo(condition, questState!);
            }
        }

        message.ConditionCount = (byte)i;

        var r = 0;
        foreach (var (reward, wireType) in GetWireRewards(activeQuest))
        {
            reward.AssignTo(message.GetQuestRewardExtended(r++), wireType, itemSerializer);
        }

        message.RewardCount = (byte)r;
    }

    private static void AssignTo(this QuestItemRequirement itemRequirement, QuestConditionRef condition, RemotePlayer player)
    {
        PrepareItemConditionData(itemRequirement, condition.RequiredItemData, player, out var requiredCount, out var currentCount, out var requirementId);
        condition.Type = ConditionType.Item;
        condition.RequiredCount = requiredCount;
        condition.CurrentCount = currentCount;
        condition.RequirementId = requirementId;
    }

    private static void AssignTo(this QuestItemRequirement itemRequirement, QuestConditionExtendedRef condition, RemotePlayer player)
    {
        PrepareItemConditionData(itemRequirement, condition.RequiredItemData, player, out var requiredCount, out var currentCount, out var requirementId);
        condition.Type = ConditionType.Item;
        condition.RequiredCount = requiredCount;
        condition.CurrentCount = currentCount;
        condition.RequirementId = requirementId;
    }

    private static void PrepareItemConditionData(
        QuestItemRequirement itemRequirement,
        Span<byte> requiredItemData,
        RemotePlayer player,
        out uint requiredCount,
        out uint currentCount,
        out ushort requirementId)
    {
        requiredCount = (uint)itemRequirement.MinimumNumber;

        // Locked items are counted here: the client then lets the player complete the quest, and the refusal tells why.
        currentCount = (uint)ItemCosts.Count(player.Inventory?.Items ?? [], itemRequirement.MatchesItem, null);
        requirementId = itemRequirement.Item!.GetItemType();
        var temporaryItem = new TemporaryItem
        {
            Definition = itemRequirement.Item,
            Level = itemRequirement.GetRequiredItemLevel() ?? 0,
        };
        temporaryItem.Durability = temporaryItem.GetMaximumDurabilityOfOnePiece();
        player.ItemSerializer.SerializeItem(requiredItemData, temporaryItem);
    }

    private static void AssignTo(this QuestMonsterKillRequirement killRequirement, QuestConditionRef condition, CharacterQuestState questState)
    {
        condition.Type = ConditionType.MonsterKills;
        condition.RequiredCount = (uint)killRequirement.MinimumNumber;
        condition.RequirementId = (ushort)killRequirement.Monster!.Number;
        condition.CurrentCount = (uint)(questState.RequirementStates.FirstOrDefault(s => s.Requirement != null && s.Requirement.Equals(killRequirement))?.KillCount ?? 0);
    }

    private static void AssignTo(this QuestMonsterKillRequirement killRequirement, QuestConditionExtendedRef condition, CharacterQuestState questState)
    {
        condition.Type = ConditionType.MonsterKills;
        condition.RequiredCount = (uint)killRequirement.MinimumNumber;
        condition.RequirementId = (ushort)killRequirement.Monster!.Number;
        condition.CurrentCount = (uint)(questState.RequirementStates.FirstOrDefault(s => s.Requirement != null && s.Requirement.Equals(killRequirement))?.KillCount ?? 0);
    }

    private static IEnumerable<(QuestItemRequirement? Item, QuestMonsterKillRequirement? MonsterKill)> GetCappedConditions(QuestDefinition activeQuest, int maxEntries = 5)
    {
        var count = 0;
        foreach (var requiredItem in activeQuest.RequiredItems)
        {
            if (count >= maxEntries)
            {
                yield break;
            }

            yield return (requiredItem, null);
            count++;
        }

        foreach (var requiredKill in activeQuest.RequiredMonsterKills)
        {
            if (count >= maxEntries)
            {
                yield break;
            }

            yield return (null, requiredKill);
            count++;
        }
    }

    /// <summary>
    /// Gets the count of the reward which is shown in the quest window of the client.
    /// An item reward gives one item when the quest is completed, its <see cref="QuestReward.Value"/> isn't used;
    /// a stack (e.g. 20 potions) counts with its pieces.
    /// </summary>
    /// <param name="questReward">The quest reward.</param>
    /// <returns>The count of the reward.</returns>
    internal static uint GetRewardCount(this QuestReward questReward)
    {
        if (questReward.RewardType != QuestRewardType.Item)
        {
            return (uint)questReward.Value;
        }

        return questReward.ItemReward is { } item ? (uint)ItemCosts.PiecesOf(item) : 1u;
    }

    private static IEnumerable<(QuestReward Reward, RewardType WireType)> GetWireRewards(QuestDefinition activeQuest, int maxEntries = 5)
    {
        var count = 0;
        foreach (var reward in activeQuest.Rewards)
        {
            var wireType = reward.RewardType.Convert();
            if (wireType == RewardType.None)
            {
                // Non-wire rewards (such as Skill or Attribute) are granted server-side on completion.
                // Writing RewardType.None into slot 0 would cause clients to ignore subsequent wire rewards.
                continue;
            }

            if (count >= maxEntries)
            {
                yield break;
            }

            yield return (reward, wireType);
            count++;
        }
    }

    private static void PrepareRewardData(
        QuestReward questReward,
        RewardType wireType,
        Span<byte> rewardedItemData,
        IItemSerializer itemSerializer,
        out RewardType rewardType,
        out uint rewardCount,
        out ushort rewardId)
    {
        rewardType = wireType;
        rewardCount = questReward.GetRewardCount();
        if (questReward.RewardType == QuestRewardType.Item && questReward.ItemReward is { } itemReward)
        {
            rewardId = itemReward.Definition!.GetItemType();
            itemSerializer.SerializeItem(rewardedItemData, itemReward);
        }
        else
        {
            rewardId = 0;
        }
    }

    private static void AssignTo(this QuestReward questReward, Network.Packets.ServerToClient.QuestRewardRef rewardStruct, RewardType wireType, IItemSerializer itemSerializer)
    {
        PrepareRewardData(questReward, wireType, rewardStruct.RewardedItemData, itemSerializer, out var rewardType, out var rewardCount, out var rewardId);
        rewardStruct.Type = rewardType;
        rewardStruct.RewardCount = rewardCount;
        rewardStruct.RewardId = rewardId;
    }

    internal static void AssignTo(this QuestReward questReward, Network.Packets.ServerToClient.QuestRewardExtendedRef rewardStruct, RewardType wireType, IItemSerializer itemSerializer)
    {
        PrepareRewardData(questReward, wireType, rewardStruct.RewardedItemData, itemSerializer, out var rewardType, out var rewardCount, out var rewardId);
        rewardStruct.Type = rewardType;
        rewardStruct.RewardCount = rewardCount;
        rewardStruct.RewardId = rewardId;
    }

    private static ushort GetItemType(this ItemDefinition item)
    {
        // since the original game server/client supports up to 512 items per group, we have to shift the group by 9 bytes instead of 8.
        return (ushort)((ushort)(item.Group << 9) | (ushort)item.Number);
    }
}