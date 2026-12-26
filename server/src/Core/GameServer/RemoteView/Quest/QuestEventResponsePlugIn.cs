// <copyright file="QuestEventResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Quest;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows new characters the quests with which they begin.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestEventResponsePlugIn_Name), Description = nameof(PlugInResources.QuestEventResponsePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5EAE1634-9589-4DEB-AEBA-93D0AC8AC5DF")]
public class QuestEventResponsePlugIn(RemotePlayer player) : IQuestEventResponsePlugIn
{
    private static readonly (ushort Number, ushort Group)[] Quests = [(0, 1), (0, 1)];

    /// <inheritdoc />
    public ValueTask ShowActiveEventQuestsAsync()
    {
        if (player.Attributes is not { } attributes || attributes[Stats.Level] > 1 || player.SelectedCharacter?.CharacterClass is not { LevelRequirementByCreation: <= 0 })
        {
            return default;
        }

        return player.Connection.SendPacketAsync(QuestEventResponseRef.GetRequiredSize(Quests.Length), data =>
        {
            var packet = new QuestEventResponseRef(data);
            for (var i = 0; i < Quests.Length; i++)
            {
                var entry = packet[i];
                (entry.Number, entry.Group) = Quests[i];
            }
        });
    }
}
