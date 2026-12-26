// <copyright file="QuestStateResponseExtendedPlugIn.cs" company="HNMO">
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
/// Shows extended clients the state of a group of quests.
/// </summary>
/// <remarks>Unconfirmed: a group without an active quest isn't shown.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStateResponseExtendedPlugIn_Name), Description = nameof(PlugInResources.QuestStateResponseExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5EA4F6F0-BF20-48AD-B491-11E707052E95")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class QuestStateResponseExtendedPlugIn(RemotePlayer player) : IQuestStateResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestStateAsync(CharacterQuestState? questState)
    {
        if (questState is null || questState.Group == QuestExtensions.LegacyGroup)
        {
            return player.SendLegacyQuestStatesAsync();
        }

        return questState.ActiveQuest is { } quest ? player.SendQuestStateExtendedAsync(quest) : default;
    }
}
