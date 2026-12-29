// <copyright file="PersonalStoreSavePostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// A purchase in a personal store while the seller is saved, with a real database. Set <c>HNMO_TEST_POSTGRES</c> to the
/// connection string of a disposable PostgreSQL server to run it.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class PersonalStoreSavePostgresTests
{
    private const int Price = 1000;

    private readonly string _databaseName = "hnmo_personal_store_save_" + Guid.NewGuid().ToString("N");
    private IDisposable? _connectionSettings;
    private PersistenceContextProvider _provider = null!;
    private GameConfiguration _configuration = null!;
    private GameContext _game = null!;

    /// <summary>Creates the database.</summary>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(connectionString) || connectionString == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a connection string to run the PostgreSQL tests of the personal store.");
        }

        var server = new NpgsqlConnectionStringBuilder(connectionString);
        this._connectionSettings = ConnectionConfigurator.UseTemporarily(new OneDatabaseSettingProvider($"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={this._databaseName};Command Timeout=120;"));
        if (!JsonConverterRegistry.Converters.OfType<LocalizedStringJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        if (!JsonConverterRegistry.Converters.OfType<BinaryAsHexJsonConverter>().Any())
        {
            JsonConverterRegistry.RegisterConverter(new BinaryAsHexJsonConverter());
        }

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await this._provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await new VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        this._configuration = (GameConfiguration)await new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._provider).GetOwnerAsync().ConfigureAwait(false);
        var maps = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        this._game = new GameContext(this._configuration, this._provider, maps, new NullLoggerFactory(), new PlugInManager([], new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = this._game.PlugInManager;
        maps.PathFinderPool = this._game.PathFinderPool;
    }

    /// <summary>Drops the database.</summary>
    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (this._connectionSettings is null)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var context = new EntityDataContext();
            await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        finally
        {
            this._connectionSettings.Dispose();
        }
    }

    /// <summary>The seller is saved between the payment and the save of the sale: the zen of both is right afterwards.</summary>
    [Test]
    public async Task ASaveBetweenPaymentAndSaleKeepsTheZenAsync()
    {
        var (seller, buyer) = await this.CreatePlayersAsync("between", 1).ConfigureAwait(false);
        var item = seller.ShopStorage!.Items.Single();
        using var context = this._provider.CreateNewTradeContext();
        var purchase = new ShopPurchase(buyer, seller, new ShopPrice(Price), context) { Item = item, ItemSlot = item.ItemSlot };
        Assert.That(await ShopPrices.GetExchange(ShopPriceKind.Zen).TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Success));

        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

        context.TakeOver(item, seller.PersistenceContext);
        await seller.ShopStorage.RemoveItemAsync(item).ConfigureAwait(false);
        item.ItemSlot = (byte)buyer.Inventory!.CheckInvSpace(item)!;
        item.SetStorePrice(null);
        await buyer.Inventory.AddItemAsync(item).ConfigureAwait(false);
        Assert.That(await BuyRequestAction.SaveSaleAsync(purchase, item, context).ConfigureAwait(false), Is.True);
        buyer.PersistenceContext.AttachWithoutParent(item);

        await this.AssertSavedAsync("between", seller, buyer, 1).ConfigureAwait(false);
    }

    /// <summary>Many purchases, while the seller is saved again and again.</summary>
    [Test]
    public async Task PurchasesWhileTheSellerIsSavedKeepZenAndItemsAsync()
    {
        const int count = 24;
        for (var round = 0; round < 10; round++)
        {
            var name = $"many{round}";
            var (seller, buyer) = await this.CreatePlayersAsync(name, count).ConfigureAwait(false);
            await seller.AddObserverAsync(buyer).ConfigureAwait(false);
            seller.ShopStorage!.StoreOpen = true;
            using var stop = new CancellationTokenSource();
            var saves = 0;
            var saving = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    await seller.SaveProgressAsync().ConfigureAwait(false);
                    saves++;
                }
            });
            foreach (var slot in seller.ShopStorage.Items.Select(item => item.ItemSlot).ToList())
            {
                await new BuyRequestAction().BuyItemAsync(buyer, seller, slot).ConfigureAwait(false);
            }

            await stop.CancelAsync().ConfigureAwait(false);
            await saving.ConfigureAwait(false);
            TestContext.Out.WriteLine($"{name}: {saves} saves, {buyer.Inventory!.Items.Count()} bought");
            await this.AssertSavedAsync(name, seller, buyer, count).ConfigureAwait(false);
        }
    }

    /// <summary>A purchase, step by step, with a save between the payment and the save of the sale.</summary>
    [Test]
    public async Task ThePurchaseKeepsTheZenAsync([Values("zen", "item", "coin")] string price, [Values("none", "seller", "buyer", "both")] string saves)
    {
        var name = "p" + price[0] + saves[..2];
        var (seller, buyer) = await this.CreatePlayersAsync(name, 1).ConfigureAwait(false);
        var bless = this._configuration.Items.First(item => item is { Group: 14, Number: 13 });
        var shopPrice = price switch
        {
            "item" => new ShopPrice(1, bless),
            "coin" => new ShopPrice(100, null, CashShopCoinType.WCoinC),
            _ => new ShopPrice(Price),
        };
        if (price == "item")
        {
            var jewel = buyer.PersistenceContext.CreateNew<Item>();
            jewel.Definition = bless;
            jewel.Durability = 1;
            Assert.That(await buyer.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
        }

        buyer.Account!.WCoinC = 1000;
        seller.Money = 5000;
        await seller.SaveProgressAsync().ConfigureAwait(false);
        await buyer.SaveProgressAsync().ConfigureAwait(false);
        var item = seller.ShopStorage!.Items.Single();
        using var context = this._provider.CreateNewTradeContext();
        var purchase = new ShopPurchase(buyer, seller, shopPrice, context) { Item = item, ItemSlot = item.ItemSlot };
        Assert.That(await ShopPrices.GetExchange(shopPrice.Kind).TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Success));
        await SaveAsync(saves, seller, buyer).ConfigureAwait(false);
        context.TakeOver(item, seller.PersistenceContext);
        await seller.ShopStorage.RemoveItemAsync(item).ConfigureAwait(false);
        item.ItemSlot = (byte)buyer.Inventory!.CheckInvSpace(item)!;
        item.SetStorePrice(null);
        await buyer.Inventory.AddItemAsync(item).ConfigureAwait(false);
        var result = "saved";
        try
        {
            result = await BuyRequestAction.SaveSaleAsync(purchase, item, context).ConfigureAwait(false) ? "saved" : "refused";
            buyer.PersistenceContext.AttachWithoutParent(item);
            foreach (var (paid, _) in purchase.PaymentItems)
            {
                seller.PersistenceContext.AttachWithoutParent(paid);
            }
        }
        catch (Exception ex)
        {
            result = ex.GetType().Name + " " + ex.Message;
        }

        await this.ReportAsync($"purchase {price} save={saves} {result}", name, seller, buyer).ConfigureAwait(false);
    }

    /// <summary>A trade with a save of the traders between the offer and its end.</summary>
    [Test]
    public async Task TheTradeKeepsTheZenAsync([Values("accept", "cancel", "leave", "onlybuyeroffers")] string end, [Values("none", "seller", "buyer", "both")] string saves)
    {
        var name = "t" + end[0] + saves[..2];
        var (second, first) = await this.CreatePlayersAsync(name, 1).ConfigureAwait(false);
        second.Money = 5000;
        await second.SaveProgressAsync().ConfigureAwait(false);
        var jewel = first.PersistenceContext.CreateNew<Item>();
        jewel.Definition = this._configuration.Items.First(item => item is { Group: 14, Number: 13 });
        jewel.Durability = 1;
        Assert.That(await first.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
        await first.AddObserverAsync(second).ConfigureAwait(false);
        await second.AddObserverAsync(first).ConfigureAwait(false);

        // An offline player may not ask for a trade, so the request is made here.
        var session = new TradeSession(first, second);
        (first.TradeSession, second.TradeSession) = (session, session);
        (first.TradingPartner, second.TradingPartner) = (second, first);
        Assert.That(await first.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await second.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
        Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        await new TradeMoneyAction().TradeMoneyAsync(first, 1000).ConfigureAwait(false);
        if (end != "onlybuyeroffers")
        {
            await new TradeMoneyAction().TradeMoneyAsync(second, 300).ConfigureAwait(false);
        }

        await first.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
        Assert.That(await first.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false), Is.True);
        await SaveAsync(saves, second, first).ConfigureAwait(false);
        var isLeaving = end == "leave";
        if (end is "accept" or "onlybuyeroffers")
        {
            await new TradeButtonAction().TradeButtonChangedAsync(first, TradeButtonState.Checked).ConfigureAwait(false);
            await new TradeButtonAction().TradeButtonChangedAsync(second, TradeButtonState.Checked).ConfigureAwait(false);
        }
        else if (end == "cancel")
        {
            await new TradeCancelAction().CancelTradeAsync(first).ConfigureAwait(false);
        }
        else
        {
            await first.DisconnectAsync().ConfigureAwait(false);
        }

        await this.ReportAsync($"trade {end} save={saves}", name, second, first, isLeaving).ConfigureAwait(false);
    }

    private static async Task SaveAsync(string who, Player seller, Player buyer)
    {
        if (who is "seller" or "both")
        {
            Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        if (who is "buyer" or "both")
        {
            Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }
    }

    // The database holds the zen of the game, right after a finished handover and in any case after one more save; and a
    // player who then spends or gets exactly the zen of the handover is saved as well.
    private async Task ReportAsync(string what, string name, Player seller, Player buyer, bool buyerLeft = false)
    {
        var isWritten = !what.StartsWith("trade cancel", StringComparison.Ordinal) && !buyerLeft;
        if (isWritten)
        {
            Assert.That(await this.ReadAsync(name).ConfigureAwait(false), Is.EqualTo((seller.Money, buyer.Money)), what + ", right after it");
            var (sellerBefore, buyerBefore) = (seller.Money, buyer.Money);
            seller.Money -= 1000;
            buyer.Money += 1000;
            await SaveAsync("both", seller, buyer).ConfigureAwait(false);
            Assert.That(await this.ReadAsync(name).ConfigureAwait(false), Is.EqualTo((sellerBefore - 1000, buyerBefore + 1000)), what + ", the same zen back");
            return;
        }

        await SaveAsync(buyerLeft ? "seller" : "both", seller, buyer).ConfigureAwait(false);
        Assert.That(await this.ReadAsync(name).ConfigureAwait(false), Is.EqualTo((5000, 1_000_000)), what + ", after one more save");
    }

    /// <summary>
    /// A server which stops during a trade: what is offered must still be in the stored inventory, whatever saved the
    /// player meanwhile. Afterwards, what waited is done.
    /// </summary>
    /// <param name="way">What saves the player.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task AStopDuringATradeLosesNothingAsync([Values("periodic", "coins", "later", "restart")] string way)
    {
        var name = "x" + way;
        var (second, first) = await this.CreatePlayersAsync(name, 1).ConfigureAwait(false);
        var jewel = first.PersistenceContext.CreateNew<Item>();
        jewel.Definition = this._configuration.Items.First(item => item is { Group: 14, Number: 13 });
        jewel.Durability = 1;
        Assert.That(await first.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
        await this._game.AddPlayerAsync(first).ConfigureAwait(false);
        await this._game.AddPlayerAsync(second).ConfigureAwait(false);
        try
        {
            await first.AddObserverAsync(second).ConfigureAwait(false);
            await second.AddObserverAsync(first).ConfigureAwait(false);
            var session = new TradeSession(first, second);
            (first.TradeSession, second.TradeSession) = (session, session);
            (first.TradingPartner, second.TradingPartner) = (second, first);
            Assert.That(await first.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
            Assert.That(await second.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
            await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
            await new TradeMoneyAction().TradeMoneyAsync(first, 1000).ConfigureAwait(false);
            await first.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
            Assert.That(await first.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false), Is.True);
            var stored = await this.ReadOwnerAsync(jewel.GetId()).ConfigureAwait(false);
            Assert.That(stored, Is.Not.Null);

            switch (way)
            {
                case "periodic":
                    await new HNMO.GameLogic.PlugIns.PeriodicSaveProgressPlugIn().ExecuteTaskAsync(this._game).ConfigureAwait(false);
                    break;
                case "coins":
                    await HNMO.GameLogic.PlugIns.Missions.MissionCoinGranter.GrantAsync(this._game, new HNMO.GameLogic.PlugIns.Missions.CoinGrant(first.Account!.LoginName, CashShopCoinType.WCoinC, 5, "Mission", "test-" + name)).ConfigureAwait(false);
                    break;
                case "later":
                    Assert.That(await first.SaveProgressOnceNothingIsOfferedAsync().ConfigureAwait(false), Is.False);
                    break;
                default:
                    Assert.That(await first.SaveProgressBeforeRestartAsync().ConfigureAwait(false), Is.True);
                    Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
                    break;
            }

            Assert.That(await this.ReadOwnerAsync(jewel.GetId()).ConfigureAwait(false), Is.EqualTo(stored), "the offered item after a stop");
            Assert.That((await this.ReadAsync(name).ConfigureAwait(false)).Buyer, Is.EqualTo(1_000_000), "the offered zen after a stop");

            if (way != "restart")
            {
                await new TradeCancelAction().CancelTradeAsync(first).ConfigureAwait(false);
            }

            if (way == "coins")
            {
                Assert.That(() => first.Account!.WCoinC, Is.EqualTo(5).After(10_000, 50), "the coins once the trade is over");
            }

            Assert.That(first.Money, Is.EqualTo(1_000_000));
            Assert.That(first.Inventory.Items, Does.Contain(jewel));
            Assert.That(await first.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(await this.ReadOwnerAsync(jewel.GetId()).ConfigureAwait(false), Is.EqualTo(stored));
        }
        finally
        {
            await this._game.RemovePlayerAsync(first).ConfigureAwait(false);
            await this._game.RemovePlayerAsync(second).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Everybody is saved for a restart. Then either all are disconnected at once, like at the server's shutdown, or the
    /// process ends hard. Whatever a player did in that moment, no item and no zen gets lost or doubled.
    /// </summary>
    /// <param name="what">What the player does.</param>
    /// <param name="stop">How the server ends.</param>
    /// <returns>A task.</returns>
    [Test]
    public async Task AServerStopKeepsItemsAndZenAsync([Values("hunting", "trade", "tradeend", "mix", "mixdone", "mixfull", "store", "storebuy", "pet", "petowned")] string what, [Values("planned", "hard")] string stop)
    {
        var rounds = stop == "hard" ? 1 : what is "trade" or "tradeend" or "storebuy" ? 20 : 3;
        for (var round = 0; round < rounds; round++)
        {
            var name = $"{stop[0]}{what[..3]}{what[^1]}{round}";
            var (second, first) = await this.CreatePlayersAsync(name, 1).ConfigureAwait(false);
            second.Money = 5000;
            var firstJewel = await this.AddJewelAsync(first, 13).ConfigureAwait(false);
            var secondJewel = await this.AddJewelAsync(second, 14).ConfigureAwait(false);
            var pet = what.StartsWith("pet", StringComparison.Ordinal) ? await this.AddPetAsync(first, isSpirit: what == "pet").ConfigureAwait(false) : null;
            await first.SaveProgressAsync().ConfigureAwait(false);
            await second.SaveProgressAsync().ConfigureAwait(false);
            await this._game.AddPlayerAsync(first).ConfigureAwait(false);
            await this._game.AddPlayerAsync(second).ConfigureAwait(false);
            await first.AddObserverAsync(second).ConfigureAwait(false);
            await second.AddObserverAsync(first).ConfigureAwait(false);
            var before = await this.ReadContentAsync(name).ConfigureAwait(false);
            switch (what)
            {
                case "trade":
                case "tradeend":
                    var session = new TradeSession(first, second);
                    (first.TradeSession, second.TradeSession) = (session, session);
                    (first.TradingPartner, second.TradingPartner) = (second, first);
                    await first.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                    await second.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                    await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
                    await new TradeMoneyAction().TradeMoneyAsync(first, 1000).ConfigureAwait(false);
                    await new TradeMoneyAction().TradeMoneyAsync(second, 300).ConfigureAwait(false);
                    await OfferAsync(first, firstJewel).ConfigureAwait(false);
                    await OfferAsync(second, secondJewel).ConfigureAwait(false);
                    Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
                    break;
                case "mix":
                case "mixfull":
                case "mixdone":
                    Assert.That(await first.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
                    first.BackupInventory = new BackupItemStorage(first.Inventory!.ItemStorage);
                    await OfferAsync(first, firstJewel).ConfigureAwait(false);
                    if (what == "mixfull")
                    {
                        while (first.Inventory.FreeSlots.Any())
                        {
                            await this.AddJewelAsync(first, 16).ConfigureAwait(false);
                        }
                    }
                    else if (what == "mixdone")
                    {
                        // The mix took the jewel and made another item, which still lies in the window.
                        await first.TemporaryStorage!.RemoveItemAsync(firstJewel).ConfigureAwait(false);
                        await first.PersistenceContext.DeleteAsync(firstJewel).ConfigureAwait(false);
                        first.BackupInventory = null;
                        var made = first.PersistenceContext.CreateNew<Item>();
                        made.Definition = this._configuration.Items.First(item => item is { Group: 12, Number: 15 });
                        made.Durability = 1;
                        Assert.That(await first.TemporaryStorage.AddItemAsync(0, made).ConfigureAwait(false), Is.True);
                    }

                    break;
                case "store":
                case "storebuy":
                    second.ShopStorage!.StoreOpen = true;
                    break;
                case "pet":
                case "petowned":
                    Assert.That(await first.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
                    first.OpenedNpc = new NonPlayerCharacter(null!, this._configuration.Monsters.First(npc => npc.NpcWindow == NpcWindow.PetTrainer), null!);
                    first.BackupInventory = new BackupItemStorage(first.Inventory!.ItemStorage);
                    await new MoveItemAction().MoveItemAsync(first, pet!.ItemSlot, Storages.Inventory, 0, Storages.PetTrainer).ConfigureAwait(false);
                    Assert.That(first.TemporaryStorage!.Items, Does.Contain(pet));
                    break;
                default:
                    first.TryAddMoney(77);
                    await this.AddJewelAsync(first, 16).ConfigureAwait(false);
                    break;
            }

            var ware = second.ShopStorage!.Items.Single().ItemSlot;
            if (what != "tradeend")
            {
                // This one closes every trade; the other case is a trade which gets finished while its players leave.
                await this._game.ForEachPlayerAsync(async player => await player.SaveProgressBeforeRestartAsync().ConfigureAwait(false)).ConfigureAwait(false);
            }

            if (stop == "planned")
            {
                if (what == "hunting")
                {
                    // Something more happens between the save of everybody and the end.
                    first.TryAddMoney(7);
                }

                var buying = what switch
                {
                    "storebuy" => Task.Run(async () => await new BuyRequestAction().BuyItemAsync(first, second, ware).ConfigureAwait(false)),
                    "tradeend" => Task.Run(async () =>
                    {
                        await new TradeButtonAction().TradeButtonChangedAsync(first, TradeButtonState.Checked).ConfigureAwait(false);
                        await new TradeButtonAction().TradeButtonChangedAsync(second, TradeButtonState.Checked).ConfigureAwait(false);
                    }),
                    _ => Task.CompletedTask,
                };
                if (what is "storebuy" or "tradeend")
                {
                    await Task.Delay(round).ConfigureAwait(false);
                }

                // The same as GameServer.ShutdownAsync.
                var players = await this._game.GetPlayersAsync().ConfigureAwait(false);
                await Task.WhenAll(players.Select(player => player.DisconnectAsync().AsTask())).ConfigureAwait(false);
                await buying.ConfigureAwait(false);
            }

            var after = await this.ReadContentAsync(name).ConfigureAwait(false);
            var expected = (what, stop) switch
            {
                ("hunting", "hard") => before with { FirstZen = before.FirstZen + 77, FirstItems = Add(before.FirstItems, "14-16") },
                ("hunting", _) => before with { FirstZen = before.FirstZen + 84, FirstItems = Add(before.FirstItems, "14-16") },
                ("mixdone", "planned") => before with { FirstItems = "12-15" },
                ("mixfull", "planned") => before with { FirstItems = after.FirstItems },
                ("storebuy", _) when after.FirstZen != before.FirstZen => before with { FirstZen = before.FirstZen - Price, SecondZen = before.SecondZen + Price, FirstItems = after.FirstItems, SecondItems = "14-14" },
                ("tradeend", _) when after.FirstZen != before.FirstZen => new Content(before.FirstZen - 700, before.FirstItems.Replace("14-13", "14-14", StringComparison.Ordinal), before.SecondZen + 700, before.SecondItems.Replace("14-14", "14-13", StringComparison.Ordinal)),
                _ => before,
            };
            Assert.That(after, Is.EqualTo(expected), $"{what}, {stop}, round {round}");
            if (what is "mixfull" && stop == "planned")
            {
                Assert.That(after.FirstItems.Split('+').Count(item => item == "14-13"), Is.EqualTo(1));
            }
            else if (what is "storebuy")
            {
                Assert.That((after.FirstItems + "+" + after.SecondItems).Split('+'), Has.Length.EqualTo((before.FirstItems + "+" + before.SecondItems).Split('+').Length));
            }

            if (stop == "hard")
            {
                await first.DisconnectAsync().ConfigureAwait(false);
                await second.DisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    private static string Add(string items, string item) => string.Join('+', items.Split('+').Append(item).Order());

    private static async Task OfferAsync(Player player, Item item)
    {
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
    }

    private async Task<Item> AddJewelAsync(Player player, short number)
    {
        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = this._configuration.Items.First(item => item.Group == 14 && item.Number == number);
        jewel.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
        return jewel;
    }

    /// <summary>Gives the player the spirit of a raven, or a raven which has gained experience.</summary>
    private async Task<Item> AddPetAsync(Player player, bool isSpirit)
    {
        var pet = player.PersistenceContext.CreateNew<Item>();
        pet.Definition = this._configuration.Items.First(item => item.Group == 13 && item.Number == (isSpirit ? 31 : 5));
        pet.Durability = 1;
        pet.PetExperience = isSpirit ? 0 : 1234;
        Assert.That(await player.Inventory!.AddItemAsync(pet).ConfigureAwait(false), Is.True);
        return pet;
    }

    private async Task<Content> ReadContentAsync(string name)
    {
        using var context = this._provider.CreateNewPlayerContext(this._configuration);
        var second = (await context.GetAccountByLoginNameAsync(name + "s").ConfigureAwait(false))!.Characters.Single().Inventory!;
        var first = (await context.GetAccountByLoginNameAsync(name + "b").ConfigureAwait(false))!.Characters.Single().Inventory!;
        return new Content(first.Money, ItemsOf(first), second.Money, ItemsOf(second));

        static string ItemsOf(ItemStorage storage) => string.Join('+', storage.Items.Select(item => $"{item.Definition!.Group}-{item.Definition.Number}" + (item.PetExperience > 0 ? $":{item.PetExperience}" : string.Empty)).Order());
    }

    private sealed record Content(int FirstZen, string FirstItems, int SecondZen, string SecondItems);

    private async Task<Guid?> ReadOwnerAsync(Guid itemId)
    {
        await using var context = new EntityDataContext();
        await context.Database.OpenConnectionAsync().ConfigureAwait(false);
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT \"ItemStorageId\" FROM data.\"Item\" WHERE \"Id\" = '{itemId}'";
        return await command.ExecuteScalarAsync().ConfigureAwait(false) as Guid?;
    }

    private async Task<(int Seller, int Buyer)> ReadAsync(string name)
    {
        using var context = this._provider.CreateNewPlayerContext(this._configuration);
        var seller = (await context.GetAccountByLoginNameAsync(name + "s").ConfigureAwait(false))!.Characters.Single().Inventory!.Money;
        return (seller, (await context.GetAccountByLoginNameAsync(name + "b").ConfigureAwait(false))!.Characters.Single().Inventory!.Money);
    }

    private async Task AssertSavedAsync(string name, Player seller, Player buyer, int count)
    {
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        using var context = this._provider.CreateNewPlayerContext(this._configuration);
        var savedSeller = (await context.GetAccountByLoginNameAsync(name + "s").ConfigureAwait(false))!.Characters.Single().Inventory!;
        var savedBuyer = (await context.GetAccountByLoginNameAsync(name + "b").ConfigureAwait(false))!.Characters.Single().Inventory!;
        Assert.Multiple(() =>
        {
            Assert.That(seller.Money + buyer.Money, Is.EqualTo(1_000_000), "zen in the game");
            Assert.That(savedSeller.Money, Is.EqualTo(seller.Money), "zen of the seller in the database");
            Assert.That(savedBuyer.Money, Is.EqualTo(buyer.Money), "zen of the buyer in the database");
            Assert.That(savedBuyer.Items, Has.Count.EqualTo(buyer.Inventory!.Items.Count()));
            Assert.That(savedSeller.Items.Concat(savedBuyer.Items).Select(item => item.GetId()).Distinct().Count(), Is.EqualTo(count), "every item is there once");
            Assert.That(savedSeller.Items.Count + savedBuyer.Items.Count, Is.EqualTo(count));
        });
    }

    private async Task<(OfflinePlayer Seller, OfflinePlayer Buyer)> CreatePlayersAsync(string name, int wares)
    {
        var ware = this._configuration.Items.First(item => item is { Width: 1, Height: 1, IsPersonalStoreSellable: true, Group: 14 });
        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            foreach (var isSeller in new[] { true, false })
            {
                var account = context.CreateNew<Account>();
                account.LoginName = name + (isSeller ? "s" : "b");
                account.PasswordHash = "x";
                account.Vault = context.CreateNew<ItemStorage>();
                var character = context.CreateNew<Character>();
                character.Name = account.LoginName;
                character.CharacterClass = this._configuration.CharacterClasses.First();
                character.CurrentMap = this._configuration.Maps.First(map => map.Number == 0);
                character.Inventory = context.CreateNew<ItemStorage>();
                character.Inventory.Money = isSeller ? 0 : 1_000_000;
                for (var i = 0; isSeller && i < wares; i++)
                {
                    var item = context.CreateNew<Item>();
                    item.Definition = ware;
                    item.Durability = 1;
                    item.ItemSlot = (byte)(InventoryConstants.FirstStoreItemSlotIndex + i);
                    item.SetStorePrice(new ShopPrice(Price));
                    character.Inventory.Items.Add(item);
                }

                account.Characters.Add(character);
            }

            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        return (await this.LoadAsync(name + "s").ConfigureAwait(false), await this.LoadAsync(name + "b").ConfigureAwait(false));
    }

    private async Task<OfflinePlayer> LoadAsync(string login)
    {
        var player = new OfflinePlayer(this._game);
        player.Account = (await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account.Characters.Single()).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        return player;
    }

    private sealed class OneDatabaseSettingProvider : IDatabaseConnectionSettingProvider
    {
        private readonly string _connectionString;

        public OneDatabaseSettingProvider(string connectionString)
        {
            this._connectionString = connectionString;
        }

        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken)
            => cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = this._connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
