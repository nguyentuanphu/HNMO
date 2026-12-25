// <copyright file="ChatServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Analyzer;
using HNMO.Network.Xor;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx.Synchronous;

/// <summary>
/// Hosts ephemeral numbered messenger rooms, single-use CSPRNG 32-bit ticket authentication, and <c>Xor3</c>-obfuscated room chat for one realm.
/// </summary>
public class ChatServer : IChatServer, IDisposable, IConnectionSource
{
    private readonly IIpAddressResolver _addressResolver;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ChatServer> _logger;
    private readonly PlugInManager? _plugInManager;
    private readonly EphemeralRoomRegistry _roomRegistry;
    private readonly ConcurrentDictionary<Guid, MessengerSocketPeer> _connectedPeers = new();
    private readonly List<ChatServerListener> _endpointListeners = [];
    private readonly byte[] _xor3Keys;
    private readonly Func<DateTime> _localClock;
    private readonly Action<Span<byte>> _csprngFill;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private ChatServerSettings _settings;
    private ServerState _serverState = ServerState.Stopped;
    private Timer? _clientSweepTimer;
    private Timer? _roomSweepTimer;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServer"/> class with default settings until <see cref="Initialize"/> is called.
    /// </summary>
    /// <param name="addressResolver">The advertised IPv4 address resolver.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="plugInManager">Optional plug-in manager for incoming packet decryption.</param>
    public ChatServer(
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory,
        PlugInManager? plugInManager = null)
        : this(new ChatServerSettings(), addressResolver, loggerFactory, plugInManager)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServer"/> class.
    /// </summary>
    /// <param name="settings">The chat-server runtime settings.</param>
    /// <param name="addressResolver">The advertised IPv4 address resolver.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="plugInManager">Optional plug-in manager for incoming packet decryption.</param>
    public ChatServer(
        ChatServerSettings settings,
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory,
        PlugInManager? plugInManager = null)
        : this(settings, addressResolver, loggerFactory, plugInManager, xor3Keys: null, localClock: null, csprngFill: null)
    {
    }

    internal ChatServer(
        ChatServerSettings settings,
        IIpAddressResolver addressResolver,
        ILoggerFactory loggerFactory,
        PlugInManager? plugInManager,
        byte[]? xor3Keys,
        Func<DateTime>? localClock,
        Action<Span<byte>>? csprngFill,
        int roomPoolCapacity = EphemeralRoomRegistry.TotalUsableRoomIds)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(addressResolver);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        this._settings = settings;
        this._addressResolver = addressResolver;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ChatServer>();
        this._plugInManager = plugInManager;
        this._xor3Keys = xor3Keys ?? DefaultKeys.Xor3Keys;
        this._localClock = localClock ?? (static () => DateTime.Now);
        this._csprngFill = csprngFill ?? RandomNumberGenerator.Fill;
        this._roomRegistry = new EphemeralRoomRegistry(loggerFactory, this._localClock, roomPoolCapacity);
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int Id => this._settings.ServerId;

    /// <inheritdoc />
    public Guid ConfigurationId => this._settings.Id;

    /// <inheritdoc />
    public string Description => this._settings.Description;

    /// <inheritdoc />
    public ServerType Type => ServerType.ChatServer;

    /// <inheritdoc />
    public ServerState ServerState
    {
        get => this._serverState;
        private set
        {
            if (this._serverState == value)
            {
                return;
            }

            this._serverState = value;
            this.RaisePropertyChanged(nameof(this.ServerState));
        }
    }

    /// <inheritdoc />
    public int MaximumConnections =>
        ChatServerSettings.NormalizeMaximumConnections(this._settings.MaximumConnections);

    /// <inheritdoc />
    public int CurrentConnections => this._connectedPeers.Count;

    /// <summary>
    /// Gets the internal room registry for deterministic room lifecycle testing.
    /// </summary>
    internal EphemeralRoomRegistry RoomRegistry => this._roomRegistry;

    /// <summary>
    /// Generates a full 32-bit CSPRNG numeric authentication token formatted as an invariant unsigned decimal string.
    /// </summary>
    /// <param name="entropyFill">Optional byte filler; defaults to <see cref="RandomNumberGenerator.Fill(Span{byte})"/>.</param>
    /// <returns>A 1-to-10-character decimal string representing an unsigned 32-bit integer.</returns>
    public static string GenerateAuthenticationToken(Action<Span<byte>>? entropyFill = null)
    {
        Span<byte> randomBytes = stackalloc byte[4];
        (entropyFill ?? RandomNumberGenerator.Fill)(randomBytes);
        var tokenValue = BinaryPrimitives.ReadUInt32LittleEndian(randomBytes);
        CryptographicOperations.ZeroMemory(randomBytes);
        return tokenValue.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Replaces the server configuration while the server is in the <see cref="ServerState.Stopped"/> state.
    /// </summary>
    /// <param name="settings">The updated chat-server settings.</param>
    public void Initialize(ChatServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (this.ServerState != ServerState.Stopped)
        {
            throw new InvalidOperationException("ChatServer settings can only be initialized while the server is stopped.");
        }

        this._settings = settings;
        this.RaisePropertyChanged(nameof(this.Id));
        this.RaisePropertyChanged(nameof(this.ConfigurationId));
        this.RaisePropertyChanged(nameof(this.Description));
        this.RaisePropertyChanged(nameof(this.MaximumConnections));
    }

    /// <inheritdoc />
    public ValueTask<ushort> CreateChatRoomAsync()
    {
        var roomId = this._roomRegistry.OpenNewChannel();
        return ValueTask.FromResult(roomId);
    }

    /// <inheritdoc />
    public async ValueTask<ChatServerAuthenticationInfo?> RegisterClientAsync(ushort roomId, string clientName)
    {
        ArgumentNullException.ThrowIfNull(clientName);

        var channel = this._roomRegistry.TryGetChannel(roomId)
            ?? throw new ArgumentException($"Chat room {roomId} was not found.", nameof(roomId));

        var index = channel.AllocateNextClientIndex();
        var token = GenerateAuthenticationToken(this._csprngFill);
        var advertisedIp = (await this._addressResolver.ResolveIPv4Async().ConfigureAwait(false)).ToString();

        var authInfo = new ChatServerAuthenticationInfo(index, roomId, clientName, advertisedIp, token);
        channel.RegisterTicket(authInfo);
        return authInfo;
    }

    /// <inheritdoc />
    public async ValueTask StartAsync()
    {
        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState != ServerState.Stopped)
            {
                return;
            }

            this.ServerState = ServerState.Starting;
            try
            {
                foreach (var endpoint in this._settings.Endpoints)
                {
                    var listener = new ChatServerListener(
                        endpoint,
                        this._plugInManager,
                        this._loggerFactory,
                        this._settings.ClientTimeout,
                        this._settings.PreAuthGate);
                    listener.ClientAccepting += this.OnClientAccepting;
                    listener.ClientAccepted += this.OnClientAcceptedAsync;
                    this._endpointListeners.Add(listener);
                    listener.Start();
                }

                var clientSweepPeriod = this._settings.ClientCleanUpInterval > TimeSpan.Zero
                    ? this._settings.ClientCleanUpInterval
                    : TimeSpan.FromMinutes(1);
                var roomSweepPeriod = this._settings.RoomCleanUpInterval > TimeSpan.Zero
                    ? this._settings.RoomCleanUpInterval
                    : TimeSpan.FromSeconds(5);

                this._clientSweepTimer = new Timer(this.OnClientSweepTick, null, clientSweepPeriod, clientSweepPeriod);
                this._roomSweepTimer = new Timer(this.OnRoomSweepTick, null, roomSweepPeriod, roomSweepPeriod);
                this.ServerState = ServerState.Started;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to start ChatServer {ServerId}; rolling back listeners.", this.Id);
                this.StopTimersAndListenersUnlocked();
                this.ServerState = ServerState.Stopped;
            }
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask ShutdownAsync()
    {
        MessengerSocketPeer[] peersSnapshot;
        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.ServerState != ServerState.Started)
            {
                return;
            }

            this.ServerState = ServerState.Stopping;
            this.StopTimersAndListenersUnlocked();
            peersSnapshot = [.. this._connectedPeers.Values];
        }
        finally
        {
            this._lifecycleLock.Release();
        }

        foreach (var peer in peersSnapshot)
        {
            try
            {
                await peer.LogOffAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Ignored chat client disconnect failure during shutdown.");
            }
        }

        await this._lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            this.ServerState = ServerState.Stopped;
        }
        finally
        {
            this._lifecycleLock.Release();
        }
    }

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StartAsync(CancellationToken cancellationToken) =>
        this.StartAsync().AsTask();

    /// <inheritdoc />
    Task Microsoft.Extensions.Hosting.IHostedService.StopAsync(CancellationToken cancellationToken) =>
        this.ShutdownAsync().AsTask();

    /// <inheritdoc />
    public IEnumerable<ICapturedConnectionInfo> GetConnections() => this._connectedPeers.Values;

    /// <inheritdoc />
    public bool AttachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (!this._connectedPeers.TryGetValue(connectionId, out var peer))
        {
            return false;
        }

        peer.AddCaptureSink(sink);
        return true;
    }

    /// <inheritdoc />
    public void DetachCaptureSink(Guid connectionId, IPacketCaptureSink sink)
    {
        if (this._connectedPeers.TryGetValue(connectionId, out var peer))
        {
            peer.RemoveCaptureSink(sink);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this.ShutdownAsync().AsTask().WaitAndUnwrapException();
        this._lifecycleLock.Dispose();
    }

    internal MessengerSocketPeer AttachTestConnection(IConnection connection)
    {
        var peer = new MessengerSocketPeer(
            this,
            connection,
            this._roomRegistry,
            this._xor3Keys,
            this._loggerFactory.CreateLogger<MessengerSocketPeer>(),
            this._localClock);
        this.RegisterActivePeer(peer);
        return peer;
    }

    internal async ValueTask SweepInactiveClientsAsync()
    {
        var cutoff = this._localClock() - this._settings.ClientTimeout;
        var snapshot = this._connectedPeers.Values.ToArray();
        foreach (var peer in snapshot)
        {
            if (peer.LastActivity < cutoff)
            {
                await peer.LogOffAsync().ConfigureAwait(false);
            }
        }
    }

    internal async ValueTask SweepExpiredRoomsAsync()
    {
        var now = this._localClock();
        var openRooms = this._roomRegistry.OpenChannels.ToArray();
        foreach (var room in openRooms)
        {
            if (room.ShouldSweepAsUnderpopulated(now))
            {
                await room.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private void OnClientAccepting(object? sender, ClientAcceptingEventArgs e)
    {
        if (this.CurrentConnections >= this.MaximumConnections)
        {
            e.Cancel = true;
        }
    }

    private ValueTask OnClientAcceptedAsync(ClientAcceptedEventArgs e)
    {
        var connection = e.AcceptedConnection;
        var peer = new MessengerSocketPeer(
            this,
            connection,
            this._roomRegistry,
            this._xor3Keys,
            this._loggerFactory.CreateLogger<MessengerSocketPeer>(),
            this._localClock);
        this.RegisterActivePeer(peer);
        _ = connection.BeginReceiveAsync();
        return ValueTask.CompletedTask;
    }

    private void RegisterActivePeer(MessengerSocketPeer peer)
    {
        peer.Disconnected += this.OnPeerDisconnected;
        if (this._connectedPeers.TryAdd(peer.Id, peer))
        {
            this.RaisePropertyChanged(nameof(this.CurrentConnections));
        }
    }

    private void OnPeerDisconnected(object? sender, EventArgs e)
    {
        if (sender is MessengerSocketPeer peer)
        {
            peer.Disconnected -= this.OnPeerDisconnected;
            if (this._connectedPeers.TryRemove(peer.Id, out _))
            {
                this.RaisePropertyChanged(nameof(this.CurrentConnections));
            }
        }
    }

    private void OnClientSweepTick(object? state)
    {
        _ = Task.Run(() => this.SweepInactiveClientsAsync().AsTask());
    }

    private void OnRoomSweepTick(object? state)
    {
        _ = Task.Run(() => this.SweepExpiredRoomsAsync().AsTask());
    }

    private void StopTimersAndListenersUnlocked()
    {
        Interlocked.Exchange(ref this._clientSweepTimer, null)?.Dispose();
        Interlocked.Exchange(ref this._roomSweepTimer, null)?.Dispose();

        foreach (var listener in this._endpointListeners)
        {
            try
            {
                listener.Stop();
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Ignored error stopping ChatServerListener.");
            }
        }

        this._endpointListeners.Clear();
    }

    private void RaisePropertyChanged(string propertyName) =>
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
