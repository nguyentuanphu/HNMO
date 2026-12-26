// <copyright file="CastleSiegeCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows a command of the leader on the map.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeCommandPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("82E94F3B-3957-49D4-A785-82F0549EFC04")]
public class CastleSiegeCommandPlugIn(RemotePlayer player) : ICastleSiegeCommandPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowGuildCommandAsync(byte team, byte positionX, byte positionY, CastleSiegeCommandType command)
        => player.Connection.SendCastleSiegeGuildCommandAsync(team, positionX, positionY, command.ToPacketValue<CastleSiegeGuildCommandType>());
}
