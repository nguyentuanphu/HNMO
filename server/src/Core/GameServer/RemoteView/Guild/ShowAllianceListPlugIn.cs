// <copyright file="ShowAllianceListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the guilds of an alliance.
/// </summary>
/// <remarks>Unconfirmed: it always counts as a success.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAllianceListPlugIn_Name), Description = nameof(PlugInResources.ShowAllianceListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A8B9C0D1-E2F3-4A4B-5C6D-7E8F9A0B1C2D")]
public class ShowAllianceListPlugIn(RemotePlayer player) : IShowAllianceListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowListAsync(IEnumerable<AllianceGuildEntry> guilds)
    {
        var entries = guilds.ToArray();
        return player.Connection.SendPacketAsync(AllianceListRef.GetRequiredSize(entries.Length), data =>
        {
            var packet = new AllianceListRef(data) { GuildCount = (byte)entries.Length, Success = true };
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = packet[i];
                entry.MemberCount = (byte)entries[i].MemberCount;
                entry.GuildName = entries[i].GuildName;
                entries[i].Logo.Span.CopyLogoTo(entry.Logo);
            }
        });
    }
}
