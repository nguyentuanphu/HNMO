// <copyright file="BotErrandTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;
using Moq;

/// <summary>
/// Tests the errands of a bot in town, and that it gets back to its hunting ground after them.
/// </summary>
[TestFixture]
public class BotErrandTest
{
    private const int Fare = 8000;
    private const int PotionPrice = 1000;

    private static readonly DateTimeOffset Start = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly Point MerchantPosition = new(100, 100);

    /// <summary>
    /// A bot which warped home for an errand heads back out as soon as the errand is done, instead of
    /// waiting for the cooldown of that warp among the weakest monsters. Until then the cooldown holds, so
    /// a bot can't warp back and forth without doing anything in town.
    /// </summary>
    /// <param name="isBuffTrip">Whether the errand is a buff trip; otherwise, it's a shopping trip.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask BotHeadsBackOutRightAfterTheErrandAsync(bool isBuffTrip)
    {
        var fixture = await CreateAsync(10 * Fare).ConfigureAwait(false);
        if (isBuffTrip)
        {
            await AddBuffNpcAsync(fixture).ConfigureAwait(false);
        }

        var huntingMap = new GameMap(fixture.HuntingMap, TimeSpan.FromMinutes(1), 8);
        fixture.PutTo(huntingMap, new Point(203, 203));
        Assert.That(await RunErrandAsync(huntingMap).ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.SelectedCharacter!.CurrentMap, Is.SameAs(fixture.HomeMap.Definition), "the bot warps home for the errand");

        fixture.PutTo(fixture.HomeMap, MerchantPosition);
        fixture.TimeProvider.Advance(TimeSpan.FromSeconds(5));
        Assert.That(await RunErrandAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(await RunErrandAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.False, "the errand is not done yet");

        await fixture.Bot.DrainPendingBotActionsAsync().ConfigureAwait(false);

        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.SelectedCharacter.CurrentMap, Is.SameAs(fixture.HuntingMap));

        ValueTask<bool> RunErrandAsync(GameMap map)
            => isBuffTrip ? fixture.Navigator.TryGetBuffAsync(map) : fixture.Navigator.TryShopAsync(map);
    }

    /// <summary>
    /// An errand on the map the bot is on anyway leaves the cooldown of its last warp alone: going
    /// shopping must not let it hop between hunting grounds sooner.
    /// </summary>
    [Test]
    public async ValueTask ErrandWithoutWarpKeepsTheCooldownAsync()
    {
        var fixture = await CreateAsync(10 * Fare).ConfigureAwait(false);
        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);
        fixture.PutTo(fixture.HomeMap, MerchantPosition);
        fixture.TimeProvider.Advance(TimeSpan.FromMinutes(1));

        await fixture.ShopAsync().ConfigureAwait(false);

        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.False);
        fixture.TimeProvider.Advance(TimeSpan.FromMinutes(2));
        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// The bot buys potions, but keeps the fare to its hunting ground: a bot which spent it stood on
    /// its starter map and could only hunt the weakest monsters there.
    /// </summary>
    [Test]
    public async ValueTask PotionsLeaveTheFareToTheHuntingGroundAsync()
    {
        var fixture = await CreateAsync(Fare + (2 * PotionPrice) + 500).ConfigureAwait(false);

        await fixture.ShopAsync().ConfigureAwait(false);

        Assert.That(fixture.Bot.Inventory!.Items.Count(), Is.GreaterThan(0));
        Assert.That(fixture.Bot.Money, Is.EqualTo(Fare + 500));
        Assert.That(await fixture.Navigator.TryEscapeOrWarpAsync().ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.SelectedCharacter!.CurrentMap, Is.SameAs(fixture.HuntingMap));
    }

    /// <summary>
    /// A bot which holds little more than the fare doesn't walk to the merchant for potions it may not buy.
    /// </summary>
    [Test]
    public async ValueTask NoTripWithoutMoneyBeyondTheFareAsync()
    {
        var fixture = await CreateAsync(Fare + (PotionPrice / 2)).ConfigureAwait(false);

        Assert.That(await fixture.Navigator.TryShopAsync(fixture.HomeMap).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// The fare to a map which the bot may not enter is none it keeps: a bot which can't warp anywhere
    /// spends its Zen on potions like before.
    /// </summary>
    /// <param name="isMissingLevel">Whether the level of the bot is too low for the warp; otherwise, the map is inactive.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask FareToAnUnreachableMapIsNotKeptAsync(bool isMissingLevel)
    {
        var fixture = await CreateAsync(2 * PotionPrice).ConfigureAwait(false);
        if (isMissingLevel)
        {
            foreach (var warp in fixture.Bot.GameContext.Configuration.WarpList)
            {
                warp.LevelRequirement = 101;
            }
        }
        else
        {
            fixture.HuntingMap.IsActive = false;
        }

        await fixture.ShopAsync().ConfigureAwait(false);

        Assert.That(fixture.Bot.Money, Is.Zero);
    }

    /// <summary>
    /// <see cref="OfflinePlayer.IsOnShoppingTrip"/> stays <c>true</c> after <c>TryShoppingAsync</c> queues
    /// the trade action until the queued action actually finishes, so neither host-bot logic nor test
    /// scripts treat the bot as free in between.
    /// </summary>
    [Test]
    public async ValueTask ShoppingTripStaysMarkedUntilQueuedTradeEndsAsync()
    {
        var fixture = await CreateAsync(10 * Fare).ConfigureAwait(false);
        fixture.PutTo(fixture.HomeMap, MerchantPosition);

        Assert.That(await fixture.Navigator.TryShopAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.IsOnShoppingTrip, Is.True);

        // Arrives at the merchant and enqueues TradeAndUpgradeAsync without running it yet.
        Assert.That(await fixture.Navigator.TryShopAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.IsOnShoppingTrip, Is.True, "IsOnShoppingTrip must stay true until the queued trade finishes.");

        await fixture.Bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        Assert.That(fixture.Bot.IsOnShoppingTrip, Is.False);
    }

    /// <summary>
    /// Even when the queued trade cannot open the merchant or fails, <see cref="OfflinePlayer.IsOnShoppingTrip"/>
    /// is cleared once the queued action ends.
    /// </summary>
    [Test]
    public async ValueTask ShoppingTripClearsFlagEvenWhenQueuedTradeFailsAsync()
    {
        var fixture = await CreateAsync(10 * Fare).ConfigureAwait(false);
        fixture.PutTo(fixture.HomeMap, MerchantPosition);

        Assert.That(await fixture.Navigator.TryShopAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(await fixture.Navigator.TryShopAsync(fixture.HomeMap).ConfigureAwait(false), Is.True);
        Assert.That(fixture.Bot.IsOnShoppingTrip, Is.True);

        // Move the bot far from the merchant before the queued action executes so TryTradeAsync fails/returns false.
        fixture.Bot.Position = new Point(0, 0);

        await fixture.Bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        Assert.That(fixture.Bot.IsOnShoppingTrip, Is.False);
    }

    private static async ValueTask<Fixture> CreateAsync(int money)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var (huntingMap, lowerWarp, upperWarp) = BotMapFloorTest.AddTwoFloorMap(gameContext, 6);
        lowerWarp.Gate!.IsSpawnGate = true;
        lowerWarp.Costs = Fare / 2;
        upperWarp.Costs = Fare;

        var homeMap = BotMapFloorTest.CreateOpenMap(5);
        gameContext.Configuration.Maps.Add(homeMap.Definition);
        homeMap.Definition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            Id = Guid.NewGuid(),
            Map = homeMap.Definition,
            IsSpawnGate = true,
            X1 = MerchantPosition.X,
            Y1 = MerchantPosition.Y,
            X2 = MerchantPosition.X,
            Y2 = MerchantPosition.Y,
        });
        await AddMerchantAsync(homeMap).ConfigureAwait(false);

        var bot = await BotMapFloorTest.CreateHunterAsync(gameContext).ConfigureAwait(false);
        bot.SelectedCharacter!.CharacterClass = new HNMO.Persistence.BasicModel.CharacterClass { HomeMap = homeMap.Definition };
        bot.Money = money;
        var timeProvider = new BotMapFloorTest.ManualTimeProvider(Start);
        var fixture = new Fixture(bot, new BotNavigator(bot, timeProvider), timeProvider, homeMap, huntingMap);
        fixture.PutTo(homeMap, MerchantPosition);
        return fixture;
    }

    private static async ValueTask AddMerchantAsync(GameMap map)
    {
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item> { CreatePotion(ItemConstants.SmallHealingPotion, 0), CreatePotion(ItemConstants.SmallManaPotion, 1) });
        var definition = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), ObjectKind = NpcObjectKind.PassiveNpc, MerchantStore = store.Object };
        await AddNpcAsync(map, definition).ConfigureAwait(false);
    }

    private static async ValueTask AddBuffNpcAsync(Fixture fixture)
    {
        var boost = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue();
        boost.ConstantValue.Value = 10;
        var duration = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue();
        duration.ConstantValue.Value = 60;
        var effect = new HNMO.Persistence.BasicModel.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 3, Duration = duration };
        effect.PowerUpDefinitions.Add(new HNMO.Persistence.BasicModel.PowerUpDefinition { TargetAttribute = Stats.DefenseBase, Boost = boost });
        var definition = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 257, ObjectKind = NpcObjectKind.PassiveNpc, NpcWindow = NpcWindow.NpcDialog };
        definition.Buffs.Add(new HNMO.Persistence.BasicModel.Buff { MagicEffectDefinition = effect });
        fixture.Bot.GameContext.Configuration.Monsters.Add(definition);
        await AddNpcAsync(fixture.HomeMap, definition).ConfigureAwait(false);
    }

    private static async ValueTask AddNpcAsync(GameMap map, MonsterDefinition definition)
    {
        var area = new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = definition,
            GameMap = map.Definition,
            X1 = MerchantPosition.X,
            X2 = MerchantPosition.X,
            Y1 = MerchantPosition.Y,
            Y2 = MerchantPosition.Y,
            Quantity = 1,
        };
        var npc = new NonPlayerCharacter(area, definition, map);
        npc.Initialize();
        await map.AddAsync(npc).ConfigureAwait(false);
    }

    private static Item CreatePotion(ItemIdentifier identifier, byte slot)
    {
        var definition = new ItemDefinition
        {
            Group = (byte)identifier.Group,
            Number = identifier.Number!.Value,
            Value = PotionPrice,
            PriceDefinition = new HNMO.Persistence.BasicModel.ItemPriceDefinition { BasePriceFormula = "value" },
            Width = 1,
            Height = 1,
            Durability = 10,
        };

        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = definition;
        item.Object.Durability = 10;
        item.Object.ItemSlot = slot;
        return item.Object;
    }

    /// <summary>
    /// A bot in its home town, where a merchant stands, with a hunting ground on another map.
    /// </summary>
    private sealed record Fixture(OfflinePlayer Bot, BotNavigator Navigator, BotMapFloorTest.ManualTimeProvider TimeProvider, GameMap HomeMap, GameMapDefinition HuntingMap)
    {
        /// <summary>
        /// Puts the bot on the map, ready to act there. Its next checks for an errand are due at once.
        /// </summary>
        public void PutTo(GameMap map, Point position)
        {
            this.Bot.SetCurrentMapSilently(map);
            this.Bot.SelectedCharacter!.CurrentMap = map.Definition;
            this.Bot.Position = position;
            foreach (var name in new[] { "_nextShoppingCheckUtc", "_nextBuffCheckUtc" })
            {
                typeof(BotNavigator).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this.Navigator, DateTime.MinValue);
            }
        }

        /// <summary>
        /// Lets the bot do its shopping at the merchant next to it, including the trade in its own tick.
        /// </summary>
        public async ValueTask ShopAsync()
        {
            Assert.That(await this.Navigator.TryShopAsync(this.HomeMap).ConfigureAwait(false), Is.True);
            Assert.That(await this.Navigator.TryShopAsync(this.HomeMap).ConfigureAwait(false), Is.True);
            await this.Bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        }
    }
}
