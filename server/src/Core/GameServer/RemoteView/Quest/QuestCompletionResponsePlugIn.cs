// <copyright file="QuestCompletionResponsePlugIn.cs" company="HNMO">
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
/// Shows that a quest is complete.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestCompletionResponsePlugIn_Name), Description = nameof(PlugInResources.QuestCompletionResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4BCA9C67-A695-4244-9F5A-3B7CAC049DB4")]
public class QuestCompletionResponsePlugIn(RemotePlayer player) : IQuestCompletionResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask QuestCompletedAsync(QuestDefinition quest)
        => quest.Group == QuestExtensions.LegacyGroup
            ? player.SendLegacyQuestStateAsync(quest)
            : player.Connection.SendQuestCompletionResponseAsync((ushort)quest.Number, (ushort)quest.Group, true);
}
