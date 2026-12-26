// <copyright file="QuestProgressExtendedPlugIn.cs" company="HNMO">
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
/// Shows extended clients how far a quest is.
/// </summary>
/// <remarks>Unconfirmed: it makes no difference whether the client asked for it.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestProgressExtendedPlugIn_Name), Description = nameof(PlugInResources.QuestProgressExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("30446944-29C6-48EE-A62E-3B724E7E444D")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class QuestProgressExtendedPlugIn(RemotePlayer player) : IQuestProgressPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowQuestProgressAsync(QuestDefinition quest, bool wasProgressionRequested) => player.SendQuestProgressExtendedAsync(quest);
}
