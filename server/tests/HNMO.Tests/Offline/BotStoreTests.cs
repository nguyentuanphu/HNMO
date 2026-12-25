// <copyright file="BotStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicItem = HNMO.Persistence.BasicModel.Item;

/// <summary>
/// Tests of <see cref="BotStore"/>: bots sell simple gear which monsters dropped, and nobody gains from it.
/// </summary>
[TestFixture]
public class BotStoreTests
{
    private static readonly byte FirstSlot = InventoryConstants.FirstStoreItemSlotIndex;

    /// <summary>
    /// A merchant never pays as much as the bot asked, for each item a bot sells: with every level, with luck and option,
    /// worn down and repaired. And the bot isn't cheaper than the merchants.
    /// </summary>
    /// <param name="realm">The kind of server.</param>
    /// <returns>The task.</returns>
    [TestCase("Season 6.3")]
    [TestCase("Classic")]
    public async Task NobodyGainsAtAMerchantAsync(string realm)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (realm == "Classic")
        {
            await new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }
        else
        {
            await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        }

        var configuration = (await provider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var merchant = new ItemPriceCalculator();
        var wares = 0;
        foreach (var definition in configuration.Items)
        {
            foreach (var level in Enumerable.Range(0, BotStore.MaximumItemLevel + 1))
            {
                foreach (var optionLevel in Enumerable.Range(0, 5))
                {
                    var item = new BasicItem { Definition = definition, Level = (byte)level, Durability = 1, HasSkill = definition.Skill is not null };
                    foreach (var option in definition.PossibleItemOptions.SelectMany(options => options.PossibleOptions).Where(option => optionLevel > 0 && (option.OptionType == ItemOptionTypes.Luck || option.OptionType == ItemOptionTypes.Option)))
                    {
                        item.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink { ItemOption = option, Level = option.OptionType == ItemOptionTypes.Luck ? 0 : optionLevel });
                    }

                    if (!BotStore.IsWare(item))
                    {
                        continue;
                    }

                    wares++;
                    var price = BotStore.GetPrice(item);
                    var paid = Math.Max(merchant.CalculateSellingPrice(item), merchant.CalculateSellingPrice(item, 1));
                    Assert.That(price, Is.GreaterThan(paid * 1.1), $"{item} costs {price}, a merchant pays {paid}");
                    Assert.That(price, Is.GreaterThanOrEqualTo(merchant.CalculateFinalBuyingPrice(item)), item.ToString());
                    Assert.That(price, Is.LessThan(50_000_000), $"{item} is simple gear");
                }
            }
        }

        Assert.That(wares, Is.GreaterThan(1000));
    }

    /// <summary>
    /// Nothing is sold of which a mix or the refinery makes more, and nothing rare or bound.
    /// </summary>
    [Test]
    public void SellsOnlySimpleGear()
    {
        Assert.That(BotStore.IsWare(CreateItem()), Is.True);
        Assert.That(BotStore.IsWare(CreateItem(level: 3)), Is.True);
        Assert.That(BotStore.IsWare(CreateItem(level: 4)), Is.False, "from level 4 on, mixes and the refinery take it");
        Assert.That(BotStore.IsWare(CreateItem(number: 3)), Is.False, "the refinery takes it on every level");
        Assert.That(BotStore.IsWare(CreateItem(option: ItemOptionTypes.Luck)), Is.True);
        Assert.That(BotStore.IsWare(CreateItem(option: ItemOptionTypes.Option)), Is.True);
        foreach (var type in new[] { ItemOptionTypes.Excellent, ItemOptionTypes.HarmonyOption, ItemOptionTypes.AncientOption, ItemOptionTypes.AncientBonus, ItemOptionTypes.SocketOption, ItemOptionTypes.GuardianOption })
        {
            Assert.That(BotStore.IsWare(CreateItem(option: type)), Is.False, type.ToString());
        }

        var socket = CreateItem();
        socket.SocketCount = 1;
        Assert.That(BotStore.IsWare(socket), Is.False);
        var ancient = CreateItem();
        ancient.ItemSetGroups.Add(new HNMO.Persistence.BasicModel.ItemOfItemSet { AncientSetDiscriminator = 1 });
        Assert.That(BotStore.IsWare(ancient), Is.False);
        var switchedOff = CreateItem();
        switchedOff.Definition!.IsActive = false;
        Assert.That(BotStore.IsWare(switchedOff), Is.False);
        var refused = CreateItem();
        refused.Definition!.IsPersonalStoreSellable = false;
        Assert.That(BotStore.IsWare(refused), Is.False);
    }

    /// <summary>
    /// The bot takes what a monster dropped, and puts it into its store. It leaves what a player dropped, and takes nothing
    /// while the host doesn't want it.
    /// </summary>
    /// <param name="isMonsterDrop">Whether a monster dropped the item.</param>
    /// <param name="personalStores">The setting of the host.</param>
    /// <returns>The task.</returns>
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task TakesOnlyWhatMonstersDropAsync(bool isMonsterDrop, bool personalStores)
    {
        var bot = await CreateBotAsync(personalStores: personalStores).ConfigureAwait(false);
        var map = bot.CurrentMap!;
        var item = new TemporaryItem { Definition = CreateItem().Definition, Durability = 20, Level = 1 };
        await map.AddAsync(new DroppedItem(item, bot.Position, map, null!) { IsMonsterDrop = isMonsterDrop }).ConfigureAwait(false);

        await new ItemPickupHandler(bot, new BotMuHelperSettings()).PickupItemsAsync().ConfigureAwait(false);

        var isTaken = isMonsterDrop && personalStores;
        Assert.That(bot.ShopStorage!.Items.Count(), Is.EqualTo(isTaken ? 1 : 0));
        Assert.That(bot.Inventory!.Items, Is.Empty);
        if (isTaken)
        {
            Assert.That(bot.ShopStorage.Items.Single().Definition, Is.SameAs(item.Definition));
        }
    }

    /// <summary>
    /// The store opens in the safezone only, for ten minutes, and then not again for two hours.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpensForAWhileAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        var time = new BotForbiddenHomeMapTests.ManualTimeProvider(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero));
        var store = new BotStore(bot, time);
        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.False, "nothing to sell");

        var item = CreateItem();
        await bot.ShopStorage!.AddItemAsync(FirstSlot, item).ConfigureAwait(false);
        bot.Position = new Point(200, 200);
        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.False, "outside of the safezone");

        bot.Position = Town;
        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.True);
        Assert.That(item.GetStorePrice()?.Amount, Is.EqualTo(BotStore.GetPrice(item)));
        Assert.That(await store.StayAsync().ConfigureAwait(false), Is.True);

        time.Advance(BotStore.OpenDuration);
        Assert.That(await store.StayAsync().ConfigureAwait(false), Is.False);
        Assert.That(bot.ShopStorage.StoreOpen, Is.False);
        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.False, "not again at once");
        time.Advance(BotStore.Pause);
        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// A purchase goes the way of every personal store. The zen of the player is gone, and the bot keeps only what it needs.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellsToAPlayerAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        var item = CreateItem();
        await OpenStoreAsync(bot, item).ConfigureAwait(false);
        var price = item.GetStorePrice()!.Value.Amount;
        var buyer = await CreateBuyerAsync(bot).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, bot, FirstSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Does.Contain(item));
        Assert.That(buyer.Money, Is.EqualTo(1_000_000 - price));
        Assert.That(bot.Money, Is.EqualTo(price));
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        Assert.That(bot.Money, Is.Zero, "the zen leaves the game");
        Assert.That(bot.ShopStorage!.StoreOpen, Is.False, "sold out");
    }

    /// <summary>
    /// An account can't buy more than the host allows in a day, not even at several bots at the same moment. A purchase which
    /// fails doesn't count.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PurchasesAreLimitedAsync()
    {
        var bots = new List<OfflinePlayer>();
        for (var i = 0; i < 6; i++)
        {
            var bot = await CreateBotAsync(maximumPurchases: 2).ConfigureAwait(false);
            await OpenStoreAsync(bot, CreateItem()).ConfigureAwait(false);
            bots.Add(bot);
        }

        // One buyer with the same account at every bot: the server handles the requests of one player one after the other, so
        // several at the same moment need several players. Each has its own bag, so nothing else than the limit stops them.
        var buyers = new List<Player>();
        foreach (var bot in bots)
        {
            var player = await CreateBuyerAsync(bot).ConfigureAwait(false);
            ((HNMO.Persistence.BasicModel.Account)player.Account!).Id = ((HNMO.Persistence.BasicModel.Account)(buyers.FirstOrDefault() ?? player).Account!).Id;
            buyers.Add(player);
        }

        var action = new BuyRequestAction();
        buyers[0].Money = 0;
        for (var i = 0; i < 3; i++)
        {
            await action.BuyItemAsync(buyers[0], bots[0], FirstSlot).ConfigureAwait(false);
        }

        Assert.That(buyers[0].Inventory!.Items, Is.Empty, "no zen");
        buyers[0].Money = 1_000_000;

        await Task.WhenAll(bots.Zip(buyers, (bot, buyer) => Task.Run(() => action.BuyItemAsync(buyer, bot, FirstSlot).AsTask()))).ConfigureAwait(false);
        Assert.That(buyers.Sum(buyer => buyer.Inventory!.Items.Count()), Is.EqualTo(2), "at the same moment");
        for (var i = 0; i < bots.Count; i++)
        {
            await action.BuyItemAsync(buyers[i], bots[i], FirstSlot).ConfigureAwait(false);
        }

        Assert.That(buyers.Sum(buyer => buyer.Inventory!.Items.Count()), Is.EqualTo(2), "one after the other");

        var other = await CreateBuyerAsync(bots.First(bot => bot.ShopStorage!.StoreOpen)).ConfigureAwait(false);
        await action.BuyItemAsync(other, bots.First(bot => bot.ShopStorage!.StoreOpen), FirstSlot).ConfigureAwait(false);
        Assert.That(other.Inventory!.Items.Count(), Is.EqualTo(1), "another account has its own limit");
    }

    /// <summary>
    /// The host changed the value of the item while the store was open, so that a merchant pays more by now: nothing is sold.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusesAPriceBelowTheMerchantsAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        var item = CreateItem();
        await OpenStoreAsync(bot, item).ConfigureAwait(false);
        item.SetStorePrice(new ShopPrice((int)BotStore.GetMinimumPrice(item) - 1));
        var buyer = await CreateBuyerAsync(bot).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, bot, FirstSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Is.Empty);
        Assert.That(buyer.Money, Is.EqualTo(1_000_000));
        Assert.That(bot.ShopStorage!.Items, Does.Contain(item));
    }

    /// <summary>
    /// An item which may not be sold any more goes back into the bag, and the bot sells the others. While the bag is full, the
    /// store stays closed.
    /// </summary>
    /// <param name="hasFullBag">Whether the bag is full.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnItemWhichMayNotBeSoldDoesNotKeepTheStoreClosedAsync(bool hasFullBag)
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        var (refused, good) = (CreateItem(), CreateItem());
        await bot.ShopStorage!.AddItemAsync(FirstSlot, refused).ConfigureAwait(false);
        await bot.ShopStorage.AddItemAsync((byte)(FirstSlot + 1), good).ConfigureAwait(false);
        refused.SetStorePrice(new ShopPrice(1));
        refused.Definition!.IsPersonalStoreSellable = false;
        var filling = new List<Item>();
        while (hasFullBag && bot.Inventory!.CheckInvSpace(refused) is { } slot)
        {
            filling.Add(CreateItem());
            await bot.Inventory.AddItemAsync((byte)slot, filling[^1]).ConfigureAwait(false);
        }

        var store = new BotStore(bot, TimeProvider.System);
        if (hasFullBag)
        {
            Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.False);
            Assert.That(bot.ShopStorage.Items, Does.Contain(refused));
            await bot.Inventory!.RemoveItemAsync(filling[0]).ConfigureAwait(false);
        }

        Assert.That(await store.TryOpenAsync().ConfigureAwait(false), Is.True);

        Assert.That(good.GetStorePrice()?.Amount, Is.EqualTo(BotStore.GetPrice(good)));
        Assert.That(bot.ShopStorage.Items, Is.EqualTo(new[] { good }));
        Assert.That(bot.Inventory!.Items, Does.Contain(refused));
    }

    /// <summary>
    /// The sale is saved when the messages go out. One which fails doesn't change that it counts, and the zen leaves the game.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ASaleCountsAlsoWhenAMessageFailsAsync()
    {
        var bot = await CreateBotAsync(maximumPurchases: 1).ConfigureAwait(false);
        await OpenStoreAsync(bot, CreateItem()).ConfigureAwait(false);
        var buyer = await CreateBuyerAsync(bot).ConfigureAwait(false);
        Moq.Mock.Get(buyer.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.Inventory.IPlayerShopBuyRequestResultPlugIn>()!)
            .Setup(view => view.ShowResultAsync(Moq.It.IsAny<IIdentifiable>(), HNMO.GameLogic.Views.Inventory.ItemBuyResult.Success, Moq.It.IsAny<Item>()))
            .Throws(new InvalidOperationException("The connection is gone."));

        try
        {
            await new BuyRequestAction().BuyItemAsync(buyer, bot, FirstSlot).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // The message.
        }

        Assert.That(buyer.Inventory!.Items.Count(), Is.EqualTo(1));
        await bot.DrainPendingBotActionsAsync().ConfigureAwait(false);
        Assert.That(bot.Money, Is.Zero, "the zen leaves the game");
        using var next = BotStore.BeginPurchase(bot, buyer);
        Assert.That(next?.IsAllowed, Is.False, "the purchase counts");
    }

    /// <summary>
    /// A purchase which began before midnight and fails after it gives nothing back to the new day.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFailedPurchaseOfYesterdayDoesNotCountForTodayAsync()
    {
        var bot = await CreateBotAsync(maximumPurchases: 1).ConfigureAwait(false);
        var buyer = await CreateBuyerAsync(bot).ConfigureAwait(false);
        var time = new BotForbiddenHomeMapTests.ManualTimeProvider(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero));
        var yesterday = BotStore.BeginPurchase(bot, buyer, time)!;
        time.Advance(TimeSpan.FromDays(1));
        var today = BotStore.BeginPurchase(bot, buyer, time)!;
        Assert.That(today.IsAllowed, Is.True);
        today.Complete(new ShopPrice(1));

        yesterday.Dispose();

        Assert.That(BotStore.BeginPurchase(bot, buyer, time)?.IsAllowed, Is.False);
    }

    private static readonly Point Town = new(100, 100);

    private static async ValueTask OpenStoreAsync(OfflinePlayer bot, Item item)
    {
        Assert.That(await bot.ShopStorage!.AddItemAsync(FirstSlot, item).ConfigureAwait(false), Is.True);
        Assert.That(await new BotStore(bot, TimeProvider.System).TryOpenAsync().ConfigureAwait(false), Is.True);
    }

    private static async ValueTask<OfflinePlayer> CreateBotAsync(bool personalStores = true, int maximumPurchases = 5)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { PersonalStores = personalStores, MaximumPurchasesPerDay = maximumPurchases }) },
        ]);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.IsAlive = true;
        bot.Attributes![Stats.Level] = 100;

        var terrain = new byte[ushort.MaxValue + 3];
        terrain[(Town.Y * 256) + Town.X + 3] = 1;
        var definition = new HNMO.Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, TerrainData = terrain };
        bot.SetCurrentMapSilently(new GameMap(definition, TimeSpan.FromMinutes(1), 8));
        bot.Position = Town;
        return bot;
    }

    private static async ValueTask<Player> CreateBuyerAsync(Player bot)
    {
        var buyer = await PlayerTestHelper.CreatePlayerAsync(bot.GameContext).ConfigureAwait(false);
        buyer.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "buyer" };
        buyer.Money = 1_000_000;
        await bot.AddObserverAsync(buyer).ConfigureAwait(false);
        return buyer;
    }

    private static BasicItem CreateItem(byte level = 0, short number = 1, ItemOptionType? option = null)
    {
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Name = "Short Sword",
            Group = 0,
            Number = number,
            Width = 1,
            Height = 3,
            Durability = 20,
            Value = 1000,
            DropLevel = 3,
            MaximumItemLevel = 15,
            IsPersonalStoreSellable = true,
            IsTradable = true,
            IsDroppable = true,
            IsStorable = true,
            IsActive = true,
        };
        var item = new BasicItem { Id = Guid.NewGuid(), Definition = definition, Durability = 20, Level = level };
        if (option is not null)
        {
            item.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink { ItemOption = new HNMO.Persistence.BasicModel.IncreasableItemOption { OptionType = option } });
        }

        return item;
    }
}
