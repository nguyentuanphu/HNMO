// <copyright file="QuestStartedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that a quest begins.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStartedPlugIn_Name), Description = nameof(PlugInResources.QuestStartedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2D813203-8266-4BB7-A267-E476AD11AC4B")]
public class QuestStartedPlugIn(RemotePlayer player) : IQuestStartedPlugIn
{
    /// <inheritdoc />
    public async ValueTask QuestStartedAsync(QuestDefinition quest)
    {
        if (quest.Group == QuestExtensions.LegacyGroup)
        {
            await player.SendLegacyQuestStateAsync(quest).ConfigureAwait(false);
            return;
        }

        await player.Connection.SendQuestStepInfoAsync((ushort)quest.Number, (ushort)quest.Group).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IQuestProgressPlugIn>(x => x.ShowQuestProgressAsync(quest, false)).ConfigureAwait(false);
    }
}
