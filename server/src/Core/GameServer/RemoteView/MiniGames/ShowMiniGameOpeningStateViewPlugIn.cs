// <copyright file="ShowMiniGameOpeningStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows when a mini game opens.</summary>
/// <remarks>Only the Chaos Castle uses two bytes for the minutes. The other games get the low one of them.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMiniGameOpeningStateViewPlugIn_Name), Description = nameof(PlugInResources.ShowMiniGameOpeningStateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B4D89EFA-0593-4CC7-B720-CD1FC2C0513A")]
public class ShowMiniGameOpeningStateViewPlugIn(RemotePlayer player) : IShowMiniGameOpeningStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowOpeningStateAsync(MiniGameType miniGameType, TimeSpan? timeUntilOpening, int playerCount)
    {
        if (!Enum.TryParse<HNMO.Network.Packets.MiniGameType>(miniGameType.ToString(), out var type))
        {
            throw new ArgumentOutOfRangeException(nameof(miniGameType), miniGameType, "This game has no opening state.");
        }

        var minutes = timeUntilOpening is { } time ? GetMinutes(time) : ushort.MaxValue;
        var users = (byte)Math.Clamp(playerCount, byte.MinValue, byte.MaxValue);
        return miniGameType == MiniGameType.ChaosCastle
            ? player.Connection.SendMiniGameOpeningStateAsync(type, (byte)(minutes >> 8), users, (byte)minutes)
            : player.Connection.SendMiniGameOpeningStateAsync(type, (byte)minutes, users, 0);
    }

    /// <summary>Gets the nearest number of minutes, and one more if there are seconds.</summary>
    private static ushort GetMinutes(TimeSpan time)
        => (ushort)Math.Clamp(Math.Round(time.TotalMinutes, MidpointRounding.ToEven) + (time.Seconds == 0 ? 0 : 1), ushort.MinValue, ushort.MaxValue);
}
