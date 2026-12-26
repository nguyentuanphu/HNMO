// <copyright file="UpdatePartyListPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Party;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Party;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows old clients the members of the party.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdatePartyListPlugIn075_Name), Description = nameof(PlugInResources.UpdatePartyListPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("125303BA-9614-45CE-A0C5-A82F1535367A")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class UpdatePartyListPlugIn075(RemotePlayer player) : IUpdatePartyListPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdatePartyListAsync()
    {
        if (player.Party?.PartyList is not { } members)
        {
            return default;
        }

        return player.Connection.SendPacketAsync(PartyList075Ref.GetRequiredSize(members.Count), data =>
        {
            var packet = new PartyList075Ref(data) { Count = (byte)members.Count };
            for (var i = 0; i < members.Count; i++)
            {
                var entry = packet[i];
                entry.Name = members[i].Name;
                entry.Index = (byte)i;
                entry.MapId = (byte)(members[i].CurrentMap?.Definition.Number ?? 0);
                entry.PositionX = members[i].Position.X;
                entry.PositionY = members[i].Position.Y;
            }
        });
    }
}
