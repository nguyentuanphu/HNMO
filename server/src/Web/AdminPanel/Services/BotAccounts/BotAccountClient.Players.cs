// <copyright file="BotAccountClient.Players.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.Threading;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using GuildJoinResponse = HNMO.Network.Packets.ServerToClient.GuildJoinResponse;

/// <content>
/// What players do with each other, and the shop, the jewels and the quests.
/// </content>
internal sealed partial class BotAccountClient
{
    private const uint WCoinC = 508;
    private const byte BoughtItems = (byte)'S';

    private readonly List<(uint Index, uint Price)> _boughtProducts = [];
    private IReadOnlyList<string> _party = [];
    private ushort _id;
    private ushort? _requester;
    private bool? _isGuildMade;
    private GuildJoinResponse.GuildJoinRequestResult? _joinResult;
    private PlayerShopSetItemPriceResponse.ItemPriceSetResult? _priceResult;
    private bool? _isStoreOpen;
    private int? _storeItems;
    private PlayerShopBuyResultExtended.ResultKind? _buyResult;
    private byte? _upgradedSlot;
    private bool? _isShopAllowed;
    private CashShopItemBuyResult.CashShopBuyResult? _shopResult;
    private CashShopStorageItemConsumeResult.CashShopConsumeResult? _useResult;
    private int? _boughtCount;
    private bool _hasQuestDialog;
    private byte? _answeredQuest;

    /// <summary>Gets the names of the party members, as the server told them.</summary>
    public IReadOnlyList<string> Party
    {
        get
        {
            lock (this._lock)
            {
                return this._party;
            }
        }
    }

    /// <summary>Gets the position in the guild; <c>null</c> without a guild.</summary>
    public GuildMemberRole? GuildRole { get; private set; }

    /// <summary>Gets the points which the character can still spend.</summary>
    public int Points { get; private set; }

    /// <summary>Gets the number of the class, if it changed since the player signed in.</summary>
    public int? NewClass { get; private set; }

    /// <summary>Gets the WCoinC, if the player had the shop open since it signed in.</summary>
    public long? Coins { get; private set; }

    /// <summary>Invites a player into the party, and waits until both see each other in it.</summary>
    /// <param name="other">The other player.</param>
    /// <param name="otherName">The name of its character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task InviteToPartyAsync(BotAccountClient other, string otherName, CancellationToken cancellationToken)
    {
        var id = await this.FindPlayerAsync(otherName, cancellationToken).ConfigureAwait(false);
        other._requester = null;
        await this._connection.SendPartyInviteRequestAsync(id).ConfigureAwait(false);
        await other.WaitAsync(() => other._requester is not null, "party request", "lời mời vào tổ đội", cancellationToken).ConfigureAwait(false);
        await other._connection.SendPartyInviteResponseAsync(true, other._requester!.Value).ConfigureAwait(false);
        await this.WaitAsync(() => this._party.Contains(otherName), "party list", "danh sách tổ đội", cancellationToken).ConfigureAwait(false);
        await other.WaitAsync(() => other._party.Contains(otherName), "party list", "danh sách tổ đội", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Leaves the party.</summary>
    /// <param name="name">The name of the own character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task LeavePartyAsync(string name, CancellationToken cancellationToken)
    {
        await this._connection.SendPartyPlayerKickRequestAsync((byte)this.Party.ToList().IndexOf(name)).ConfigureAwait(false);
        await this.WaitForPartyAsync(0, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the party has this number of members.</summary>
    /// <param name="count">The number.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task WaitForPartyAsync(int count, CancellationToken cancellationToken)
        => this.WaitAsync(() => this._party.Count == count, $"party of {count}", $"tổ đội {count} người", cancellationToken);

    /// <summary>Founds a guild.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, if the server refused it.</returns>
    public async Task<bool> TryMakeGuildAsync(string name, CancellationToken cancellationToken)
    {
        this._isGuildMade = null;
        await this._connection.SendGuildCreateRequestAsync(name, new byte[32]).ConfigureAwait(false);
        await this.WaitAsync(() => this._isGuildMade is not null, "answer to the new guild", "trả lời khi lập hội", cancellationToken).ConfigureAwait(false);
        if (this._isGuildMade != true)
        {
            return false;
        }

        await this.WaitForGuildAsync(GuildMemberRole.GuildMaster, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Asks a guild master for the membership; the guild master accepts.</summary>
    /// <param name="master">The guild master.</param>
    /// <param name="masterName">The name of its character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task JoinGuildAsync(BotAccountClient master, string masterName, CancellationToken cancellationToken)
    {
        var id = await this.FindPlayerAsync(masterName, cancellationToken).ConfigureAwait(false);
        master._requester = null;
        this._joinResult = null;
        await HNMO.Network.Packets.ClientToServer.ConnectionExtensions.SendGuildJoinRequestAsync(this._connection, id).ConfigureAwait(false);
        await master.WaitAsync(() => master._requester is not null, "request to join the guild", "lời xin vào hội", cancellationToken).ConfigureAwait(false);
        await master._connection.SendGuildJoinResponseAsync(true, master._requester!.Value).ConfigureAwait(false);
        await this.WaitAsync(() => this._joinResult is not null, "answer of the guild master", "trả lời của chủ hội", cancellationToken).ConfigureAwait(false);
        if (this._joinResult != GuildJoinResponse.GuildJoinRequestResult.Accepted)
        {
            throw new BotAccountTestException($"The guild didn't take the player: {this._joinResult}.", $"Không vào được hội: {this._joinResult}.");
        }

        await this.WaitForGuildAsync(GuildMemberRole.NormalMember, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Leaves the guild. When its master leaves, the guild ends.</summary>
    /// <param name="name">The name of the own character.</param>
    /// <param name="password">The password of the account; the server asks for it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task LeaveGuildAsync(string name, string password, CancellationToken cancellationToken)
    {
        await this._connection.SendGuildKickPlayerRequestAsync(name, password).ConfigureAwait(false);
        await this.WaitForGuildAsync(null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits until the player has this position in a guild.</summary>
    /// <param name="role">The position; <c>null</c> for no guild.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public Task WaitForGuildAsync(GuildMemberRole? role, CancellationToken cancellationToken)
        => this.WaitAsync(() => this.GuildRole == role, $"position in the guild ({role?.ToString() ?? "none"})", $"chức vụ trong hội ({role?.ToString() ?? "không có"})", cancellationToken);

    /// <summary>Puts items into the personal store and opens it.</summary>
    /// <param name="items">The items with their prices in zen.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The items at their places in the store.</returns>
    public async Task<IReadOnlyList<BotAccountItem>> OpenStoreAsync(IEnumerable<(BotAccountItem Item, uint Price)> items, CancellationToken cancellationToken)
    {
        var result = new List<BotAccountItem>();
        foreach (var (item, price) in items)
        {
            var moved = await this.MoveAsync(item, ItemStorageKind.Inventory, ItemStorageKind.PlayerShop, cancellationToken).ConfigureAwait(false);
            this._priceResult = null;
            await this._connection.SendPlayerShopSetItemPriceExtendedAsync(price, 0, 0, moved.Slot).ConfigureAwait(false);
            await this.WaitAsync(() => this._priceResult is not null, "answer to the price", "trả lời khi đặt giá", cancellationToken).ConfigureAwait(false);
            if (this._priceResult != PlayerShopSetItemPriceResponse.ItemPriceSetResult.Success)
            {
                throw new BotAccountTestException($"The server refused the price: {this._priceResult}.", $"Máy chủ không nhận giá bán: {this._priceResult}.");
            }

            result.Add(moved);
        }

        this._isStoreOpen = null;
        await this._connection.SendPlayerShopOpenAsync("test").ConfigureAwait(false);
        await this.WaitAsync(() => this._isStoreOpen == true, "open store", "gian hàng mở ra", cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Looks into the store of another player.</summary>
    /// <param name="sellerName">The name of the seller's character.</param>
    /// <param name="count">How many items have to be there.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task LookIntoStoreAsync(string sellerName, int count, CancellationToken cancellationToken)
    {
        var id = await this.FindPlayerAsync(sellerName, cancellationToken).ConfigureAwait(false);
        this._storeItems = null;
        await this._connection.SendPlayerShopItemListRequestAsync(id, sellerName).ConfigureAwait(false);
        await this.WaitAsync(() => this._storeItems == count, $"store with {count} items", $"gian hàng có {count} món", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Buys an item from the store of another player.</summary>
    /// <param name="sellerName">The name of the seller's character.</param>
    /// <param name="slot">The place of the item in the store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, if the server refused it.</returns>
    public async Task<bool> TryBuyAsync(string sellerName, byte slot, CancellationToken cancellationToken)
    {
        var id = await this.FindPlayerAsync(sellerName, cancellationToken).ConfigureAwait(false);
        this._buyResult = null;
        await this._connection.SendPlayerShopItemBuyRequestAsync(id, sellerName, slot).ConfigureAwait(false);
        await this.WaitAsync(() => this._buyResult is not null, "answer of the store", "trả lời khi mua ở gian hàng", cancellationToken).ConfigureAwait(false);
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
        return this._buyResult == PlayerShopBuyResultExtended.ResultKind.Success;
    }

    /// <summary>Uses a jewel on an item, and waits until the item changed.</summary>
    /// <param name="jewel">The jewel.</param>
    /// <param name="item">The item.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task UseJewelAsync(BotAccountItem jewel, BotAccountItem item, CancellationToken cancellationToken)
    {
        this._upgradedSlot = null;
        await this._connection.SendConsumeItemRequestAsync(jewel.Slot, item.Slot, default).ConfigureAwait(false);
        await this.WaitAsync(() => this._upgradedSlot == item.Slot, "item with the jewel", "món đồ sau khi ép ngọc", cancellationToken).ConfigureAwait(false);
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Opens the cash shop and asks for the coins.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c>, if it is off.</returns>
    public async Task<bool> TryOpenShopAsync(CancellationToken cancellationToken)
    {
        this._isShopAllowed = null;
        await this._connection.SendCashShopOpenStateAsync(false).ConfigureAwait(false);
        await this.WaitAsync(() => this._isShopAllowed is not null, "answer of the cash shop", "trả lời của cửa hàng", cancellationToken).ConfigureAwait(false);
        if (this._isShopAllowed != true)
        {
            return false;
        }

        await this.AskForCoinsAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Buys in the open cash shop, takes the item into the bag and closes the shop.</summary>
    /// <param name="package">The number of the package.</param>
    /// <param name="product">The number of the price option.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task BuyInShopAsync(int package, int product, CancellationToken cancellationToken)
    {
        this._shopResult = null;
        await this._connection.SendCashShopItemBuyRequestAsync((uint)package, 0, (uint)product, 0, WCoinC, 0).ConfigureAwait(false);
        await this.WaitAsync(() => this._shopResult is not null, "answer to the purchase", "trả lời khi mua ở cửa hàng", cancellationToken).ConfigureAwait(false);
        if (this._shopResult != CashShopItemBuyResult.CashShopBuyResult.Success)
        {
            throw new BotAccountTestException($"The cash shop refused the purchase: {this._shopResult}.", $"Cửa hàng không bán: {this._shopResult}.");
        }

        await this.AskForCoinsAsync(cancellationToken).ConfigureAwait(false);
        lock (this._lock)
        {
            this._boughtProducts.Clear();
            this._boughtCount = null;
        }

        await this._connection.SendCashShopStorageListRequestAsync(1, BoughtItems).ConfigureAwait(false);
        await this.WaitAsync(() => this._boughtCount > 0 && this._boughtProducts.Count == this._boughtCount, "bought item", "món vừa mua", cancellationToken).ConfigureAwait(false);
        this._useResult = null;
        var (index, price) = this._boughtProducts[^1];
        await this._connection.SendCashShopStorageItemConsumeRequestAsync(index, price, 0, 0).ConfigureAwait(false);
        await this.WaitAsync(() => this._useResult is not null, "answer to taking the bought item", "trả lời khi lấy món vừa mua", cancellationToken).ConfigureAwait(false);
        if (this._useResult != CashShopStorageItemConsumeResult.CashShopConsumeResult.Success)
        {
            throw new BotAccountTestException($"The bought item can't be taken: {this._useResult}.", $"Không lấy được món vừa mua: {this._useResult}.");
        }

        await this._connection.SendCashShopOpenStateAsync(true).ConfigureAwait(false);
        await this.SettleAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts a quest at the NPC next to the player and hands in what it asks for.</summary>
    /// <param name="npc">The number of the NPC.</param>
    /// <param name="quest">The number of the quest.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task DoQuestAsync(short npc, byte quest, CancellationToken cancellationToken)
    {
        if (!this._hasQuestDialog)
        {
            await this.SendTalkAsync(npc, cancellationToken).ConfigureAwait(false);
            await this.WaitAsync(() => this._hasQuestDialog, "quest window of the NPC", "cửa sổ nhiệm vụ của NPC", cancellationToken).ConfigureAwait(false);
        }

        foreach (var state in (LegacyQuestState[])[LegacyQuestState.Active, LegacyQuestState.Complete])
        {
            this._answeredQuest = null;
            await this._connection.SendLegacyQuestStateSetRequestAsync(quest, state).ConfigureAwait(false);
            await this.WaitAsync(() => this._answeredQuest == quest, "answer to the quest", "trả lời của nhiệm vụ", cancellationToken).ConfigureAwait(false);
            await this.SettleAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task AskForCoinsAsync(CancellationToken cancellationToken)
    {
        this.Coins = null;
        await this._connection.SendCashShopPointInfoRequestAsync().ConfigureAwait(false);
        await this.WaitAsync(() => this.Coins is not null, "coins", "số coin", cancellationToken).ConfigureAwait(false);
    }

    private async Task<ushort> FindPlayerAsync(string name, CancellationToken cancellationToken)
    {
        await this.WaitAsync(() => this._players.ContainsKey(name), "other test player", "nhân vật thử còn lại", cancellationToken).ConfigureAwait(false);
        lock (this._lock)
        {
            return this._players[name];
        }
    }

    private void ReadGuilds(AssignCharacterToGuild guilds)
    {
        for (var i = 0; i < guilds.PlayerCount; i++)
        {
            if ((guilds[i].PlayerId & 0x7FFF) == this._id)
            {
                this.GuildRole = guilds[i].Role;
            }
        }
    }

    private void ReadParty(PartyList party)
        => this._party = [.. Enumerable.Range(0, party.Count).Select(i => party[i].Name)];

    private void ReadStore(byte[] data)
    {
        switch (data[3])
        {
            case 0x01:
                this._priceResult = ((PlayerShopSetItemPriceResponse)data.AsMemory()).Result;
                break;
            case 0x02:
                this._isStoreOpen = ((PlayerShopOpenSuccessful)data.AsMemory()).Success;
                break;
            case 0x06:
                PlayerShopBuyResultExtended result = data.AsMemory();
                if (result.Result == PlayerShopBuyResultExtended.ResultKind.Success)
                {
                    this.Get(ItemStorageKind.Inventory)[result.ItemSlot] = BotAccountItem.Read(result.ItemSlot, result.ItemData, out _);
                }

                this._buyResult = result.Result;
                break;
        }
    }

    private void ReadShop(byte[] data)
    {
        switch (data[3])
        {
            case 0x01:
                this.Coins = (long)((CashShopPointInfo)data.AsMemory()).WCoinC;
                break;
            case 0x02:
                this._isShopAllowed = ((CashShopOpenStateResponse)data.AsMemory()).IsAllowed;
                break;
            case 0x03:
                this._shopResult = ((CashShopItemBuyResult)data.AsMemory()).Result;
                break;
            case 0x06:
                this._boughtCount = ((CashShopStorageListResponse)data.AsMemory()).PageItemCount;
                break;
            case 0x0B:
                this._useResult = ((CashShopStorageItemConsumeResult)data.AsMemory()).Result;
                break;
            case 0x0D:
                CashShopStorageItem item = data.AsMemory();
                this._boughtProducts.Add((item.StorageIndex, item.PriceSequence));
                break;
        }
    }

    private void ReadQuestReward(LegacyQuestReward reward)
    {
        if ((reward.PlayerId & 0x7FFF) != this._id)
        {
            return;
        }

        switch (reward.Reward)
        {
            case LegacyQuestReward.QuestRewardType.LevelUpPoints:
                this.Points += reward.Count;
                break;
            case LegacyQuestReward.QuestRewardType.CharacterEvolutionFirstToSecond:
                this.NewClass = reward.Count >> 3;
                break;
        }
    }
}
