// <copyright file="LegacyQuestRewardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using GameReward = HNMO.DataModel.Configuration.Quests.QuestRewardType;
using ShownReward = HNMO.Network.Packets.ServerToClient.LegacyQuestReward.QuestRewardType;

/// <summary>
/// Shows what somebody got for an old quest.
/// </summary>
/// <remarks>Unconfirmed: which attributes belong to which reward. The client doesn't get others.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.LegacyQuestRewardPlugIn_Name), Description = nameof(PlugInResources.LegacyQuestRewardPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("53BEDA2A-9FE6-406D-AE6D-8E4DDDA3D73D")]
public class LegacyQuestRewardPlugIn(RemotePlayer player) : ILegacyQuestRewardPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAsync(Player receiver, GameReward rewardType, int value, AttributeDefinition? attributeReward)
        => GetReward(rewardType, attributeReward) is { } reward
            ? player.Connection.SendLegacyQuestRewardAsync(receiver.GetId(player), reward, (byte)value)
            : default;

    private static ShownReward? GetReward(GameReward reward, AttributeDefinition? attribute) => reward switch
    {
        GameReward.LevelUpPoints => ShownReward.LevelUpPoints,
        GameReward.CharacterEvolutionFirstToSecond => ShownReward.CharacterEvolutionFirstToSecond,
        GameReward.CharacterEvolutionSecondToThird => ShownReward.CharacterEvolutionSecondToThird,
        GameReward.Attribute when attribute == Stats.IsSkillComboAvailable => ShownReward.ComboSkill,
        GameReward.Attribute when attribute == Stats.PointsPerLevelUp || attribute == Stats.GainHeroStatusQuestCompleted => ShownReward.LevelUpPointsPerLevelIncrease,
        _ => null,
    };
}
