// <copyright file="DuelStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows in which of the four rooms somebody fights.
/// </summary>
/// <remarks>Unconfirmed: a room is open while somebody fights in it and fewer than ten watch.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelStatusUpdatePlugIn_Name), Description = nameof(PlugInResources.DuelStatusUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9C37DF93-7E1C-44BB-914D-DB8B3F96FEE0")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelStatusUpdatePlugIn(RemotePlayer player) : IDuelStatusUpdatePlugIn
{
    private const int RoomCount = 4;

    /// <inheritdoc />
    public ValueTask UpdateStatusAsync(DuelRoom?[] duelRooms) => player.Connection.SendPacketAsync(DuelStatusRef.Length, data =>
    {
        var packet = new DuelStatusRef(data);
        for (var i = 0; i < Math.Min(duelRooms.Length, RoomCount); i++)
        {
            if (duelRooms[i] is { } room)
            {
                var entry = packet[i];
                entry.Player1Name = room.Requester.Name;
                entry.Player2Name = room.Opponent.Name;
                entry.DuelRunning = room.State == DuelState.DuelStarted;
                entry.DuelOpen = entry.DuelRunning && room.Spectators.Count < 10;
            }
        }
    });
}
