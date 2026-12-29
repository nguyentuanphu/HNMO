// <copyright file="Batch14AntiFloodBoundsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Diagnostics;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Pathfinding;

/// <summary>Verifies fail-closed bounds, throttle, wraparound, and overflow guards across movement, items, trade, store, and vault actions.</summary>
[TestFixture]
internal class Batch14AntiFloodBoundsTests
{
    /// <summary>WalkRules.CutAtObstacle stops before map-edge wraparound and non-adjacent jumps.</summary>
    [Test]
    public void CutAtObstacleRejectsWraparoundAndNonAdjacentSteps()
    {
        var terrain = new GameMapTerrain(null);
        terrain.WalkMap[0, 10] = true;
        terrain.WalkMap[255, 10] = true;
        terrain.WalkMap[10, 10] = true;
        terrain.WalkMap[11, 10] = true;
        terrain.WalkMap[13, 10] = true;

        var wrapLeft = new[] { new WalkingStep(new(0, 10), new(255, 10), Direction.NorthWest) };
        var wrapRight = new[] { new WalkingStep(new(255, 10), new(0, 10), Direction.SouthEast) };
        var jump = new[]
        {
            new WalkingStep(new(10, 10), new(11, 10), Direction.SouthEast),
            new WalkingStep(new(11, 10), new(13, 10), Direction.SouthEast),
        };

        Assert.That(WalkRules.CutAtObstacle(terrain, wrapLeft).IsEmpty, Is.True);
        Assert.That(WalkRules.CutAtObstacle(terrain, wrapRight).IsEmpty, Is.True);
        Assert.That(WalkRules.CutAtObstacle(terrain, jump).Length, Is.EqualTo(1));
    }

    /// <summary>PositionResyncThrottle limits bursts to once per second and clears cleanly on reset.</summary>
    [Test]
    public void PositionResyncThrottleLimitsBurstsAndResets()
    {
        var clock = new ManualClock();
        var throttle = new PositionResyncThrottle(clock);

        Assert.That(throttle.TryAcquire(), Is.True);
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(40);
            Assert.That(throttle.TryAcquire(), Is.False);
        }

        clock.Advance(250);
        Assert.That(throttle.TryAcquire(), Is.True);

        throttle.Reset();
        Assert.That(throttle.TryAcquire(), Is.True);
    }

    /// <summary>Walking with empty, oversized, or restricted-state (frozen/stunned/asleep) requests holds position unchanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WalkToAsyncRejectsOversizedAndRestrictedStateRequestsAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var start = player.Position;
            await player.WalkToAsync(start, ReadOnlyMemory<WalkingStep>.Empty).ConfigureAwait(false);
            Assert.That(player.Position, Is.EqualTo(start));

            var tooMany = Enumerable.Range(0, Walker.MaximumSteps + 4)
                .Select(i => new WalkingStep(new((byte)(start.X + i), start.Y), new((byte)(start.X + i + 1), start.Y), Direction.SouthEast))
                .ToArray();
            await player.WalkToAsync(tooMany[^1].To, tooMany).ConfigureAwait(false);
            Assert.That(player.Position, Is.EqualTo(start));

            var singleStep = new[] { new WalkingStep(start, new((byte)(start.X + 1), start.Y), Direction.SouthEast) };
            foreach (var restriction in new[] { Stats.IsFrozen, Stats.IsStunned, Stats.IsAsleep })
            {
                player.Attributes![restriction] = 1;
                await player.WalkToAsync(singleStep[0].To, singleStep).ConfigureAwait(false);
                Assert.That(player.Position, Is.EqualTo(start));
                player.Attributes[restriction] = 0;
            }

            if (!Debugger.IsAttached)
            {
                await player.MoveByClientRequestAsync(new(120, 120)).ConfigureAwait(false);
                Assert.That(player.Position, Is.EqualTo(start));
            }
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Burst invalid-slot MoveItemAction calls fail closed and conserve inventory items and money.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveItemBurstInvalidSlotsConservesItemsAndMoneyAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var definition = new Persistence.BasicModel.ItemDefinition
            {
                Id = Guid.NewGuid(),
                Group = 14,
                Number = 0,
                Name = "Apple",
                Width = 1,
                Height = 1,
                Durability = 1,
                IsActive = true,
            };
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = definition;
            item.Durability = 1;
            var bagSlot = (byte)StorageLayout.Inventory.FirstGridSlot;
            await player.Inventory!.AddItemAsync(bagSlot, item).ConfigureAwait(false);
            var startMoney = player.Money;

            var action = new MoveItemAction();
            foreach (var slot in new byte[] { 200, 240, 254, 255 })
            {
                await action.MoveItemAsync(player, slot, Storages.Inventory, bagSlot, Storages.Inventory).ConfigureAwait(false);
                await action.MoveItemAsync(player, bagSlot, Storages.Inventory, slot, Storages.Inventory).ConfigureAwait(false);
            }

            Assert.That(player.Inventory.GetItem(bagSlot), Is.SameAs(item));
            Assert.That(player.Inventory.Items, Has.Count.EqualTo(1));
            Assert.That(player.Money, Is.EqualTo(startMoney));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>TradeOffer rejects uint overflow and maximum breaches without altering existing balances.</summary>
    [Test]
    public void TradeOfferRejectsOverflowAndMaximumBreaches()
    {
        var offer = new TradeOffer(500, 200);
        Assert.That(offer.Change(uint.MaxValue, 1000), Is.Null);
        Assert.That(offer.Change(701, 1000), Is.Null);
        Assert.That(offer.Change(600, 500), Is.Null);

        var finish = TradeOffer.Finish(new(int.MaxValue, 0), new(100, 10), int.MaxValue);
        Assert.That(finish.Succeeded, Is.False);
        Assert.That(finish.First, Is.EqualTo(new TradeOffer(int.MaxValue, 0)));
        Assert.That(finish.Second, Is.EqualTo(new TradeOffer(100, 10)));
    }

    /// <summary>SetItemPriceAction rejects negative prices and out-of-range slots cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SetItemPriceRejectsNegativeAndOutOfRangeSlotsAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var action = new SetItemPriceAction();
            Assert.That(await action.TrySetPriceAsync(player, 255, new ShopPrice(100)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.ItemSlotOutOfRange));
            Assert.That(await action.TrySetPriceAsync(player, 204, new ShopPrice(-1)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.ItemNotFound));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Selling a max-priced item that would overflow player Zen fails safely without deleting the item or altering Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellItemToNpcAtMaxPriceRejectsOverflowAndConservesItemAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = int.MaxValue;
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.TryAddMoney(500);
            var npcDef = new Persistence.BasicModel.MonsterDefinition
            {
                Id = Guid.NewGuid(),
                Number = 250,
                NpcWindow = NpcWindow.Merchant,
                MerchantStore = new Persistence.BasicModel.ItemStorage { Id = Guid.NewGuid() },
            };
            var area = new Persistence.BasicModel.MonsterSpawnArea { Id = Guid.NewGuid(), Quantity = 1, X1 = player.Position.X, Y1 = player.Position.Y, X2 = player.Position.X, Y2 = player.Position.Y };
            var merchant = new NonPlayerCharacter(area, npcDef, world.FirstMap);
            merchant.Position = player.Position;
            await world.FirstMap.AddAsync(merchant).ConfigureAwait(false);
            await new TalkNpcAction().TalkToNpcAsync(player, merchant).ConfigureAwait(false);
            Assert.That(player.OpenedNpc, Is.SameAs(merchant));

            var definition = new Persistence.BasicModel.ItemDefinition
            {
                Id = Guid.NewGuid(),
                Group = 0,
                Number = 0,
                Name = "ExpensiveTestItem",
                Width = 1,
                Height = 1,
                Durability = 1,
                Value = int.MaxValue,
                IsActive = true,
                IsSellableToNpc = true,
                PriceDefinition = new Persistence.BasicModel.ItemPriceDefinition
                {
                    Id = Guid.NewGuid(),
                    Modifiers = ItemPriceModifiers.All,
                },
            };
            definition.PriceDefinition.PricePerLevel.Add(new Persistence.BasicModel.ItemLevelPrice { Id = Guid.NewGuid(), Level = 15, Price = 3_000_000_000L });

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = definition;
            item.Durability = 1;
            item.Level = 15;
            item.HasSkill = true;
            var bagSlot = (byte)StorageLayout.Inventory.FirstGridSlot;
            await player.Inventory!.AddItemAsync(bagSlot, item).ConfigureAwait(false);

            var sellingPrice = world.ItemPrices.GetSellingPrice(item);
            Assert.That(sellingPrice, Is.EqualTo(1_000_000_000L));

            // Player already holds MaximumInventoryMoney - 100, so selling a 1B item must fail closed with item & Zen conserved.
            player.TryAddMoney(int.MaxValue - 600);
            var startMoney = player.Money;
            var sold = await new SellItemToNpcAction().SellItemAsync(player, bagSlot).ConfigureAwait(false);
            Assert.That(sold, Is.False);
            Assert.That(player.Inventory.GetItem(bagSlot), Is.SameAs(item));
            Assert.That(player.Money, Is.EqualTo(startMoney));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }
}
