// <copyright file="LegacyQuestStateDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the window of an NPC with old quests.
/// </summary>
/// <remarks>Unconfirmed: which quest it shows, and that the kills are only shown for an active one.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.LegacyQuestStateDialogPlugIn_Name), Description = nameof(PlugInResources.LegacyQuestStateDialogPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F43DA7A9-1ACC-4FBB-9E15-8BE977F4CAF9")]
public class LegacyQuestStateDialogPlugIn(RemotePlayer player) : ILegacyQuestStateDialogPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowAsync()
    {
        var state = player.GetQuestState(QuestExtensions.LegacyGroup);
        var quest = state?.ActiveQuest
            ?? player.GetAvailableQuestsOfOpenedNpc().Where(x => x.Group == QuestExtensions.LegacyGroup).MinBy(x => x.Number)
            ?? state?.LastFinishedQuest;
        var number = quest?.Number ?? 0;
        await player.Connection.SendLegacyQuestStateDialogAsync((byte)number, player.GetLegacyQuestStateByte(number)).ConfigureAwait(false);
        if (quest is null || quest != state?.ActiveQuest || quest.RequiredMonsterKills.Count == 0)
        {
            return;
        }

        var kills = player.GetConditions(quest).Where(x => x.Type == (int)ConditionType.MonsterKills).ToArray();
        await player.Connection.SendPacketAsync(LegacyQuestMonsterKillInfoRef.Length, data =>
        {
            var packet = new LegacyQuestMonsterKillInfoRef(data) { QuestIndex = (byte)number };
            for (var i = 0; i < kills.Length; i++)
            {
                var entry = packet[i];
                entry.MonsterNumber = kills[i].Id;
                entry.KillCount = kills[i].CurrentCount;
            }
        }).ConfigureAwait(false);
    }
}
