// <copyright file="ChatServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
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
    private readonly IList<ChatServerListener> _failedListeners = new List<ChatServerListener>();
    private readonly Lock _listenersLock = new();
    private readonly Lock _lifecycleLock = new();

    private CancellationTokenSource? _startRetryCts;
    private int _startRetryAttempts;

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

    /// <summary>
    /// Gets a value indicating whether the server has been initialized with settings.
    /// </summary>
    public bool IsInitialized => this._settings is not null;

    private bool HasBoundPrimaryListener
    {
        get
        {
            lock (this._listenersLock)
            {
                return this._listeners.Any(l => l.IsPrimaryBound);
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
        if (this.ServerState != ServerState.Started || !this.HasBoundPrimaryListener)
        {
            this._logger.LogWarning("RegisterClient: Chat server is not ready (state: {State}) for room {RoomId} and '{ClientName}'.", this.ServerState, roomId, clientName);
            return null;
        }

        if (roomId == ushort.MaxValue)
        {
            this._logger.LogWarning("RegisterClient: Invalid chat room sentinel id {RoomId} for '{ClientName}'.", roomId, clientName);
            return null;
        }

        var room = this._manager.GetChatRoom(roomId);
        if (room is null)
        {
            var errorMessage = $"RegisterClient: Could not find chat room with id {roomId} for '{clientName}'.";
            this._logger.LogError(errorMessage);
            throw new ArgumentException(errorMessage, nameof(roomId));
        }

        var ipAddress = this._addressResolver is ConfigurableIpResolver configurableIpResolver
            ? await configurableIpResolver.ResolveInitialNonBlockingAsync().ConfigureAwait(false)
            : await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false);
        this._advertisedHost = ipAddress.ToString();
        var index = room.GetNextClientIndex();
        var token = this.GenerateUniqueRoomToken(room);
        var authenticationInfo = new ChatServerAuthenticationInfo(index, roomId, clientName, ipAddress.ToString(), token);
        room.RegisterClient(authenticationInfo);
        return authenticationInfo;
    }

    /// <inheritdoc/>
    public ValueTask<ushort> CreateChatRoomAsync()
    {
        if (this.ServerState != ServerState.Started || !this.HasBoundPrimaryListener)
        {
            this._logger.LogWarning("CreateChatRoom: Chat server is not ready (state: {State}).", this.ServerState);
            return ValueTask.FromResult(ushort.MaxValue);
        }

        return ValueTask.FromResult(this._manager.CreateChatRoom());
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await this.StartWithRetryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the listener of this chat server instance.
    /// </summary>
    public async ValueTask StartAsync()
    {
        await this.StartWithRetryAsync(CancellationToken.None).ConfigureAwait(false);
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
        List<ChatServerListener> listenersSnapshot;
        lock (this._lifecycleLock)
        {
            this.CancelStartRetryCore();
            if (this._serverState != ServerState.Started)
            {
                // It may have waited for its port until now: nobody opens it any more, so it isn't shown as closed either.
                this.ClearFailedListeners();
                return;
            }

            this._logger.LogInformation("Begin shutdown");
            this._serverState = HNMO.Interfaces.ServerState.Stopping;
            this.RemoveCleanupTimers();
            lock (this._listenersLock)
            {
                listenersSnapshot = this._listeners.ToList();
                this._listeners.Clear();
            }
        }

        this.RaisePropertyChanged(nameof(this.ServerState));
        if (this._addressResolver is ConfigurableIpResolver configurable)
        {
            configurable.AddressChanged -= this.OnResolverAddressChanged;
            configurable.ConfigurationChanged -= this.OnResolverConfigurationChanged;
        }

        this._advertisedHost = null;

        foreach (var listener in listenersSnapshot)
        {
            listener.Stop();
        }

        this.ClearFailedListeners();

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

        lock (this._lifecycleLock)
        {
            this._serverState = HNMO.Interfaces.ServerState.Stopped;
        }

        this.RaisePropertyChanged(nameof(this.ServerState));
        this._logger.LogInformation("Finished shutdown");
    }

    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
    /// </summary>
    public void Dispose()
    {
        lock (this._lifecycleLock)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isDisposed = true;
            this.CancelStartRetryCore();
        }

        this.ClearFailedListeners();
        this._randomNumberGenerator.Dispose();
        this._clientCleanupTimer?.Dispose();
        this._roomCleanupTimer?.Dispose();
    }

    private async ValueTask StartWithRetryAsync(CancellationToken cancellationToken)
    {
        if (this._isDisposed || this._serverState != ServerState.Stopped || this._settings is null)
        {
            return;
        }

        if (this._addressResolver is ConfigurableIpResolver configurable)
        {
            configurable.AddressChanged -= this.OnResolverAddressChanged;
            configurable.AddressChanged += this.OnResolverAddressChanged;
            configurable.ConfigurationChanged -= this.OnResolverConfigurationChanged;
            configurable.ConfigurationChanged += this.OnResolverConfigurationChanged;
            var initialAddress = await configurable.ResolveInitialNonBlockingAsync().ConfigureAwait(false);
            this._advertisedHost = initialAddress.ToString();
        }

        ServerState? notifyState = null;
        var shouldLogRetry = false;
        lock (this._lifecycleLock)
        {
            if (this._isDisposed || this._serverState != ServerState.Stopped || this._settings is null)
            {
                return;
            }

            if (this.TryStartCore(isRetry: false, out notifyState))
            {
                this._startRetryAttempts = 0;
                this.CancelStartRetryCore();
            }
            else if (!this._isDisposed && !cancellationToken.IsCancellationRequested && this._settings is { Endpoints.Count: > 0 } && this._startRetryCts is null)
            {
                this._startRetryAttempts = 1;
                var cts = cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : new CancellationTokenSource();
                this._startRetryCts = cts;
                shouldLogRetry = true;
                _ = Task.Run(() => this.RetryBindLoopAsync(cts));
            }
        }

        if (notifyState is not null)
        {
            this.RaisePropertyChanged(nameof(this.ServerState));
        }

        if (shouldLogRetry)
        {
            this._logger.LogWarning(
                "ChatServer primary listener bind failed; retrying in background every {Delay} s at most until bound or stopped.",
                BridgeListenerHost.MaximumRetryDelay.TotalSeconds);
        }
    }

    private bool TryStartCore(bool isRetry, out ServerState? notifyState)
    {
        notifyState = null;
        if (!isRetry)
        {
            this._logger.LogInformation("Begin starting");
        }

        var oldState = this._serverState;
        if (!isRetry)
        {
            this._serverState = HNMO.Interfaces.ServerState.Starting;
        }

        try
        {
            this.ClearFailedListeners();
            this.CreateListeners();
            List<ChatServerListener> listenersSnapshot;
            lock (this._listenersLock)
            {
                listenersSnapshot = this._listeners.ToList();
            }

            foreach (var listener in listenersSnapshot)
            {
                listener.Start();
            }

            if (listenersSnapshot.Count == 0 || !listenersSnapshot.Any(l => l.IsPrimaryBound))
            {
                throw new InvalidOperationException("No chat server listener bound a primary port.");
            }

            this.CreateCleanupTimers();

            this._serverState = HNMO.Interfaces.ServerState.Started;
            notifyState = HNMO.Interfaces.ServerState.Started;
            this._logger.LogInformation("Finished starting");
            return true;
        }
        catch (Exception ex)
        {
            if (!isRetry || this._startRetryAttempts % 60 == 0)
            {
                this._logger.LogError(ex, "Error while starting");
            }

            this.RemoveCleanupTimers();
            List<ChatServerListener> listenersSnapshot;
            lock (this._listenersLock)
            {
                listenersSnapshot = this._listeners.ToList();
                this._listeners.Clear();
            }

            foreach (var listener in listenersSnapshot)
            {
                try
                {
                    if (listener.IsPrimaryBound)
                    {
                        listener.Stop();
                    }
                    else
                    {
                        lock (this._listenersLock)
                        {
                            this._failedListeners.Add(listener);
                        }
                    }
                }
                catch (Exception stopEx)
                {
                    this._logger.LogDebug(stopEx, "Error while stopping partial listener after failed start.");
                }
            }

            this._serverState = oldState;
            return false;
        }
    }

    private async Task RetryBindLoopAsync(CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                int failures;
                lock (this._lifecycleLock)
                {
                    if (this._isDisposed || !ReferenceEquals(this._startRetryCts, cts) || this._serverState != ServerState.Stopped)
                    {
                        return;
                    }

                    failures = Math.Max(1, this._startRetryAttempts);
                }

                await Task.Delay(BridgeListenerHost.RetryDelay(failures), token).ConfigureAwait(false);

                ServerState? notifyState = null;
                var bound = false;
                var recoveredAfter = 0;
                lock (this._lifecycleLock)
                {
                    if (this._isDisposed || token.IsCancellationRequested || !ReferenceEquals(this._startRetryCts, cts) || this._serverState != ServerState.Stopped)
                    {
                        return;
                    }

                    if (this.TryStartCore(isRetry: true, out notifyState))
                    {
                        recoveredAfter = this._startRetryAttempts;
                        this._startRetryAttempts = 0;
                        this._startRetryCts = null;
                        bound = true;
                    }
                    else
                    {
                        this._startRetryAttempts++;
                    }
                }

                if (notifyState is not null)
                {
                    this.RaisePropertyChanged(nameof(this.ServerState));
                }

                if (bound)
                {
                    this._logger.LogWarning("ChatServer primary listener bound and started after {Attempts} failed attempt(s).", recoveredAfter);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown or disposal cancelled the retry loop.
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "ChatServer bind retry loop ended unexpectedly.");
        }
        finally
        {
            lock (this._lifecycleLock)
            {
                if (ReferenceEquals(this._startRetryCts, cts))
                {
                    this._startRetryCts = null;
                }
            }

            cts.Dispose();
        }
    }

    private void CancelStartRetryCore()
    {
        var cts = this._startRetryCts;
        this._startRetryCts = null;
        this._startRetryAttempts = 0;
        cts?.Cancel();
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

    private void ClearFailedListeners()
    {
        List<ChatServerListener> failedSnapshot;
        lock (this._listenersLock)
        {
            failedSnapshot = this._failedListeners.ToList();
            this._failedListeners.Clear();
        }

        foreach (var listener in failedSnapshot)
        {
            try
            {
                listener.Stop();
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Error while clearing failed chat listener registration.");
            }
        }
    }

    private void CreateListeners()
    {
        var idleTimeout = this.Settings.ClientTimeout > TimeSpan.Zero ? this.Settings.ClientTimeout : (TimeSpan?)null;
        lock (this._listenersLock)
        {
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
    }

    /// <summary>
    /// Generates a cryptographically random 32-bit unsigned integer authentication token encoded as invariant decimal text.
    /// </summary>
    /// <returns>The random authentication token string.</returns>
    private string GetRandomAuthenticationToken()
    {
        Span<byte> authenticationToken = stackalloc byte[sizeof(uint)];
        this._randomNumberGenerator.GetBytes(authenticationToken);
        return BinaryPrimitives.ReadUInt32LittleEndian(authenticationToken).ToString(CultureInfo.InvariantCulture);
    }

    private string GenerateUniqueRoomToken(ChatRoom room)
    {
        for (var attempt = 0; attempt < 16; attempt++)
        {
            var candidate = this.GetRandomAuthenticationToken();
            if (!room.HasPendingToken(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to generate a unique chat room authentication token.");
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