// <copyright file="CurrentlyActiveQuestsPlugIn.cs" company="HNMO">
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
/// Shows which quests are active.
/// </summary>
/// <remarks>Unconfirmed: quests of the old group are in the list too.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CurrentlyActiveQuestsPlugIn_Name), Description = nameof(PlugInResources.CurrentlyActiveQuestsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9851157D-97CA-42F3-840C-8448D02B49A4")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class CurrentlyActiveQuestsPlugIn(RemotePlayer player) : ICurrentlyActiveQuestsPlugIn
{
    private const int MaximumQuests = 62;

    /// <inheritdoc />
    public ValueTask ShowActiveQuestsAsync()
    {
        QuestDefinition[] quests = [.. (player.SelectedCharacter?.QuestStates ?? []).Select(x => x.ActiveQuest).OfType<QuestDefinition>().Take(MaximumQuests)];
        return player.Connection.SendPacketAsync(QuestStateListRef.GetRequiredSize(quests.Length), data =>
        {
            var packet = new QuestStateListRef(data) { QuestCount = (byte)quests.Length };
            for (var i = 0; i < quests.Length; i++)
            {
                var entry = packet[i];
                entry.Number = (ushort)quests[i].Number;
                entry.Group = (ushort)quests[i].Group;
            }
        });
    }
}
