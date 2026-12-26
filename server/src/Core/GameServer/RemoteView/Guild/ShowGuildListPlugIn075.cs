// <copyright file="ShowGuildListPlugIn075.cs" company="HNMO">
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
/// Shows old clients the members of the guild.
/// </summary>
/// <remarks>Missing: the points of the present war, so they stay 0.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowGuildListPlugIn075_Name), Description = nameof(PlugInResources.ShowGuildListPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("1A7148DF-6E1B-47C7-9148-426F5E35F421")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class ShowGuildListPlugIn075(RemotePlayer player) : IShowGuildListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildListAsync(IReadOnlyCollection<GuildListEntry> players, Interfaces.Guild guild)
    {
        var members = players.ToArray();
        return player.Connection.SendPacketAsync(GuildList075Ref.GetRequiredSize(members.Length), data =>
        {
            var packet = new GuildList075Ref(data)
            {
                IsInGuild = true,
                GuildMemberCount = (byte)members.Length,
                TotalScore = (uint)guild.Score,
            };
            for (var i = 0; i < members.Length; i++)
            {
                var entry = packet[i];
                entry.Name = members[i].PlayerName ?? string.Empty;
                entry.ServerId = members[i].ServerId;
                entry.ServerId2 = members[i].GetSecondServerId();
            }
        });
    }
}
