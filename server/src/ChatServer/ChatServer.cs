// <copyright file="ChatServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Timers;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Timer = System.Timers.Timer;

/// <summary>
/// Chat Server Listener that accepts incoming connections.
/// </summary>
public sealed class ChatServer : IChatServer, IDisposable, IConnectionSource
{
    private readonly ChatRoomManager _manager;
    private readonly ILogger<ChatServer> _logger;
    private readonly IIpAddressResolver _addressResolver;
    private readonly ILoggerFactory _loggerFactory;
    private readonly PlugInManager _plugInManager;

    private readonly RandomNumberGenerator _randomNumberGenerator;

    private readonly IList<IChatClient> _connectedClients = new List<IChatClient>();
    private readonly Lock _clientsLock = new();

    private readonly IList<ChatServerListener> _listeners = new List<ChatServerListener>();

    private Timer? _clientCleanupTimer;
    private Timer? _roomCleanupTimer;

    private ChatServerSettings? _settings;

    private string? _advertisedHost;

    private bool _isDisposed;

    private ServerState _serverState;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServer" /> class.
    /// </summary>
    /// <param name="addressResolver">The address resolver which returns the address on which the listener will be bound to.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    public ChatServer(IIpAddressResolver addressResolver, ILoggerFactory loggerFactory, PlugInManager plugInManager)
    {
        this._addressResolver = addressResolver;
        this._loggerFactory = loggerFactory;
        this._plugInManager = plugInManager;
        this._logger = loggerFactory.CreateLogger<ChatServer>();
        this._manager = new ChatRoomManager(loggerFactory);
        this._randomNumberGenerator = RandomNumberGenerator.Create();
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc/>
    public string Description => this._settings?.Description ?? string.Empty;

    /// <inheritdoc/>
    public int Id => this.Settings?.ServerId ?? SpecialServerIds.ChatServer;

    /// <inheritdoc />
    public Guid ConfigurationId => this._settings?.Id ?? Guid.Empty;

    /// <inheritdoc />
    public ServerType Type => ServerType.ChatServer;

    /// <inheritdoc/>
    public ServerState ServerState
    {
        get => this._serverState;
        private set
        {
            if (value != this._serverState)
            {
                this._serverState = value;
                this.RaisePropertyChanged();
            }
        }
    }

    /// <inheritdoc/>
    public int MaximumConnections => this.Settings.MaximumConnections is <= 0 or int.MaxValue
        ? ChatServerSettings.DefaultMaximumConnections
        : this.Settings.MaximumConnections;

    /// <inheritdoc/>
    public int CurrentConnections
    {
        get
        {
            lock (this._clientsLock)
            {
                return this._connectedClients.Count;
            }
        }
    }

    private ChatServerSettings Settings => this._settings ?? throw new InvalidOperationException("The server was not initialized before");

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ICapturedConnectionInfo>> GetConnectionsAsync()
    {
        List<IChatClient> snapshot;
        lock (this._clientsLock)
        {
            snapshot = this._connectedClients.ToList();
        }

        IReadOnlyList<ICapturedConnectionInfo> result = snapshot
            .OfType<ChatClient>()
            .Select(client => client.Connection is { } connection
                ? new ChatClientConnectionInfo(client, connection, this.Id, this.Description)
                : null)
            .Where(info => info is not null)
            .Select(info => (ICapturedConnectionInfo)info!)
            .ToList();
        return ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    public async ValueTask<ChatServerAuthenticationInfo?> RegisterClientAsync(ushort roomId, string clientName)
    {
        var room = this._manager.GetChatRoom(roomId);
        if (room is null)
        {
            var errorMessage = $"RegisterClient: Could not find chat room with id {roomId} for '{clientName}'.";
            this._logger.LogError(errorMessage);
            throw new ArgumentException(errorMessage, nameof(roomId));
        }

        var ipAddress = this._addressResolver is ConfigurableIpResolver configurable
            ? await configurable.ResolveInitialNonBlockingAsync().ConfigureAwait(false)
            : await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false);
        this._advertisedHost = ipAddress.ToString();
        var index = room.GetNextClientIndex();
        var authenticationInfo = new ChatServerAuthenticationInfo(index, roomId, clientName, ipAddress.ToString(), this.GetRandomAuthenticationToken(index));
        room.RegisterClient(authenticationInfo);
        return authenticationInfo;
    }

    /// <inheritdoc/>
    public ValueTask<ushort> CreateChatRoomAsync()
    {
        return ValueTask.FromResult(this._manager.CreateChatRoom());
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.StartAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the listener of this chat server instance.
    /// </summary>
    public async ValueTask StartAsync()
    {
        if (this.ServerState != ServerState.Stopped || this._settings is null)
        {
            return;
        }

        this._logger.LogInformation("Begin starting");
        var oldState = this.ServerState;
        this.ServerState = HNMO.Interfaces.ServerState.Starting;
        try
        {
            if (this._addressResolver is ConfigurableIpResolver configurable)
            {
                configurable.AddressChanged -= this.OnResolverAddressChanged;
                configurable.ConfigurationChanged -= this.OnResolverConfigurationChanged;
                configurable.AddressChanged += this.OnResolverAddressChanged;
                configurable.ConfigurationChanged += this.OnResolverConfigurationChanged;
                var initialAddress = await configurable.ResolveInitialNonBlockingAsync().ConfigureAwait(false);
                this._advertisedHost = initialAddress.ToString();
            }

            this.CreateListeners();
            foreach (var listener in this._listeners)
            {
                listener.Start();
            }

            this.CreateCleanupTimers();

            this.ServerState = HNMO.Interfaces.ServerState.Started;
            this._logger.LogInformation("Finished starting");
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error while starting");
            if (this._addressResolver is ConfigurableIpResolver configurable)
            {
                configurable.AddressChanged -= this.OnResolverAddressChanged;
                configurable.ConfigurationChanged -= this.OnResolverConfigurationChanged;
            }

            this.RemoveCleanupTimers();
            foreach (var listener in this._listeners)
            {
                try
                {
                    listener.Stop();
                }
                catch (Exception stopEx)
                {
                    this._logger.LogDebug(stopEx, "Error while stopping partial listener after failed start.");
                }
            }

            this._listeners.Clear();
            this.ServerState = oldState;
        }
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await this.ShutdownAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Initializes the server with the specified settings.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <exception cref="System.InvalidOperationException">Can only initialize when server is stopped.</exception>
    public void Initialize(ChatServerSettings settings)
    {
        if (this.ServerState != ServerState.Stopped)
        {
            throw new InvalidOperationException("Can only initialize when server is stopped.");
        }

        this._settings = settings;
    }

    /// <inheritdoc/>
    public async ValueTask ShutdownAsync()
    {
        if (this.ServerState != ServerState.Started)
        {
            return;
        }

        this._logger.LogInformation("Begin shutdown");
        this.ServerState = HNMO.Interfaces.ServerState.Stopping;
        if (this._addressResolver is ConfigurableIpResolver configurable)
        {
            configurable.AddressChanged -= this.OnResolverAddressChanged;
            configurable.ConfigurationChanged -= this.OnResolverConfigurationChanged;
        }

        this._advertisedHost = null;
        this.RemoveCleanupTimers();
        foreach (var listener in this._listeners)
        {
            listener.Stop();
        }

        this._listeners.Clear();

        this._logger.LogDebug("Disconnecting all clients");
        List<IChatClient> clients;
        lock (this._clientsLock)
        {
            clients = this._connectedClients.ToList();
        }

        foreach (var client in clients)
        {
            try
            {
                await client.LogOffAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Error logging client off.");
            }
        }

        this.ServerState = HNMO.Interfaces.ServerState.Stopped;
        this._logger.LogInformation("Finished shutdown");
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public void Dispose()
    {
        if (!this._isDisposed)
        {
            this._isDisposed = true;
            this._randomNumberGenerator.Dispose();
            this._clientCleanupTimer?.Dispose();
            this._roomCleanupTimer?.Dispose();
        }
    }

    private void CreateCleanupTimers()
    {
        this._clientCleanupTimer = new Timer(this.Settings.ClientCleanUpInterval.TotalMilliseconds);
        this._clientCleanupTimer.Elapsed += this.ClientCleanupInactiveClients;
        this._clientCleanupTimer.Start();
        this._roomCleanupTimer = new Timer(this.Settings.RoomCleanUpInterval.TotalMilliseconds);
        this._roomCleanupTimer.Elapsed += this.ClientCleanupUnusedRooms;
        this._roomCleanupTimer.Start();
    }

    private void RemoveCleanupTimers()
    {
        this._clientCleanupTimer?.Stop();
        this._clientCleanupTimer?.Dispose();
        this._clientCleanupTimer = null;

        this._roomCleanupTimer?.Stop();
        this._roomCleanupTimer?.Dispose();
        this._roomCleanupTimer = null;
    }

    private void CreateListeners()
    {
        var idleTimeout = this.Settings.ClientTimeout > TimeSpan.Zero ? this.Settings.ClientTimeout : (TimeSpan?)null;
        foreach (var endpoint in this.Settings.Endpoints)
        {
            var listener = new ChatServerListener(
                endpoint,
                this._plugInManager,
                this._loggerFactory,
                idleTimeout,
                advertisedHostProvider: () => this._advertisedHost);
            listener.ClientAccepted += this.ChatClientAcceptedAsync;
            listener.ClientAccepting += this.ChatClientAcceptingAsync;
            this._listeners.Add(listener);
        }
    }

    /// <summary>
    /// Gets a random authentication token.
    /// </summary>
    /// <param name="clientIndex">Index of the client.</param>
    /// <returns>The random authentication token as a string.</returns>
    /// <remarks>
    ///  This is the original way of generating the token - not especially secure, but to keep it simple, I leave it that way.
    /// </remarks>
    private string GetRandomAuthenticationToken(byte clientIndex)
    {
        var authenticationToken = new byte[] { clientIndex, 0, 0, 0 };
        this._randomNumberGenerator.GetBytes(authenticationToken, 2, 2);
        var tokenAsString = authenticationToken.MakeDwordBigEndian(0).ToString();
        return tokenAsString;
    }

    private async ValueTask ChatClientAcceptingAsync(CancelEventArgs e)
    {
        e.Cancel = this.CurrentConnections >= this.MaximumConnections;
    }

    private async ValueTask ChatClientAcceptedAsync(ClientAcceptedEventArgs e)
    {
        var chatClient = new ChatClient(e.AcceptedConnection, this._manager, this._loggerFactory.CreateLogger<ChatClient>());
        lock (this._clientsLock)
        {
            this._connectedClients.Add(chatClient);
        }

        this.RaisePropertyChanged(nameof(this.CurrentConnections));
        chatClient.Disconnected += this.ChatClientDisconnected;
    }

    private void ChatClientDisconnected(object? sender, EventArgs e)
    {
        if (sender is IChatClient client)
        {
            lock (this._clientsLock)
            {
                this._connectedClients.Remove(client);
            }
        }

        this.RaisePropertyChanged(nameof(this.CurrentConnections));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Catching all Exceptions.")]
    private async void ClientCleanupInactiveClients(object? sender, ElapsedEventArgs e)
    {
        try
        {
            var bottomDateTimeMargin = DateTime.Now.Subtract(this.Settings.ClientTimeout);
            List<IChatClient> snapshot;
            lock (this._clientsLock)
            {
                snapshot = this._connectedClients.ToList();
            }

            for (int i = snapshot.Count - 1; i >= 0; i--)
            {
                var client = snapshot[i];
                if (client.LastActivity >= bottomDateTimeMargin)
                {
                    continue;
                }

                this._logger.LogDebug(
                    "Disconnecting client {Client}, because of activity timeout. LastActivity: {ClientLastActivity}", client, client.LastActivity);

                await client.LogOffAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error during checking for inactive clients");
        }
    }

    private void ClientCleanupUnusedRooms(object? sender, ElapsedEventArgs e)
    {
        try
        {
            var rooms = this._manager.OpenedRooms.Where(room => room.AuthenticationRequiredUntil < DateTime.Now && room.ConnectedClients.Count < 2).ToList();
            foreach (var room in rooms)
            {
                this._logger.LogInformation($"Cleaning up room {room.RoomId}");
                room.Close();
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Error during cleanup of unused rooms");
        }
    }

    /// <summary>
    /// Called when a property changed.
    /// </summary>
    /// <param name="propertyName">Name of the property.</param>
    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void OnResolverAddressChanged(object? sender, AdvertisedAddressChangedEventArgs e)
    {
        this._advertisedHost = e.NewAddress.ToString();
    }

#pragma warning disable VSTHRD100 // Exceptions are handled.
    private async void OnResolverConfigurationChanged(object? sender, EventArgs e)
#pragma warning restore VSTHRD100
    {
        try
        {
            if (this._addressResolver is ConfigurableIpResolver configurable)
            {
                var updated = await configurable.ResolveInitialNonBlockingAsync().ConfigureAwait(false);
                this._advertisedHost = updated.ToString();
            }
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Failed to update ChatServer advertised address after IP resolver configuration change.");
        }
    }
}