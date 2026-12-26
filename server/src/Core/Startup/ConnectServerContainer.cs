// <copyright file="ConnectServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The connect servers of this program. They listen from the start of the program on.</summary>
/// <param name="servers">All servers of the program.</param>
/// <param name="persistenceContextProvider">Gives the settings.</param>
/// <param name="registrations">Tell the connect servers which game servers there are for their clients.</param>
/// <param name="hostSettings">What the host decides.</param>
/// <param name="createServer">Makes a server.</param>
/// <param name="logger">The logger.</param>
public sealed class ConnectServerContainer(
    ServerList servers,
    IPersistenceContextProvider persistenceContextProvider,
    GameServerRegistrations registrations,
    IServerHostSettings hostSettings,
    Func<IConnectServerSettings, IConnectServer> createServer,
    ILogger<ConnectServerContainer> logger)
    : ServerContainerBase(logger), IConnectServerInstanceManager
{
    private readonly System.Threading.Lock _lock = new();
    private readonly List<IConnectServer> _connectServers = [];

    /// <summary>Finds the port of a connect server: if the host chose another port for the first realm, the web port of this realm moves with it.</summary>
    /// <param name="storedPort">The stored port.</param>
    /// <param name="hostConnectServerPort">The port which the host chose for the first realm.</param>
    /// <param name="seasonOffset">The distance of the ports of this realm.</param>
    /// <returns>The port.</returns>
    public static int ResolveClientListenerPort(int storedPort, int? hostConnectServerPort, int seasonOffset)
        => HNMO.ConnectServer.ConnectServer.ResolveClientListenerPort(storedPort, hostConnectServerPort ?? 0, seasonOffset);

    /// <inheritdoc />
    public Task RestartAllAsync(CancellationToken cancellationToken) => this.RestartAllAsync(true, cancellationToken);

    /// <inheritdoc />
    /// <remarks>The server gets to know the game servers, but it doesn't start; that's a step of its own.</remarks>
    public async ValueTask InitializeConnectServerAsync(Guid connectServerDefinitionId)
    {
        await this.RemoveConnectServerAsync(connectServerDefinitionId).ConfigureAwait(false);
        using var context = persistenceContextProvider.CreateNewConfigurationContext();
        if (await context.GetByIdAsync<ConnectServerDefinition>(connectServerDefinitionId).ConfigureAwait(false) is { } definition)
        {
            this.CreateServer(definition);
        }
    }

    /// <inheritdoc />
    public async ValueTask RemoveConnectServerAsync(Guid connectServerDefinitionId)
    {
        IConnectServer? server;
        lock (this._lock)
        {
            server = this._connectServers.Find(x => x.ConfigurationId == connectServerDefinitionId);
        }

        if (server is not null)
        {
            await this.EndServerAsync(server).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var context = persistenceContextProvider.CreateNewConfigurationContext();
            foreach (var definition in await context.GetAsync<ConnectServerDefinition>(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await this.StartServerAsync(definition).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // The host and panel must still start when loading the connect servers fails.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The connect servers couldn't be loaded.");
        }
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        IConnectServer[] running;
        lock (this._lock)
        {
            running = [.. this._connectServers];
        }

        foreach (var server in running)
        {
            await this.EndServerAsync(server).ConfigureAwait(false);
        }
    }

    private async Task StartServerAsync(IConnectServerSettings settings)
    {
        if (this.CreateServer(settings) is not { } server)
        {
            return;
        }

        var startedWithoutThrow = false;
        try
        {
            await server.StartAsync().ConfigureAwait(false);
            startedWithoutThrow = true;
        }
#pragma warning disable CA1031 // The other servers have to start.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The connect server {Server} couldn't be started.", settings.Description);
        }

        if (startedWithoutThrow && server.ServerState != ServerState.Started)
        {
            this.Logger.LogError("The connect server {Server} doesn't run; it is {State}.", settings.Description, server.ServerState);
        }
    }

    private IConnectServer? CreateServer(IConnectServerSettings settings)
    {
        try
        {
            var version = registrations.Get(settings.Client);
            var server = createServer(new ConnectServerHostSettings(settings, hostSettings));
            lock (this._lock)
            {
                this._connectServers.Add(server);
            }

            servers.Add(server);
            version.AddObserver(server);
            return server;
        }
#pragma warning disable CA1031 // The other servers have to start.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The connect server {Server} couldn't be made.", settings.Description);
            return null;
        }
    }

    private async Task EndServerAsync(IConnectServer server)
    {
        await this.ShutdownAsync(server).ConfigureAwait(false);
        registrations.RemoveObserver(server);
        servers.Remove(server);
        lock (this._lock)
        {
            this._connectServers.Remove(server);
        }

        (server as IDisposable)?.Dispose();
    }
}
