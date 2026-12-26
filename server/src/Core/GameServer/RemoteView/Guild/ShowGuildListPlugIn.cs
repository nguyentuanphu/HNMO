// <copyright file="ShowGuildListPlugIn.cs" company="HNMO">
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
/// Shows the members of the guild.
/// </summary>
/// <remarks>Missing: the points of the present war, so they stay 0.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildListPlugIn_Name), Description = nameof(PlugInResources.ShowGuildListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F72A9968-100B-481F-ABA1-1DD597FDAD47")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class ShowGuildListPlugIn(RemotePlayer player) : IShowGuildListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildListAsync(IReadOnlyCollection<GuildListEntry> players, Interfaces.Guild guild)
    {
        var members = players.ToArray();
        return player.Connection.SendPacketAsync(GuildListRef.GetRequiredSize(members.Length), data =>
        {
            var packet = new GuildListRef(data)
            {
                IsInGuild = true,
                GuildMemberCount = (byte)members.Length,
                TotalScore = (uint)guild.Score,
                RivalGuildName = guild.Hostility?.Name ?? string.Empty,
            };
            for (var i = 0; i < members.Length; i++)
            {
                var entry = packet[i];
                entry.Name = members[i].PlayerName ?? string.Empty;
                entry.ServerId = members[i].ServerId;
                entry.ServerId2 = members[i].GetSecondServerId();
                entry.Role = members[i].PlayerPosition.ToMemberRole();
            }
        });
    }
}
