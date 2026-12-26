// <copyright file="QuestCancelledPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that a quest was given up.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestCancelledPlugIn_Name), Description = nameof(PlugInResources.QuestCancelledPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("733C8E1A-A663-4804-96E3-1EA955438970")]
public class QuestCancelledPlugIn(RemotePlayer player) : IQuestCancelledPlugIn
{
    /// <inheritdoc />
    public ValueTask QuestCancelledAsync(QuestDefinition quest)
        => quest.Group == QuestExtensions.LegacyGroup
            ? player.SendLegacyQuestStatesAsync()
            : player.Connection.SendQuestCancelledAsync((ushort)quest.Number, (ushort)quest.Group);
}
