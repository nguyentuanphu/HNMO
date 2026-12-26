// <copyright file="CastleSiegeMachineInterfacePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeMachineType = HNMO.GameLogic.Views.CastleSiege.CastleSiegeMachineType;

/// <summary>Opens the dialog of a siege machine.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineInterfacePlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineInterfacePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("60F1C3AC-2A7A-44B1-8DE1-8CB030E1A38A")]
public class CastleSiegeMachineInterfacePlugIn(RemotePlayer player) : ICastleSiegeMachineInterfacePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMachineInterfaceAsync(bool success, CastleSiegeMachineType machineType, ushort machineId)
        => player.Connection.SendCastleSiegeMachineInterfaceAsync(success ? (byte)1 : (byte)0, machineType.ToPacketValue<Network.Packets.ServerToClient.CastleSiegeMachineType>(), machineId);
}
