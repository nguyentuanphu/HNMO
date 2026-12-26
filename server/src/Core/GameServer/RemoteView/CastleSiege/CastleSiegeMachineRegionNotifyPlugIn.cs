// <copyright file="CastleSiegeMachineRegionNotifyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;
using CastleSiegeMachineType = HNMO.GameLogic.Views.CastleSiege.CastleSiegeMachineType;

/// <summary>Warns of the shot of a siege machine.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineRegionNotifyPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineRegionNotifyPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9056C2A5-7506-47D7-B248-FAB73E5CAB02")]
public class CastleSiegeMachineRegionNotifyPlugIn(RemotePlayer player) : ICastleSiegeMachineRegionNotifyPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMachineRegionAsync(CastleSiegeMachineType machineType, Point target)
        => player.Connection.SendCastleSiegeMachineRegionNotifyAsync(machineType.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeMachineType>(), target.X, target.Y);
}
