// <copyright file="HnmoPacketRateLimiterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.IO.Pipelines;
using System.Threading;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.PlayerShop;
using HNMO.GameServer.MessageHandler.Trade;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.PlayerShop;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;
using BasicModel = HNMO.Persistence.BasicModel;
using TradeButtonState = HNMO.GameLogic.Views.Trade.TradeButtonState;

/// <summary>The per-player limit on HNMO's own packets.</summary>
[TestFixture]
public class HnmoPacketRateLimiterTest
{
    /// <summary>A burst is allowed, a loop is cut off, and the bucket refills with time.</summary>
    [Test]
    public async Task ABurstPassesALoopIsCutOffAndTimeRefillsAsync()
    {
        long now = 1_000;
        var limiter = new HnmoPacketRateLimiter(() => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var allowed = Enumerable.Range(0, 100).Count(_ => limiter.TryTake(player));
        Assert.That(allowed, Is.EqualTo(HnmoPacketRateLimiter.Burst), "a client in a loop gets the burst, then nothing");

        now += 1_000;
        allowed = Enumerable.Range(0, 100).Count(_ => limiter.TryTake(player));
        Assert.That(allowed, Is.EqualTo((int)HnmoPacketRateLimiter.PerSecond), "one second refills one second's worth");

        now += 60_000;
        allowed = Enumerable.Range(0, 100).Count(_ => limiter.TryTake(player));
        Assert.That(allowed, Is.EqualTo(HnmoPacketRateLimiter.Burst), "a long pause refills only up to the burst");
    }

    /// <summary>Normal play (a few packets a second) is never refused, and players don't share a bucket.</summary>
    [Test]
    public async Task NormalPlayIsNeverRefusedAndPlayersAreSeparateAsync()
    {
        long now = 0;
        var limiter = new HnmoPacketRateLimiter(() => now);
        var first = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var second = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        for (var i = 0; i < 600; i++)
        {
            now += 200;
            Assert.That(limiter.TryTake(first), Is.True, $"packet {i} at five a second");
        }

        while (limiter.TryTake(first))
        {
        }

        Assert.That(limiter.TryTake(second), Is.True, "another player's bucket is full");
    }

    /// <summary>NPC buy and sell handlers enforce per-player burst caps (10) while still returning normal failure packets.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NpcBuyAndSellHandlersRateLimitFloodsPerPlayerAsync()
    {
        var first = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var second = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var storeItem = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition
            {
                Group = 14,
                Number = 0,
                Width = 1,
                Height = 1,
                Durability = 1,
                Value = 500,
                IsSellableToNpc = false,
                PriceDefinition = new BasicModel.ItemPriceDefinition { BasePriceFormula = "value" },
            },
            ItemSlot = 0,
            Durability = 1,
        };
        var merchantStore = new BasicModel.ItemStorage();
        merchantStore.Items.Add(storeItem);
        first.OpenedNpc = new HNMO.GameLogic.NPC.NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { MerchantStore = merchantStore }, null!);
        first.Money = 0;

        var buyHandler = new BuyNpcItemHandlerPlugIn();
        var buyPacket = (Memory<byte>)new BuyItemFromNpcRequest(new byte[BuyItemFromNpcRequest.Length]);
        for (var i = 0; i < 20; i++)
        {
            await buyHandler.HandlePacketAsync(first, buyPacket).ConfigureAwait(false);
        }

        await buyHandler.HandlePacketAsync(second, buyPacket).ConfigureAwait(false);
        Mock.Get(first.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.AtLeast(10));
        Mock.Get(first.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.AtMost(12));
        Mock.Get(first.ViewPlugIns.GetPlugIn<IBuyNpcItemFailedPlugIn>()!)
            .Verify(p => p.BuyNpcItemFailedAsync(), Times.Exactly(20));
        Mock.Get(second.ViewPlugIns.GetPlugIn<IBuyNpcItemFailedPlugIn>()!)
            .Verify(p => p.BuyNpcItemFailedAsync(), Times.Once);

        var nonSellable = new BasicModel.Item
        {
            Definition = storeItem.Definition,
            ItemSlot = 12,
            Durability = 1,
        };
        await first.Inventory!.AddItemAsync(12, nonSellable).ConfigureAwait(false);

        var sellHandler = new SellItemToNpcHandlerPlugIn();
        var sellPacket = (Memory<byte>)new SellItemToNpcRequest(new byte[SellItemToNpcRequest.Length]) { ItemSlot = 12 };
        Mock.Get(first.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!).Invocations.Clear();
        for (var i = 0; i < 20; i++)
        {
            await sellHandler.HandlePacketAsync(first, sellPacket).ConfigureAwait(false);
        }

        await sellHandler.HandlePacketAsync(second, sellPacket).ConfigureAwait(false);
        Mock.Get(first.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.AtLeast(10));
        Mock.Get(first.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.AtMost(12));
        Mock.Get(first.ViewPlugIns.GetPlugIn<IItemSoldToNpcPlugIn>()!)
            .Verify(p => p.ItemSoldToNpcAsync(false), Times.Exactly(20));
        Mock.Get(second.ViewPlugIns.GetPlugIn<IItemSoldToNpcPlugIn>()!)
            .Verify(p => p.ItemSoldToNpcAsync(false), Times.Once);
    }

    /// <summary>Personal shop open/buy and character list handlers enforce burst caps (6) per player.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PlayerShopAndCharacterListHandlersRateLimitFloodsPerPlayerAsync()
    {
        static async Task<Player> CreateSellerAsync()
        {
            var seller = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            seller.Attributes![Stats.Level] = 6;
            var item = new BasicModel.Item
            {
                Definition = new BasicModel.ItemDefinition { Number = 1, Group = 0, Width = 1, Height = 1, Durability = 20, IsPersonalStoreSellable = true },
                ItemSlot = InventoryConstants.FirstStoreItemSlotIndex,
                Durability = 20,
                StorePrice = 1000,
            };
            await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, item).ConfigureAwait(false);
            return seller;
        }

        var seller1 = await CreateSellerAsync().ConfigureAwait(false);
        var seller2 = await CreateSellerAsync().ConfigureAwait(false);
        var openHandler = new PlayerShopOpenPacketHandlerPlugIn();
        var openPacket = (Memory<byte>)new PlayerShopOpen(new byte[PlayerShopOpen.Length]) { StoreName = "Shop" };
        for (var i = 0; i < 12; i++)
        {
            await openHandler.HandlePacketAsync(seller1, openPacket).ConfigureAwait(false);
        }

        await openHandler.HandlePacketAsync(seller2, openPacket).ConfigureAwait(false);
        Mock.Get(seller1.ViewPlugIns.GetPlugIn<IPlayerShopOpenedPlugIn>()!)
            .Verify(p => p.PlayerShopOpenedAsync(seller1), Times.Exactly(6));
        Mock.Get(seller2.ViewPlugIns.GetPlugIn<IPlayerShopOpenedPlugIn>()!)
            .Verify(p => p.PlayerShopOpenedAsync(seller2), Times.Once);

        var buyer1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var buyer2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        seller2.SelectedCharacter!.Name = "SellerTwo";
        await buyer1.CurrentMap!.AddAsync(seller2).ConfigureAwait(false);
        var buyShopHandler = new PlayerShopBuyRequestPacketHandlerPlugIn();
        var buyShopPacket = (Memory<byte>)new PlayerShopItemBuyRequest(new byte[PlayerShopItemBuyRequest.Length])
        {
            PlayerId = seller2.Id,
            PlayerName = "Mismatch",
        };
        for (var i = 0; i < 12; i++)
        {
            await buyShopHandler.HandlePacketAsync(buyer1, buyShopPacket).ConfigureAwait(false);
        }

        await buyShopHandler.HandlePacketAsync(buyer2, buyShopPacket).ConfigureAwait(false);
        Mock.Get(buyer1.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(p => p.ShowResultAsync(null, ItemBuyResult.NameMismatchOrPriceMissing, null), Times.Exactly(6));
        Mock.Get(buyer1.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(p => p.ShowResultAsync(null, ItemBuyResult.NotAvailable, null), Times.Exactly(6));
        Mock.Get(buyer2.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(p => p.ShowResultAsync(null, ItemBuyResult.NotAvailable, null), Times.Once);

        var list1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var list2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var charListHandler = new CharacterListRequestPacketHandlerPlugIn();
        var emptyPacket = new byte[4];
        for (var i = 0; i < 12; i++)
        {
            if (list1.PlayerState.CurrentState == PlayerState.CharacterSelection)
            {
                await list1.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            }

            await list1.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await charListHandler.HandlePacketAsync(list1, emptyPacket).ConfigureAwait(false);
        }

        await list2.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await charListHandler.HandlePacketAsync(list2, emptyPacket).ConfigureAwait(false);
        Mock.Get(list1.ViewPlugIns.GetPlugIn<IShowCharacterListPlugIn>()!)
            .Verify(p => p.ShowCharacterListAsync(), Times.Exactly(6));
        Mock.Get(list2.ViewPlugIns.GetPlugIn<IShowCharacterListPlugIn>()!)
            .Verify(p => p.ShowCharacterListAsync(), Times.Once);
    }

    /// <summary>Rate-limited NPC buy requests return <see cref="IBuyNpcItemFailedPlugIn.BuyNpcItemFailedAsync"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BuyNpcItemHandler_RateLimited_SendsBuyNpcItemFailedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new BuyNpcItemHandlerPlugIn();
        var packet = (Memory<byte>)new BuyItemFromNpcRequest(new byte[BuyItemFromNpcRequest.Length]);
        for (var i = 0; i < 12; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IBuyNpcItemFailedPlugIn>()!)
            .Verify(p => p.BuyNpcItemFailedAsync(), Times.Exactly(12));
    }

    /// <summary>Rate-limited NPC sell requests return <see cref="IItemSoldToNpcPlugIn.ItemSoldToNpcAsync"/> with <c>false</c>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SellItemToNpcHandler_RateLimited_SendsItemSoldToNpcFalseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new SellItemToNpcHandlerPlugIn();
        var packet = (Memory<byte>)new SellItemToNpcRequest(new byte[SellItemToNpcRequest.Length]);
        for (var i = 0; i < 12; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IItemSoldToNpcPlugIn>()!)
            .Verify(p => p.ItemSoldToNpcAsync(false), Times.Exactly(12));
    }

    /// <summary>Rate-limited personal shop open requests return the failed <c>0x3F 0x02 0x00</c> result.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PlayerShopOpenHandler_RateLimited_SendsOpenFailedPacketAsync()
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugIn<HNMO.GameLogic.Views.IViewPlugIn, PlayerShopOpenedPlugIn>();
        var baseConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(baseConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        await using var gameContext = new GameServerContext(
            new BasicModel.GameServerDefinition
            {
                GameConfiguration = baseConfig,
                ServerConfiguration = new BasicModel.GameServerConfiguration(),
            },
            new Mock<IGuildServer>().Object,
            new Mock<IEventPublisher>().Object,
            new Mock<ILoginServer>().Object,
            new Mock<IFriendServer>().Object,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            NullLoggerFactory.Instance,
            manager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = manager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 1;

        var handler = new PlayerShopOpenPacketHandlerPlugIn();
        var packet = (Memory<byte>)new PlayerShopOpen(new byte[PlayerShopOpen.Length]) { StoreName = "Shop" };
        for (var i = 0; i < 6; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Assert.That(output.Length, Is.EqualTo(0), "first 6 invalid-open calls fail silently without opening");

        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        Assert.That(output.ToArray(), Is.EqualTo(new byte[] { 0xC1, 0x05, 0x3F, 0x02, 0x00 }));
    }

    /// <summary>Rate-limited personal shop buy requests return <see cref="ItemBuyResult.NotAvailable"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PlayerShopBuyRequestHandler_RateLimited_SendsNotAvailableResultAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new PlayerShopBuyRequestPacketHandlerPlugIn();
        var packet = (Memory<byte>)new PlayerShopItemBuyRequest(new byte[PlayerShopItemBuyRequest.Length]);
        for (var i = 0; i < 8; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(p => p.ShowResultAsync(null, ItemBuyResult.NotAvailable, null), Times.Exactly(8));
    }

    /// <summary>Rate-limited character list repeats while already in <see cref="PlayerState.CharacterSelection"/> keep the socket open and warn.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CharacterListRequestHandler_RateLimitedInCharacterSelection_KeepsConnectionAliveWithoutLogoutAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new CharacterListRequestPacketHandlerPlugIn();
        var packet = new byte[4];
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);

        for (var i = 0; i < 8; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCharacterListPlugIn>()!)
            .Verify(p => p.ShowCharacterListAsync(), Times.Once);
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Verify(p => p.LogoutAsync(It.IsAny<LogoutType>()), Times.Never);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.Exactly(2));
    }

    /// <summary>
    /// Rate-limited character list requests arriving while <see cref="PlayerState.Authenticated"/> is awaiting
    /// <c>0xF3 0x00</c> close cleanly back to server selection instead of hanging the client or sending 0 characters.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CharacterListRequestHandler_RateLimitedInAuthenticated_LogsOutToPreventClientHangAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new CharacterListRequestPacketHandlerPlugIn();
        var packet = new byte[4];
        for (var i = 0; i < 12; i++)
        {
            if (player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                break;
            }

            if (player.PlayerState.CurrentState == PlayerState.CharacterSelection)
            {
                await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            }

            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCharacterListPlugIn>()!)
            .Verify(p => p.ShowCharacterListAsync(), Times.AtLeast(6));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCharacterListPlugIn>()!)
            .Verify(p => p.ShowCharacterListAsync(), Times.AtMost(8));
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Verify(p => p.LogoutAsync(LogoutType.BackToServerSelection), Times.Once);
        Assert.That(player.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True);
    }

    /// <summary>Rate-limited trade requests return <see cref="IShowTradeRequestAnswerPlugIn.ShowTradeRequestAnswerAsync"/> with <c>false</c>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TradeRequestHandler_RateLimited_SendsTradeRequestAnswerFalseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TradeRequestHandlerPlugIn();
        var packet = new byte[] { 0xC3, 5, 0x36, 0x00, 0x99 };
        for (var i = 0; i < 10; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(p => p.ShowTradeRequestAnswerAsync(false), Times.Exactly(2));
    }

    /// <summary>Rate-limited trade accept packets return <see cref="IShowTradeRequestAnswerPlugIn.ShowTradeRequestAnswerAsync"/> with <c>false</c>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TradeAcceptHandler_RateLimited_SendsTradeRequestAnswerFalseAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TradeAcceptHandlerPlugIn();
        var packet = new byte[] { 0xC1, 4, 0x37, 0x00 };
        for (var i = 0; i < 10; i++)
        {
            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(p => p.ShowTradeRequestAnswerAsync(false), Times.Exactly(10));
    }

    /// <summary>Rate-limited trade accept requests must also notify the waiting requester and clear <see cref="PlayerState.TradeRequested"/>.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TradeAcceptHandler_RateLimited_NotifiesRequesterAndClearsTradeRequestedAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var accepter = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var requester = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var handler = new TradeAcceptHandlerPlugIn();
        var declinePacket = new byte[] { 0xC1, 4, 0x37, 0x00 };

        // Exhaust accepter's burst before the requester opens a trade request.
        for (var i = 0; i < 8; i++)
        {
            await handler.HandlePacketAsync(accepter, declinePacket).ConfigureAwait(false);
        }

        Assert.That(await requester.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await accepter.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        var session = new TradeSession(requester, accepter);
        requester.TradeSession = session;
        accepter.TradeSession = session;
        requester.TradingPartner = accepter;
        accepter.TradingPartner = requester;
        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!).Invocations.Clear();
        Mock.Get(accepter.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!).Invocations.Clear();

        await handler.HandlePacketAsync(accepter, new byte[] { 0xC1, 4, 0x37, 0x01 }).ConfigureAwait(false);

        Mock.Get(requester.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(p => p.ShowTradeRequestAnswerAsync(false), Times.Once);
        Mock.Get(accepter.ViewPlugIns.GetPlugIn<IShowTradeRequestAnswerPlugIn>()!)
            .Verify(p => p.ShowTradeRequestAnswerAsync(false), Times.Once);
        Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(requester.TradingPartner, Is.Null);
        Assert.That(accepter.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(accepter.TradingPartner, Is.Null);
    }

    /// <summary>Rate-limited trade button packets must not spoof partner button state via <see cref="IChangeTradeButtonStatePlugIn"/> and warn the sender.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TradeButtonHandler_RateLimited_DoesNotOverwritePartnerButtonStateAndWarnsSenderAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var trader = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        Assert.That(await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);

        var handler = new TradeButtonHandlerPlugIn();
        for (var i = 0; i < 8; i++)
        {
            var stateByte = (byte)((i & 1) == 0 ? 1 : 0);
            await handler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, stateByte }).ConfigureAwait(false);
        }

        Assert.That(await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);
        Assert.That(await partner.PlayerState.TryAdvanceToAsync(PlayerState.TradeButtonPressed).ConfigureAwait(false), Is.True);
        trader.TradingPartner = partner;
        partner.TradingPartner = trader;
        Mock.Get(trader.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!).Invocations.Clear();
        Mock.Get(partner.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!).Invocations.Clear();
        Mock.Get(trader.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations.Clear();

        await handler.HandlePacketAsync(trader, new byte[] { 0xC1, 4, 0x3C, 0x01 }).ConfigureAwait(false);

        Mock.Get(trader.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!)
            .Verify(p => p.ChangeTradeButtonStateAsync(It.IsAny<TradeButtonState>()), Times.Never);
        Mock.Get(partner.ViewPlugIns.GetPlugIn<IChangeTradeButtonStatePlugIn>()!)
            .Verify(p => p.ChangeTradeButtonStateAsync(It.IsAny<TradeButtonState>()), Times.Never);
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        Mock.Get(trader.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(p => p.ShowMessageAsync(It.IsAny<string>(), HNMO.Interfaces.MessageType.BlueNormal), Times.Once);
    }

    /// <summary>Verifies that <see cref="PlayerShopOpenedPlugIn.PlayerShopOpenFailedAsync"/> clears non-zero pooled output bytes before writing bitfield flags.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PlayerShopOpenedPlugIn_OpenFailed_ClearsDirtyOutputSpanAsync()
    {
        var output = new MemoryStream();
        var writer = new DirtySpanPipeWriter(PipeWriter.Create(output, new StreamPipeWriterOptions(leaveOpen: true)), fillByte: 0x34);
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new AsyncLock());

        var manager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var gameContext = new Mock<IGameServerContext>();
        gameContext.Setup(c => c.PersistenceContextProvider).Returns(new Mock<IPersistenceContextProvider>().Object);
        gameContext.Setup(c => c.Configuration).Returns(new DataModel.Configuration.GameConfiguration());
        gameContext.Setup(c => c.PlugInManager).Returns(manager);
        gameContext.Setup(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(manager));
        gameContext.Setup(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        var remotePlayer = new RemotePlayer(gameContext.Object, connection.Object, default);

        var plugIn = new PlayerShopOpenedPlugIn(remotePlayer);
        await plugIn.PlayerShopOpenFailedAsync().ConfigureAwait(false);
        Assert.That(output.ToArray(), Is.EqualTo(new byte[] { 0xC1, 0x05, 0x3F, 0x02, 0x00 }));

        output.SetLength(0);
        await plugIn.PlayerShopOpenedAsync(remotePlayer).ConfigureAwait(false);
        Assert.That(output.ToArray(), Is.EqualTo(new byte[] { 0xC1, 0x05, 0x3F, 0x02, 0x01 }));
    }

    private sealed class DirtySpanPipeWriter(PipeWriter inner, byte fillByte) : PipeWriter
    {
        public override void Advance(int bytes) => inner.Advance(bytes);

        public override void CancelPendingFlush() => inner.CancelPendingFlush();

        public override void Complete(Exception? exception = null) => inner.Complete(exception);

        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default) => inner.FlushAsync(cancellationToken);

        public override Memory<byte> GetMemory(int sizeHint = 0)
        {
            var mem = inner.GetMemory(sizeHint);
            mem.Span.Fill(fillByte);
            return mem;
        }

        public override Span<byte> GetSpan(int sizeHint = 0)
        {
            var span = inner.GetSpan(sizeHint);
            span.Fill(fillByte);
            return span;
        }
    }
}
