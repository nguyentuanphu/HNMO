// <copyright file="UpdateMiniGameStateViewViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that the state of a game changes.</summary>
/// <remarks>Unconfirmed: which value belongs to which state. The specification only has the values. States without a value of their own send nothing.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("FB4622A0-65CE-4D86-9A02-848A874F0AC1")]
public class UpdateMiniGameStateViewViewPlugIn(RemotePlayer player) : IUpdateMiniGameStateViewPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateStateAsync(MiniGameType type, MiniGameState state)
        => (type, state) switch
        {
            (MiniGameType.DevilSquare, MiniGameState.Closed) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DevilSquareClosed),
            (MiniGameType.DevilSquare, MiniGameState.Open) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DevilSquareOpened),
            (MiniGameType.DevilSquare, MiniGameState.Playing or MiniGameState.Ended) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DevilSquareRunning),
            (MiniGameType.BloodCastle, MiniGameState.Closed) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.BloodCastleClosed),
            (MiniGameType.BloodCastle, MiniGameState.Open) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.BloodCastleOpened),
            (MiniGameType.BloodCastle, MiniGameState.Ended) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.BloodCastleFinished),
            (MiniGameType.ChaosCastle, MiniGameState.Closed) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.ChaosCastleClosed),
            (MiniGameType.ChaosCastle, MiniGameState.Open) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.ChaosCastleOpened),
            (MiniGameType.ChaosCastle, MiniGameState.Ended) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.ChaosCastleFinished),
            (MiniGameType.Doppelganger, MiniGameState.Closed) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DoppelgangerEntranceClosing),
            (MiniGameType.Doppelganger, MiniGameState.Playing) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DoppelgangerStarting),
            (MiniGameType.Doppelganger, MiniGameState.Ended) => this.SendAsync(UpdateMiniGameState.MiniGameTypeState.DoppelgangerEnding),
            _ => default,
        };

    private ValueTask SendAsync(UpdateMiniGameState.MiniGameTypeState state) => player.Connection.SendUpdateMiniGameStateAsync(state);
}
