// <copyright file="QuestExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Describes quests for the client.
/// </summary>
internal static class QuestExtensions
{
    /// <summary>The group of the quests which old clients know too. They have only a number.</summary>
    public const short LegacyGroup = 0;

    private const int LegacyListLength = 6;
    private const int StatesPerByte = 4;
    private const int BitsPerState = 2;

    /// <summary>Gets the state of an old quest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the quest.</param>
    /// <returns>The state.</returns>
    /// <remarks>Unconfirmed: the numbers follow each other, so that all before the last finished one are complete.</remarks>
    public static LegacyQuestState GetLegacyQuestState(this Player player, int number)
    {
        var state = player.GetQuestState(LegacyGroup);
        return state?.ActiveQuest?.Number == number ? LegacyQuestState.Active
            : state?.LastFinishedQuest is { } last && last.Number >= number ? LegacyQuestState.Complete
            : LegacyQuestState.Inactive;
    }

    /// <summary>Gets the byte which contains the state of an old quest and of its neighbours.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the quest.</param>
    /// <returns>The byte, as it is in the list.</returns>
    /// <remarks>Unconfirmed: the byte holds four states, as in the list.</remarks>
    public static byte GetLegacyQuestStateByte(this Player player, int number)
    {
        var first = number - (number % StatesPerByte);
        var result = 0;
        for (var i = 0; i < StatesPerByte; i++)
        {
            result |= (int)player.GetLegacyQuestState(first + i) << (i * BitsPerState);
        }

        return (byte)result;
    }

    /// <summary>Shows the states of the old quests.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendLegacyQuestStatesAsync(this RemotePlayer player) => player.Connection.SendPacketAsync(LegacyListLength, data =>
    {
        const int KnownQuests = 7;
        var packet = new LegacyQuestStateListRef(data);
        for (var i = 0; i < KnownQuests; i++)
        {
            packet[i] = player.GetLegacyQuestState(i);
        }
    });

    /// <summary>Shows the new state of an old quest.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The task.</returns>
    public static ValueTask SendLegacyQuestStateAsync(this RemotePlayer player, QuestDefinition quest)
        => player.Connection.SendLegacySetQuestStateResponseAsync((byte)quest.Number, 0, player.GetLegacyQuestStateByte(quest.Number));

    /// <summary>Gets what has to be done for a quest, as far as the client has place for it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The conditions.</returns>
    /// <remarks>Unconfirmed: monsters come before items, and an action of the client isn't among them.</remarks>
    public static QuestLine[] GetConditions(this RemotePlayer player, QuestDefinition quest)
    {
        var state = player.GetQuestState(quest.Group) is { } known && known.ActiveQuest == quest ? known : null;
        var kills = quest.RequiredMonsterKills.Select(x => new QuestLine(
            (int)ConditionType.MonsterKills,
            (ushort)(x.Monster?.Number ?? 0),
            (uint)x.MinimumNumber,
            (uint)(state?.RequirementStates.FirstOrDefault(known => known.Requirement == x)?.KillCount ?? 0),
            []));
        var items = quest.RequiredItems.Select(x => new QuestLine(
            (int)ConditionType.Item,
            x.Item.GetQuestNumber(),
            (uint)x.MinimumNumber,
            (uint)(player.Inventory?.Items.Count(item => player.GameContext.QuestItemMatcher.IsMatch(x, item)) ?? 0),
            x.Item is null ? [] : player.Write(new TemporaryItem { Definition = x.Item, Durability = 1 })));
        return [.. kills.Concat(items).Take(QuestDefinitionValidation.MaximumWireConditions)];
    }

    /// <summary>Gets what somebody gets for a quest, as far as the client knows it and has place for it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="quest">The quest.</param>
    /// <returns>The rewards.</returns>
    public static QuestLine[] GetRewards(this RemotePlayer player, QuestDefinition quest)
        => [.. quest.Rewards.Where(x => x.RewardType.IsWireReward()).Take(QuestDefinitionValidation.MaximumWireRewards).Select(x => new QuestLine(
            (int)(x.RewardType switch
            {
                QuestRewardType.Experience => RewardType.Experience,
                QuestRewardType.Money => RewardType.Money,
                QuestRewardType.Item => RewardType.Item,
                _ => RewardType.GensContribution,
            }),
            x.ItemReward?.Definition.GetQuestNumber() ?? 0,
            (uint)x.Value,
            0,
            x.ItemReward?.Definition is null ? [] : player.Write(x.ItemReward)))];

    private static ushort GetQuestNumber(this DataModel.Configuration.Items.ItemDefinition? definition)
        => definition is null ? (ushort)0 : (ushort)((definition.Group << 9) | (ushort)definition.Number);

    private static byte[] Write(this RemotePlayer player, Item item)
    {
        var result = new byte[player.ItemSerializer.NeededSpace];
        return result[..player.ItemSerializer.SerializeItem(result, item)];
    }
}
