// <copyright file="GameServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The game servers of this program. They are made with the start of the program, but start later.</summary>
/// <param name="servers">All servers of the program.</param>
/// <param name="gameServers">The game servers by their number.</param>
/// <param name="persistenceContextProvider">Gives the settings.</param>
/// <param name="factory">Makes a server.</param>
/// <param name="hostSettings">What the host decides.</param>
/// <param name="logger">The logger.</param>
/// <param name="timeProvider">The clock; by default the one of the system.</param>
/// <param name="onReload">Reads what else depends on the stored configuration again.</param>
public sealed class GameServerContainer(
    ServerList servers,
    ConcurrentDictionary<int, IGameServer> gameServers,
    IPersistenceContextProvider persistenceContextProvider,
    IGameServerFactory factory,
    IServerHostSettings hostSettings,
    ILogger<GameServerContainer> logger,
    TimeProvider? timeProvider = null,
    Func<CancellationToken, Task>? onReload = null)
    : ServerContainerBase(logger), IGameServerInstanceManager
{
    /// <summary>The time in which all servers have to be ready.</summary>
    public static readonly TimeSpan ReadinessTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(100);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private IContext? _context;

    /// <summary>Gets the configuration with which the game servers run; <c>null</c> before they are made.</summary>
    public GameConfiguration? GameConfiguration { get; private set; }

    /// <inheritdoc />
    public async ValueTask RestartAllAsync(bool onDatabaseInit) => await this.RestartAllAsync(onDatabaseInit, CancellationToken.None).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask InitializeGameServerAsync(byte serverId)
    {
        await this.RemoveGameServerAsync(serverId).ConfigureAwait(false);
        var definitions = await this.GetDefinitionsAsync(CancellationToken.None).ConfigureAwait(false);
        if (definitions.FirstOrDefault(x => x.ServerID == serverId) is { } definition)
        {
            this.AddServer(definition);
        }
    }

    /// <inheritdoc />
    public async ValueTask RemoveGameServerAsync(byte serverId)
    {
        if (gameServers.TryGetValue(serverId, out var server))
        {
            await this.EndServerAsync(server).ConfigureAwait(false);
        }
    }

    /// <summary>Starts all game servers, if this realm should run them. If one isn't ready in time, all end again.</summary>
    /// <param name="cancellationToken">Ends the start.</param>
    /// <returns>The task.</returns>
    /// <exception cref="GameServerRestartException">A server wasn't ready in time.</exception>
    public override async Task StartServersAsync(CancellationToken cancellationToken)
    {
        if (!hostSettings.ShouldStartGameServers)
        {
            this.Logger.LogInformation("The game servers of this realm don't run.");
            return;
        }

        IGameServer[] all = [.. gameServers.OrderBy(x => x.Key).Select(x => x.Value)];
        IGameServer[] started = [.. all.Where(x => x.ServerState != ServerState.Started)];
        var starts = started.Select(this.StartServerAsync).ToList();
        var begin = this._time.GetTimestamp();
        while (this._time.GetElapsedTime(begin) < ReadinessTimeout
            && started.Where((x, i) => x.ServerState != ServerState.Started && !HasGivenUp(x, starts[i])).Any())
        {
            await Task.Delay(CheckInterval, this._time, cancellationToken).ConfigureAwait(false);
        }

        IGameServer[] failed = [.. all.Where(x => x.ServerState != ServerState.Started)];
        if (failed.Length > 0)
        {
            await Task.WhenAll(started.Select(this.ShutdownInTimeAsync)).ConfigureAwait(false);
            throw new GameServerRestartException(
                failed.Length,
                all.Length,
                [.. failed.Select(x => string.IsNullOrWhiteSpace(x.Description) ? $"GameServer {x.Id}" : x.Description)]);
        }
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (var definition in (await this.GetDefinitionsAsync(cancellationToken).ConfigureAwait(false)).OrderBy(x => x.ServerID))
            {
                this.AddServer(definition);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // The host and panel must still start when loading the game servers fails.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The game servers couldn't be loaded.");
        }
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
        => await Task.WhenAll(gameServers.Values.Select(this.EndServerAsync)).ConfigureAwait(false);

    /// <inheritdoc />
    protected override Task ReloadAsync(CancellationToken cancellationToken)
    {
        this._context?.Dispose();
        this._context = null;
        return onReload?.Invoke(cancellationToken) ?? Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._context?.Dispose();
        }

        base.Dispose(disposing);
    }

    private static bool HasGivenUp(IGameServer server, Task start) => start.IsCompleted && server.ServerState is ServerState.Stopped or ServerState.Timeout;

    private async Task<IEnumerable<GameServerDefinition>> GetDefinitionsAsync(CancellationToken cancellationToken)
    {
        // The servers use the objects of this context as long as they run.
        this._context ??= persistenceContextProvider.CreateNewConfigurationContext();
        List<GameServerDefinition> definitions = [.. await this._context.GetAsync<GameServerDefinition>(cancellationToken).ConfigureAwait(false)];
        this.GameConfiguration = definitions.Find(x => x.GameConfiguration is not null)?.GameConfiguration;
        return definitions;
    }

    private void AddServer(GameServerDefinition definition)
    {
        try
        {
            var server = factory.Create(definition);
            gameServers[definition.ServerID] = server;
            servers.Add(server);
        }
#pragma warning disable CA1031 // The other servers have to be there.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The game server {Server} couldn't be made.", definition.Description);
        }
    }

    private async Task StartServerAsync(IGameServer server)
    {
        try
        {
            await server.StartAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The state of the server says that it doesn't run.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The game server {Server} couldn't be started.", server.Description);
        }
    }

    private async Task ShutdownInTimeAsync(IGameServer server)
    {
        // A server which hangs in its start could hang here, too.
        try
        {
            await this.ShutdownAsync(server).WaitAsync(ReadinessTimeout, this._time).ConfigureAwait(false);
        }
        catch (TimeoutException exception)
        {
            this.Logger.LogError(exception, "The game server {Server} doesn't end.", server.Description);
        }
    }

    private async Task EndServerAsync(IGameServer server)
    {
        await this.ShutdownAsync(server).ConfigureAwait(false);
        servers.Remove(server);
        foreach (var entry in gameServers.Where(x => ReferenceEquals(x.Value, server)))
        {
            gameServers.TryRemove(entry);
        }

        if (server is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }
}
