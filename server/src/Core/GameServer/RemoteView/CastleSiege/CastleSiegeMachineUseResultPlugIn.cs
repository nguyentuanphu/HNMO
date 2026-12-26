// <copyright file="CastleSiegeMachineUseResultPlugIn.cs" company="HNMO">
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

/// <summary>Shows whether a siege machine has fired.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineUseResultPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineUseResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7BC6B9B3-C5C3-4627-A5F9-836589126E54")]
public class CastleSiegeMachineUseResultPlugIn(RemotePlayer player) : ICastleSiegeMachineUseResultPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMachineUseResultAsync(bool success, ushort machineId, CastleSiegeMachineType machineType, Point target)
        => player.Connection.SendCastleSiegeMachineUseResultAsync(success ? (byte)1 : (byte)0, machineId, machineType.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeMachineType>(), target.X, target.Y);
}
