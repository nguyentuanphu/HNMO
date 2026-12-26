// <copyright file="CastleSiegeStatusPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.CastleSiege;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how far the siege is.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeStatusPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeStatusPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("32D4E4C6-9CA0-4238-ADD8-14649E11A021")]
public class CastleSiegeStatusPlugIn(RemotePlayer player) : ICastleSiegeStatusPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowStatusAsync(CastleSiegeStatus? status)
    {
        if (status is null)
        {
            return player.Connection.SendPacketAsync(CastleSiegeStatusResponseRef.Length, data => _ = new CastleSiegeStatusResponseRef(data));
        }

        var (start, end, battle) = (ToClient(status.StateStart), ToClient(status.StateEnd), ToClient(status.BattleStart));
        return player.Connection.SendCastleSiegeStatusResponseAsync(
            1,
            status.State.ToPacketValue<CastleSiegeState>(),
            (ushort)start.Year,
            (byte)start.Month,
            (byte)start.Day,
            (byte)start.Hour,
            (byte)start.Minute,
            (ushort)end.Year,
            (byte)end.Month,
            (byte)end.Day,
            (byte)end.Hour,
            (byte)end.Minute,
            (ushort)battle.Year,
            (byte)battle.Month,
            (byte)battle.Day,
            (byte)battle.Hour,
            (byte)battle.Minute,
            status.OwnerGuildName,
            status.OwnerGuildMasterName,
            Math.Ceiling(status.RemainingTime.TotalSeconds).ToInteger());
    }

    /// <summary>The client can't show the largest date, which stands for no date.</summary>
    private static DateTime ToClient(DateTime date) => date == DateTime.MaxValue ? DateTime.MinValue : date;
}
