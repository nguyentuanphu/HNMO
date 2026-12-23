// <copyright file="PlayerConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using HNMO.GameLogic;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using Microsoft.Extensions.Logging;

/// <summary>Joins a player with the connection of its client: when one of both ends, the other one ends too.</summary>
/// <remarks>
/// A client which doesn't answer is asked once, after half of the idle time of its connection. If it sends nothing at all until the
/// whole time is over, the connection closes, everything which waits for the client ends, and the player leaves the game.
/// Unconfirmed: any packet counts as an answer, as the connection does it. <see cref="Player.LastSignOfLife"/> only changes with the
/// two reports of the client, and the specification names nothing which reads it, so it closes nothing.
/// </remarks>
public sealed class PlayerConnection : IAsyncDisposable
{
    private readonly Player _player;
    private readonly Connection _connection;

    /// <summary>Initializes a new instance of the <see cref="PlayerConnection"/> class. Create it before the connection begins to receive.</summary>
    /// <param name="player">The player.</param>
    /// <param name="connection">The connection of its client.</param>
    public PlayerConnection(Player player, Connection connection)
    {
        this._player = player;
        this._connection = connection;
        connection.IdleProbeRequested += this.AskClient;
        connection.Disconnected += player.DisconnectAsync;
        player.PlayerDisconnected += this.CloseAsync;
    }

    /// <summary>Closes the connection, and waits until the player has left.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisposeAsync()
    {
        await this._connection.DisconnectAsync().ConfigureAwait(false);
        await this._player.DisconnectAsync().ConfigureAwait(false);
        this._connection.IdleProbeRequested -= this.AskClient;
        this._connection.Disconnected -= this._player.DisconnectAsync;
        this._player.PlayerDisconnected -= this.CloseAsync;
        this._connection.Dispose();
    }

    private async ValueTask CloseAsync(Player player) => await this._connection.DisconnectAsync().ConfigureAwait(false);

    private void AskClient() => _ = this.AskClientAsync();

    private async Task AskClientAsync()
    {
        try
        {
            await this._connection.SendPingRequestAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._player.Logger.LogWarning(exception, "The client of {Player} couldn't be asked whether it's still there.", this._player.Name);
        }
    }
}
