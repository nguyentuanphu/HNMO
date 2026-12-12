// <copyright file="BoundGiftItemK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// K3: a bound gift item can't leave its owner (trade, NPC sale, drop, personal store, market), and a mix or a jewel
/// stack that uses a bound item makes a bound item. Where the test setup allows it, a refusal has a control where the
/// same item, not bound, goes through.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BoundGiftItemK3Tests
{
    private const byte InventorySlot = 20;
    private const byte GoblinBoxMixId = 47;

    private GameConfiguration? _seasonSix;
    private IGameContext? _seasonSixContext;

    /// <summary>Starts every test with an empty tag registry.</summary>
    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    /// <summary>Leaves an empty tag registry for the next fixture.</summary>
    [TearDown]
    public void TearDown() => GiftItemRegistry.ResetForTests();

    /// <summary>A bound item is not dropped; the same item unbound is.</summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemIsNotDroppedAsync(bool bound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = CreateItem(bound);
        await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, InventorySlot, new Point(10, 10)).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(InventorySlot), bound ? Is.SameAs(item) : Is.Null);
    }

    /// <summary>
    /// A bound item may be sold to an NPC (owner decision on #506), like the same item unbound: the zen stays in the
    /// account, and the item never just takes space.
    /// </summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemCanBeSoldToAnNpcAsync(bool bound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item>());
        player.OpenedNpc = new NonPlayerCharacter(null!, new MonsterDefinition { MerchantStore = store.Object }, null!);
        var item = CreateItem(bound);
        await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

        var sold = await new SellItemToNpcAction().SellItemAsync(player, InventorySlot).ConfigureAwait(false);

        Assert.That(sold, Is.True);
        Assert.That(player.Inventory.GetItem(InventorySlot), Is.Null);
        Assert.That(player.Money, Is.GreaterThan(0));
    }

    /// <summary>A bound item can't be put into a trade; the same item unbound can.</summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemIsNotMovedIntoATradeAsync(bool bound)
    {
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = CreateItem(bound);
        await trader1.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(trader1, InventorySlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);

        Assert.That(trader1.Inventory.GetItem(InventorySlot), bound ? Is.SameAs(item) : Is.Null);
        Assert.That(trader1.TemporaryStorage!.GetItem(0), bound ? Is.Null : Is.SameAs(item));
    }

    /// <summary>
    /// A bound item that is in the trade window anyway (not moved there by <see cref="MoveItemAction"/>) cancels the
    /// trade when both press OK, so it never reaches the other player.
    /// </summary>
    [Test]
    public async ValueTask ATradeWithABoundItemIsCancelledAsync()
    {
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);
        var item = CreateItem(bound: true);
        await trader1.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);

        var buttons = new TradeButtonAction();
        await buttons.TradeButtonChangedAsync(trader1, TradeButtonState.Checked).ConfigureAwait(false);
        await buttons.TradeButtonChangedAsync(trader2, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(trader2.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(trader1.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>A bound item can't be put into a personal store; the same item unbound can.</summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemIsNotMovedIntoAPersonalStoreAsync(bool bound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = CreateItem(bound);
        await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(player, InventorySlot, Storages.Inventory, InventoryConstants.FirstStoreItemSlotIndex, Storages.PersonalStore).ConfigureAwait(false);

        Assert.That(player.ShopStorage!.GetItem(InventoryConstants.FirstStoreItemSlotIndex), bound ? Is.Null : Is.SameAs(item));
    }

    /// <summary>
    /// A bound item that is in a personal store anyway (put there before K3) can't be bought from it; the same item
    /// unbound can.
    /// </summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemCanNotBeBoughtFromAPersonalStoreAsync(bool bound)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var seller = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        gameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        buyer.Money = 1_000_000;
        var item = CreateItem(bound);
        item.StorePrice = 100;
        await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, item).ConfigureAwait(false);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, InventoryConstants.FirstStoreItemSlotIndex).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items.Contains(item), Is.EqualTo(!bound));
        Assert.That(buyer.Money, bound ? Is.EqualTo(1_000_000) : Is.LessThan(1_000_000));
    }

    /// <summary>
    /// A bound item can't be listed on the item market: it is refused as bound, stays in the bag and no listing is
    /// made. The same item unbound is listed.
    /// </summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemIsNotListedOnTheMarketAsync(bool bound)
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-k3-market-{Guid.NewGuid():N}.json");
        try
        {
            var market = new MarketPlugIn
            {
                Configuration = new MarketConfiguration { FileName = stateFile, AccessFee = 0, ListingZenFee = 0, SafeZoneOnly = false },
            };
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Account!.LoginName = "k3market";
            player.SelectedCharacter!.Name = "K3Seller";
            var item = new HNMO.Persistence.BasicModel.Item
            {
                Definition = new HNMO.Persistence.BasicModel.ItemDefinition
                {
                    Name = "Test Sword",
                    Width = 1,
                    Height = 1,
                    Durability = 10,
                    IsTradable = true,
                    IsPersonalStoreSellable = true,
                    IsStorable = true,
                },
                Durability = 1,
                Serial = Guid.NewGuid(),
            };
            if (bound)
            {
                Bind(item);
            }

            await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

            await market.ListItemAsync(player, InventorySlot, MarketCurrency.Zen, 1_000).ConfigureAwait(false);

            var shown = Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!).Invocations
                .Select(i => i.Arguments.FirstOrDefault() as string ?? string.Empty).ToList();
            var refusedAsBound = shown.Any(text => text.Contains("Bound gift items", StringComparison.Ordinal) || text.Contains("quà tặng đã khóa", StringComparison.Ordinal));
            Assert.That(refusedAsBound, Is.EqualTo(bound), string.Join(" | ", shown));
            Assert.That(player.Inventory.GetItem(InventorySlot), bound ? Is.SameAs(item) : Is.Null);
            Assert.That(market.GetEngine().Store.Read(d => d.Listings.Count), Is.EqualTo(bound ? 0 : 1));
        }
        finally
        {
            File.Delete(stateFile);
        }
    }

    /// <summary>A chaos machine mix with a bound ingredient makes a bound result; without one the result isn't bound.</summary>
    /// <param name="keyBound">Whether the key that goes into the mix is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask AMixWithABoundIngredientMakesABoundResultAsync(bool keyBound)
    {
        var context = await this.GetSeasonSixContextAsync().ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.OpenedNpc = new NonPlayerCharacter(null!, this._seasonSix!.Monsters.First(m => m.NpcWindow == NpcWindow.ChaosMachine), null!);
        var key = await this.AddToChaosMachineAsync(player, 113).ConfigureAwait(false); // Golden Key
        await this.AddToChaosMachineAsync(player, 121).ConfigureAwait(false); // Sealed Golden Box
        var keyTag = keyBound ? Bind(key) : null;

        await new ItemCraftAction().MixItemsAsync(player, GoblinBoxMixId, 0).ConfigureAwait(false);

        var result = player.TemporaryStorage!.Items.Single();
        Assert.That(result.Definition!.Number, Is.EqualTo(123));
        Assert.That(GiftItemRegistry.IsBound(result.Serial), Is.EqualTo(keyBound));
        if (keyTag is not null)
        {
            var tag = GiftItemRegistry.GetTag(result.Serial)!;
            Assert.That(tag.GiftId, Is.EqualTo(keyTag.GiftId));
            Assert.That(tag.GrantedBy, Is.EqualTo(keyTag.GrantedBy));
            Assert.That(tag.Source, Is.EqualTo("ChaosMix"));
        }
    }

    /// <summary>
    /// Jewel stacking at the jewel NPC: one bound jewel in ten makes the bundle bound, and a bound bundle unstacks into
    /// ten bound jewels.
    /// </summary>
    [Test]
    public async ValueTask StackingAndUnstackingKeepsJewelsBoundAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var single = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var mixed = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(single);
        context.Configuration.Items.Add(mixed);
        context.Configuration.JewelMixes.Add(new HNMO.Persistence.BasicModel.JewelMix { Number = 0, SingleJewel = single, MixedJewel = mixed });
        var lahap = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 256, Designation = "Lahap", NpcWindow = NpcWindow.Lahap };
        player.OpenedNpc = new NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, lahap, player.CurrentMap!);
        player.TryAddMoney(10_000_000);

        for (byte i = 0; i < 10; i++)
        {
            var jewel = player.PersistenceContext.CreateNew<Item>();
            jewel.Definition = single;
            jewel.Durability = 1;
            await player.Inventory!.AddItemAsync((byte)(InventoryConstants.EquippableSlotsCount + i), jewel).ConfigureAwait(false);
            if (i == 7)
            {
                Bind(jewel);
            }
        }

        var action = new ItemStackAction();
        await action.StackItemsAsync(player, 0, 10).ConfigureAwait(false);

        var bundle = player.Inventory!.Items.Single(i => i.Definition == mixed);
        Assert.That(player.Inventory.Items.Count(i => i.Definition == single), Is.Zero);
        Assert.That(GiftItemRegistry.IsBound(bundle.Serial), Is.True);

        await action.UnstackItemsAsync(player, 0, bundle.ItemSlot).ConfigureAwait(false);

        var jewels = player.Inventory.Items.Where(i => i.Definition == single).ToList();
        Assert.That(jewels, Has.Count.EqualTo(10));
        Assert.That(jewels.All(j => GiftItemRegistry.IsBound(j.Serial)), Is.True);
    }

    /// <summary>Stacking ten jewels that are not bound makes a bundle that is not bound.</summary>
    [Test]
    public async ValueTask StackingUnboundJewelsMakesAnUnboundBundleAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var single = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var mixed = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(single);
        context.Configuration.Items.Add(mixed);
        context.Configuration.JewelMixes.Add(new HNMO.Persistence.BasicModel.JewelMix { Number = 0, SingleJewel = single, MixedJewel = mixed });
        var lahap = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 256, Designation = "Lahap", NpcWindow = NpcWindow.Lahap };
        player.OpenedNpc = new NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, lahap, player.CurrentMap!);
        player.TryAddMoney(10_000_000);
        for (byte i = 0; i < 10; i++)
        {
            var jewel = player.PersistenceContext.CreateNew<Item>();
            jewel.Definition = single;
            jewel.Durability = 1;
            await player.Inventory!.AddItemAsync((byte)(InventoryConstants.EquippableSlotsCount + i), jewel).ConfigureAwait(false);
        }

        await new ItemStackAction().StackItemsAsync(player, 0, 10).ConfigureAwait(false);

        var bundle = player.Inventory!.Items.Single(i => i.Definition == mixed);
        Assert.That(GiftItemRegistry.GetTag(bundle.Serial), Is.Null);
    }

    /// <summary>
    /// Dragging a bound stack onto a stack that isn't bound makes the target bound, so bound pieces can't be washed by
    /// merging; merging two stacks that aren't bound leaves the target unbound.
    /// </summary>
    /// <param name="sourceBound">Whether the dragged stack is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask MergingABoundStackBindsTheTargetAsync(bool sourceBound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var source = CreateItem(sourceBound);
        var target = CreateItem(bound: false);
        target.Definition = source.Definition;
        source.Durability = 3;
        target.Durability = 2;
        await player.Inventory!.AddItemAsync(InventorySlot, source).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(InventorySlot + 1, target).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(player, InventorySlot, Storages.Inventory, InventorySlot + 1, Storages.Inventory).ConfigureAwait(false);

        Assert.That(target.Durability, Is.EqualTo(5));
        Assert.That(player.Inventory.GetItem(InventorySlot), Is.Null);
        Assert.That(GiftItemRegistry.IsBound(target.Serial), Is.EqualTo(sourceBound));
    }

    /// <summary>Splitting a bound stack gives a bound part; splitting an unbound stack gives an unbound part.</summary>
    /// <param name="bound">Whether the stack is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask SplittingABoundStackGivesABoundPartAsync(bool bound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var stack = CreateItem(bound);
        stack.Durability = 5;
        await player.Inventory!.AddItemAsync(InventorySlot, stack).ConfigureAwait(false);

        var (success, message) = await new HNMO.GameLogic.PlugIns.ItemStacks.ItemStackPlugIn().SplitAsync(player, inVault: false, InventorySlot, 2).ConfigureAwait(false);

        Assert.That(success, Is.True, message);
        var part = player.Inventory.Items.Single(i => !ReferenceEquals(i, stack) && i.Definition == stack.Definition);
        Assert.That(part.Durability, Is.EqualTo(2));
        Assert.That(GiftItemRegistry.IsBound(part.Serial), Is.EqualTo(bound));
    }

    /// <summary>
    /// A bound item can't be placed in escrow: the seller is told, it stays in the bag and no contract is made. The
    /// same item unbound goes into a contract.
    /// </summary>
    /// <param name="bound">Whether the item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemIsNotPlacedInEscrowAsync(bool bound)
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-k3-escrow-{Guid.NewGuid():N}.json");
        try
        {
            var states = new List<string>();
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.SelectedCharacter!.Name = "K3EscrowSeller";
            player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "k3escrow", RegistrationDate = DateTime.UtcNow.AddYears(-1) };
            Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IHnmoEscrowViewPlugIn>()!)
                .Setup(v => v.ShowEscrowAsync(It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<string, bool>((json, _) => states.Add(json))
                .Returns(ValueTask.CompletedTask);
            var escrow = new HNMO.GameLogic.PlugIns.Escrow.EscrowContractsPlugIn
            {
                Configuration = new HNMO.GameLogic.PlugIns.Escrow.EscrowConfiguration { Enabled = true, FileName = file, MinAccountAgeDays = 0, RequireSecondPassword = false },
            };
            var item = CreateRealItem(bound);
            await player.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);

            var request = System.Text.Json.JsonSerializer.Serialize(new { slots = new[] { (int)InventorySlot }, priceCurrency = "WCoinC", priceAmount = 10, deadlineHours = 24 });
            await escrow.HandlePacketAsync(player, 1, request).ConfigureAwait(false);

            var contracts = escrow.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "k3escrow"));
            Assert.That(states.Any(s => s.Contains("Bound gift items cannot be placed in escrow", StringComparison.Ordinal)), Is.EqualTo(bound), string.Join(" | ", states));
            Assert.That(contracts, Is.EqualTo(bound ? 0 : 1), string.Join(" | ", states));
            Assert.That(player.Inventory.GetItem(InventorySlot), bound ? Is.SameAs(item) : Is.Null);
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// With auto-unbind after 30 days, a bound gift is still bound on day 29 and tradable on day 31; it keeps its gift
    /// trace and records the auto-unbind. With 0 days it stays bound.
    /// </summary>
    /// <param name="days">The auto-unbind days of the host settings.</param>
    /// <param name="age">How many days ago the item was given.</param>
    /// <param name="stillBound">Whether the item is expected to be bound.</param>
    [TestCase(30, 29, true)]
    [TestCase(30, 31, false)]
    [TestCase(0, 3650, true)]
    public void ABoundGiftIsUnboundAfterTheHostsDays(int days, int age, bool stillBound)
    {
        GiftItemRegistry.AutoUnbindDaysOverride = days;
        var item = CreateItem(bound: false);
        var given = DateTimeOffset.UtcNow.AddDays(-age);
        var giftId = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(item.Serial!.Value, IsGift: true, IsBound: true, giftId, "GiftBox", "host", "Launch event winner", given));

        Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.EqualTo(stillBound));
        var tag = GiftItemRegistry.GetTag(item.Serial)!;
        Assert.That(tag.IsGift, Is.True);
        Assert.That(tag.GiftId, Is.EqualTo(giftId));
        Assert.That(tag.GrantedBy, Is.EqualTo("host"));
        Assert.That(tag.IsBound, Is.EqualTo(stillBound));
        Assert.That(tag.UnboundBy, stillBound ? Is.Null : Is.EqualTo(GiftItemRegistry.AutoUnbindActor));
        Assert.That(tag.UnboundAtUtc, stillBound ? Is.Null : Is.Not.Null);
    }

    /// <summary>A bound gift that is over its days can be traded again: the trade move goes through.</summary>
    [Test]
    public async ValueTask AnAutoUnboundGiftCanBeMovedIntoATradeAsync()
    {
        GiftItemRegistry.AutoUnbindDaysOverride = 7;
        var trader1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var trader2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = CreateItem(bound: false);
        GiftItemRegistry.Register(new GiftItemTag(item.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", DateTimeOffset.UtcNow.AddDays(-8)));
        await trader1.Inventory!.AddItemAsync(InventorySlot, item).ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(trader1, trader2).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(trader2, true).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(trader1, InventorySlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);

        Assert.That(trader1.TemporaryStorage!.GetItem(0), Is.SameAs(item));
        Assert.That(GiftItemRegistry.GetTag(item.Serial)!.UnboundBy, Is.EqualTo(GiftItemRegistry.AutoUnbindActor));
    }

    /// <summary>A mix result keeps the gift time of its bound ingredient, so the auto-unbind days count from the gift.</summary>
    [Test]
    public void AMixResultKeepsTheGiftTime()
    {
        var ingredient = CreateItem(bound: false);
        var given = DateTimeOffset.UtcNow.AddDays(-40);
        GiftItemRegistry.Register(new GiftItemTag(ingredient.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Launch event winner", given));
        var result = CreateItem(bound: false);

        BoundItemInheritance.BindResults(BoundItemInheritance.FindBound([ingredient]), [result], "ChaosMix");

        Assert.That(GiftItemRegistry.GetTag(result.Serial)!.CreatedAtUtc, Is.EqualTo(given));
        Assert.That(GiftItemRegistry.IsBound(result.Serial), Is.True);
    }

    /// <summary>
    /// K3 review #5: of several bound ingredients the newest gift time is kept, so mixing a new gift with an old one
    /// can't make the new one tradable early.
    /// </summary>
    [Test]
    public void FindBoundKeepsTheNewestGiftTime()
    {
        var old = CreateItem(bound: false);
        var recent = CreateItem(bound: false);
        var oldTime = DateTimeOffset.UtcNow.AddDays(-40);
        var recentTime = DateTimeOffset.UtcNow.AddDays(-1);
        GiftItemRegistry.Register(new GiftItemTag(old.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Old gift for the winner", oldTime));
        GiftItemRegistry.Register(new GiftItemTag(recent.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "New gift for the winner", recentTime));

        Assert.That(BoundItemInheritance.FindBound([old, recent])!.CreatedAtUtc, Is.EqualTo(recentTime));
        Assert.That(BoundItemInheritance.FindBound([recent, old])!.CreatedAtUtc, Is.EqualTo(recentTime));
    }

    /// <summary>
    /// K3 review #5: merging a newer bound gift onto an older bound stack moves the stack's gift time forward; an older
    /// source never moves it back.
    /// </summary>
    /// <param name="sourceIsNewer">Whether the merged source is the newer gift.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void MergingKeepsTheNewerGiftTime(bool sourceIsNewer)
    {
        var source = CreateItem(bound: false);
        var target = CreateItem(bound: false);
        var oldTime = DateTimeOffset.UtcNow.AddDays(-40);
        var recentTime = DateTimeOffset.UtcNow.AddDays(-1);
        GiftItemRegistry.Register(new GiftItemTag(source.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Source gift for the winner", sourceIsNewer ? recentTime : oldTime));
        GiftItemRegistry.Register(new GiftItemTag(target.Serial!.Value, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Target gift for the winner", sourceIsNewer ? oldTime : recentTime));

        BoundItemInheritance.BindResults(BoundItemInheritance.FindBound([source]), [target], "MergeStack");

        Assert.That(GiftItemRegistry.GetTag(target.Serial)!.CreatedAtUtc, Is.EqualTo(recentTime));
    }

    /// <summary>
    /// K3 review #8: picking a bound drop up onto a stack in the bag binds the stack (whole and partial pickup); an
    /// unbound drop leaves it unbound.
    /// </summary>
    /// <param name="dropBound">Whether the drop is bound.</param>
    /// <param name="overCap">Whether the drop is bigger than the room left on the stack (partial pickup).</param>
    /// <returns>The test task.</returns>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public async Task PickingABoundDropOntoAStackBindsTheStackAsync(bool dropBound, bool overCap)
    {
        var previousLimit = HNMO.DataModel.ItemExtensions.StackLimit;
        try
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
            HNMO.DataModel.ItemExtensions.StackLimit = null;
            var bless = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 5 };
            var existing = new HNMO.Persistence.BasicModel.Item { Definition = bless, Durability = overCap ? (byte)4 : (byte)2, Serial = Guid.NewGuid() };
            await player.Inventory!.AddItemAsync(InventorySlot, existing).ConfigureAwait(false);
            var dropped = new HNMO.Persistence.BasicModel.Item { Definition = bless, Durability = 3, Serial = Guid.NewGuid() };
            if (dropBound)
            {
                Bind(dropped);
            }

            var drop = new DroppedItem(dropped, player.Position, player.CurrentMap!, player);
            await player.CurrentMap!.AddAsync(drop).ConfigureAwait(false);

            var (success, _) = await drop.TryPickUpByAsync(player).ConfigureAwait(false);

            Assert.That(success, Is.True);
            Assert.That(GiftItemRegistry.IsBound(existing.Serial), Is.EqualTo(dropBound));
        }
        finally
        {
            HNMO.DataModel.ItemExtensions.StackLimit = previousLimit;
        }
    }

    private static Item CreateRealItem(bool bound)
    {
        var item = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition
            {
                Name = "Test Sword",
                Width = 1,
                Height = 1,
                Durability = 10,
                IsTradable = true,
                IsPersonalStoreSellable = true,
                IsStorable = true,
            },
            Durability = 1,
            Serial = Guid.NewGuid(),
        };
        if (bound)
        {
            Bind(item);
        }

        return item;
    }

    private static GiftItemTag Bind(Item item)
    {
        var tag = new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "Launch event winner", CreatedAtUtc: DateTimeOffset.UtcNow);
        GiftItemRegistry.Register(tag);
        return tag;
    }

    private static Item CreateItem(bool bound)
    {
        var definitionMock = new Mock<ItemDefinition>();
        definitionMock.SetupAllProperties();
        definitionMock.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
        var definition = definitionMock.Object;
        definition.Width = 1;
        definition.Height = 1;
        definition.Durability = 10;
        definition.IsDroppable = true;
        definition.IsSellableToNpc = true;
        definition.IsTradable = true;
        definition.IsPersonalStoreSellable = true;
        definition.IsStorable = true;
        definition.Value = 100;

        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = definition;
        item.Object.Durability = 1;
        item.Object.Serial = Guid.NewGuid();
        if (bound)
        {
            Bind(item.Object);
        }

        return item.Object;
    }

    private async ValueTask<IGameContext> GetSeasonSixContextAsync()
    {
        if (this._seasonSixContext is { } existing)
        {
            return existing;
        }

        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        this._seasonSix = (await contextProvider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var mapInitializer = new MapInitializer(this._seasonSix, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._seasonSix, contextProvider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        this._seasonSixContext = gameContext;
        return gameContext;
    }

    private async ValueTask<Item> AddToChaosMachineAsync(Player player, short number)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._seasonSix!.Items.Single(i => i.Group == 14 && i.Number == number);
        item.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        return item;
    }
}
