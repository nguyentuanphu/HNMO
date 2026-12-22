// <copyright file="DuelStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Duel;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IDuelStatusUpdatePlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelStatusUpdatePlugIn_Name), Description = nameof(PlugInResources.DuelStatusUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9C37DF93-7E1C-44BB-914D-DB8B3F96FEE0")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelStatusUpdatePlugIn : IDuelStatusUpdatePlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuelStatusUpdatePlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public DuelStatusUpdatePlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask UpdateStatusAsync(DuelRoom?[] duelRooms)
    {
        if (this._player.Connection is not { } connection)
        {
            return;
        }

        int WritePacket()
        {
            var length = DuelStatusRef.Length;
            var span = connection.Output.GetSpan(length)[..length];
            span.Clear();
            var packet = new DuelStatusRef(span);
            for (int i = 0; i < duelRooms.Length; i++)
            {
                var duelRoom = duelRooms[i];
                var duelStatus = packet[i];
                if (duelRoom is not null)
                {
                    duelStatus.Player1Name = duelRoom.Requester.Name;
                    duelStatus.Player2Name = duelRoom.Opponent.Name;
                    duelStatus.DuelRunning = duelRoom.State == DuelState.DuelStarted;
                    duelStatus.DuelOpen = duelRoom.IsOpen;
                }
            }

            return length;
        }

        await connection.SendAsync(WritePacket).ConfigureAwait(false);
    }
}