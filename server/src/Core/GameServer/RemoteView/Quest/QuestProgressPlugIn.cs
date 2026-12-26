// <copyright file="QuestProgressPlugIn.cs" company="HNMO">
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
/// Shows how far a quest is.
/// </summary>
/// <remarks>Unconfirmed: it makes no difference whether the client asked for it.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestProgressPlugIn_Name), Description = nameof(PlugInResources.QuestProgressPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5D2B7F90-FEFA-4889-B339-D64512471613")]
public class QuestProgressPlugIn(RemotePlayer player) : IQuestProgressPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestProgressAsync(QuestDefinition quest, bool wasProgressionRequested) => player.SendQuestProgressAsync(quest);
}
