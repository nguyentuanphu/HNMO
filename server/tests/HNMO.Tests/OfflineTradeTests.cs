// <copyright file="OfflineTradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit and integration tests for <see cref="OfflineTradeEngine"/> and <see cref="OfflineTradePlugIn"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class OfflineTradeTests
{
    /// <summary>Verifies <see cref="OfflineTradeEngine.EvaluateStart"/> covers all rules and limits.</summary>
    [Test]
    public void EngineValidatesStoreSafeZoneLevelMapCoinsAndZenFee()
    {
        var cfg = new OfflineTradeConfiguration
        {
            SafeZoneOnly = true,
            AllowCoinCurrencies = false,
            MaxDurationHours = 24,
            OpenFeeZen = 10000,
            StopWhenSoldOut = true,
            MinimumLevel = 50,
            AllowedMapNumbers = [0, 2],
        };

        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, false, true, true, false, false, true, 1, true, 0, 100, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.Disabled));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, false, 1, true, 0, 100, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.StoreNotOpen));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 0, true, 0, 100, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.StoreEmpty));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, false, 0, 100, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.NotInSafeZone));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 3, 100, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.MapNotAllowed));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 0, 49, 50000, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.LevelTooLow));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 0, 100, 50000, true).Reason,
            Is.EqualTo(OfflineTradeDenialReason.CoinCurrenciesNotAllowed));
        Assert.That(
            OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 1, true, 0, 100, 9999, false).Reason,
            Is.EqualTo(OfflineTradeDenialReason.NotEnoughZen));

        cfg.AllowCoinCurrencies = true;
        var ok = OfflineTradeEngine.EvaluateStart(cfg, true, true, true, false, false, true, 2, true, 0, 100, 20000, true);
        Assert.That(ok.Allowed, Is.True);
        Assert.That(ok.ZenFee, Is.EqualTo(10000));
        Assert.That(ok.MaxDurationHours, Is.EqualTo(24));

        var start = new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(23), 24), Is.False);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(24), 24), Is.True);
        Assert.That(OfflineTradeEngine.IsExpired(start, start.AddHours(500), 0), Is.False);
    }

    /// <summary>Verifies disabled <c>/offtrade</c> refuses in EN/VI and enabled validates safe zone.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask CommandRefusesWhenDisabledAndRequiresSafeZoneWhenActiveAsync()
    {
        var disabledCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = false,
        };
        var offCtx = GameContextTestHelper.CreateGameContext([disabledCfg]);
        var pVi = await PlayerTestHelper.CreatePlayerAsync(offCtx).ConfigureAwait(false);
        pVi.Culture = CultureInfo.GetCultureInfo("vi-VN");
        var cmd = new OfflineTradeChatCommandPlugIn();
        await cmd.HandleCommandAsync(pVi, "/offtrade").ConfigureAwait(false);
        Mock.Get(pVi.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("/offtrade") && m.Contains("chưa được bật")), MessageType.BlueNormal), Times.Once);

        var enabledCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration { SafeZoneOnly = true, MinimumLevel = 1 }),
        };
        var onCtx = GameContextTestHelper.CreateGameContext([enabledCfg]);
        var seller = await PlayerTestHelper.CreatePlayerAsync(onCtx).ConfigureAwait(false);
        seller.Account!.LoginName = "seller1";
        seller.Attributes![Stats.Level] = 10;

        var storeDef = CreateSellableItemDefinition();
        var item = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = storeDef, Level = 3, Durability = 1, StorePrice = 2000 };
        Assert.That(await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, item).ConfigureAwait(false), Is.True);
        seller.SelectedCharacter!.StoreName = "SafeZone Shop";
        seller.ShopStorage!.StoreOpen = true;

        // Safezone defaults to false on test map; must warn and refuse.
        await cmd.HandleCommandAsync(seller, "/offtrade").ConfigureAwait(false);
        Mock.Get(seller.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("safe zone")), MessageType.BlueNormal), Times.Once);
    }

    /// <summary>Verifies an active off-trade session keeps its shop open without combat AI and stops cleanly when sold out.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask OffTradeSessionKeepsShopOpenWithoutCombatAiAndStopsWhenSoldOutAsync()
    {
        var pluginCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                MinimumLevel = 1,
                OpenFeeZen = 500,
                StopWhenSoldOut = true,
            }),
        };

        var persistence = new InMemoryPersistenceContextProvider();
        var baseCtx = persistence.CreateNewContext();
        var gameConfig = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.TerrainData = CreateSafeZoneTerrain();
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);
        gameConfig.MaximumLevel = 400;

        var charClass = baseCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);

        var storeDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
        storeDef.Name = "Dragon Sword";
        storeDef.Width = 1;
        storeDef.Height = 1;
        storeDef.Durability = 10;
        storeDef.MaximumItemLevel = 15;
        storeDef.IsDroppable = true;
        storeDef.IsSellableToNpc = true;
        storeDef.IsTradable = true;
        storeDef.IsPersonalStoreSellable = true;
        storeDef.IsStorable = true;
        gameConfig.Items.Add(storeDef);

        var account = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        account.LoginName = "trader1";
        var character = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        character.Name = "OffTrader";
        character.CharacterClass = charClass;
        character.CurrentMap = mapDef;
        character.PositionX = 120;
        character.PositionY = 120;
        character.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        character.Inventory.Money = 2000;
        character.StoreName = "Cheap Sword";
        character.IsStoreOpened = true;
        character.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 6)); // a store opens from level 6
        var storeItem = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Item>();
        storeItem.Definition = storeDef;
        storeItem.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        storeItem.Durability = 1;
        storeItem.StorePrice = 1500;
        character.Inventory.Items.Add(storeItem);
        account.Characters.Add(character);
        await baseCtx.SaveChangesAsync().ConfigureAwait(false);

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([pluginCfg], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var offlinePlayer = new OfflinePlayer(gameContext);
        Assert.That(gameContext.OfflinePlayerManager.TryAdd("trader1", offlinePlayer), Is.True);
        Assert.That(await offlinePlayer.InitializeOffTradeAsync("trader1", "OffTrader", 12, true).ConfigureAwait(false), Is.True);

        try
        {
            Assert.That(offlinePlayer.IsOffTrade, Is.True);
            Assert.That(offlinePlayer.ShopStorage!.StoreOpen, Is.True);
            Assert.That(offlinePlayer.SelectedCharacter!.StoreName, Is.EqualTo("Cheap Sword"));
            Assert.That(offlinePlayer.ShopStorage.Items.Count(), Is.EqualTo(1));

            // Now a buyer purchases the last item; seller receives Zen and stops automatically.
            var buyer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            buyer.Money = 10000;
            await offlinePlayer.AddObserverAsync(buyer).ConfigureAwait(false);
            await new BuyRequestAction().BuyItemAsync(buyer, offlinePlayer, InventoryConstants.FirstStoreItemSlotIndex).ConfigureAwait(false);

            Assert.That(buyer.Money, Is.EqualTo(8500));
            Assert.That(buyer.Inventory!.Items.Any(i => i.Definition?.Name == "Dragon Sword"), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("trader1"), Is.False);
        }
        finally
        {
            await gameContext.OfflinePlayerManager.StopAsync("trader1").ConfigureAwait(false);
        }
    }

    /// <summary>Verifies successful <c>/offtrade</c> start deducts Zen fee and records an <see cref="ActivityLogEntry"/>, while failure logs nothing.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask SuccessfulOffTradeOpenRecordsZenFeeActivityLogAsync()
    {
        var tempActivityFile = Path.Combine(Path.GetTempPath(), $"hnmo-offtrade-act-{Guid.NewGuid():N}.json");
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        try
        {
            var offTradeCfg = new PlugInConfiguration
            {
                TypeId = typeof(OfflineTradePlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration
                {
                    SafeZoneOnly = false,
                    MinimumLevel = 1,
                    OpenFeeZen = 1234,
                    MaxDurationHours = 8,
                    StopWhenSoldOut = true,
                }),
            };
            var activityCfg = new PlugInConfiguration
            {
                TypeId = typeof(ActivityLogPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { FileName = tempActivityFile }),
            };
            var onboardingDisabledCfg = new PlugInConfiguration
            {
                TypeId = typeof(OnboardingPlugIn).GUID,
                IsActive = false,
            };

            var persistence = new InMemoryPersistenceContextProvider();
            var baseCtx = persistence.CreateNewContext();
            var gameConfig = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
            var mapDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
            mapDef.Number = 0;
            mapDef.Name = "Lorencia";
            mapDef.TerrainData = CreateSafeZoneTerrain();
            gameConfig.Maps.Add(mapDef);
            gameConfig.MaximumPartySize = 5;
            gameConfig.RecoveryInterval = int.MaxValue;
            gameConfig.MaximumInventoryMoney = int.MaxValue;
            gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);
            gameConfig.MaximumLevel = 400;

            var charClass = baseCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
            charClass.Number = 1;
            charClass.Name = "Dark Knight";
            charClass.HomeMap = mapDef;
            gameConfig.CharacterClasses.Add(charClass);

            var storeDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
            storeDef.Name = "Dragon Sword";
            storeDef.Width = 1;
            storeDef.Height = 1;
            storeDef.Durability = 10;
            storeDef.MaximumItemLevel = 15;
            storeDef.IsDroppable = true;
            storeDef.IsSellableToNpc = true;
            storeDef.IsTradable = true;
            storeDef.IsPersonalStoreSellable = true;
            storeDef.IsStorable = true;
            gameConfig.Items.Add(storeDef);

            var account = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
            account.LoginName = "feeacct";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw", 4);
            var character = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
            character.Name = "FeeTrader";
            character.CharacterClass = charClass;
            character.CurrentMap = mapDef;
            character.PositionX = 120;
            character.PositionY = 120;
            character.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
            character.Inventory.Money = 500;
            var shopItem = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Item>();
            shopItem.Definition = storeDef;
            shopItem.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
            shopItem.Level = 3;
            shopItem.Durability = 1;
            shopItem.StorePrice = 100;
            character.Inventory.Items.Add(shopItem);
            character.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 10));
            account.Characters.Add(character);
            await baseCtx.SaveChangesAsync().ConfigureAwait(false);

            var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager([offTradeCfg, activityCfg, onboardingDisabledCfg], new NullLoggerFactory(), null, null);
            var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var player = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedAccount = await player.PersistenceContext.GetAccountByLoginNameAsync("feeacct").ConfigureAwait(false);
            player.Account = loadedAccount;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await player.SetSelectedCharacterAsync(loadedAccount!.Characters.Single()).ConfigureAwait(false);
            player.SelectedCharacter!.StoreName = "Fee Shop";
            player.ShopStorage!.StoreOpen = true;

            // Insufficient Zen must refuse without logging an OffTradeOpen activity.
            Assert.That(await OfflineTradePlugIn.TryStartAsync(player).ConfigureAwait(false), Is.False);
            Assert.That(ActivityLogStore.Open(tempActivityFile).Query(new ActivityLogQuery { Account = "feeacct" }), Is.Empty);

            player.Money = 5000;
            Assert.That(await OfflineTradePlugIn.TryStartAsync(player).ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.TryGetPlayer("feeacct", out var offlineTrader), Is.True);
            Assert.That(offlineTrader!.Money, Is.EqualTo(3766));

            var entries = ActivityLogStore.Open(tempActivityFile).Query(new ActivityLogQuery { Account = "feeacct", Kind = ActivityKind.PersonalStore });
            Assert.That(entries, Has.Count.EqualTo(1));
            var entry = entries[0];
            Assert.That(entry.Account, Is.EqualTo("feeacct"));
            Assert.That(entry.Character, Is.EqualTo("FeeTrader"));
            Assert.That(entry.ZenDelta, Is.EqualTo(-1234));
            Assert.That(entry.ItemSummary, Is.EqualTo("OffTradeOpen"));
            Assert.That(entry.Details, Does.Contain("Action=OffTradeOpen"));
            await gameContext.OfflinePlayerManager.StopAsync("feeacct").ConfigureAwait(false);
        }
        finally
        {
            ActivityLogStore.ResetForTests();
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            if (File.Exists(tempActivityFile))
            {
                File.Delete(tempActivityFile);
            }
        }
    }

    private static HNMO.Persistence.BasicModel.ItemDefinition CreateSellableItemDefinition() =>
        new()
        {
            Name = "Lorencia Blade",
            Width = 1,
            Height = 1,
            Durability = 10,
            MaximumItemLevel = 15,
            IsDroppable = true,
            IsSellableToNpc = true,
            IsTradable = true,
            IsPersonalStoreSellable = true,
            IsStorable = true,
        };

    private static byte[] CreateSafeZoneTerrain()
    {
        var data = new byte[ushort.MaxValue + 3];
        for (var i = 3; i < data.Length; i++)
        {
            data[i] = 0x01; // safezone bit
        }

        return data;
    }

    private sealed class PersistedTestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() =>
            Mock.Of<ICustomPlugInContainer<IViewPlugIn>>();
    }

    /// <summary>Verifies seller proceeds rounding for 0%, 5%, and 50% sale fees.</summary>
    [Test]
    public void SaleFee_RoundsDownSellerProceeds_ForZeroFiveAndFiftyPercent()
    {
        Assert.Multiple(() =>
        {
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(100, 0), Is.EqualTo(100));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(100, 5), Is.EqualTo(95));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(19, 5), Is.EqualTo(18));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(1, 5), Is.EqualTo(0));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(100, 50), Is.EqualTo(50));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(101, 50), Is.EqualTo(50));
            Assert.That(OfflineTradePlugIn.ComputeSellerProceeds(100, 99), Is.EqualTo(50)); // clamped to 50%
        });
    }

    /// <summary>Verifies 0%, 5%, and 50% sale fees apply to Zen and coin sales while the seller is offline.</summary>
    /// <returns>Async task.</returns>
    [TestCase(0, 1000, 1000)]
    [TestCase(5, 1000, 950)]
    [TestCase(50, 1000, 500)]
    public async ValueTask OfflineSale_AppliesConfiguredFeePercent_ToZenAndCoins_WhileSellerIsOfflineAsync(
        int feePercent,
        int priceAmount,
        int expectedSellerProceeds)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var baseCtx = persistence.CreateNewContext();
        var gameConfig = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.TerrainData = CreateSafeZoneTerrain();
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.MaximumLevel = 400;

        var charClass = baseCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);

        var storeDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
        storeDef.Name = "Dragon Sword";
        storeDef.Width = 1;
        storeDef.Height = 1;
        storeDef.Durability = 10;
        storeDef.MaximumItemLevel = 15;
        storeDef.IsDroppable = true;
        storeDef.IsSellableToNpc = true;
        storeDef.IsTradable = true;
        storeDef.IsPersonalStoreSellable = true;
        storeDef.IsStorable = true;
        gameConfig.Items.Add(storeDef);

        var offTradePlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                MinimumLevel = 0,
                AllowCoinCurrencies = true,
                SaleFeePercent = feePercent,
            }),
        };

        var buyerAcc = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        buyerAcc.LoginName = "buyer";
        buyerAcc.WCoinC = 5000;
        var buyerChar = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        buyerChar.Name = "BuyerOne";
        buyerChar.CharacterClass = charClass;
        buyerChar.CurrentMap = mapDef;
        buyerChar.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        buyerChar.Inventory.Money = 5000;
        buyerAcc.Characters.Add(buyerChar);

        var sellerAcc = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        sellerAcc.LoginName = "seller";
        sellerAcc.WCoinC = 0;
        var sellerChar = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        sellerChar.Name = "SellerOff";
        sellerChar.CharacterClass = charClass;
        sellerChar.CurrentMap = mapDef;
        sellerChar.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        sellerChar.Inventory.Money = 0;
        var shopItem = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Item>();
        shopItem.Definition = storeDef;
        shopItem.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        shopItem.Level = 3;
        shopItem.Durability = 1;
        shopItem.StorePrice = 100;
        sellerChar.Inventory.Items.Add(shopItem);
        sellerChar.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 10));
        sellerAcc.Characters.Add(sellerChar);

        await baseCtx.SaveChangesAsync().ConfigureAwait(false);

        var prevOverride = OfflineTradePlugIn.IsOffStoreHubEnabledOverride;
        OfflineTradePlugIn.IsOffStoreHubEnabledOverride = static () => true;
        try
        {
            var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager([offTradePlugInCfg], new NullLoggerFactory(), null, null);
            var gameContext = new GameContext(
                gameConfig,
                persistence,
                mapInitializer,
                new NullLoggerFactory(),
                plugInManager,
                NullDropGenerator.Instance,
                new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var buyer = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(buyer).ConfigureAwait(false);
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedBuyerAccount = await buyer.PersistenceContext.GetAccountByLoginNameAsync("buyer").ConfigureAwait(false);
            buyer.Account = loadedBuyerAccount;
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await buyer.SetSelectedCharacterAsync(loadedBuyerAccount!.Characters.Single()).ConfigureAwait(false);
            buyer.Money = 5000;

            var sellerPlayer = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(sellerPlayer).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedSellerAccount = await sellerPlayer.PersistenceContext.GetAccountByLoginNameAsync("seller").ConfigureAwait(false);
            sellerPlayer.Account = loadedSellerAccount;
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await sellerPlayer.SetSelectedCharacterAsync(loadedSellerAccount!.Characters.Single()).ConfigureAwait(false);
            sellerPlayer.Money = 0;
            sellerPlayer.SelectedCharacter!.StoreName = "Seller Shop";
            sellerPlayer.ShopStorage!.StoreOpen = true;

            Assert.That(await OfflineTradePlugIn.TryStartAsync(sellerPlayer).ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.TryGetPlayer("seller", out var seller), Is.True);
            Assert.That(seller, Is.Not.Null);

            // 1. Zen sale while seller is offline
            var zenExchange = new HNMO.GameLogic.PlayerShopCurrencies.ZenShopCurrencyExchange();
            using var zenTradeCtx = persistence.CreateNewTradeContext();
            var zenPurchase = new HNMO.GameLogic.PlayerShopCurrencies.ShopPurchase(
                buyer,
                seller!,
                new HNMO.GameLogic.PlayerShopCurrencies.ShopPrice(priceAmount),
                zenTradeCtx);
            var zenResult = await zenExchange.TryPayAsync(zenPurchase).ConfigureAwait(false);
            Assert.That(zenResult, Is.EqualTo(HNMO.GameLogic.PlayerShopCurrencies.ShopPaymentResult.Success));
            Assert.That(zenPurchase.SellerProceeds, Is.EqualTo(expectedSellerProceeds));
            Assert.That(buyer.Money, Is.EqualTo(5000 - priceAmount));
            Assert.That(seller!.Money, Is.EqualTo(expectedSellerProceeds));

            // 2. Coin sale while seller is offline
            var coinExchange = new HNMO.GameLogic.PlayerShopCurrencies.AccountCoinShopCurrencyExchange();
            using var coinTradeCtx = persistence.CreateNewTradeContext();
            var coinPurchase = new HNMO.GameLogic.PlayerShopCurrencies.ShopPurchase(
                buyer,
                seller,
                new HNMO.GameLogic.PlayerShopCurrencies.ShopPrice(priceAmount, CoinType: HNMO.DataModel.Configuration.CashShopCoinType.WCoinC),
                coinTradeCtx);
            var coinResult = await coinExchange.TryPayAsync(coinPurchase).ConfigureAwait(false);
            Assert.That(coinResult, Is.EqualTo(HNMO.GameLogic.PlayerShopCurrencies.ShopPaymentResult.Success));
            Assert.That(coinPurchase.SellerProceeds, Is.EqualTo(expectedSellerProceeds));
            Assert.That(buyer.Account!.WCoinC, Is.EqualTo(5000 - priceAmount));
            await HNMO.GameLogic.CashShop.CashShopCoinExtensions.ApplyPendingCashShopCoinGrantsAsync(seller).ConfigureAwait(false);
            Assert.That(seller.Account!.WCoinC, Is.EqualTo(expectedSellerProceeds));

            // 3. Hub switch off disables fee without losing stored configuration
            OfflineTradePlugIn.IsOffStoreHubEnabledOverride = static () => false;
            Assert.That(OfflineTradePlugIn.GetSellerProceeds(seller, priceAmount), Is.EqualTo(priceAmount));

            await gameContext.OfflinePlayerManager.StopAsync("seller").ConfigureAwait(false);
        }
        finally
        {
            OfflineTradePlugIn.IsOffStoreHubEnabledOverride = prevOverride;
        }
    }

    [Test]
    public async ValueTask FailedZenSave_WithFiftyPercentFee_RestoresExactSellerAndBuyerMoneyAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var baseCtx = persistence.CreateNewContext();
        var gameConfig = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.TerrainData = CreateSafeZoneTerrain();
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.MaximumLevel = 400;

        var charClass = baseCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);

        var storeDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
        storeDef.Name = "Dragon Sword";
        storeDef.Width = 1;
        storeDef.Height = 1;
        storeDef.Durability = 10;
        storeDef.MaximumItemLevel = 15;
        storeDef.IsDroppable = true;
        storeDef.IsSellableToNpc = true;
        storeDef.IsTradable = true;
        storeDef.IsPersonalStoreSellable = true;
        storeDef.IsStorable = true;
        gameConfig.Items.Add(storeDef);

        var offTradeCfg = new OfflineTradeConfiguration
        {
            SafeZoneOnly = false,
            MinimumLevel = 0,
            AllowCoinCurrencies = true,
            SaleFeePercent = 50,
        };
        var offTradePlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(offTradeCfg),
        };

        var buyerAcc = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        buyerAcc.LoginName = "buyer_undo";
        var buyerChar = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        buyerChar.Name = "BuyerUndo";
        buyerChar.CharacterClass = charClass;
        buyerChar.CurrentMap = mapDef;
        buyerChar.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        buyerAcc.Characters.Add(buyerChar);

        var sellerAcc = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        sellerAcc.LoginName = "seller_undo";
        var sellerChar = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        sellerChar.Name = "SellerUndo";
        sellerChar.CharacterClass = charClass;
        sellerChar.CurrentMap = mapDef;
        sellerChar.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        var shopItem = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Item>();
        shopItem.Definition = storeDef;
        shopItem.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        shopItem.Level = 3;
        shopItem.Durability = 1;
        shopItem.StorePrice = 1000;
        sellerChar.Inventory.Items.Add(shopItem);
        sellerChar.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 10));
        sellerAcc.Characters.Add(sellerChar);

        await baseCtx.SaveChangesAsync().ConfigureAwait(false);

        var prevOverride = OfflineTradePlugIn.IsOffStoreHubEnabledOverride;
        OfflineTradePlugIn.IsOffStoreHubEnabledOverride = static () => true;
        try
        {
            var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager([offTradePlugInCfg], new NullLoggerFactory(), null, null);
            var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var buyer = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(buyer).ConfigureAwait(false);
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedBuyerAcc = await buyer.PersistenceContext.GetAccountByLoginNameAsync("buyer_undo").ConfigureAwait(false);
            buyer.Account = loadedBuyerAcc;
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await buyer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await buyer.SetSelectedCharacterAsync(loadedBuyerAcc!.Characters.Single()).ConfigureAwait(false);
            buyer.Money = 2000;

            var sellerPlayer = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(sellerPlayer).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedSellerAcc = await sellerPlayer.PersistenceContext.GetAccountByLoginNameAsync("seller_undo").ConfigureAwait(false);
            sellerPlayer.Account = loadedSellerAcc;
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await sellerPlayer.SetSelectedCharacterAsync(loadedSellerAcc!.Characters.Single()).ConfigureAwait(false);
            sellerPlayer.Money = 300;
            sellerPlayer.SelectedCharacter!.StoreName = "Undo Shop";
            sellerPlayer.ShopStorage!.StoreOpen = true;

            Assert.That(await OfflineTradePlugIn.TryStartAsync(sellerPlayer).ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.TryGetPlayer("seller_undo", out var seller), Is.True);

            var failingContext = new Mock<IContext>();
            failingContext.Setup(c => c.SaveChangesAsync(It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(false);
            var soldItem = seller!.ShopStorage!.GetItem(InventoryConstants.FirstStoreItemSlotIndex)!;
            var purchase = new HNMO.GameLogic.PlayerShopCurrencies.ShopPurchase(
                buyer,
                seller,
                new HNMO.GameLogic.PlayerShopCurrencies.ShopPrice(1000),
                failingContext.Object);

            var zenExchange = new HNMO.GameLogic.PlayerShopCurrencies.ZenShopCurrencyExchange();
            Assert.That(await zenExchange.TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(HNMO.GameLogic.PlayerShopCurrencies.ShopPaymentResult.Success));
            Assert.That(purchase.SellerProceeds, Is.EqualTo(500));

            // Simulate host changing the fee before UndoSaleAsync runs; Undo must still use purchase.SellerProceeds (500).
            OfflineTradePlugIn.Get(gameContext)!.Configuration!.SaleFeePercent = 0;

            var undoMethod = typeof(HNMO.GameLogic.PlayerActions.PlayerStore.BuyRequestAction)
                .GetMethod("UndoSaleAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            await buyer.Inventory!.AddItemAsync(0, soldItem).ConfigureAwait(false);
            await ((ValueTask)undoMethod.Invoke(null, [purchase, soldItem, InventoryConstants.FirstStoreItemSlotIndex])!).ConfigureAwait(false);

            Assert.That(seller.Money, Is.EqualTo(300));
            Assert.That(buyer.Money, Is.EqualTo(2000));

            await gameContext.OfflinePlayerManager.StopAsync("seller_undo").ConfigureAwait(false);
        }
        finally
        {
            OfflineTradePlugIn.IsOffStoreHubEnabledOverride = prevOverride;
        }
    }

    [Test]
    public async ValueTask PendingCoinSale_ReconciledAfterRestart_GrantsNetProceedsOnceAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var ctx = persistence.CreateNewContext();
        var buyerAcc = ctx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        buyerAcc.LoginName = "buyer_reconcile";
        var sellerAcc = ctx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        sellerAcc.LoginName = "seller_reconcile";
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var opId = Guid.NewGuid();
        var receiptRef = $"ps-buy-{opId:N}";
        var sellerRef = $"ps-sell-{opId:N}";

        // Record buyer debit receipt in DB, but omit seller grant to simulate crash before grant persisted.
        var receipt = HNMO.GameLogic.CashShop.CashShopBalanceReceipt.Record(
            ctx,
            buyerAcc,
            HNMO.DataModel.Configuration.CashShopCoinType.WCoinC,
            -1000,
            HNMO.GameLogic.CashShop.CashShopBalanceReason.PlayerStorePurchase,
            "SellerOff");
        if (receipt is not null)
        {
            receipt.Reference = receiptRef;
        }
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var pending = new HNMO.GameLogic.PlayerShopCurrencies.PendingPlayerStoreSale
        {
            OperationId = opId,
            ReceiptReference = receiptRef,
            SellerGrantReference = sellerRef,
            BuyerAccountId = buyerAcc.GetId(),
            BuyerLogin = "buyer_reconcile",
            BuyerCharacterName = "BuyerOff",
            SellerAccountId = sellerAcc.GetId(),
            SellerLogin = "seller_reconcile",
            SellerCharacterName = "SellerOff",
            ItemId = Guid.NewGuid(),
            ItemSlot = InventoryConstants.FirstStoreItemSlotIndex,
            CoinType = HNMO.DataModel.Configuration.CashShopCoinType.WCoinC,
            Price = 1000,
            SellerProceeds = 500,
            CreatedAtUtc = DateTime.UtcNow,
            State = HNMO.GameLogic.PlayerShopCurrencies.PendingPlayerStoreSaleState.Pending,
        };
        Assert.That(HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleStore.TryRecordPending(pending), Is.True);
        try
        {
            var gameConfig = ctx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
            var mockGameContext = new Mock<IGameContext>();
            mockGameContext.SetupGet(g => g.PersistenceContextProvider).Returns(persistence);
            mockGameContext.SetupGet(g => g.Configuration).Returns(gameConfig);
            var gameContext = mockGameContext.Object;

            var sellerGrantMethod = typeof(HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleReconciler)
                .GetMethod("ProbeAndHandlePaymentProofAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.That(sellerGrantMethod, Is.Not.Null);

            // Call twice to verify idempotency (granted once, with net 500 proceeds, not 1000).
            var first = await ((ValueTask<bool?>)sellerGrantMethod!.Invoke(null, [gameContext, pending, TimeSpan.Zero, DateTime.UtcNow, NullLogger.Instance])!).ConfigureAwait(false);
            var second = await ((ValueTask<bool?>)sellerGrantMethod.Invoke(null, [gameContext, pending, TimeSpan.Zero, DateTime.UtcNow, NullLogger.Instance])!).ConfigureAwait(false);
            Assert.That(first, Is.True);
            Assert.That(second, Is.True);

            using var verifyCtx = persistence.CreateNewContext();
            var grants = (await verifyCtx.GetAsync<HNMO.Persistence.BasicModel.CashShopCoinGrant>().ConfigureAwait(false))
                .Where(g => g.AccountId == sellerAcc.GetId())
                .ToList();
            Assert.That(grants, Has.Count.EqualTo(1));
            Assert.That(grants.Single().Amount, Is.EqualTo(500));
        }
        finally
        {
            HNMO.GameLogic.PlayerShopCurrencies.PlayerStorePendingSaleStore.Remove(opId);
        }
    }

    [Test]
    public async ValueTask TryStartAsync_SavesUnsavedStoreOpen_SoOfflineShopStaysOpenAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var baseCtx = persistence.CreateNewContext();
        var gameConfig = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.TerrainData = CreateSafeZoneTerrain();
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.MaximumLevel = 400;

        var charClass = baseCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);

        var storeDef = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemDefinition>();
        storeDef.Name = "Dragon Sword";
        storeDef.Width = 1;
        storeDef.Height = 1;
        storeDef.Durability = 10;
        storeDef.MaximumItemLevel = 15;
        storeDef.IsDroppable = true;
        storeDef.IsSellableToNpc = true;
        storeDef.IsTradable = true;
        storeDef.IsPersonalStoreSellable = true;
        storeDef.IsStorable = true;
        gameConfig.Items.Add(storeDef);

        var offTradePlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                MinimumLevel = 0,
            }),
        };

        var sellerAcc = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        sellerAcc.LoginName = "selleropen";
        var sellerChar = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        sellerChar.Name = "SellerOpen";
        sellerChar.StoreName = "Seller Open Shop";
        sellerChar.CharacterClass = charClass;
        sellerChar.CurrentMap = mapDef;
        sellerChar.Inventory = baseCtx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        var shopItem = baseCtx.CreateNew<HNMO.Persistence.BasicModel.Item>();
        shopItem.Definition = storeDef;
        shopItem.ItemSlot = InventoryConstants.FirstStoreItemSlotIndex;
        shopItem.Durability = 1;
        shopItem.StorePrice = 100;
        sellerChar.Inventory.Items.Add(shopItem);
        sellerChar.Attributes.Add(new HNMO.Persistence.BasicModel.StatAttribute(Stats.Level, 10));
        sellerAcc.Characters.Add(sellerChar);
        await baseCtx.SaveChangesAsync().ConfigureAwait(false);

        var prevOverride = OfflineTradePlugIn.IsOffStoreHubEnabledOverride;
        OfflineTradePlugIn.IsOffStoreHubEnabledOverride = static () => true;
        try
        {
            var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
            var plugInManager = new PlugInManager([offTradePlugInCfg], new NullLoggerFactory(), null, null);
            await using var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;

            var sellerPlayer = new PersistedTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(sellerPlayer).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            var loadedAcc = await sellerPlayer.PersistenceContext.GetAccountByLoginNameAsync("selleropen").ConfigureAwait(false);
            sellerPlayer.Account = loadedAcc;
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await sellerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await sellerPlayer.SetSelectedCharacterAsync(loadedAcc!.Characters.Single()).ConfigureAwait(false);

            // Open the store in memory WITHOUT calling SaveProgressAsync() first; TryStartAsync must save it.
            sellerPlayer.ShopStorage!.StoreOpen = true;
            Assert.That(await OfflineTradePlugIn.TryStartAsync(sellerPlayer).ConfigureAwait(false), Is.True);
            Assert.That(gameContext.OfflinePlayerManager.TryGetPlayer("selleropen", out var offSeller), Is.True);
            Assert.That(offSeller!.ShopStorage!.StoreOpen, Is.True, "TryStartAsync must persist StoreOpen before offline transition");

            await gameContext.OfflinePlayerManager.StopAsync("selleropen").ConfigureAwait(false);
        }
        finally
        {
            OfflineTradePlugIn.IsOffStoreHubEnabledOverride = prevOverride;
        }
    }

    /// <summary>Verifies <see cref="OfflineTradePlugIn.TryStartAsync"/> denies an open store without a name and sends a clear message.</summary>
    [Test]
    public async Task TryStartAsync_DeniesBlankStoreName_WithClearMessageAsync()
    {
        var decision = OfflineTradeEngine.EvaluateStart(
            new OfflineTradeConfiguration(),
            isPlugInActive: true,
            hasCharacter: true,
            isAlive: true,
            isInMiniGame: false,
            alreadyOffline: false,
            isStoreOpen: true,
            storeItemCount: 1,
            isSafeZone: true,
            mapNumber: 0,
            level: 10,
            zen: 1000,
            usesNonZenCurrency: false,
            hasStoreName: false);

        Assert.Multiple(() =>
        {
            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.Reason, Is.EqualTo(OfflineTradeDenialReason.StoreNameRequired));
        });

        var offTradePlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(OfflineTradePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new OfflineTradeConfiguration
            {
                SafeZoneOnly = false,
                MinimumLevel = 0,
            }),
        };

        var gameContext = GameContextTestHelper.CreateGameContext([offTradePlugInCfg]);
        var sellerPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        sellerPlayer.Account!.LoginName = "sellerblank";
        sellerPlayer.SelectedCharacter!.StoreName = "   ";
        sellerPlayer.Attributes![Stats.Level] = 10;

        var storeDef = CreateSellableItemDefinition();
        var shopItem = new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = storeDef, Level = 3, Durability = 1, StorePrice = 100 };
        Assert.That(await sellerPlayer.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, shopItem).ConfigureAwait(false), Is.True);
        sellerPlayer.ShopStorage!.StoreOpen = true;

        var started = await OfflineTradePlugIn.TryStartAsync(sellerPlayer).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(started, Is.False);
            Assert.That(gameContext.OfflinePlayerManager.IsActive("sellerblank"), Is.False);
            Mock.Get(sellerPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                p => p.ShowMessageAsync(It.Is<string>(m => m.Contains("name", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal),
                Times.Once);
        });
    }
}
