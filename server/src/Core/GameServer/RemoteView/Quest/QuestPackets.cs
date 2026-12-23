// <copyright file="QuestPackets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using HNMO.DataModel.Configuration.Quests;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Sends quests with their conditions and rewards.
/// </summary>
internal static class QuestPackets
{
    /// <summary>Shows a quest with its conditions and rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendQuestProgressAsync(this RemotePlayer player, QuestDefinition quest)
    {
        var (conditions, rewards) = (player.GetConditions(quest), player.GetRewards(quest));
        return player.Connection.SendPacketAsync(QuestProgressRef.Length, data =>
        {
            var packet = new QuestProgressRef(data)
            {
                QuestNumber = (ushort)quest.Number,
                QuestGroup = (ushort)quest.Group,
                ConditionCount = (byte)conditions.Length,
                RewardCount = (byte)rewards.Length,
            };
            for (var i = 0; i < conditions.Length; i++)
            {
                Write(packet.GetQuestCondition(i), conditions[i]);
            }

            for (var i = 0; i < rewards.Length; i++)
            {
                Write(packet.GetQuestReward(i), rewards[i]);
            }
        });
    }

    /// <summary>Shows a quest with its conditions and rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendQuestProgressExtendedAsync(this RemotePlayer player, QuestDefinition quest)
    {
        var (conditions, rewards) = (player.GetConditions(quest), player.GetRewards(quest));
        return player.Connection.SendPacketAsync(QuestProgressExtendedRef.Length, data =>
        {
            var packet = new QuestProgressExtendedRef(data)
            {
                QuestNumber = (ushort)quest.Number,
                QuestGroup = (ushort)quest.Group,
                ConditionCount = (byte)conditions.Length,
                RewardCount = (byte)rewards.Length,
            };
            for (var i = 0; i < conditions.Length; i++)
            {
                Write(packet.GetQuestConditionExtended(i), conditions[i]);
            }

            for (var i = 0; i < rewards.Length; i++)
            {
                Write(packet.GetQuestRewardExtended(i), rewards[i]);
            }
        });
    }

    /// <summary>Shows a quest with its conditions and rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendQuestStateAsync(this RemotePlayer player, QuestDefinition quest)
    {
        var (conditions, rewards) = (player.GetConditions(quest), player.GetRewards(quest));
        return player.Connection.SendPacketAsync(QuestStateRef.Length, data =>
        {
            var packet = new QuestStateRef(data)
            {
                QuestNumber = (ushort)quest.Number,
                QuestGroup = (ushort)quest.Group,
                ConditionCount = (byte)conditions.Length,
                RewardCount = (byte)rewards.Length,
            };
            for (var i = 0; i < conditions.Length; i++)
            {
                Write(packet.GetQuestCondition(i), conditions[i]);
            }

            for (var i = 0; i < rewards.Length; i++)
            {
                Write(packet.GetQuestReward(i), rewards[i]);
            }
        });
    }

    /// <summary>Shows a quest with its conditions and rewards.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendQuestStateExtendedAsync(this RemotePlayer player, QuestDefinition quest)
    {
        var (conditions, rewards) = (player.GetConditions(quest), player.GetRewards(quest));
        return player.Connection.SendPacketAsync(QuestStateExtendedRef.Length, data =>
        {
            var packet = new QuestStateExtendedRef(data)
            {
                QuestNumber = (ushort)quest.Number,
                QuestGroup = (ushort)quest.Group,
                ConditionCount = (byte)conditions.Length,
                RewardCount = (byte)rewards.Length,
            };
            for (var i = 0; i < conditions.Length; i++)
            {
                Write(packet.GetQuestConditionExtended(i), conditions[i]);
            }

            for (var i = 0; i < rewards.Length; i++)
            {
                Write(packet.GetQuestRewardExtended(i), rewards[i]);
            }
        });
    }

    private static void Write(QuestConditionRef target, QuestLine condition)
    {
        target.Type = (ConditionType)condition.Type;
        target.RequirementId = condition.Id;
        target.RequiredCount = condition.Count;
        target.CurrentCount = condition.CurrentCount;
        condition.ItemData.CopyTo(target.RequiredItemData);
    }

    private static void Write(QuestRewardRef target, QuestLine reward)
    {
        target.Type = (RewardType)reward.Type;
        target.RewardId = reward.Id;
        target.RewardCount = reward.Count;
        reward.ItemData.CopyTo(target.RewardedItemData);
    }

    private static void Write(QuestConditionExtendedRef target, QuestLine condition)
    {
        target.Type = (ConditionType)condition.Type;
        target.RequirementId = condition.Id;
        target.RequiredCount = condition.Count;
        target.CurrentCount = condition.CurrentCount;
        condition.ItemData.CopyTo(target.RequiredItemData);
    }

    private static void Write(QuestRewardExtendedRef target, QuestLine reward)
    {
        target.Type = (RewardType)reward.Type;
        target.RewardId = reward.Id;
        target.RewardCount = reward.Count;
        reward.ItemData.CopyTo(target.RewardedItemData);
    }
}
