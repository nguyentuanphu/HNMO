// <copyright file="FunModeConnectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.NPC;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies end-to-end Fun / Lucky x2 Mode wiring (<c>feat/110-fun-mode-connect</c>):
/// 4-realm ON/OFF gating, Hub + Host 2-layer gating, persistent daily caps across restart,
/// bag-full and failed-save rollback, ChaosMix/JewelDrop/Ritual/GmDup, <c>[Fun/Clone]</c> badge,
/// Classic purity guard, and Cross-Host Arena export exclusion.
/// </summary>
[TestFixture]
public sealed class FunModeConnectTests
{
    private string _tempDir = null!;
    private string _dailyCapPath = null!;

    /// <summary>Creates an isolated temp directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fun-connect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this._dailyCapPath = Path.Combine(this._tempDir, "daily-caps.json");
    }

    /// <summary>Cleans up temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Defaults are all OFF, and both Hub + Host switches are required across all 4 realms (arena always OFF).</summary>
    [TestCase("classic", true)]
    [TestCase("s6", true)]
    [TestCase("s9", true)]
    [TestCase("arena", false)]
    public void Gate_RequiresBothHubAndHostSwitches_AndBlocksArena(string realm, bool expectedWhenBothOn)
    {
        var defaultCfg = FunLuckyModeConfig.CreateDefault();
        Assert.Multiple(() =>
        {
            Assert.That(defaultCfg.Enabled, Is.False);
            Assert.That(defaultCfg.LuckyDoubleChancePercent, Is.Zero);
            Assert.That(defaultCfg.GmCloneCommandEnabled, Is.False);
            Assert.That(defaultCfg.NostalgicVaultChaosRitualEnabled, Is.False);
        });

        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var hubOn = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [FunLuckyModeService.HubSwitchKey],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");
        var hubOff = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [],
            DisabledFeatures: [FunLuckyModeService.HubSwitchKey],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "off");

        var hostOn = new FunLuckyModeConfig { Enabled = true };

        Assert.Multiple(() =>
        {
            Assert.That(FunLuckyModeService.IsEnabled(realm, hubOff, defaultCfg), Is.False);
            Assert.That(FunLuckyModeService.IsEnabled(realm, hubOn, defaultCfg), Is.False);
            Assert.That(FunLuckyModeService.IsEnabled(realm, hubOff, hostOn), Is.False);
            Assert.That(FunLuckyModeService.IsEnabled(realm, hubOn, hostOn), Is.EqualTo(expectedWhenBothOn));
        });
    }

    /// <summary>Daily GM /dup and Vault/Chaos ritual caps persist across service restarts and roll back on failed save or full bag.</summary>
    [Test]
    public async Task DailyCaps_PersistAcrossRestart_AndRollbackOnFailedSaveOrFullBagAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [FunLuckyModeService.HubSwitchKey],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            GmCloneCommandEnabled = true,
            MaxDailyGmClones = 2,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 1,
        };

        var sword = new TemporaryItem
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2, Name = "Kris" },
            Level = 9,
        };

        // 1. First service instance uses 1 GM /dup and 1 ritual -> persisted to disk.
        var svc1 = new FunLuckyModeService(() => now, this._dailyCapPath);
        var dup1 = svc1.TryGmDup("s6", policy, cfg, true, "gm1", sword, 1);
        Assert.That(dup1.Succeeded, Is.True);
        Assert.That(dup1.RemainingDailyCap, Is.EqualTo(1));

        svc1.BeginVaultChaosRitual("player1", VaultOrChaosRitualSource.ChaosMachine, sword);
        Assert.That(svc1.CloseOrCancelVaultChaosRitual("player1"), Is.True);
        var ritual1 = svc1.CompleteVaultChaosRitual("s6", policy, cfg, "player1", VaultOrChaosRitualSource.ChaosMachine);
        Assert.That(ritual1.Triggered, Is.True);

        // 2. Simulated restart: new FunLuckyModeService reading the same dailyCapPath remembers used counts!
        var svc2 = new FunLuckyModeService(() => now.AddMinutes(5), this._dailyCapPath);
        svc2.BeginVaultChaosRitual("player1", VaultOrChaosRitualSource.Vault, sword);
        Assert.That(svc2.CloseOrCancelVaultChaosRitual("player1"), Is.True);
        var ritual2 = svc2.CompleteVaultChaosRitual("s6", policy, cfg, "player1", VaultOrChaosRitualSource.Vault);
        Assert.That(ritual2.Triggered, Is.False);
        Assert.That(ritual2.ReasonCode, Is.EqualTo("daily_cap_exceeded"));

        // 3. Failed save in player's own save turn leaves neither a copy nor a used-up daily count.
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var dup2 = svc2.TryGmDup("s6", policy, cfg, true, "gm1", sword, 1);
        Assert.That(dup2.Succeeded, Is.True);
        Assert.That(dup2.RemainingDailyCap, Is.EqualTo(0));

        var savedOk = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(
            player,
            dup2.ClonedItems[0],
            saveOverride: () => throw new PersistenceConflictException(new InvalidOperationException("conflict"))).ConfigureAwait(false);
        Assert.That(savedOk, Is.False);
        Assert.That(player.Inventory!.Items.Any(FunCloneTag.IsFunClone), Is.False);

        svc2.RollbackGmDupCount("gm1", 1);
        var dupRetry = svc2.TryGmDup("s6", policy, cfg, true, "gm1", sword, 1);
        Assert.That(dupRetry.Succeeded, Is.True);

        var savedRetry = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(
            player,
            dupRetry.ClonedItems[0],
            saveOverride: () => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(savedRetry, Is.True);
        Assert.That(player.Inventory.Items.Count(FunCloneTag.IsFunClone), Is.EqualTo(1));
    }

    /// <summary>Verifies [Fun/Clone] badge (EN/VI), Classic purity guard, and Cross-Host Arena export exclusion.</summary>
    [Test]
    public void TooltipBadge_ClassicGuard_AndCrossHostArenaExportExclusion()
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        var cloned = new TemporaryItem
        {
            Serial = Guid.NewGuid(),
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2 },
        };
        FunCloneTag.Register(cloned.Serial!.Value, bindToAccount: true, "GmDup", "gm1", "test", now);

        Assert.Multiple(() =>
        {
            Assert.That(FunCloneTag.GetTooltipBadge(cloned, vietnamese: false), Is.EqualTo("[Fun/Clone]"));
            Assert.That(FunCloneTag.GetTooltipBadge(cloned, vietnamese: true), Is.EqualTo("[Vui/Bản sao]"));
            Assert.That(FunCloneTag.IsAllowedInCrossHostArenaExport(cloned), Is.False);
        });

        var s9SocketItem = new TemporaryItem
        {
            Definition = new BasicModel.ItemDefinition { Group = 12, Number = 40, Width = 1, Height = 1 },
            SocketCount = 3,
        };
        Assert.Multiple(() =>
        {
            Assert.That(FunLuckyModeService.IsItemAllowedForSeason(s9SocketItem, "classic"), Is.False);
            Assert.That(FunLuckyModeService.IsItemAllowedForSeason(s9SocketItem, "s9"), Is.True);
        });

        var gate = new CrossHostVenueGateConfig(true, "on", true, true, true);
        var input = new CrossHostPassportExportInput(
            "HeroOne",
            "HNMO-1",
            "DK",
            3,
            "s6",
            "equalized",
            "arena_01",
            new PassportAppearanceSnapshot(1, 0, 0, 0, null, null, null, null, null, []),
            new PassportStatsSnapshot(400, 100, 1000, 500, 1000, 200, 0, 2700, 5000, 1000, 3000, 500),
            [
                new PassportEquippedItemDescriptor(0, 0, 0, 13, true, true, 4, 1, 0, [], 0, 0, IsFunClone: false),
                new PassportEquippedItemDescriptor(1, 0, 1, 13, true, true, 4, 1, 0, [], 0, 0, IsFunClone: true),
            ]);

        var exported = CrossHostCharacterPassportExporter.Export(gate, input, hostHasVerifiedGoogleLogin: true);
        Assert.That(exported.Exported, Is.True);
        Assert.That(exported.PassportJson, Does.Contain("\"itemIndex\":0"));
        Assert.That(exported.PassportJson, Does.Not.Contain("\"itemIndex\":1"));
    }

    /// <summary>AQ-1/2/3/4/5: BackupInventory check, DisconnectWithoutSave on unknown save, account-ID cap key, post-save cap write, and unbound-copy trade/shop/market/vault refusal.</summary>
    [Test]
    public async Task AqFaults_BackupInventory_DisconnectWithoutSave_AccountCapKey_PostSaveWrite_AndUnboundRefusalAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Name = "CharOne";
        var accountId = Guid.NewGuid();
        typeof(Player).GetProperty(nameof(Player.Account))!.SetValue(player, new BasicModel.Account { Id = accountId, LoginName = "acct1" });
        Assert.That(FunLuckyModeService.ResolveAccountCapKey(player), Is.EqualTo($"acc:{accountId:N}"));

        // AQ-3: Changing character name keeps the same account cap key.
        player.SelectedCharacter.Name = "CharTwo";
        Assert.That(FunLuckyModeService.ResolveAccountCapKey(player), Is.EqualTo($"acc:{accountId:N}"));

        // AQ-5: Even if bindToAccount = false, [Fun/Clone] stays marked and IsBoundToOwner() is true; Vault/Trade/PersonalStore refuse it.
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        var unboundClone = new BasicModel.Item
        {
            Serial = Guid.NewGuid(),
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2, IsTradable = true, IsStorable = true, IsPersonalStoreSellable = true },
            ItemSlot = 12,
        };
        FunCloneTag.Register(unboundClone.Serial!.Value, bindToAccount: false, "GmDup", "gm1", "test", now);
        Assert.Multiple(() =>
        {
            Assert.That(FunCloneTag.IsFunClone(unboundClone), Is.True);
            Assert.That(unboundClone.IsBoundToOwner(), Is.True);
        });

        await player.Inventory!.AddItemAsync(12, unboundClone).ConfigureAwait(false);
        var moveAction = new HNMO.GameLogic.PlayerActions.Items.MoveItemAction();
        await moveAction.MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.Vault).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(12), Is.SameAs(unboundClone), "Vault must refuse [Fun/Clone] even when BindFunClonesToAccount=false");

        // AQ-4: reserveCap=false does not write daily cap file until CommitGmDupCount.
        var svc = new FunLuckyModeService(dailyCapFilePath: this._dailyCapPath, utcNow: () => now);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [FunLuckyModeService.HubSwitchKey],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");
        var cfg = new FunLuckyModeConfig { Enabled = true, GmCloneCommandEnabled = true, MaxDailyGmClones = 1, BindFunClonesToAccount = false };
        var dupRes = svc.TryGmDup("s6", policy, cfg, true, FunLuckyModeService.ResolveAccountCapKey(player), unboundClone, 1, reserveCap: false);
        Assert.That(dupRes.Succeeded, Is.True);
        Assert.That(File.Exists(this._dailyCapPath), Is.False, "Daily cap must not be written before item is saved.");

        svc.CommitGmDupCount(FunLuckyModeService.ResolveAccountCapKey(player), 1);
        Assert.That(File.Exists(this._dailyCapPath), Is.True);

        // AQ-1: BackupInventory non-null refuses copy without adding or saving.
        player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);
        var saveCalled = false;
        var blockedByBackup = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(
            player,
            dupRes.ClonedItems[0],
            saveOverride: () =>
            {
                saveCalled = true;
                return ValueTask.FromResult(true);
            }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blockedByBackup, Is.False);
            Assert.That(saveCalled, Is.False);
        });
        player.BackupInventory = null;

        // AQ-2: Unknown save (false) calls DisconnectWithoutSave instead of removing the item in memory.
        var okSaveFalse = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveAsync(
            player,
            dupRes.ClonedItems[0],
            saveOverride: () => ValueTask.FromResult(false)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okSaveFalse, Is.False);
            Assert.That(player.SavesDisabled, Is.True);
            Assert.That(player.DisconnectWithoutSaveTask, Is.Not.Null);
        });
    }

    /// <summary>
    /// Verifies that a real Chaos Mix success queues the <c>[Fun/Clone]</c> bonus while the crafting result is in
    /// <see cref="Player.TemporaryStorage"/>, delivers it when the Chaos Machine closes, and never delivers a second copy after disconnect.
    /// </summary>
    [Test]
    public async ValueTask RealChaosMixSuccess_DeliversBonusOnClose_AndClearsOnDisconnectAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var setupCtx = persistence.CreateNewContext();
        var gameConfig = setupCtx.CreateNew<BasicModel.GameConfiguration>();
        gameConfig.MaximumLevel = 400;

        var mapDef = setupCtx.CreateNew<BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.Name = "Lorencia";
        mapDef.IsActive = true;
        mapDef.TerrainData = new byte[3 + (256 * 256)];
        gameConfig.Maps.Add(mapDef);

        var inputDef = setupCtx.CreateNew<BasicModel.ItemDefinition>();
        inputDef.Group = 14;
        inputDef.Number = 13;
        inputDef.Name = "Jewel of Bless";
        inputDef.Width = 1;
        inputDef.Height = 1;
        inputDef.Durability = 1;
        gameConfig.Items.Add(inputDef);

        var resultDef = setupCtx.CreateNew<BasicModel.ItemDefinition>();
        resultDef.Group = 12;
        resultDef.Number = 15;
        resultDef.Name = "Jewel of Chaos";
        resultDef.Width = 1;
        resultDef.Height = 1;
        resultDef.Durability = 1;
        resultDef.IsTradable = true;
        resultDef.IsStorable = true;
        resultDef.IsPersonalStoreSellable = true;
        gameConfig.Items.Add(resultDef);

        var chaosGoblin = setupCtx.CreateNew<BasicModel.MonsterDefinition>();
        chaosGoblin.Number = 238;
        chaosGoblin.Designation = "Chaos Goblin";
        chaosGoblin.NpcWindow = NpcWindow.ChaosMachine;
        gameConfig.Monsters.Add(chaosGoblin);

        var charClass = setupCtx.CreateNew<BasicModel.CharacterClass>();
        charClass.Number = 1;
        charClass.Name = "Dark Knight";
        charClass.HomeMap = mapDef;
        gameConfig.CharacterClasses.Add(charClass);
        await setupCtx.SaveChangesAsync().ConfigureAwait(false);

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        await using var _ = gameContext;

        var settings = new BasicModel.SimpleCraftingSettings
        {
            Money = 0,
            NpcPriceDivisor = 1,
        };
        var req = new BasicModel.ItemCraftingRequiredItem
        {
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            SuccessResult = MixResult.Disappear,
        };
        req.PossibleItems.Add(inputDef);
        settings.RequiredItems.Add(req);
        var resItem = new BasicModel.ItemCraftingResultItem
        {
            ItemDefinition = resultDef,
        };
        settings.ResultItems.Add(resItem);

        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var svc = new FunLuckyModeService(dailyCapFilePath: this._dailyCapPath, utcNow: () => now);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [FunLuckyModeService.HubSwitchKey],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            LuckyDoubleChancePercent = 25,
            BindFunClonesToAccount = true,
        };

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var spawnArea = new BasicModel.MonsterSpawnArea();
        player.OpenedNpc = new NonPlayerCharacter(spawnArea, chaosGoblin, (await gameContext.GetMapAsync(0).ConfigureAwait(false))!);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);

        var inputItem = player.PersistenceContext.CreateNew<Item>();
        inputItem.Definition = inputDef;
        inputItem.Durability = 1;
        await player.TemporaryStorage!.AddItemAsync(inputItem).ConfigureAwait(false);

        var handler = new HNMO.GameLogic.PlayerActions.Items.SimpleItemCraftingHandler(settings);
        HNMO.GameLogic.PlayerActions.Items.BaseItemCraftingHandler.LuckyMixContextOverride.Value = () => ("s6", policy, cfg, svc, 0);
        try
        {
            var (craftResult, craftedItem) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(craftResult, Is.EqualTo(HNMO.GameLogic.Views.NPC.CraftingResult.Success));
                Assert.That(craftedItem, Is.Not.Null);
                Assert.That(player.TemporaryStorage.Items.Count(), Is.EqualTo(1));
                Assert.That(player.PendingLuckyMixBonusItems.Count, Is.EqualTo(1));
                Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(0));
            });

            var closeAction = new HNMO.GameLogic.PlayerActions.CloseNpcDialogAction();
            await closeAction.CloseNpcDialogAsync(player).ConfigureAwait(false);

            var invItems = player.Inventory!.Items.ToList();
            Assert.Multiple(() =>
            {
                Assert.That(invItems.Count, Is.EqualTo(2), "Inventory must contain the crafted item plus the [Fun/Clone] bonus after closing Chaos Machine.");
                Assert.That(invItems.Count(FunCloneTag.IsFunClone), Is.EqualTo(1));
                Assert.That(player.PendingLuckyMixBonusItems.IsEmpty, Is.True);
            });

            // Re-closing or disconnecting must never deliver a second copy.
            await closeAction.CloseNpcDialogAsync(player).ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Count(), Is.EqualTo(2));

            // Disconnect before close clears any pending bonus item without delivering it.
            player.OpenedNpc = new NonPlayerCharacter(spawnArea, chaosGoblin, (await gameContext.GetMapAsync(0).ConfigureAwait(false))!);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
            var inputItem2 = player.PersistenceContext.CreateNew<Item>();
            inputItem2.Definition = inputDef;
            inputItem2.Durability = 1;
            await player.TemporaryStorage.AddItemAsync(inputItem2).ConfigureAwait(false);

            var (craftResult2, _) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.That(craftResult2, Is.EqualTo(HNMO.GameLogic.Views.NPC.CraftingResult.Success));
            Assert.That(player.PendingLuckyMixBonusItems.Count, Is.EqualTo(1));

            await player.DisconnectAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(player.PendingLuckyMixBonusItems.IsEmpty, Is.True);
                Assert.That(player.Inventory.Items.Count(FunCloneTag.IsFunClone), Is.EqualTo(1));
            });
        }
        finally
        {
            HNMO.GameLogic.PlayerActions.Items.BaseItemCraftingHandler.LuckyMixContextOverride.Value = null;
        }
    }

    /// <summary>SellItemToNpcAction refuses [Fun/Clone] items across all 4 realms (no real Zen gained).</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FunClone_SellToNpc_IsBlockedAsync(string realm)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ((GameContext)player.GameContext).Configuration.MaximumInventoryMoney = 2_000_000_000;
        var npc = new HNMO.DataModel.Configuration.MonsterDefinition
        {
            Number = 250,
            Designation = "Shopkeeper",
            MerchantStore = new BasicModel.ItemStorage(),
        };
        player.OpenedNpc = new HNMO.GameLogic.NPC.NonPlayerCharacter(
            new BasicModel.MonsterSpawnArea { GameMap = player.CurrentMap!.Definition, MonsterDefinition = npc, Quantity = 1 },
            npc,
            player.CurrentMap);

        var clone = new BasicModel.Item
        {
            Serial = Guid.NewGuid(),
            Definition = new BasicModel.ItemDefinition
            {
                Group = 0,
                Number = 0,
                Width = 1,
                Height = 2,
                Name = "Clone Kris",
                IsSellableToNpc = true,
                IsDroppable = true,
                IsTradable = true,
                IsStorable = true,
                Durability = 10,
            },
            Durability = 10,
            ItemSlot = 12,
        };
        FunCloneTag.Register(clone.Serial!.Value, bindToAccount: false, "GmDup", "gm1", realm, DateTimeOffset.UtcNow);
        await player.Inventory!.AddItemAsync(12, clone).ConfigureAwait(false);
        var moneyBefore = player.Money;

        var sellAction = new HNMO.GameLogic.PlayerActions.Items.SellItemToNpcAction();
        var sold = await sellAction.SellItemAsync(player, 12).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(sold, Is.False);
            Assert.That(player.Inventory.GetItem(12), Is.SameAs(clone));
            Assert.That(player.Money, Is.EqualTo(moneyBefore));
        });
    }

    /// <summary>MoveItemAction blocks [Fun/Clone] items from entering ChaosMachine and every non-inventory storage.</summary>
    [TestCase("s6", Storages.ChaosMachine)]
    [TestCase("s9", Storages.ChaosMachine)]
    [TestCase("arena", Storages.ChaosMachine)]
    [TestCase("classic", Storages.ChaosMachine)]
    [TestCase("s6", Storages.Refinery)]
    [TestCase("s6", Storages.PetTrainer)]
    [TestCase("s6", Storages.Smelting)]
    [TestCase("s6", Storages.ChaosCardMaster)]
    [TestCase("s6", Storages.SeedCrafting)]
    public async Task FunClone_MoveToNonInventoryStorage_IsBlockedAsync(string realm, Storages targetStorage)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var clone = new BasicModel.Item
        {
            Serial = Guid.NewGuid(),
            Definition = new BasicModel.ItemDefinition
            {
                Group = 12,
                Number = 15,
                Width = 1,
                Height = 1,
                Name = "Clone Jewel",
                IsTradable = true,
                IsStorable = true,
                IsPersonalStoreSellable = true,
                Durability = 1,
            },
            Durability = 1,
            ItemSlot = 12,
        };
        FunCloneTag.Register(clone.Serial!.Value, bindToAccount: false, "GmDup", "gm1", realm, DateTimeOffset.UtcNow);
        await player.Inventory!.AddItemAsync(12, clone).ConfigureAwait(false);

        var moveAction = new HNMO.GameLogic.PlayerActions.Items.MoveItemAction();
        await moveAction.MoveItemAsync(player, 12, Storages.Inventory, 0, targetStorage).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(12), Is.SameAs(clone), $"{targetStorage} must refuse [Fun/Clone] in {realm}");
    }

    /// <summary>DropItemAction blocks [Fun/Clone] openable boxes from dropping ground loot.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FunClone_DropOpenableBox_IsBlockedAsync(string realm)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var boxDef = new BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 11,
            Width = 1,
            Height = 1,
            Name = "Box of Kundun",
            IsDroppable = true,
            Durability = 1,
        };
        boxDef.DropItems.Add(new BasicModel.ItemDropItemGroup
        {
            SourceItemLevel = 1,
            Chance = 1.0,
        });
        var cloneBox = new BasicModel.Item
        {
            Serial = Guid.NewGuid(),
            Definition = boxDef,
            Level = 1,
            Durability = 1,
            ItemSlot = 12,
        };
        FunCloneTag.Register(cloneBox.Serial!.Value, bindToAccount: false, "GmDup", "gm1", realm, DateTimeOffset.UtcNow);
        await player.Inventory!.AddItemAsync(12, cloneBox).ConfigureAwait(false);

        var dropAction = new HNMO.GameLogic.PlayerActions.Items.DropItemAction();
        await dropAction.DropItemAsync(player, 12, player.Position).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(12), Is.SameAs(cloneBox), $"DropItemAction must refuse [Fun/Clone] openable box in {realm}");
    }

    /// <summary>Two concurrent /dup calls at cap-1 allow strictly one and ReleaseGmDupCount refunds failed saves.</summary>
    [Test]
    public async Task FunDup_ConcurrentAtCapMinusOne_AllowsOnlyOne_AndReleaseRefundsAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: false,
            GlobalDisable: [],
            EnabledFeatures: [FunLuckyModeService.HubSwitchKey],
            DisabledFeatures: [],
            Revision: 1,
            IssuedAt: now.AddMinutes(-5),
            ExpiresAt: now.AddDays(1),
            Message: "ok");
        var cfg = new FunLuckyModeConfig { Enabled = true, GmCloneCommandEnabled = true, MaxDailyGmClones = 1 };
        var svc = new FunLuckyModeService(dailyCapFilePath: this._dailyCapPath, utcNow: () => now);
        var source = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 2, Name = "Kris", Durability = 10 },
            Durability = 10,
        };

        var tasks = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(() => svc.TryGmDup("s6", policy, cfg, true, "gm-race", source, 1, reserveCap: true)))
            .ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Succeeded), Is.EqualTo(1));
            Assert.That(results.Count(r => r.ReasonCode == "daily_cap_exceeded"), Is.EqualTo(1));
        });

        // Refund the reserved slot when save fails -> next call can succeed again.
        svc.ReleaseGmDupCount("gm-race", 1);
        var retry = svc.TryGmDup("s6", policy, cfg, true, "gm-race", source, 1, reserveCap: true);
        Assert.That(retry.Succeeded, Is.True);
    }
}
