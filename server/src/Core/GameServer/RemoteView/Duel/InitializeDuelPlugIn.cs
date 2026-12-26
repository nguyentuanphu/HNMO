// <copyright file="InitializeDuelPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows who fights in the room into which the player comes.
/// </summary>
/// <remarks>Missing: the number of the effect which the client also gets here, so it isn't sent. Unconfirmed: the order of the packets.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.InitializeDuelPlugIn_Name), Description = nameof(PlugInResources.InitializeDuelPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("41ECFA38-3EAE-4408-B7AC-82F26D8DCCD7")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class InitializeDuelPlugIn(RemotePlayer player) : IInitializeDuelPlugIn
{
    /// <inheritdoc />
    public async ValueTask InitializeDuelAsync(DuelRoom duelRoom)
    {
        await player.Connection.SendDuelInitAsync(
            0,
            (byte)duelRoom.Index,
            duelRoom.Requester.Name,
            duelRoom.Opponent.Name,
            duelRoom.Requester.GetId(player),
            duelRoom.Opponent.GetId(player)).ConfigureAwait(false);
        await player.Connection.SendDuelHealthBarInitAsync().ConfigureAwait(false);
    }
}
