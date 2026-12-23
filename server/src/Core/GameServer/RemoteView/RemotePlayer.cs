// <copyright file="RemotePlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Buffers;
using System.ComponentModel.Design;
using System.Net;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.MessageHandler;
using HNMO.Interfaces;
using HNMO.Network;
using Microsoft.Extensions.Logging;

/// <summary>A player whose client is connected over the network.</summary>
/// <remarks>
/// Its packets are handled one after the other. Its views and handlers follow the version of the client.
/// Missing: telling the rules about stacks of items whose packet is handled, because these rules are HNMO originals.
/// </remarks>
public sealed class RemotePlayer : Player, IClientVersionProvider, IHasIpAddress, IHasClientMachineId
{
    private const int SmallPacket = 255;

    private readonly byte[] _smallPacket = new byte[SmallPacket];
    private readonly PlayerConnection _link;
    private volatile IConnection? _connection;
    private ClientVersion _clientVersion;

    /// <summary>Initializes a new instance of the <see cref="RemotePlayer"/> class. Create it before the connection begins to receive.</summary>
    /// <param name="gameContext">The game of this server.</param>
    /// <param name="connection">The connection of the client.</param>
    /// <param name="clientVersion">The version of the client, until it logs in with another one.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public RemotePlayer(IGameServerContext gameContext, IConnection connection, ClientVersion clientVersion, IRandomizer? random = null)
        : base(gameContext, random)
    {
        this.GameServerContext = gameContext;
        this._connection = connection;
        this._clientVersion = clientVersion;
        this.IpAddress = GetAddress(connection.EndPoint);
        this.ClientMachineId = (connection as IHasClientMachineId)?.ClientMachineId;
        this.MainPacketHandler = new(this, gameContext.PlugInManager, gameContext.LoggerFactory);
        this.MainPacketHandler.Initialize();
        this.Views = (ViewPlugInContainer)this.ViewPlugIns;
        this._link = new(this, connection);
        this.PlayerDisconnected += this.ForgetConnectionAsync;
        connection.PacketReceived += this.PacketReceivedAsync;
    }

    /// <inheritdoc />
    public event EventHandler? ClientVersionChanged;

    /// <summary>Gets the game of this server.</summary>
    public IGameServerContext GameServerContext { get; }

    /// <summary>Gets or sets the version of the client. The views and handlers change with it.</summary>
    public ClientVersion ClientVersion
    {
        get => this._clientVersion;
        set
        {
            if (this._clientVersion != value)
            {
                this._clientVersion = value;
                this.ClientVersionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <inheritdoc />
    public string? IpAddress { get; }

    /// <inheritdoc />
    public string? ClientMachineId { get; }

    /// <inheritdoc />
    public override bool IsPlayerStoreOpeningAfterEnterSupported => this.ClientVersion.Season > 100;

    /// <summary>Gets the connection, or <c>null</c> after the player has left.</summary>
    internal IConnection? Connection => this._connection;

    /// <summary>Gets the handlers of the packets.</summary>
    internal MainPacketHandlerPlugInContainer MainPacketHandler { get; }

    /// <summary>Gets what writes how characters look.</summary>
    internal IAppearanceSerializer AppearanceSerializer => this.Views.GetPlugIn<IAppearanceSerializer>() ?? throw new InvalidOperationException("No appearance serializer fits the client.");

    /// <summary>Gets what writes items.</summary>
    internal IItemSerializer ItemSerializer => this.Views.GetPlugIn<IItemSerializer>() ?? throw new InvalidOperationException("No item serializer fits the client.");

    private ViewPlugInContainer Views { get; }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        try
        {
            await this._link.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
    {
        var services = new ServiceContainer();
        services.AddService(typeof(RemotePlayer), this);
        return new ViewPlugInContainer(this.GameContext.PlugInManager, this, this.GameContext.LoggerFactory, services);
    }

    /// <inheritdoc />
    protected override void OnDisposed()
    {
        this.MainPacketHandler.Dispose();
        this.Views.Dispose();
    }

    private static string? GetAddress(EndPoint? endPoint)
        => (endPoint as IPEndPoint)?.Address is { } address ? (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString() : null;

    private ValueTask ForgetConnectionAsync(Player player)
    {
        if (this._connection is { } connection)
        {
            connection.PacketReceived -= this.PacketReceivedAsync;
            this._connection = null;
        }

        return default;
    }

    private async ValueTask PacketReceivedAsync(ReadOnlySequence<byte> packet)
    {
        try
        {
            var length = (int)Math.Min(packet.Length, packet.GetPacketSize());
            using var large = length > SmallPacket ? MemoryPool<byte>.Shared.Rent(length) : null;
            var buffer = (large?.Memory ?? this._smallPacket)[..length];
            packet.Slice(0, length).CopyTo(buffer.Span);
            await this.HandlePacketExclusiveAsync(() => this.MainPacketHandler.HandlePacketAsync(this, buffer)).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A packet which can't be handled must not end the connection.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "A packet of {Player} couldn't be handled.", this.Name);
        }
    }
}
