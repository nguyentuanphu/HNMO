// <copyright file="NetworkObservationHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Collections.Concurrent;
using System.Net;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Analyzer.Archive;
using Microsoft.Extensions.Logging;

/// <summary>Knows the connections of a game server, and writes their packets into the archive from the login on.</summary>
/// <param name="serverId">The identifier of the server.</param>
/// <param name="archive">The archive, if there is one.</param>
/// <param name="logger">The logger.</param>
public sealed class NetworkObservationHandler(int serverId, IPacketArchive? archive, ILogger logger) : IConnectionSource
{
    private readonly ConcurrentDictionary<Guid, WatchedConnection> _connections = new();
    private readonly ConcurrentDictionary<Task, bool> _endings = new();

    /// <summary>Ends the sessions in the archive which this server left open when it crashed.</summary>
    public void EndInterruptedSessions()
    {
        try
        {
            archive?.EndInterruptedSessions(serverId);
        }
#pragma warning disable CA1031 // The archive must not stop anything else.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "The interrupted sessions of server {Id} couldn't be ended.", serverId);
        }
    }

    /// <summary>Follows a player until the connection ends.</summary>
    /// <param name="player">The player.</param>
    public void Watch(RemotePlayer player)
    {
        if (player.Connection is not { } connection)
        {
            return;
        }

        var watched = new WatchedConnection(player, connection, serverId);
        this._connections[connection.Id] = watched;
        player.PlayerState.StateChanged += (_, _) => this.OnStateChanged(watched);
        player.ClientVersionChanged += (_, _) => watched.WriteVersion();
        connection.Disconnected += () => this.OnDisconnectedAsync(watched);
        if (!connection.Connected)
        {
            this.Forget(watched);
        }
    }

    /// <inheritdoc />
    public IEnumerable<ICapturedConnectionInfo> GetConnections() => this._connections.Values;

    /// <inheritdoc />
    public bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (!this._connections.TryGetValue(connectionId, out var watched) || !watched.IsConnected)
        {
            return false;
        }

        watched.Connection.AddCaptureSink(sink);
        return true;
    }

    /// <inheritdoc />
    public void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (this._connections.TryGetValue(connectionId, out var watched))
        {
            watched.Connection.RemoveCaptureSink(sink);
        }
    }

    /// <summary>Waits until the sessions which have ended are written.</summary>
    /// <returns>A task.</returns>
    public Task CompleteAsync() => Task.WhenAll(this._endings.Keys);

    private void OnStateChanged(WatchedConnection watched)
    {
        var state = watched.Player.PlayerState.CurrentState;
        if (state == PlayerState.Authenticated && archive is { IsEnabled: true })
        {
            watched.StartSession(archive);
        }
        else if (state == PlayerState.EnteredWorld)
        {
            watched.WriteCharacter();
        }
    }

    private ValueTask OnDisconnectedAsync(WatchedConnection watched)
    {
        this.Forget(watched);
        return default;
    }

    private void Forget(WatchedConnection watched)
    {
        this._connections.TryRemove(watched.Id, out _);
        if (watched.EndSession() is not { } writer)
        {
            return;
        }

        // The connection doesn't wait for the disk, but the end of the server does.
        var ending = Task.Run(async () =>
        {
            try
            {
                await writer.CompleteAsync().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The archive must not stop anything else.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogError(exception, "The archive of a connection to server {Id} couldn't be finished.", serverId);
            }
        });
        this._endings[ending] = true;
        _ = ending.ContinueWith(x => this._endings.TryRemove(x, out _), TaskScheduler.Default);
    }

    private sealed class WatchedConnection(RemotePlayer player, IConnection connection, int serverId) : ICapturedConnectionInfo
    {
        private readonly System.Threading.Lock _lock = new();
        private ArchivedSessionWriter? _writer;
        private bool _hasEnded;

        public Guid Id => connection.Id;

        public EndPoint? RemoteEndPoint => connection.EndPoint;

        public string? AccountName => player.Account?.LoginName;

        public string? CharacterName => player.SelectedCharacter?.Name;

        public int ServerId => serverId;

        public (byte Season, byte Episode)? ClientVersion => (player.ClientVersion.Season, player.ClientVersion.Episode);

        public bool IsConnected => connection.Connected;

        public RemotePlayer Player => player;

        public IConnection Connection => connection;

        public void StartSession(IPacketArchive target)
        {
            lock (this._lock)
            {
                if (this._hasEnded || this._writer is not null)
                {
                    return;
                }

                this._writer = target.BeginSession(this.AccountName ?? string.Empty, serverId, this.RemoteEndPoint);
                if (this._writer is { } writer)
                {
                    connection.AddCaptureSink(writer);
                }
            }

            this.WriteVersion();
        }

        public void WriteVersion() => this._writer?.SetClientVersion(player.ClientVersion.Season, player.ClientVersion.Episode);

        public void WriteCharacter()
        {
            if (this.CharacterName is { } name)
            {
                this._writer?.AddCharacterName(name);
            }
        }

        public ArchivedSessionWriter? EndSession()
        {
            lock (this._lock)
            {
                if (this._hasEnded)
                {
                    return null;
                }

                this._hasEnded = true;
                if (this._writer is { } writer)
                {
                    connection.RemoveCaptureSink(writer);
                }

                return this._writer;
            }
        }
    }
}
