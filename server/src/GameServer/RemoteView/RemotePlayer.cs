// <copyright file="RemotePlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Buffers;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// A player that is playing through a remote connection.
/// </summary>
public class RemotePlayer : Player, IClientVersionProvider, IHasIpAddress, IHasClientMachineId, IHasHostComputerOrigin
{
    private readonly byte[] _packetBuffer = new byte[0xFF];

    private readonly string? _ipAddress;

    private ClientVersion _clientVersion;

    /// <summary>
    /// Initializes a new instance of the <see cref="RemotePlayer"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="connection">The remote connection.</param>
    /// <param name="clientVersion">The expected client version of the connected player.</param>
    public RemotePlayer(IGameServerContext gameContext, IConnection connection, ClientVersion clientVersion)
        : base(gameContext)
    {
        this.Connection = connection;
        this._clientVersion = clientVersion;
        this._ipAddress = connection.EndPoint is System.Net.IPEndPoint ipEndPoint
            ? (ipEndPoint.Address.IsIPv4MappedToIPv6 ? ipEndPoint.Address.MapToIPv4() : ipEndPoint.Address).ToString()
            : null;
        this.IsOnHostComputer = connection is Connection { IsRelayed: true } && IsHostEndPoint(connection.EndPoint);
        this.ClientMachineId = (connection as IHasClientMachineId)?.ClientMachineId;
        this.MainPacketHandler = new MainPacketHandlerPlugInContainer(this, gameContext.PlugInManager, gameContext.LoggerFactory);
        this.MainPacketHandler.Initialize();
        this.Connection!.PacketReceived += this.PacketReceivedAsync;
        this.Connection!.Disconnected += this.DisconnectAsync;
    }

    /// <inheritdoc />
    public event EventHandler? ClientVersionChanged;

    /// <inheritdoc />
    public string? IpAddress => this._ipAddress;

    /// <inheritdoc />
    /// <remarks>
    /// Only HNMO's web bridge can say so: it knows how the browser reached it. A direct connection from this computer may
    /// just as well be a tunnel which carries everybody's connections.
    /// </remarks>
    public bool IsOnHostComputer { get; }

    /// <inheritdoc />
    public string? ClientMachineId { get; set; }

    /// <summary>
    /// Gets the game server context.
    /// </summary>
    public IGameServerContext GameServerContext => (IGameServerContext)this.GameContext;

    /// <inheritdoc />
    public ClientVersion ClientVersion
    {
        get => this._clientVersion;

        set
        {
            if (value == this.ClientVersion)
            {
                return;
            }

            this._clientVersion = value;
            this.ClientVersionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets the connection.
    /// </summary>
    internal IConnection? Connection { get; private set; }

    /// <summary>
    /// Gets the currently effective appearance serializer.
    /// </summary>
    internal IAppearanceSerializer AppearanceSerializer => this.ViewPlugIns.GetPlugIn<IAppearanceSerializer>() ?? throw new Exception("No appearance serializer available.");

    /// <summary>
    /// Gets the currently effective item serializer.
    /// </summary>
    internal IItemSerializer ItemSerializer => this.ViewPlugIns.GetPlugIn<IItemSerializer>() ?? throw new Exception("No item serializer available.");

    /// <summary>
    /// Gets the main packet handler.
    /// </summary>
    /// <value>
    /// The main packet handler.
    /// </value>
    internal MainPacketHandlerPlugInContainer MainPacketHandler { get; }

    /// <inheritdoc />
    protected override bool IsPlayerStoreOpeningAfterEnterSupported => this.ClientVersion.Season > 100;

    /// <inheritdoc />
    public override bool IsWebClient => this.Connection?.IsRelayed == true;

    /// <summary>
    /// Whether an address the web bridge told is the host's own browser: this computer, with the browser's port. The
    /// bridge sends port 0 for a visitor who came through a proxy or tunnel on this computer.
    /// </summary>
    /// <param name="endPoint">The address.</param>
    /// <returns><c>true</c> for the host's own browser.</returns>
    internal static bool IsHostEndPoint(System.Net.EndPoint? endPoint)
        => endPoint is System.Net.IPEndPoint { Port: not 0 } ip
           && System.Net.IPAddress.IsLoopback(ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address);

    /// <inheritdoc />
    protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
    {
        return new ViewPlugInContainer(this, this.ClientVersion, this.GameContext.PlugInManager);
    }

    /// <inheritdoc/>
    protected override async ValueTask InternalDisconnectAsync()
    {
        if (this.Connection is { } connection)
        {
            this.Connection = null;
            if (connection.Connected)
            {
                await connection.DisconnectAsync().ConfigureAwait(false);
            }

            connection.Dispose();
        }

        await base.InternalDisconnectAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async ValueTask DisposeAsyncCore()
    {
        // The teardown above only reaches the connection when the base teardown succeeded - a throw
        // out of it (which DisconnectAsync catches and continues from) would otherwise leave the
        // player disposed while its socket stays open with the packet handler still subscribed,
        // feeding client packets into the disposed player until the client gives up. And once the
        // player state advanced to Finished, the connection's own Disconnected -> DisconnectAsync
        // callback can no longer run the teardown either - so the disposal is the last place which
        // can still close it.
        if (this.Connection is { } connection)
        {
            this.Connection = null;
            connection.PacketReceived -= this.PacketReceivedAsync;
            connection.Disconnected -= this.DisconnectAsync;
            try
            {
                if (connection.Connected)
                {
                    await connection.DisconnectAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Error while disconnecting the connection of player {Player} during disposal.", this);
            }
            finally
            {
                connection.Dispose();
            }
        }

        try
        {
            await base.DisposeAsyncCore().ConfigureAwait(false);
        }
        finally
        {
            // The packet handlers are subscribed to the server-wide plugin manager; without this, every
            // connection ever accepted stays reachable from it, even one which never logged in.
            this.MainPacketHandler.Dispose();
        }
    }

    /// <summary>
    /// Is getting called when a packet got received from the connection of the player.
    /// </summary>
    /// <param name="sequence">The packet.</param>
    private async ValueTask PacketReceivedAsync(ReadOnlySequence<byte> sequence)
    {
        using var loggingScope = this.Logger.BeginScope(
            ("GameServer", this.GameServerContext.Id),
            ("Connection", this.Connection!),
            ("Account", this.GetAccountName()),
            ("Character", this.GetSelectedCharacterName()));

        Memory<byte> buffer = Memory<byte>.Empty;
        try
        {
            IMemoryOwner<byte>? owner = null;
            if (sequence.Length <= this._packetBuffer.Length)
            {
                sequence.CopyTo(this._packetBuffer);
                buffer = this._packetBuffer.AsMemory(0, this._packetBuffer.GetPacketSize());
            }
            else
            {
                owner = MemoryPool<byte>.Shared.Rent((int)sequence.Length);
                buffer = owner.Memory[..(int)sequence.Length];
                sequence.CopyTo(buffer.Span);
            }

            try
            {
                if (this.Logger.IsEnabled(LogLevel.Debug))
                {
                    this.Logger.LogDebug("[C->S] {0}", buffer.ToArray().AsString());
                }

                // HNMO's stack rules answer for this player while its request is handled (unlocked stack kinds).
                GameLogic.PlugIns.ItemStacks.ItemStackRules.CurrentPlayer = this;
                if (this.PlayerState.CurrentState.IsLoggedIn())
                {
                    await GameLogic.PlugIns.AntiCheat.AntiCheatPlugIn.NotifyClientPacketAsync(this).ConfigureAwait(false);
                }

                // K3 round 10 (SF-1): a packet queued behind an action whose commit lost its answer isn't handled; the player
                // is being disconnected without a save.
                await this.HandlePacketExclusiveAsync(() => this.MainPacketHandler.HandlePacketAsync(this, buffer)).ConfigureAwait(false);
            }
            finally
            {
                owner?.Dispose();
            }
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, $"Error while processing the message: {buffer.ToArray().AsString()}");
        }
    }

    private string GetAccountName()
    {
        var account = this.Account;
        if (account != null)
        {
            return account.LoginName;
        }

        return string.Empty;
    }

    private string GetSelectedCharacterName()
    {
        var character = this.SelectedCharacter;
        if (character != null)
        {
            return character.Name;
        }

        return string.Empty;
    }
}