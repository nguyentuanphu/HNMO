// <copyright file="BotAccountClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HNMO.DataModel;
using HNMO.Network;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ConnectServer;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using Microsoft.Extensions.Logging.Abstractions;
using Pipelines.Sockets.Unofficial;
using GuildJoinResponse = HNMO.Network.Packets.ServerToClient.GuildJoinResponse;

/// <summary>
/// A player of the test with real accounts. It knows the server only through the game port, as the game does, and keeps
/// what the server tells it, so that this can be compared with the saved data.
/// </summary>
internal sealed partial class BotAccountClient : IAsyncDisposable
{
    /// <summary>The first place of the bag; the ones before are worn items.</summary>
    internal const byte FirstBagSlot = 12;

    /// <summary>The number of places of the bag.</summary>
    internal const byte BagSize = 64;

    private const byte FailedMove = 0xFF;

    private static readonly byte[] ClientVersion = [0x32, 0x30, 0x34, 0x30, 0x34];
    private static readonly byte[] ClientSerial = Encoding.ASCII.GetBytes("k1Pk2jcET48mxL3b");
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(20);

    private readonly Lock _lock = new();
    private readonly Connection _connection;
    private readonly Dictionary<ItemStorageKind, SortedDictionary<byte, BotAccountItem>> _storages = [];
    private readonly Dictionary<ushort, ushort> _npcs = [];
    private readonly Dictionary<string, ushort> _players = new(StringComparer.Ordinal);
    private (ItemStorageKind Storage, byte Slot)? _moving;
    private bool? _hasMoved;
    private LoginResponse.LoginResult? _loginResult;
    private NpcWindowResponse.NpcWindow? _window;
    private ItemCraftingResult.CraftingResult? _mixResult;
    private TradeFinished.TradeResult? _tradeResult;
    private bool? _tradeAccepted;
    private bool _isAskedToTrade;
    private bool _hasSetTradeMoney;
    private bool _hasMixItems;
    private uint _offeredMoney;
    private int _offeredItems;
    private int _inventoryLists;
    private bool _isLoggedOut;
    private volatile bool _isDisconnected;

    private BotAccountClient(Connection connection)
    {
        this._connection = connection;
        connection.PacketReceived += this.OnPacketAsync;
        connection.Disconnected += () =>
        {
            this._isDisconnected = true;
            return ValueTask.CompletedTask;
        };
    }

    /// <summary>Gets the zen in the bag, as the server told it.</summary>
    public uint Money { get; private set; }

    /// <summary>Gets the zen in the vault, as the server told it.</summary>
    public uint VaultMoney { get; private set; }

    /// <summary>
    /// Connects to a game server as the game does: the connect server tells which one.
    /// </summary>
    /// <param name="connectServerPort">The port of the connect server on this computer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connected player.</returns>
    public static async Task<BotAccountClient> ConnectAsync(int connectServerPort, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AnswerTime);
        try
        {
            // The server tells players an address they can reach. From this computer it is always the local one.
            var port = await FindGameServerPortAsync(connectServerPort, timeout.Token).ConfigureAwait(false);
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            var pipe = SocketConnection.Create(socket);
            var encryption = new OpenSourceClientNetworkEncryptionFactoryPlugIn();
            var connection = new Connection(
                pipe,
                encryption.CreateDecryptor(pipe.Input, DataDirection.ServerToClient),
                encryption.CreateEncryptor(pipe.Output, DataDirection.ClientToServer),
                new NullLogger<Connection>());
            var client = new BotAccountClient(connection);
            _ = connection.BeginReceiveAsync();
            return client;
        }
        catch (Exception ex) when (ex is SocketException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new BotAccountTestException("The game port doesn't answer.", "Cổng vào game không trả lời.");
        }
    }

    /// <summary>
    /// Signs in and enters the game with a character.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="characterName">The character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, if the server says that the account is still signed in.</returns>
    public async Task<bool> TryEnterAsync(string loginName, string password, string characterName, CancellationToken cancellationToken)
    {
        // The game waits for the greeting of the server before it sends the password.
        await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        await this._connection.SendLoginLongPasswordAsync(Encrypt(loginName, 10), Encrypt(password, 20), (uint)Environment.TickCount, ClientVersion, ClientSerial).ConfigureAwait(false);
        await this.WaitAsync(() => this._loginResult is not null, "answer to the login", "trả lời đăng nhập", cancellationToken).ConfigureAwait(false);
        if (this._loginResult == LoginResponse.LoginResult.AccountAlreadyConnected)
        {
            return false;
        }

        if (this._loginResult != LoginResponse.LoginResult.Okay)
        {
            throw new BotAccountTestException($"The server refused the login: {this._loginResult}.", $"Máy chủ từ chối đăng nhập: {this._loginResult}.");
        }

        await this._connection.SendRequestCharacterListAsync(0).ConfigureAwait(false);
        await this._connection.SendSelectCharacterAsync(characterName).ConfigureAwait(false);
        await this.WaitAsync(() => this._inventoryLists > 0, "list of the bag", "danh sách đồ trong túi", cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Gets the items of a storage, as the server told them.
    /// </summary>
    /// <param name="storage">The storage.</param>
    /// <returns>The items, by their place.</returns>
    public IReadOnlyList<BotAccountItem> GetItems(ItemStorageKind storage = ItemStorageKind.Inventory)
    {
        lock (this._lock)
        {
            return [.. this.Get(storage).Values];
        }
    }

    /// <summary>
    /// Opens the window of an NPC next to the player.
    /// </summary>
    /// <param name="number">The number of the NPC.</param>
    /// <param name="window">The window it opens.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task TalkAsync(short number, NpcWindowResponse.NpcWindow window, CancellationToken cancellationToken)
    {
        await this.SendTalkAsync(number, cancellationToken).ConfigureAwait(false);
        await this.WaitAsync(() => this._window == window, "window of the NPC", "cửa sổ của NPC", cancellationToken).ConfigureAwait(false);

        // The items of the vault come right behind the window.
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Moves an item to the first place there which takes it.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="from">Where it is.</param>
    /// <param name="to">Where it shall go.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The item at its new place.</returns>
    public async Task<BotAccountItem> MoveAsync(BotAccountItem item, ItemStorageKind from, ItemStorageKind to, CancellationToken cancellationToken)
    {
        // A larger item covers more places than its own; then the server refuses, and the next place is tried. In the bag
        // it goes from the end, because everything new is put to its beginning.
        IEnumerable<byte> places = Enumerable.Range(to == ItemStorageKind.PlayerShop ? InventoryConstants.FirstStoreItemSlotIndex : 0, to == ItemStorageKind.Inventory ? BagSize : 32).Select(static i => (byte)i);
        if (to == ItemStorageKind.Inventory)
        {
            places = places.Reverse().Select(static i => (byte)(FirstBagSlot + i));
        }

        foreach (var place in places)
        {
            lock (this._lock)
            {
                if (this.Get(to).ContainsKey(place))
                {
                    continue;
                }

                this._moving = (from, item.Slot);
                this._hasMoved = null;
            }

            await this._connection.SendItemMoveRequestExtendedAsync(from, item.Slot, to, place).ConfigureAwait(false);
            await this.WaitAsync(() => this._hasMoved is not null, "answer to the move of an item", "trả lời khi chuyển đồ", cancellationToken).ConfigureAwait(false);
            if (this._hasMoved == true)
            {
                return item with { Slot = place };
            }
        }

        throw new BotAccountTestException($"The server refused to move the item {item}.", $"Máy chủ không cho chuyển món đồ {item}.");
    }

    /// <summary>Puts zen into the vault, or takes it out.</summary>
    /// <param name="direction">The direction.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task MoveVaultMoneyAsync(VaultMoveMoneyRequest.VaultMoneyMoveDirection direction, uint amount, CancellationToken cancellationToken)
    {
        var expected = direction == VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault ? this.VaultMoney + amount : this.VaultMoney - amount;
        await this._connection.SendVaultMoveMoneyRequestAsync(direction, amount).ConfigureAwait(false);
        await this.WaitAsync(() => this.VaultMoney == expected, "zen of the vault", "số zen trong kho", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Closes the vault.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task CloseVaultAsync(CancellationToken cancellationToken)
    {
        await HNMO.Network.Packets.ClientToServer.ConnectionExtensions.SendVaultClosedAsync(this._connection).ConfigureAwait(false);
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Mixes what is in the machine, and takes everything out of it afterwards.</summary>
    /// <param name="mixNumber">The number of the mix.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How it ended.</returns>
    public async Task<ItemCraftingResult.CraftingResult> MixAsync(byte mixNumber, CancellationToken cancellationToken)
    {
        lock (this._lock)
        {
            this._mixResult = null;
            this._hasMixItems = false;
        }

        await this._connection.SendChaosMachineMixRequestAsync((ChaosMachineMixRequest.ChaosMachineMixType)mixNumber, 0).ConfigureAwait(false);
        await this.WaitAsync(() => this._mixResult is not null && this._hasMixItems, "result of the mix", "kết quả ép đồ", cancellationToken).ConfigureAwait(false);
        foreach (var item in this.GetItems(ItemStorageKind.ChaosMachine))
        {
            await this.MoveAsync(item, ItemStorageKind.ChaosMachine, ItemStorageKind.Inventory, cancellationToken).ConfigureAwait(false);
        }

        await this._connection.SendCraftingDialogCloseRequestAsync().ConfigureAwait(false);
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
        return this._mixResult!.Value;
    }

    /// <summary>Opens a trade with the other player.</summary>
    /// <param name="partner">The other player.</param>
    /// <param name="partnerName">The name of its character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task OpenTradeAsync(BotAccountClient partner, string partnerName, CancellationToken cancellationToken)
    {
        var id = await this.FindPlayerAsync(partnerName, cancellationToken).ConfigureAwait(false);
        this.ResetTrade();
        partner.ResetTrade();
        await this._connection.SendTradeRequestAsync(id).ConfigureAwait(false);
        await partner.WaitAsync(() => partner._isAskedToTrade, "trade request", "lời mời giao dịch", cancellationToken).ConfigureAwait(false);
        await partner._connection.SendTradeRequestResponseAsync(true).ConfigureAwait(false);
        await this.WaitAsync(() => this._tradeAccepted == true, "trade window", "cửa sổ giao dịch", cancellationToken).ConfigureAwait(false);
        await partner.WaitAsync(() => partner._tradeAccepted == true, "trade window", "cửa sổ giao dịch", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Offers an item and zen in the open trade, and waits until the other player sees them.</summary>
    /// <param name="partner">The other player.</param>
    /// <param name="item">The item.</param>
    /// <param name="money">The zen.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task OfferAsync(BotAccountClient partner, BotAccountItem item, uint money, CancellationToken cancellationToken)
    {
        await this.MoveAsync(item, ItemStorageKind.Inventory, ItemStorageKind.Trade, cancellationToken).ConfigureAwait(false);
        await partner.WaitAsync(() => partner._offeredItems > 0, "offered item", "món đồ được đưa ra", cancellationToken).ConfigureAwait(false);
        if (money > 0)
        {
            await this._connection.SendSetTradeMoneyAsync(money).ConfigureAwait(false);
            await this.WaitAsync(() => this._hasSetTradeMoney, "answer to the offered zen", "trả lời khi đưa zen", cancellationToken).ConfigureAwait(false);
            await partner.WaitAsync(() => partner._offeredMoney == money, "offered zen", "số zen được đưa ra", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Presses OK on both sides and waits for the end of the trade.</summary>
    /// <param name="partner">The other player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task FinishTradeAsync(BotAccountClient partner, CancellationToken cancellationToken)
    {
        foreach (var client in (BotAccountClient[])[this, partner])
        {
            lock (client._lock)
            {
                client._inventoryLists = 0;
            }

            await client._connection.SendTradeButtonStateChangeAsync(TradeButtonState.Checked).ConfigureAwait(false);
        }

        foreach (var client in (BotAccountClient[])[this, partner])
        {
            await client.WaitForTradeEndAsync(TradeFinished.TradeResult.Success, cancellationToken).ConfigureAwait(false);
            await client.WaitAsync(() => client._inventoryLists > 0, "bag after the trade", "túi đồ sau giao dịch", cancellationToken).ConfigureAwait(false);
            await client.SettleAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Waits until the trade ended.</summary>
    /// <param name="expected">How it has to end.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task WaitForTradeEndAsync(TradeFinished.TradeResult expected, CancellationToken cancellationToken)
    {
        await this.WaitAsync(() => this._tradeResult is not null, "end of the trade", "kết thúc giao dịch", cancellationToken).ConfigureAwait(false);
        if (this._tradeResult != expected)
        {
            throw new BotAccountTestException($"The trade ended with {this._tradeResult} instead of {expected}.", $"Giao dịch kết thúc với {this._tradeResult} thay vì {expected}.");
        }
    }

    /// <summary>Leaves the game with the menu, as a player does.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task LogOutAsync(CancellationToken cancellationToken)
    {
        await this._connection.SendLogOutAsync(LogOutType.CloseGame).ConfigureAwait(false);
        await this.WaitAsync(() => this._isLoggedOut || this._isDisconnected, "logout", "đăng xuất", cancellationToken).ConfigureAwait(false);
        await this.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Waits until everything the server has sent is read.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task SettleAsync(CancellationToken cancellationToken) => Task.Delay(500, cancellationToken);

    /// <summary>Cuts the connection without a word, as a lost internet connection does.</summary>
    /// <returns>The task.</returns>
    public async ValueTask DisposeAsync()
    {
        await this._connection.DisconnectAsync().ConfigureAwait(false);
        this._connection.Dispose();
    }

    /// <summary>Reads what the server sent.</summary>
    /// <param name="data">The packet.</param>
    internal void Read(byte[] data)
    {
        lock (this._lock)
        {
            var isLong = data[0] is 0xC2 or 0xC4;
            var code = data[isLong ? 3 : 2];
            if (isLong)
            {
                this.ReadLong(data, code);
            }
            else
            {
                this.ReadShort(data, code);
            }
        }
    }

    private static async Task<int> FindGameServerPortAsync(int connectServerPort, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, connectServerPort, cancellationToken).ConfigureAwait(false);
        var stream = client.GetStream();
        await using var streamScope = stream.ConfigureAwait(false);
        await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false); // its greeting

        var listRequest = new byte[ServerListRequest.Length];
        _ = new ServerListRequest(listRequest);
        await stream.WriteAsync(listRequest, cancellationToken).ConfigureAwait(false);
        ServerListResponse list = (await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false)).AsMemory();
        if (list.ServerCount == 0)
        {
            throw new BotAccountTestException("No game server is on.", "Chưa có máy chủ game nào đang bật.");
        }

        var infoRequest = new byte[ConnectionInfoRequest.Length];
        _ = new ConnectionInfoRequest(infoRequest) { ServerId = Enumerable.Range(0, list.ServerCount).Min(i => list[i].ServerId) };
        await stream.WriteAsync(infoRequest, cancellationToken).ConfigureAwait(false);
        ConnectionInfo info = (await ReadPacketAsync(stream, cancellationToken).ConfigureAwait(false)).AsMemory();
        return info.Port;
    }

    private static async Task<byte[]> ReadPacketAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[3];
        await stream.ReadExactlyAsync(header.AsMemory(0, 2), cancellationToken).ConfigureAwait(false);
        var headerSize = 2;
        int length = header[1];
        if (header[0] is 0xC2 or 0xC4)
        {
            await stream.ReadExactlyAsync(header.AsMemory(2, 1), cancellationToken).ConfigureAwait(false);
            length = (header[1] << 8) | header[2];
            headerSize = 3;
        }

        var packet = new byte[length];
        header.AsSpan(0, headerSize).CopyTo(packet);
        await stream.ReadExactlyAsync(packet.AsMemory(headerSize), cancellationToken).ConfigureAwait(false);
        return packet;
    }

    private static Memory<byte> Encrypt(string value, int length)
    {
        var buffer = new byte[length];
        Encoding.ASCII.GetBytes(value).AsSpan(0, Math.Min(value.Length, length)).CopyTo(buffer);
        new Xor3Encryptor(0).Encrypt(buffer);
        return buffer;
    }

    private async Task SendTalkAsync(short number, CancellationToken cancellationToken)
    {
        await this.WaitAsync(() => this._npcs.ContainsKey((ushort)number), "NPC next to the player", "NPC ở gần nhân vật", cancellationToken).ConfigureAwait(false);
        ushort id;
        lock (this._lock)
        {
            id = this._npcs[(ushort)number];
            this._window = null;
            this.Get(ItemStorageKind.ChaosMachine).Clear();
        }

        await this._connection.SendTalkToNpcRequestAsync(id).ConfigureAwait(false);
    }

    private ValueTask OnPacketAsync(ReadOnlySequence<byte> packet)
    {
        this.Read(packet.ToArray());
        return ValueTask.CompletedTask;
    }

    private void ReadLong(byte[] data, byte code)
    {
        switch (code)
        {
            case 0xF3 when data[4] == CharacterInventory.SubCode:
                this.ReadItems(ItemStorageKind.Inventory, data.AsSpan(6), data[5]);
                this._inventoryLists++;
                break;
            case 0x31:
                var storage = data[4] == (byte)StoreItemList.ItemWindow.Normal ? ItemStorageKind.Vault : ItemStorageKind.ChaosMachine;
                this.ReadItems(storage, data.AsSpan(6), data[5]);
                this._hasMixItems |= storage == ItemStorageKind.ChaosMachine;
                break;
            case 0x13:
                AddNpcsToScope npcs = data.AsMemory();
                for (var i = 0; i < npcs.NpcCount; i++)
                {
                    this._npcs[npcs[i].TypeNumber] = (ushort)(npcs[i].Id & 0x7FFF);
                }

                break;
            case 0x12:
                AddCharacterToScopeExtended player = data.AsMemory();
                this._players[player.Name] = (ushort)(player.Id & 0x7FFF);
                break;
            case 0x3F when data[4] == PlayerShopItemListExtended.SubCode:
                this._storeItems = ((PlayerShopItemListExtended)data.AsMemory()).ItemCount;
                break;
            case 0x65:
                this.ReadGuilds(data.AsMemory());
                break;
        }
    }

    private void ReadShort(byte[] data, byte code)
    {
        switch (code)
        {
            case 0xF1 when data[3] == GameServerEntered.SubCode:
                this._id = (ushort)(((GameServerEntered)data.AsMemory()).PlayerId & 0x7FFF);
                break;
            case 0xF1 when data[3] == LoginResponse.SubCode:
                this._loginResult = new LoginResponse(data).Success;
                break;
            case 0xF1 when data[3] == LogoutResponse.SubCode:
                this._isLoggedOut = true;
                break;
            case 0xF3 when data[3] == CharacterInformationExtended.SubCode:
                CharacterInformationExtended character = data.AsMemory();
                this.Money = character.Money;
                this.Points = character.LevelUpPoints;
                break;
            case 0xF3 when data[3] == InventoryItemUpgraded.SubCode:
                this.Get(ItemStorageKind.Inventory)[data[4]] = BotAccountItem.Read(data[4], data.AsSpan(5), out _);
                this._upgradedSlot = data[4];
                break;
            case 0x22 when data[3] == InventoryMoneyUpdate.SubCode:
                this.Money = ((InventoryMoneyUpdate)data.AsMemory()).Money;
                break;
            case 0x22 when data[3] < 0xFD && data.Length > 8:
                this.Get(ItemStorageKind.Inventory)[data[3]] = BotAccountItem.Read(data[3], data.AsSpan(4), out _);
                break;
            case 0x24:
                this.ReadMove(data);
                break;
            case 0x28:
                this.Get(ItemStorageKind.Inventory).Remove(data[3]);
                break;
            case 0x2A when this.Get(ItemStorageKind.Inventory).TryGetValue(data[3], out var changed):
                this.Get(ItemStorageKind.Inventory)[data[3]] = changed with { Durability = data[4] };
                break;
            case 0x30:
                this._window = (NpcWindowResponse.NpcWindow)data[3];
                break;
            case 0x36:
                this._isAskedToTrade = true;
                break;
            case 0x37:
                this._tradeAccepted = data[3] == 1;
                break;
            case 0x39:
                this._offeredItems++;
                break;
            case 0x3A:
                this._hasSetTradeMoney = true;
                break;
            case 0x3B:
                this._offeredMoney = ((TradeMoneyUpdate)data.AsMemory()).MoneyAmount;
                break;
            case 0x3D:
                this._tradeResult = (TradeFinished.TradeResult)data[3];
                break;
            case 0x3F:
                this.ReadStore(data);
                break;
            case 0x40:
                this._requester = ((PartyRequest)data.AsMemory()).RequesterId;
                break;
            case 0x42 when data[3] == PartyList.SubCode:
                this.ReadParty(data.AsMemory());
                break;
            case 0x43:
                this._party = [];
                break;
            case 0x50:
                this._requester = ((HNMO.Network.Packets.ServerToClient.GuildJoinRequest)data.AsMemory()).RequesterId;
                break;
            case 0x51:
                this._joinResult = (GuildJoinResponse.GuildJoinRequestResult)data[3];
                break;
            case 0x56:
                this._isGuildMade = ((GuildCreationResult)data.AsMemory()).Success;
                break;
            case 0x5D when (((GuildMemberLeftGuild)data.AsMemory()).PlayerId & 0x7FFF) == this._id:
                this.GuildRole = null;
                break;
            case 0x81 when data[3] == 1:
                VaultMoneyUpdate money = data.AsMemory();
                this.VaultMoney = money.VaultMoney;
                this.Money = money.InventoryMoney;
                break;
            case 0x86:
                this._mixResult = (ItemCraftingResult.CraftingResult)data[3];
                break;
            case 0xA1:
                this._hasQuestDialog = true;
                break;
            case 0xA2:
                this._answeredQuest = data[3];
                break;
            case 0xA3:
                this.ReadQuestReward(data.AsMemory());
                break;
            case 0xD2:
                this.ReadShop(data);
                break;
        }
    }

    private void ReadMove(byte[] data)
    {
        if (this._moving is not { } from)
        {
            return;
        }

        this._moving = null;
        this._hasMoved = data[3] != FailedMove;
        if (this._hasMoved == true)
        {
            this.Get(from.Storage).Remove(from.Slot);
            this.Get((ItemStorageKind)data[3])[data[4]] = BotAccountItem.Read(data[4], data.AsSpan(5), out _);
        }
    }

    private void ReadItems(ItemStorageKind storage, ReadOnlySpan<byte> data, int count)
    {
        var items = this.Get(storage);
        items.Clear();
        for (var i = 0; i < count; i++)
        {
            var item = BotAccountItem.Read(data[0], data[1..], out var length);
            items[item.Slot] = item;
            data = data[(1 + length)..];
        }
    }

    private SortedDictionary<byte, BotAccountItem> Get(ItemStorageKind storage)
    {
        // The personal store is a part of the bag with places of its own.
        storage = storage == ItemStorageKind.PlayerShop ? ItemStorageKind.Inventory : storage;
        if (!this._storages.TryGetValue(storage, out var items))
        {
            this._storages[storage] = items = [];
        }

        return items;
    }

    private void ResetTrade()
    {
        lock (this._lock)
        {
            this._isAskedToTrade = false;
            this._tradeAccepted = null;
            this._tradeResult = null;
            this._hasSetTradeMoney = false;
            this._offeredMoney = 0;
            this._offeredItems = 0;
            this.Get(ItemStorageKind.Trade).Clear();
        }
    }

    private async Task WaitAsync(Func<bool> condition, string english, string vietnamese, CancellationToken cancellationToken)
    {
        var end = DateTime.UtcNow + AnswerTime;
        while (true)
        {
            lock (this._lock)
            {
                if (condition())
                {
                    return;
                }
            }

            if (this._isDisconnected)
            {
                throw new BotAccountTestException($"The server closed the connection (expected: {english}).", $"Máy chủ đã ngắt kết nối (đang chờ: {vietnamese}).");
            }

            if (DateTime.UtcNow > end)
            {
                throw new BotAccountTestException($"The server didn't send this in time: {english}.", $"Máy chủ không gửi kịp: {vietnamese}.");
            }

            await Task.Delay(25, cancellationToken).ConfigureAwait(false);
        }
    }
}
