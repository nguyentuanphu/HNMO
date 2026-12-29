// <copyright file="LegacyQuestRewardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.MessageHandler.Quests;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// The default implementation of the <see cref="ILegacyQuestRewardPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LegacyQuestRewardPlugIn_Name), Description = nameof(PlugInResources.LegacyQuestRewardPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("53BEDA2A-9FE6-406D-AE6D-8E4DDDA3D73D")]
public class LegacyQuestRewardPlugIn : ILegacyQuestRewardPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="LegacyQuestRewardPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public LegacyQuestRewardPlugIn(RemotePlayer player)
    {
        this._player = player;
    }

    /// <inheritdoc />
    public async ValueTask ShowAsync(Player receiver, QuestRewardType reward, int value, AttributeDefinition? attributeReward)
    {
        var receiverId = receiver.GetId(this._player);
        switch (reward)
        {
            case QuestRewardType.LevelUpPoints:
                await this._player.Connection.SendLegacyQuestRewardAsync(receiverId, LegacyQuestReward.QuestRewardType.LevelUpPoints, (byte)value).ConfigureAwait(false);
                break;
            case QuestRewardType.CharacterEvolutionFirstToSecond:
                await this._player.Connection.SendLegacyQuestRewardAsync(receiverId, LegacyQuestReward.QuestRewardType.CharacterEvolutionFirstToSecond, (byte)(this._player.SelectedCharacter!.CharacterClass!.Number << 3)).ConfigureAwait(false);
                break;
            case QuestRewardType.CharacterEvolutionSecondToThird:
                await this._player.Connection.SendLegacyQuestRewardAsync(receiverId, LegacyQuestReward.QuestRewardType.CharacterEvolutionSecondToThird, (byte)(this._player.SelectedCharacter!.CharacterClass!.Number << 3)).ConfigureAwait(false);
                break;
            case QuestRewardType.Attribute:
                if (attributeReward == Stats.IsSkillComboAvailable)
                {
                    await this._player.Connection.SendLegacyQuestRewardAsync(receiverId, LegacyQuestReward.QuestRewardType.ComboSkill, 0).ConfigureAwait(false);
                }

                if (attributeReward == Stats.PointsPerLevelUp)
                {
                    var questLevel = this._player.GetQuestState(QuestConstants.LegacyQuestGroup)?.ActiveQuest?.MinimumCharacterLevel ?? 220;
                    var points = Math.Max(0, this._player.Level - questLevel) * value;
                    await this._player.Connection.SendLegacyQuestRewardAsync(receiverId, LegacyQuestReward.QuestRewardType.LevelUpPointsPerLevelIncrease, (byte)points).ConfigureAwait(false);
                }

                break;
            default:
                this._player.Logger.LogDebug("Unknown quest reward: {0}", reward);
                break;
        }
    }
}