// <copyright file="UpdatePartyListPlugIn.cs" company="HNMO">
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
/// Shows the members of the party.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdatePartyListPlugIn_Name), Description = nameof(PlugInResources.UpdatePartyListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BF880A4B-F4F6-41F0-ADFF-6EAB0E99D985")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class UpdatePartyListPlugIn(RemotePlayer player) : IUpdatePartyListPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdatePartyListAsync()
    {
        if (player.Party?.PartyList is not { } members)
        {
            return default;
        }

        return player.Connection.SendPacketAsync(PartyListRef.GetRequiredSize(members.Count), data =>
        {
            var packet = new PartyListRef(data) { Count = (byte)members.Count };
            for (var i = 0; i < members.Count; i++)
            {
                var entry = packet[i];
                entry.Name = members[i].Name;
                entry.Index = (byte)i;
                entry.MapId = (byte)(members[i].CurrentMap?.Definition.Number ?? 0);
                entry.PositionX = members[i].Position.X;
                entry.PositionY = members[i].Position.Y;
                entry.CurrentHealth = members[i].CurrentHealth;
                entry.MaximumHealth = members[i].MaximumHealth;
            }
        });
    }
}
