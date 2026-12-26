// <copyright file="QuestStateResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the state of a group of quests.
/// </summary>
/// <remarks>Unconfirmed: a group without an active quest isn't shown.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStateResponsePlugIn_Name), Description = nameof(PlugInResources.QuestStateResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BBE63528-67DC-4D5F-8C9D-D09AB488CC55")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class QuestStateResponsePlugIn(RemotePlayer player) : IQuestStateResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestStateAsync(CharacterQuestState? questState)
    {
        if (questState is null || questState.Group == QuestExtensions.LegacyGroup)
        {
            return player.SendLegacyQuestStatesAsync();
        }

        return questState.ActiveQuest is { } quest ? player.SendQuestStateAsync(quest) : default;
    }
}
