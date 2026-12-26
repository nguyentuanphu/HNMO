// <copyright file="CastleSiegeGuildListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the guilds which take part in the siege.</summary>
/// <remarks>Unconfirmed: the mark for taking part is set for the guild which leads an alliance.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeGuildListPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeGuildListPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7AA5CCA9-F6DE-4A5A-93A0-5049C653809D")]
public class CastleSiegeGuildListPlugIn(RemotePlayer player) : ICastleSiegeGuildListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildListAsync(byte result, IReadOnlyCollection<CastleSiegeGuildParticipant> guilds)
        => player.Connection.SendPacketAsync(CastleSiegeGuildListRef.GetRequiredSize(guilds.Count), data =>
        {
            var packet = new CastleSiegeGuildListRef(data) { Result = result, GuildCount = (uint)guilds.Count };
            var i = 0;
            foreach (var guild in guilds)
            {
                var entry = packet[i++];
                entry.Side = guild.Side.ToPacketValue<CastleSiegeJoinSide>();
                entry.IsInvolved = guild.IsAllianceMaster;
                entry.GuildName = guild.GuildName;
                entry.Score = guild.Score.ToInteger();
            }
        });
}
