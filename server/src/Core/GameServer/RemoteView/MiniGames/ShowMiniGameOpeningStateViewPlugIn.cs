// <copyright file="ShowMiniGameOpeningStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows when a mini game opens.</summary>
/// <remarks>Unconfirmed: only the Chaos Castle uses two bytes for the minutes; they are rounded up, so that 0 means open; an unknown time is the greatest one; games which the packet doesn't know send nothing.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("B4D89EFA-0593-4CC7-B720-CD1FC2C0513A")]
public class ShowMiniGameOpeningStateViewPlugIn(RemotePlayer player) : IShowMiniGameOpeningStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowOpeningStateAsync(MiniGameType miniGameType, TimeSpan? timeUntilOpening, int playerCount)
    {
        if (!Enum.TryParse<HNMO.Network.Packets.MiniGameType>(miniGameType.ToString(), out var type))
        {
            return default;
        }

        var minutes = timeUntilOpening is { } time ? Math.Ceiling(time.TotalMinutes) : double.MaxValue;
        var users = (byte)Math.Clamp(playerCount, byte.MinValue, byte.MaxValue);
        if (miniGameType != MiniGameType.ChaosCastle)
        {
            return player.Connection.SendMiniGameOpeningStateAsync(type, (byte)Math.Clamp(minutes, byte.MinValue, byte.MaxValue), users, 0);
        }

        var both = (ushort)Math.Clamp(minutes, ushort.MinValue, ushort.MaxValue);
        return player.Connection.SendMiniGameOpeningStateAsync(type, (byte)(both >> 8), users, (byte)both);
    }
}
