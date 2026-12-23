// <copyright file="CastleSiegeNpcListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeNpcInfo = HNMO.GameLogic.Views.CastleSiege.CastleSiegeNpcInfo;

/// <summary>Shows the gates or the statues of the castle.</summary>
/// <remarks>Unconfirmed: the result is 1, and 0 for an empty list.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("FF326700-AB94-44BB-AF03-A3068C28004B")]
public class CastleSiegeNpcListPlugIn(RemotePlayer player) : ICastleSiegeNpcListPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowNpcListAsync(IReadOnlyList<CastleSiegeNpcInfo> npcs)
        => player.Connection.SendPacketAsync(CastleSiegeNpcListRef.GetRequiredSize(npcs.Count), data =>
        {
            var packet = new CastleSiegeNpcListRef(data) { Result = npcs.Count > 0 ? (byte)1 : (byte)0, NpcCount = (uint)npcs.Count };
            for (var i = 0; i < npcs.Count; i++)
            {
                var npc = npcs[i];
                var entry = packet[i];
                entry.NpcNumber = npc.Number;
                entry.NpcIndex = npc.InstanceId;
                entry.DefenseUpgradeLevel = npc.DefenseLevel;
                entry.RegenerationLevel = npc.RegenerationLevel;
                entry.MaxHp = npc.MaximumHealth.ToInteger();
                entry.CurrentHp = npc.CurrentHealth.ToInteger();
                entry.PositionX = npc.X;
                entry.PositionY = npc.Y;
                entry.IsAlive = npc.IsAlive;
            }
        });
}
