// <copyright file="Batch11CrossBatchSoakTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Muun;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Duels;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Cross-batch soak and regression tests exercising interactions across Batches #5-#10.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch11CrossBatchSoakTests
{
    private const byte FirstBagSlot = 12;

    /// <summary>Resets global registries after every test so soak tests never leak static state.</summary>
    [TearDown]
    public void ResetStatics()
    {
        SharedAccountStore.Current = null;
        CashShopBoughtProduct.ClearCacheForTests();
        CashShopTestSpeedUpTracker.ResetForTests();
        ItemTraceRegistry.ResetForTests();
    }

    /// <summary>SharedCoins + Trade + Save-lock deferral + ChangeCoins rollback + zero-delta fallback when store unreachable + flush on trade cancel.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedCoinsTradeDeferralAndZeroDeltaFallbackAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var jewel = CreateDef(14, 13, "Jewel of Bless");
        var (seller, _) = await EnterAsync(world, "SoakSeller", money: 500, itemDef: jewel).ConfigureAwait(false);
        var (buyer, _) = await EnterAsync(world, "SoakBuyer", money: 500, itemDef: jewel).ConfigureAwait(false);
        await using var ds = seller.ConfigureAwait(false);
        await using var db = buyer.ConfigureAwait(false);

        var account = seller.Account!;
        account.LoginName = "soak_coin_user";
        account.WCoinC = 300;
        account.WCoinP = 20;
        account.GoblinPoints = 10;

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "s@x.io", AccountState.Normal, "en", null, new CoinBalances(300, 20, 10)));
        SharedAccountStore.Current = store;
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));

        // Open trade and detach offered items.
        var itemS = seller.Inventory!.GetItem(FirstBagSlot)!;
        var itemB = buyer.Inventory!.GetItem(FirstBagSlot)!;
        Assert.That(await new TradeRequestAction().RequestTradeAsync(seller, buyer).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(buyer, true).ConfigureAwait(false);
        Assert.That(await seller.Inventory.RemoveItemAsync(itemS).ConfigureAwait(false), Is.True);
        Assert.That(await seller.TemporaryStorage!.AddItemAsync(itemS).ConfigureAwait(false), Is.True);
        Assert.That(await buyer.Inventory.RemoveItemAsync(itemB).ConfigureAwait(false), Is.True);
        Assert.That(await buyer.TemporaryStorage!.AddItemAsync(itemB).ConfigureAwait(false), Is.True);

        recorder.Reset();

        // Plain SaveProgressAsync defers while item is offered.
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.False);
        Assert.That(seller.HasDeferredSave, Is.True);

        // ChangeCoinsAsync defers and rolls back local balance.
        var changeCoins = typeof(CashShopCoinExtensions).GetMethod("ChangeCoinsAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        var changed = await ((ValueTask<bool>)changeCoins.Invoke(null, [seller, CashShopCoinType.WCoinC, -50, CashShopBalanceReason.MarketPurchase, null])!).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.False);
            Assert.That(account.WCoinC, Is.EqualTo(300));
            Assert.That(recorder.SaveCount, Is.Zero);
        });

        // Trade cancel restores offered item and flushes the deferred save cleanly.
        await new TradeCancelAction().CancelTradeAsync(seller).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(seller.HasDeferredSave, Is.False);
            Assert.That(seller.Inventory.GetItem(FirstBagSlot), Is.SameAs(itemS));
            Assert.That(recorder.SaveCount, Is.GreaterThanOrEqualTo(1));
        });

        // With an unreachable non-coordinated store, zero-delta saves succeed while non-zero-delta saves block.
        SharedAccountStore.Current = DispatchProxy.Create<ISharedAccountStore, ThrowingStoreProxy>();
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));
        var localSaves = 0;
        var zeroDelta = await SharedCoins.Instance.SaveAsync(seller, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);
        account.WCoinC += 15;
        var nonZeroDelta = await SharedCoins.Instance.SaveAsync(seller, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(zeroDelta, Is.True);
            Assert.That(nonZeroDelta, Is.False);
            Assert.That(localSaves, Is.EqualTo(1));
        });
        world.Logger.Errors.Clear();
    }

    /// <summary>Chaos Machine: ItemCraftAction.Create resolves all 5 Batch6 handlers, SaveProgressAfterMixAsync persists while result sits in TemporaryStorage, MultipleAllowed batches work, and LevelLowered never raises +2 to +6.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineMixSaveAfterMixMultipleAllowedLevelLoweredAndBatch6HandlersAsync()
    {
        var world = new PlayerWorld();
        var recorder = new RecordingPersistenceProvider();
        world.PersistenceContextProvider = recorder.Provider;

        var emptySettings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid() };
        Type[] batch6Handlers =
        [
            typeof(LordsMixCrafting),
            typeof(ChaosCardCrafting),
            typeof(LuckyItemTicketExchangeCrafting),
            typeof(LuckyItemRefiningCrafting),
            typeof(SocketWeaponCrafting),
        ];
        foreach (var handlerType in batch6Handlers)
        {
            Assert.That(ItemCraftAction.Create(handlerType.FullName!, emptySettings), Is.InstanceOf(handlerType), handlerType.Name);
        }

        // 1. MultipleAllowed mix via ItemCraftAction persists via SaveProgressAfterMixAsync while result sits in TemporaryStorage.
        var inputDef = CreateDef(14, 13, "Input Jewel");
        var outputDef = CreateDef(12, 15, "Output Chaos");
        world.Configuration.Items.Add(inputDef);
        world.Configuration.Items.Add(outputDef);

        var multiSettings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            MultipleAllowed = true,
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var req = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
            FailResult = MixResult.Disappear,
        };
        req.PossibleItems.Add(inputDef);
        multiSettings.RequiredItems.Add(req);
        multiSettings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = outputDef });

        var multiCrafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 77,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = multiSettings,
        };

        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 238, NpcWindow = NpcWindow.ChaosMachine };
        npcDef.ItemCraftings.Add(multiCrafting);

        var (player, _) = await EnterAsync(world, "SoakCrafter", money: 100_000).ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, world.FirstMap)
        {
            Position = player.Position,
        };
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        var in1 = await AddInventoryItemAsync(player, 12, inputDef).ConfigureAwait(false);
        var in2 = await AddInventoryItemAsync(player, 13, inputDef).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 13, Storages.Inventory, 1, Storages.ChaosMachine).ConfigureAwait(false);

        recorder.Reset();
        await new ItemCraftAction().MixItemsAsync(player, 77, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.TemporaryStorage!.Items.Any(x => x.Definition == outputDef), Is.True);
            Assert.That(player.TemporaryStorage.Items.Any(x => x == in1 || x == in2), Is.False);
            Assert.That(recorder.SaveCount, Is.EqualTo(1), "SaveProgressAfterMixAsync must persist immediately after mix.");
        });

        // 2. LevelLowered failure must never raise +2 to +6, and must lower +9 down to +6.
        foreach (var existing in player.TemporaryStorage!.Items.ToList())
        {
            await player.TemporaryStorage.RemoveItemAsync(existing).ConfigureAwait(false);
        }

        var gearDef = CreateDef(0, 1, "Test Sword");
        gearDef.MaximumItemLevel = 15;
        gearDef.Durability = 50;
        var failSettings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            SuccessPercent = 0,
            MaximumSuccessPercent = 0,
        };
        var failReq = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            MaximumItemLevel = 15,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = MixResult.LevelLowered,
            LevelAfterFail = 6,
        };
        failReq.PossibleItems.Add(gearDef);
        failSettings.RequiredItems.Add(failReq);
        var failHandler = new SimpleItemCraftingHandler(failSettings);

        var lowItem = ModelBuilder.Item(gearDef, level: 2);
        lowItem.Durability = 40;
        await player.TemporaryStorage.AddItemAsync(0, lowItem).ConfigureAwait(false);
        var (lowRes, _) = await failHandler.DoMixAsync(player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(lowRes, Is.EqualTo(CraftingResult.Failed));
            Assert.That(lowItem.Level, Is.EqualTo((byte)2), "LevelLowered must never raise +2 to +6.");
        });

        await player.TemporaryStorage.RemoveItemAsync(lowItem).ConfigureAwait(false);
        var highItem = ModelBuilder.Item(gearDef, level: 9);
        highItem.Durability = 80;
        await player.TemporaryStorage.AddItemAsync(0, highItem).ConfigureAwait(false);
        var (highRes, _) = await failHandler.DoMixAsync(player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(highRes, Is.EqualTo(CraftingResult.Failed));
            Assert.That(highItem.Level, Is.EqualTo((byte)6));
        });
    }

    /// <summary>Cash Shop DB snapshots survive catalog edit/removal + cache clear, 14/120 credits Goblin Points, TimedEffect restores across logout, and SubType == 0 boosts coexist.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopDbSnapshotsGoblinPointsTimedEffectRestoreAndSubTypeZeroAsync()
    {
        var world = new PlayerWorld { Restrictions = PlayerRestrictions.Instance };
        world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        var feature = new FeaturePlugInContainer(world.PlugInManager).GetPlugIn<CashShopFeaturePlugIn>()!;
        feature.Configuration = (CashShopSettings)feature.CreateDefaultConfig();
        var shop = new Model.CashShopConfiguration { Id = Guid.NewGuid(), ScriptYear = 2026, BannerYear = 2025 };
        world.Configuration.CashShopConfiguration = shop;

        var originalDef = CreateDef(14, 1, "Original Elixir");
        var mutatedDef = CreateDef(14, 2, "Mutated Elixir");
        var goblinCoinDef = CreateDef(14, 120, "Goblin Gold Coin");
        var boostDefA = CreateEffectDef(world, 120, subType: 0, power: 5f);
        var boostDefB = CreateEffectDef(world, 121, subType: 0, power: 9f);
        var scrollItemA = CreateDef(14, 70, "Boost A");
        var scrollItemB = CreateDef(14, 71, "Boost B");
        scrollItemA.ConsumeEffect = boostDefA;
        scrollItemB.ConsumeEffect = boostDefB;
        foreach (var def in new[] { originalDef, mutatedDef, goblinCoinDef, scrollItemA, scrollItemB })
        {
            world.Configuration.Items.Add(def);
        }

        var snapProd = new Model.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 10, ProductSequence = 10, ItemDefinition = originalDef, ItemLevel = 5, Quantity = 1, Price = 100, Duration = TimeSpan.FromHours(2) };
        var coinProd = new Model.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 11, ProductSequence = 11, ItemDefinition = goblinCoinDef, Quantity = 250, Price = 50 };
        var boostProdA = new Model.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 12, ProductSequence = 12, ItemDefinition = scrollItemA, Quantity = 1, Price = 20, Duration = TimeSpan.FromMinutes(40) };
        var boostProdB = new Model.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 13, ProductSequence = 13, ItemDefinition = scrollItemB, Quantity = 1, Price = 20, Duration = TimeSpan.FromMinutes(60) };
        var pkg = new Model.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 1, Price = 250, IsForSale = true, IsGiftable = true };
        foreach (var p in new[] { snapProd, coinProd, boostProdA, boostProdB })
        {
            pkg.Products.Add(p);
        }

        shop.Packages.Add(pkg);

        var (player, _) = await EnterAsync(world, "ShopSoak").ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        player.Account!.WCoinC = 1000;
        player.Account.GoblinPoints = 100;

        var actions = new CashShopActions();
        await actions.OpenAsync(player).ConfigureAwait(false);
        await actions.BuyAsync(player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        world.Clock.Advance(1000);
        await actions.BuyAsync(player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        world.Clock.Advance(1000);
        await actions.BuyAsync(player, 1, 12, CashShopCoinType.WCoinC).ConfigureAwait(false);
        world.Clock.Advance(1000);
        await actions.BuyAsync(player, 1, 13, CashShopCoinType.WCoinC).ConfigureAwait(false);

        // Mutate & clear catalog and wipe in-memory snapshot cache before redeeming snapshot item.
        CashShopBoughtProduct.ClearCacheForTests();
        snapProd.ItemDefinition = mutatedDef;
        snapProd.ItemLevel = 0;
        snapProd.Duration = TimeSpan.Zero;
        shop.Packages.Clear();

        var expectedSnapExpiry = world.Clock.UtcNow + TimeSpan.FromHours(2);
        await actions.UseStorageItemAsync(player, 0, 10).ConfigureAwait(false);
        await actions.UseStorageItemAsync(player, 0, 11).ConfigureAwait(false);
        await actions.UseStorageItemAsync(player, 0, 12).ConfigureAwait(false);
        await actions.UseStorageItemAsync(player, 0, 13).ConfigureAwait(false);

        var delivered = player.Inventory!.Items.Single(x => x.Definition == originalDef);
        var receipts = await player.PersistenceContext.GetAsync<CashShopCoinGrant>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(delivered.Level, Is.EqualTo((byte)5));
            Assert.That(delivered.ExpiresAtUtc, Is.EqualTo(expectedSnapExpiry));
            Assert.That(player.Account.GoblinPoints, Is.EqualTo(350));
            Assert.That(receipts.Any(r => r.CoinType == CashShopCoinType.GoblinPoints && r.Amount == 250 && CashShopBalanceReceipt.Read(r.Reason)?.Action == nameof(CashShopBalanceReason.PackageBonus)), Is.True);
            Assert.That(player.MagicEffectList.HasEffect(120), Is.True);
            Assert.That(player.MagicEffectList.HasEffect(121), Is.True);
        });

        // Logout saves both SubType == 0 KeepsAcrossLogout boosts; login 10 min later restores remaining duration.
        var logoutAt = world.Clock.UtcNow;
        var saved = await CharacterTimedEffectRestore.SaveActiveEffectsAsync(player, logoutAt).ConfigureAwait(false);
        await player.MagicEffectList.RemoveEffectAsync(120).ConfigureAwait(false);
        await player.MagicEffectList.RemoveEffectAsync(121).ConfigureAwait(false);
        var restored = await CharacterTimedEffectRestore.RestoreOnLoginAsync(player, logoutAt + TimeSpan.FromMinutes(10)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.EqualTo(2));
            Assert.That(restored, Is.EqualTo(2));
            Assert.That(player.MagicEffectList.ActiveEffects.Single(x => x.Id == 120).Duration, Is.EqualTo(TimeSpan.FromMinutes(30)));
            Assert.That(player.MagicEffectList.ActiveEffects.Single(x => x.Id == 121).Duration, Is.EqualTo(TimeSpan.FromMinutes(50)));
        });
    }

    /// <summary>Master skills: semicolon Formula, cast+passive bonus, Blood Howling bleed proc, and /clearmaster reset &amp; refund.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterSkillsFormulaSemicolonPassiveProcAndClearMasterAsync()
    {
        var world = new PlayerWorld { HasStoredStates = false };
        var (attacker, views) = await EnterAsync(world, "MasterAtk", money: 6_000_000).ConfigureAwait(false);
        var (target, _) = await EnterAsync(world, "MasterDummy", money: 0).ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        target.Position = new Point(100, 100);

        var masterDef = new Model.MasterSkillDefinition
        {
            Id = Guid.NewGuid(),
            Rank = 1,
            MinimumLevel = 1,
            MaximumLevel = 20,
            ValueFormula = "if(level < 10; 0; 1)",
            DisplayValueFormula = "if(level < 10; level * 2; max(level; 15))",
        };
        masterDef.PassivePowerUps.Add(ModelBuilder.PowerUp(Stats.MaximumHealth, 150));
        var masterSkill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 330,
            Name = "Soak Master",
            SkillType = SkillType.DirectHit,
            MasterDefinition = masterDef,
        };

        var hpBefore = attacker.Attributes![Stats.MaximumHealth];
        var entry = attacker.SkillList!.Learn(masterSkill, 10);
        Assert.Multiple(() =>
        {
            Assert.That(entry.CalculateValue(), Is.EqualTo(1f));
            Assert.That(entry.CalculateDisplayValue(), Is.EqualTo(15f));
            Assert.That(attacker.Attributes[Stats.MaximumHealth], Is.EqualTo(hpBefore + 150));
        });

        // Blood Howling bleed proc executes against live target.
        attacker.Attributes.AddElement(new SimpleElement(100, AggregateType.AddRaw), Stats.BloodHowlingChance);
        attacker.Attributes.AddElement(new SimpleElement(40, AggregateType.AddRaw), Stats.BloodHowlingBonus);
        var proc = await MasterSkillProcs.TryApplyAsync(
            new AttackSkill(DamageType.Physical, 10) { SkillNumber = 1 },
            attacker,
            target,
            new HitInfo(100, 0, default),
            new LateDamage(world.Clock, new AlwaysHitRandom()),
            new AlwaysHitRandom()).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(proc, Is.EqualTo(MasterSkillProcKind.Bleed));
            Assert.That(target.HasEffect(EffectRules.StrongBleeding), Is.True);
        });

        // /clearmaster deletes learned rows, refunds Master points, removes passive HP, and resyncs client.
        views.TakeLog();
        await new ClearMasterChatCommandPlugIn().HandleCommandAsync(attacker, "/clearmaster").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(attacker.Attributes[Stats.MaximumHealth], Is.EqualTo(hpBefore));
            Assert.That(attacker.SelectedCharacter!.LearnedSkills, Does.Not.Contain(entry));
            Assert.That(attacker.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(10));
            Assert.That(attacker.Money, Is.EqualTo(1_000_000));
            Assert.That(views.TakeLog(), Has.Some.Contains("Cleared master skills and refunded 10 Master points"));
        });
    }

    /// <summary>Season 9 Muun (energy toggle) + Pentagram/Errtel clash + HitSplit ShieldRateIncrease clamping + Classic isolation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineMuunPentagramHitSplitAndClassicIsolationAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b11-s9-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var world = new PlayerWorld { Realm = RealmKind.SeasonNine, HasStoredStates = false };
            var muunStateFile = Path.Combine(tempDir, "muun.json");
            var pentStateFile = Path.Combine(tempDir, "pent.json");
            var s9PlugIn = new SeasonNineSystemsPlugIn
            {
                StateStore = new HnmoStateStore("s9"),
                StateFileName = muunStateFile,
                Configuration = new()
                {
                    Enabled = true,
                    SeasonNineOnly = true,
                    MuunEnabled = true,
                    PentagramEnabled = true,
                    PentagramMaterialsEnabled = true,
                    PentagramElementalAdvantageBonusPct = 20,
                    PentagramCriticalBonusPct = 25,
                    PentagramElementalDamageMultiplier = 1.0,
                },
            };
            world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(s9PlugIn);

            var muunDef = CreateDef(MuunConstants.DefaultMuunItemGroup, 1, "SoakRex");
            var pentDef = CreateDef(12, 200, "SoakPent", EquipmentSlots.PentagramSlot);
            var errtelDef = CreateDef(12, 221, "SoakErrtel");
            world.Configuration.Items.Add(muunDef);
            world.Configuration.Items.Add(pentDef);
            world.Configuration.Items.Add(errtelDef);

            var (player, _) = await EnterAsync(world, "S9Soak", money: 100_000).ConfigureAwait(false);
            await using var dp = player.ConfigureAwait(false);

            // Muun equip + energy drain toggle.
            var baseDmg = player.Attributes![Stats.BaseDamageBonus];
            await AddInventoryItemAsync(player, 12, muunDef).ConfigureAwait(false);
            Assert.That((await s9PlugIn.Muuns.EquipAsync(player, 12).ConfigureAwait(false)).Ok, Is.True);
            Assert.That(await s9PlugIn.Muuns.AddEnergyAsync(player, 50).ConfigureAwait(false), Is.True);
            Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg + 10));
            Assert.That(await s9PlugIn.Muuns.DrainEnergyAsync(player, 500).ConfigureAwait(false), Is.True);
            Assert.That(player.Attributes[Stats.BaseDamageBonus], Is.EqualTo(baseDmg));

            // Pentagram equip + Errtel attach + elemental clash calculation.
            var pentItem = ModelBuilder.Item(pentDef);
            pentItem.PentagramElement = (byte)PentagramElement.Fire;
            pentItem.Serial = Guid.NewGuid();
            var errtelItem = ModelBuilder.Item(errtelDef, level: 1);
            errtelItem.PentagramElement = (byte)PentagramElement.Fire;
            await player.Inventory!.AddItemAsync(20, pentItem).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(21, errtelItem).ConfigureAwait(false);

            var pentService = new PentagramService(new FileHnmoStateStore(), pentStateFile);
            Assert.That((await pentService.HandleCommandAsync(player, PentagramAction.Equip, 20, 0, 0, s9PlugIn.Configuration).ConfigureAwait(false)).Ok, Is.True);
            Assert.That((await pentService.HandleCommandAsync(player, PentagramAction.AttachErrtel, 21, 0, PentagramService.EquippedSentinel, s9PlugIn.Configuration).ConfigureAwait(false)).Ok, Is.True);
            var clash = PentagramService.BuildClash(player, player);
            Assert.That(clash, Is.Not.Null);
            Assert.That(clash!.AttackerElement, Is.EqualTo(PentagramElement.Fire));

            // HitSplit clamps ShieldRatio - ShieldDecreaseRateIncrease (ShieldRateIncrease is already included in ShieldRatio in 1.0.9 data).
            var attacker = TestCombatant.Player(new() { [CombatAttribute.ShieldDecreaseRateIncrease] = 0.125f });
            var defender = TestCombatant.Player(new() { [CombatAttribute.CurrentShield] = 1000f, [CombatAttribute.ShieldRatio] = 0.50f, [CombatAttribute.ShieldRateIncrease] = 0.25f });
            var split = HitSplit.Split(new DamageOutcome(1000, default, 1000, 0), attacker, defender, null, new ScriptedRandomSource(0.99));
            Assert.That((split.Hit.ShieldDamage, split.Hit.HealthDamage), Is.EqualTo((375, 625)));

            // Classic isolation blocks Harmony jewel, master scroll, and S6/S9 NPC windows.
            world.Realm = RealmKind.Classic;
            var masterScroll = ModelBuilder.Item(CreateDef(15, 50, "MasterScroll"));
            masterScroll.Definition!.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 300, MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Rank = 1, Root = new Model.MasterSkillRoot { Id = Guid.NewGuid() } } };
            var harmony = ModelBuilder.Item(CreateDef(14, 42, "Harmony"));
            var sword = ModelBuilder.Item(CreateDef(0, 1, "Sword", EquipmentSlots.RightHandSlot));
            sword.Definition!.PossibleItemOptions.Add(new Model.ItemOptionDefinition { Id = Guid.NewGuid(), PossibleOptions = { new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.HarmonyOption } } });
            await player.Inventory.AddItemAsync(22, masterScroll).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(23, harmony).ConfigureAwait(false);
            await player.Inventory.AddItemAsync(24, sword).ConfigureAwait(false);

            var learnResult = await new LearnablesConsumeHandlerPlugIn().ConsumeItemAsync(player, masterScroll, null, FruitUsage.Undefined).ConfigureAwait(false);
            var harmonyResult = await new HarmonyJewelConsumeHandlerPlugIn().ConsumeItemAsync(player, harmony, sword, FruitUsage.Undefined).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(learnResult, Is.False);
                Assert.That(harmonyResult, Is.False);
                Assert.That(PlayerRestrictions.Instance.IsWindowAllowed(RealmKind.Classic, NpcWindow.ElphisRefinery), Is.False);
                Assert.That(PlayerRestrictions.Instance.IsWindowAllowed(RealmKind.Classic, NpcWindow.SeedMaster), Is.False);
                Assert.That(PlayerRestrictions.Instance.IsWindowAllowed(RealmKind.Classic, NpcWindow.VaultStorage), Is.True);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Events + Duel + Personal Store + Vault + AccountSafety: expired ticket skip, HasOfferedItems refusals, spectator unhide on close, and legacy Lock unlock non-resurrection.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventsDuelStoreVaultAndLegacyAccountSafetySoakAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-b11-safety-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var world = new PlayerWorld { DuelRules = new TestDuelRules(), SkillRules = new SkillRules(false) };
            world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
            var duelConfig = new Model.DuelConfiguration
            {
                Id = Guid.NewGuid(),
                MaximumScore = 1,
                MinimumCharacterLevel = 10,
                MaximumSpectatorsPerDuelRoom = 2,
                Exit = PlayerWorld.Gate(world.FirstMap, 20, 20, 20, 20),
            };
            duelConfig.DuelAreas.Add(new Model.DuelArea
            {
                Id = Guid.NewGuid(),
                Index = 0,
                FirstPlayerGate = PlayerWorld.Gate(world.SecondMap, 100, 100, 100, 100),
                SecondPlayerGate = PlayerWorld.Gate(world.SecondMap, 102, 100, 102, 100),
                SpectatorsGate = PlayerWorld.Gate(world.SecondMap, 104, 100, 104, 100),
            });
            world.Configuration.DuelConfiguration = duelConfig;
            world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, UpdateDuelScorePlugIn>();

            var ticketDef = CreateDef(13, 18, "BC Ticket");
            var sellDef = CreateDef(14, 1, "Shop Gem");
            sellDef.IsPersonalStoreSellable = true;
            sellDef.IsStorable = true;
            var bcDef = new Model.MiniGameDefinition
            {
                Id = Guid.NewGuid(),
                Type = MiniGameType.BloodCastle,
                GameLevel = 1,
                IsActive = true,
                MaximumPlayerCount = 10,
                TicketItem = ticketDef,
                TicketItemLevel = 1,
                MinimumCharacterLevel = 15,
                MaximumCharacterLevel = 400,
                Entrance = PlayerWorld.Gate(world.SecondMap, 60, 60, 60, 60),
                MapCreationPolicy = MiniGameMapCreationPolicy.OnePerPlayer,
            };
            world.Configuration.MiniGameDefinitions.Add(bcDef);

            var (hero, heroViews) = await EnterAsync(world, "SoakHero", money: 5000, level: 50).ConfigureAwait(false);
            var (partner, _) = await EnterAsync(world, "SoakPartner", money: 5000, level: 50).ConfigureAwait(false);
            var (spec, _) = await EnterAsync(world, "SoakSpec", money: 0, level: 50).ConfigureAwait(false);
            await using var dh = hero.ConfigureAwait(false);
            await using var dp = partner.ConfigureAwait(false);
            await using var ds = spec.ConfigureAwait(false);

            // 1. EnterMiniGameAction skips expired tickets and picks the valid one.
            var expiredTicket = await AddInventoryItemAsync(hero, 12, ticketDef, level: 1).ConfigureAwait(false);
            expiredTicket.ExpiresAtUtc = world.Clock.UtcNow.AddMinutes(-1);
            var validTicket = await AddInventoryItemAsync(hero, 13, ticketDef, level: 1).ConfigureAwait(false);

            // 2. Duel spectator is unhidden when the duel closes.
            var duel = new DuelActions();
            await duel.HandleDuelRequestAsync(hero, partner).ConfigureAwait(false);
            await duel.HandleDuelResponseAsync(partner, hero, accepted: true).ConfigureAwait(false);
            await AdvanceUntilAsync(world, () => hero.DuelRoom?.State == DuelState.DuelStarted).ConfigureAwait(false);
            await duel.HandleDuelChannelJoinRequestAsync(spec, 0).ConfigureAwait(false);
            Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(1).After(2000, 10));
            await duel.HandleStopDuelRequestAsync(partner).ConfigureAwait(false);
            await AdvanceUntilAsync(world, () => world.DuelRoomManager.GetRoom(0) is null).ConfigureAwait(false);
            Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(0).After(2000, 10));
            await hero.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await partner.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            // 3. Active trade session (HasOfferedItems) refuses OpenStoreAction, MoveItemAction (into vault), and EnterMiniGameAction.
            var gem = await AddInventoryItemAsync(hero, 14, sellDef).ConfigureAwait(false);
            Assert.That(await hero.ShopStorage!.AddItemAsync(204, ModelBuilder.Item(sellDef)).ConfigureAwait(false), Is.True);
            Assert.That(await new SetItemPriceAction().TrySetPriceAsync(hero, 204, new ShopPrice(100)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
            var vault = hero.OpenVault()!;
            Assert.That(await new TradeRequestAction().RequestTradeAsync(hero, partner).ConfigureAwait(false), Is.True, $"heroState={hero.PlayerState.CurrentState} partnerState={partner.PlayerState.CurrentState} heroPos={hero.Position} partnerPos={partner.Position}");
            Assert.That(hero.TradeSession, Is.Not.Null);

            heroViews.TakeLog();
            await new OpenStoreAction().OpenStoreAsync(hero, "BusyShop").ConfigureAwait(false);
            await new MoveItemAction().MoveItemAsync(hero, 14, Storages.Inventory, 0, Storages.Vault).ConfigureAwait(false);
            await new EnterMiniGameAction().TryEnterMiniGameAsync(hero, MiniGameType.BloodCastle, 1, 12).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(hero.ShopStorage.StoreOpen, Is.False);
                Assert.That(hero.Inventory!.GetItem(14), Is.SameAs(gem));
                Assert.That(vault.GetItem(0), Is.Null);
                Assert.That(hero.CurrentMiniGame, Is.Null);
                Assert.That(hero.Inventory.GetItem(12), Is.SameAs(expiredTicket));
                Assert.That(hero.Inventory.GetItem(13), Is.SameAs(validTicket));
                Assert.That(heroViews.TakeLog(), Has.Some.Contains("BloodCastle Failed"));
            });
            await new TradeCancelAction().CancelTradeAsync(hero).ConfigureAwait(false);

            // After trade closes, entering with named expired slot 12 skips it and consumes valid slot 13 instead.
            var miniGames = new TestMiniGames(world);
            world.MiniGames = miniGames;
            await new EnterMiniGameAction().TryEnterMiniGameAsync(hero, MiniGameType.BloodCastle, 1, 12).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(hero.CurrentMiniGame, Is.Not.Null);
                Assert.That(hero.Inventory!.GetItem(12), Is.SameAs(expiredTicket), "Expired ticket must be skipped.");
                Assert.That(hero.Inventory.GetItem(13), Is.Null, "Valid ticket must be consumed.");
            });

            // 4. AccountSafetyPlugIn unlocks migrated legacy Locks without resurrection.
            var legacyFile = Path.Combine(tempDir, "account-safety.json");
            var stateFile = Path.Combine(tempDir, "hnmo-state.json");
            var store = new InMemoryStateStore();
            gem.EnsureSerial();
            hero.Account!.LoginName = "legacy_soak";
            hero.Account.VaultPassword = VaultPinSecurity.HashPin("2468");
            File.WriteAllText(legacyFile, JsonSerializer.Serialize(new
            {
                Accounts = new Dictionary<string, object>
                {
                    ["legacy_soak"] = new
                    {
                        Locks = new[] { new { ItemId = gem.GetId(), Description = "Shop Gem" } },
                    },
                },
            }));

            var safety1 = new AccountSafetyPlugIn { Configuration = new() { FileName = stateFile, UnlockWaitHours = 0 }, StateStore = store };
            Assert.That(safety1.IsItemLocked(hero, gem), Is.True);
            Assert.That(safety1.TryUnlockItem(hero, "inventory", 14, "2468", out _), Is.True);
            var safety2 = new AccountSafetyPlugIn { Configuration = new() { FileName = stateFile, UnlockWaitHours = 0 }, StateStore = store };
            Assert.That(safety2.IsItemLocked(hero, gem), Is.False);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static Model.ItemDefinition CreateDef(byte group, short number, string name, params int[] slots)
    {
        var def = ModelBuilder.Definition(slots);
        (def.Group, def.Number, def.Width, def.Height, def.Durability, def.Name, def.IsActive) = (group, number, 1, 1, 1, name, true);
        def.MaximumItemLevel = 15;
        return def;
    }

    private static Model.MagicEffectDefinition CreateEffectDef(PlayerWorld world, short number, byte subType, float power)
    {
        var def = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, SubType = subType, Name = $"Effect {number}" };
        var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        boost.ConstantValue.Value = power;
        def.PowerUpDefinitions.Add(new Model.PowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = Stats.DefenseBase, Boost = boost });
        world.Configuration.MagicEffects.Add(def);
        return def;
    }

    private static async Task<(Player Player, PlayerViews Views)> EnterAsync(PlayerWorld world, string name, int money = 0, int level = 20, Model.ItemDefinition? itemDef = null)
    {
        var character = world.Character();
        character.Name = name;
        character.Inventory!.Money = money;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), level) { Id = Guid.NewGuid() });
        if (itemDef is not null)
        {
            character.Inventory.Items.Add(new Model.Item { Id = Guid.NewGuid(), Definition = itemDef, ItemSlot = FirstBagSlot, Durability = 1 });
        }

        return await world.EnterAsync(character).ConfigureAwait(false);
    }

    private static async Task<Model.Item> AddInventoryItemAsync(Player player, byte slot, Model.ItemDefinition def, byte level = 0)
    {
        var item = ModelBuilder.Item(def, level: level);
        item.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private sealed class TestMiniGames(PlayerWorld world) : IMiniGameManager
    {
        private readonly Dictionary<MiniGameDefinition, MiniGameContext> _games = [];

        public event EventHandler<GameMap>? GameMapCreated;

        public event EventHandler<GameMap>? GameMapRemoved;

        public IReadOnlyList<GameMap> Maps => [.. this._games.Values.Select(x => x.Map)];

        public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition definition, Player? requester)
            => this._games.GetValueOrDefault(definition);

        public IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType)
            => [.. this._games.Where(x => x.Key.Type == miniGameType).Select(x => x.Value)];

        public ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition definition, Player? requester)
        {
            if (!this._games.TryGetValue(definition, out var game))
            {
                game = new MiniGameContext(definition, world.SecondMap);
                this._games[definition] = game;
                this.GameMapCreated?.Invoke(this, game.Map);
            }

            return ValueTask.FromResult<MiniGameContext?>(game);
        }

        public ValueTask<bool> TryRejoinAsync(Player player) => ValueTask.FromResult(false);

        public ValueTask RemoveAsync(MiniGameContext miniGame)
        {
            if (this._games.Remove(miniGame.Definition))
            {
                this.GameMapRemoved?.Invoke(this, miniGame.Map);
            }

            return default;
        }
    }

    private static async Task AdvanceUntilAsync(PlayerWorld world, Func<bool> condition)
    {
        for (var i = 0; i < 40 && !condition(); i++)
        {
            world.Clock.Advance(500);
            await Task.Delay(15).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    private sealed class RecordingPersistenceProvider
    {
        private readonly InMemoryPersistenceContextProvider _inner = new();

        public RecordingPersistenceProvider()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var innerCtx = (IPlayerContext)method.Invoke(this._inner, args)!;
                    return ProxyFactory.Create<IPlayerContext>((m, a) =>
                    {
                        var result = m.Invoke(innerCtx, a);
                        if (m.Name == nameof(IContext.SaveChangesAsync) && result is ValueTask<bool> vt)
                        {
                            return this.InterceptAsync(vt);
                        }

                        return result;
                    });
                }

                return method.Invoke(this._inner, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int SaveCount { get; private set; }

        public void Reset() => this.SaveCount = 0;

        private async ValueTask<bool> InterceptAsync(ValueTask<bool> innerSave)
        {
            var saved = await innerSave.ConfigureAwait(false);
            if (saved)
            {
                this.SaveCount++;
            }

            return saved;
        }
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutate)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var current = this._sections.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : null;
            var next = mutate(current);
            this._sections[key] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class AlwaysHitRandom : IRandomizer
    {
        public int NextInt(int min, int max) => min;

        public int NextInt(uint min, uint max) => (int)min;

        public uint NextUInt(uint min, uint max) => min;

        public double NextDouble() => 0.0;

        public bool NextRandomBool(int percent) => percent > 0;

        public bool NextRandomBool(double percent) => percent > 0;

        public bool NextRandomBool(int chances, int outOf) => chances > 0;

        public bool NextRandomBool() => true;
    }

    private class ThrowingStoreProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException(targetMethod?.Name);
    }

    public class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
