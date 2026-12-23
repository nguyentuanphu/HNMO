// <copyright file="CastleSiegeJoinSidePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeJoinSide = HNMO.DataModel.Configuration.CastleSiegeJoinSide;

/// <summary>Shows on which side the player is.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("175ECFB8-476A-4371-A416-A1B1C5E19402")]
public class CastleSiegeJoinSidePlugIn(RemotePlayer player) : ICastleSiegeJoinSidePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowJoinSideAsync(CastleSiegeJoinSide side)
        => player.Connection.SendCastleSiegeJoinSideNotificationAsync(side.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeJoinSide>());
}
