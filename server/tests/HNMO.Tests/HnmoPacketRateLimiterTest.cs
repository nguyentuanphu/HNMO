// <copyright file="HnmoPacketRateLimiterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.PlayerShop;
using HNMO.Network.Packets.ClientToServer;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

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

    /// <summary>NPC buy and sell handlers enforce per-player burst caps (10) while keeping another player unaffected.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NpcBuyAndSellHandlersRateLimitFloodsPerPlayerAsync()
    {
        var first = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var second = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);

        var buyHandler = new BuyNpcItemHandlerPlugIn();
        var buyPacket = (Memory<byte>)new BuyItemFromNpcRequest(new byte[BuyItemFromNpcRequest.Length]);
        for (var i = 0; i < 20; i++)
        {
            await buyHandler.HandlePacketAsync(first, buyPacket).ConfigureAwait(false);
        }

        await buyHandler.HandlePacketAsync(second, buyPacket).ConfigureAwait(false);
        Mock.Get(first.ViewPlugIns.GetPlugIn<IBuyNpcItemFailedPlugIn>()!)
            .Verify(p => p.BuyNpcItemFailedAsync(), Times.Exactly(10));
        Mock.Get(second.ViewPlugIns.GetPlugIn<IBuyNpcItemFailedPlugIn>()!)
            .Verify(p => p.BuyNpcItemFailedAsync(), Times.Once);

        var sellHandler = new SellItemToNpcHandlerPlugIn();
        var sellPacket = (Memory<byte>)new SellItemToNpcRequest(new byte[SellItemToNpcRequest.Length]);
        for (var i = 0; i < 20; i++)
        {
            await sellHandler.HandlePacketAsync(first, sellPacket).ConfigureAwait(false);
        }

        await sellHandler.HandlePacketAsync(second, sellPacket).ConfigureAwait(false);
        Mock.Get(first.ViewPlugIns.GetPlugIn<IItemSoldToNpcPlugIn>()!)
            .Verify(p => p.ItemSoldToNpcAsync(false), Times.Exactly(10));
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
        var buyShopHandler = new PlayerShopBuyRequestPacketHandlerPlugIn();
        var buyShopPacket = (Memory<byte>)new PlayerShopItemBuyRequest(new byte[PlayerShopItemBuyRequest.Length]);
        for (var i = 0; i < 12; i++)
        {
            await buyShopHandler.HandlePacketAsync(buyer1, buyShopPacket).ConfigureAwait(false);
        }

        await buyShopHandler.HandlePacketAsync(buyer2, buyShopPacket).ConfigureAwait(false);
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
}
