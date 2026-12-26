// <copyright file="CastleSiegeLifeStoneStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how far a life stone is built.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeLifeStoneStatePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeLifeStoneStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E21D4021-6F9A-4D89-8CA1-32DF76F9C799")]
public class CastleSiegeLifeStoneStatePlugIn(RemotePlayer player) : ICastleSiegeLifeStoneStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLifeStoneBuildTimeAsync(ushort npcId, byte buildTime)
        => player.Connection.SendCastleSiegeLifeStoneBuildTimeAsync(npcId, buildTime);
}
