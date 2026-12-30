// <copyright file="PartyHealthViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Party;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Party;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the health of the members of a party, in tenths.
/// </summary>
/// <remarks>Unconfirmed: the mana isn't shown, because the packet has no place for it.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PartyHealthViewPlugIn_Name), Description = nameof(PlugInResources.PartyHealthViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CEE58BCB-FB8C-4AEB-9FC8-5D3A11FA7C03")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class PartyHealthViewPlugIn(RemotePlayer player) : IPartyHealthViewPlugIn
{
    private byte[] _shown = [];

    /// <inheritdoc />
    public bool IsHealthUpdateNeeded() => !this.GetHealth().SequenceEqual(this._shown);

    /// <inheritdoc />
    public ValueTask UpdatePartyHealthAsync()
    {
        var health = this.GetHealth();
        this._shown = health;
        return player.Connection.SendPacketAsync(PartyHealthUpdateRef.GetRequiredSize(health.Length), data =>
        {
            var packet = new PartyHealthUpdateRef(data) { Count = (byte)health.Length };
            for (var i = 0; i < health.Length; i++)
            {
                var entry = packet[i];
                entry.Index = (byte)i;
                entry.Value = health[i];
            }
        });
    }

    private static byte GetTenths(IPartyMember member)
        => member.MaximumHealth == 0 || member.CurrentHealth == 0
            ? (byte)0
            : (byte)Math.Clamp((double)member.CurrentHealth / member.MaximumHealth * 10, 1, 10);

    private byte[] GetHealth() => player.Party?.PartyList.Select(GetTenths).ToArray() ?? [];
}
