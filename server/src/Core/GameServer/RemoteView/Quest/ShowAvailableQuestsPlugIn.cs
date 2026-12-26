// <copyright file="ShowAvailableQuestsPlugIn.cs" company="HNMO">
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
/// Shows which quests the NPC offers. More than one packet can hold can't be shown.
/// </summary>
/// <remarks>Unconfirmed: the number is the one with which a quest is offered.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAvailableQuestsPlugIn_Name), Description = nameof(PlugInResources.ShowAvailableQuestsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("63C7B3E2-EF66-49BB-A9F8-EFBD2389588F")]
public class ShowAvailableQuestsPlugIn(RemotePlayer player) : IShowAvailableQuestsPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAvailableQuestsAsync()
    {
        if (player.OpenedNpc is not { } npc)
        {
            return default;
        }

        (short Group, short Number)[] quests = [.. player.GetAvailableQuestsOfOpenedNpc().Select(x => (x.Group, x.StartingNumber)).Distinct()];
        return player.Connection.SendPacketAsync(AvailableQuestsRef.GetRequiredSize(quests.Length), data =>
        {
            var packet = new AvailableQuestsRef(data) { QuestNpcNumber = (ushort)npc.Definition.Number, QuestCount = (ushort)quests.Length };
            for (var i = 0; i < quests.Length; i++)
            {
                var entry = packet[i];
                entry.Number = (ushort)quests[i].Number;
                entry.Group = (ushort)quests[i].Group;
            }
        });
    }
}
