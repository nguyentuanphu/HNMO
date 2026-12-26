// <copyright file="CastleSiegeMiniMapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the small map of the siege.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMiniMapPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMiniMapPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CDD72871-1133-4546-9E53-6E1BB00D4441")]
public class CastleSiegeMiniMapPlugIn(RemotePlayer player) : ICastleSiegeMiniMapPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPlayerPositionsAsync(IReadOnlyList<CastleSiegeMiniMapPlayerInfo> players)
        => player.Connection.SendPacketAsync(CastleSiegeMiniMapPlayerPositionsRef.GetRequiredSize(players.Count), data =>
        {
            var packet = new CastleSiegeMiniMapPlayerPositionsRef(data) { PlayerCount = (uint)players.Count };
            for (var i = 0; i < players.Count; i++)
            {
                var entry = packet[i];
                entry.PositionX = players[i].X;
                entry.PositionY = players[i].Y;
            }
        });

    /// <inheritdoc />
    public ValueTask ShowNpcPositionsAsync(IReadOnlyList<CastleSiegeMiniMapNpcInfo> npcs)
    {
        var count = Math.Min(npcs.Count, byte.MaxValue);
        return player.Connection.SendPacketAsync(CastleSiegeMiniMapNpcPositionsRef.GetRequiredSize(count), data =>
        {
            var packet = new CastleSiegeMiniMapNpcPositionsRef(data) { NpcCount = (byte)count };
            for (var i = 0; i < count; i++)
            {
                var entry = packet[i];
                entry.NpcType = npcs[i].IsGate ? CastleSiegeMiniMapNpcType.Gate : CastleSiegeMiniMapNpcType.GuardianStatue;
                entry.PositionX = npcs[i].X;
                entry.PositionY = npcs[i].Y;
            }
        });
    }
}
