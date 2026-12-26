// <copyright file="CastleSiegeSwitchInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using CastleSiegeSwitchInfo = HNMO.GameLogic.Views.CastleSiege.CastleSiegeSwitchInfo;

/// <summary>Shows who stands on a switch of the crown.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeSwitchInfoPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeSwitchInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("28A5C92F-D3CF-42D6-B0D6-77C1CDB0913F")]
public class CastleSiegeSwitchInfoPlugIn(RemotePlayer player) : ICastleSiegeSwitchInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowSwitchInfoAsync(CastleSiegeSwitchInfo switchInfo)
        => player.Connection.SendCastleSiegeSwitchInfoAsync(
            switchInfo.ObjectId,
            switchInfo.IsOccupied,
            switchInfo.Side.ToPacketValue<CastleSiegeJoinSide>(),
            switchInfo.GuildName,
            switchInfo.CharacterName);
}
