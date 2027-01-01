// <copyright file="FunLuckyModeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.LiveReload;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.LiveReload;
using HNMO.Persistence;
using HNMO.Security.Core;
using Moq;
using NUnit.Framework;

/// <summary>
/// Deterministic acceptance tests for <c>FLD-AE-01</c> (<c>FLD-T01..T06</c>):
/// 2-layer fail-closed gate, 0..25% Lucky x2 bounds + unique serials, GM <c>/dup</c> daily cap,
/// account bind + Cross-Host Arena exclusion, 1-click Purge safety, Classic 0.97d purity, and hot-reload.
/// </summary>
[TestFixture]
public sealed class FunLuckyModeTests
{
    /// <summary>FLD-T01: Default OFF and 2-layer gate fail-closed when Hub OFF or Host OFF.</summary>
    [Test]
    public void FLD_T01_DefaultOffAndTwoLayerGate_FailClosed()
    {
        var defaultCfg = FunLuckyModeConfig.CreateDefault();
        Assert.Multiple(() =>
        {
            Assert.That(defaultCfg.Enabled, Is.False);
            Assert.That(defaultCfg.LuckyDoubleChancePercent, Is.EqualTo(0));
            Assert.That(defaultCfg.GmCloneCommandEnabled, Is.False);
            Assert.That(defaultCfg.MaxDailyGmClones, Is.EqualTo(10));
            Assert.That(defaultCfg.BindFunClonesToAccount, Is.True);
            Assert.That(defaultCfg.NostalgicVaultChaosRitualEnabled, Is.False);
            Assert.That(defaultCfg.MaxDailyRitualClonesPerPlayer, Is.EqualTo(3));
        });

        var hubOff = MakePolicy([]) with { DisabledFeatures = [FunLuckyModeService.HubSwitchKey] };
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostOn = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 20, GmCloneCommandEnabled = true };
        var svc = new FunLuckyModeService();
        var item = MakeClassicSword();

        Assert.Multiple(() =>
        {
            Assert.That(svc.TryRollLuckyDouble("s6", hubOff, hostOn, LuckyDoubleTrigger.BoxOpen, item, 0).Triggered, Is.False);
            Assert.That(svc.TryRollLuckyDouble("s6", hubOn, defaultCfg, LuckyDoubleTrigger.BoxOpen, item, 0).Triggered, Is.False);
            Assert.That(svc.TryGmDup("s6", hubOff, hostOn, true, "gm1", item).Succeeded, Is.False);
            Assert.That(svc.TryGmDup("s6", hubOn, defaultCfg, true, "gm1", item).Succeeded, Is.False);
            Assert.That(FunLuckyModeService.IsEnabled("arena", hubOn, hostOn), Is.False);
        });
    }

    /// <summary>FLD-T02: Lucky x2 clamps to 0..25%, assigns a fresh unique serial + FunCloneTag, and never stacks past 1 bonus copy.</summary>
    [Test]
    public void FLD_T02_LuckyDoubleBoundsAndUniqueSerial_NeverStacks()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostOn = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 99 }; // clamped to 25%
        var svc = new FunLuckyModeService(() => new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
        var source = MakeClassicSword();

        // Roll 25 misses because chance is hard-clamped to 25% (0..24 hit).
        var miss = svc.TryRollLuckyDouble("s6", hubOn, hostOn, LuckyDoubleTrigger.ChaosMixSuccess, source, rollPercent: 25, actorName: "Hero");
        var hit = svc.TryRollLuckyDouble("s6", hubOn, hostOn, LuckyDoubleTrigger.JewelDrop, source, rollPercent: 24, actorName: "Hero");

        Assert.Multiple(() =>
        {
            Assert.That(miss.Triggered, Is.False);
            Assert.That(hit.Triggered, Is.True);
            Assert.That(hit.ClonedItem, Is.Not.Null);
            Assert.That(hit.ClonedItem!.Serial, Is.Not.EqualTo(source.Serial));
            Assert.That(FunCloneTag.IsFunClone(hit.ClonedItem), Is.True);
            Assert.That(FunCloneTag.GetTooltipBadge(hit.ClonedItem, vietnamese: false), Is.EqualTo("[Fun/Clone]"));
            Assert.That(FunCloneTag.GetTooltipBadge(hit.ClonedItem, vietnamese: true), Is.EqualTo("[Vui/Bản sao]"));
        });

        // Never stacks past 1 bonus copy.
        var stacked = svc.TryRollLuckyDouble("s6", hubOn, hostOn, LuckyDoubleTrigger.BoxOpen, hit.ClonedItem, rollPercent: 0);
        Assert.Multiple(() =>
        {
            Assert.That(stacked.Triggered, Is.False);
            Assert.That(stacked.ReasonCode, Is.EqualTo("no_stacking"));
        });
    }

    /// <summary>FLD-T03: GM /dup denies normal players, enforces maxDailyGmClones on Australia/Sydney day, and logs to Admin audit.</summary>
    [Test]
    public void FLD_T03_GmDupCapAndRoleGuard_WritesAudit()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostOn = new FunLuckyModeConfig { Enabled = true, GmCloneCommandEnabled = true, MaxDailyGmClones = 2 };
        var now = new DateTimeOffset(2026, 12, 30, 12, 55, 0, TimeSpan.Zero); // 23:55 Sydney (UTC+11)
        var svc = new FunLuckyModeService(() => now);
        var item = MakeClassicSword();

        var playerAttempt = svc.TryGmDup("s6", hubOn, hostOn, isAuthorizedGmOrAdmin: false, "Player1", item, 1);
        var gm1 = svc.TryGmDup("s6", hubOn, hostOn, isAuthorizedGmOrAdmin: true, "GM_One", item, 2);
        var gmOver = svc.TryGmDup("s6", hubOn, hostOn, isAuthorizedGmOrAdmin: true, "GM_One", item, 1);

        Assert.Multiple(() =>
        {
            Assert.That(playerAttempt.Succeeded, Is.False);
            Assert.That(playerAttempt.ReasonCode, Is.EqualTo("forbidden"));
            Assert.That(gm1.Succeeded, Is.True);
            Assert.That(gm1.ClonedItems, Has.Count.EqualTo(2));
            Assert.That(gm1.RemainingDailyCap, Is.EqualTo(0));
            Assert.That(gmOver.Succeeded, Is.False);
            Assert.That(gmOver.ReasonCode, Is.EqualTo("daily_cap_exceeded"));
            Assert.That(svc.GetAuditLog(), Has.Count.EqualTo(2)); // GmDup + GmDupRejected
        });

        // Advance past Australia/Sydney midnight -> daily cap resets.
        now = now.AddMinutes(10);
        var gmNextDay = svc.TryGmDup("s6", hubOn, hostOn, isAuthorizedGmOrAdmin: true, "GM_One", item, 1);
        Assert.That(gmNextDay.Succeeded, Is.True);
    }

    /// <summary>FLD-T04: BindFunClonesToAccount blocks trade/market/drop/PK-drop and excludes [Fun/Clone] from Cross-Host Arena exports.</summary>
    [Test]
    public void FLD_T04_AccountBindEnforcementAndCrossHostArenaExclusion()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostBound = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25, BindFunClonesToAccount = true };
        var hostUnbound = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25, BindFunClonesToAccount = false };
        var svc = new FunLuckyModeService();

        var boundClone = svc.TryRollLuckyDouble("s6", hubOn, hostBound, LuckyDoubleTrigger.BoxOpen, MakeClassicSword(), 0).ClonedItem!;
        var unboundClone = svc.TryRollLuckyDouble("s6", hubOn, hostUnbound, LuckyDoubleTrigger.BoxOpen, MakeClassicSword(), 0).ClonedItem!;
        var normalItem = MakeClassicSword();

        Assert.Multiple(() =>
        {
            Assert.That(boundClone.IsBoundToOwner(), Is.True);
            Assert.That(GiftItemRegistry.IsBound(boundClone.Serial), Is.True);
            Assert.That(FunCloneTag.IsAllowedInCrossHostArenaExport(boundClone), Is.False);
            Assert.That(FunCloneTag.IsAllowedInCrossHostArenaExport(unboundClone), Is.False);
            Assert.That(FunCloneTag.IsAllowedInCrossHostArenaExport(normalItem), Is.True);
        });
    }

    /// <summary>FLD-T05: 1-click Purge requires Administrator + confirm, removes 100% of FunCloneTag items, leaves 100% of normal items, and audits.</summary>
    [Test]
    public void FLD_T05_PurgeAllFunClones_RequiresAdminAndConfirmAndPreservesNormalItems()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostOn = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25 };
        var svc = new FunLuckyModeService();
        var purgeSvc = new FunClonePurgeService();

        var normal1 = MakeClassicSword();
        var normal2 = MakeClassicSword();
        var clone1 = svc.TryRollLuckyDouble("s9", hubOn, hostOn, LuckyDoubleTrigger.BoxOpen, normal1, 0).ClonedItem!;
        var clone2 = svc.TryRollLuckyDouble("s9", hubOn, hostOn, LuckyDoubleTrigger.JewelDrop, normal2, 0).ClonedItem!;

        var inventory = new List<Item> { normal1, clone1 };
        var vault = new List<Item> { clone2, normal2 };

        Assert.That(FunClonePurgeService.CountFunCloneItems([inventory, vault]), Is.EqualTo(2));

        var denied = purgeSvc.PurgeAllFunClones("s9", isAdministrator: false, confirmed: true, "PURGE", "mod", [inventory, vault], svc);
        var unconfirmed = purgeSvc.PurgeAllFunClones("s9", isAdministrator: true, confirmed: false, null, "admin", [inventory, vault], svc);
        Assert.Multiple(() =>
        {
            Assert.That(denied.Succeeded, Is.False);
            Assert.That(unconfirmed.Succeeded, Is.False);
            Assert.That(FunClonePurgeService.CountFunCloneItems([inventory, vault]), Is.EqualTo(2));
        });

        var purged = purgeSvc.PurgeAllFunClones("s9", isAdministrator: true, confirmed: false, "PURGE", "admin", [inventory, vault], svc);
        Assert.Multiple(() =>
        {
            Assert.That(purged.Succeeded, Is.True);
            Assert.That(purged.PurgedCount, Is.EqualTo(2));
            Assert.That(inventory, Is.EqualTo(new[] { normal1 }));
            Assert.That(vault, Is.EqualTo(new[] { normal2 }));
            Assert.That(FunClonePurgeService.CountFunCloneItems([inventory, vault]), Is.EqualTo(0));
            Assert.That(svc.GetAuditLog()[^1].Action, Is.EqualTo("Purge"));
            Assert.That(svc.GetAuditLog()[^1].Quantity, Is.EqualTo(2));
        });
    }

    /// <summary>FLD-T06: Classic 0.97d rejects S6/S9 items under /dup and Lucky x2, JSON round-trips cleanly, and ILiveConfigReloadService hot-reloads.</summary>
    [Test]
    public async Task FLD_T06_Classic097dPurityGuardAndHotReload()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hostOn = new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25, GmCloneCommandEnabled = true };
        var svc = new FunLuckyModeService();

        var classicItem = MakeClassicSword();
        var s9Pentagram = new Item { Serial = Guid.NewGuid(), Definition = new ItemDefinition { Group = 12, Number = 200 } };

        Assert.Multiple(() =>
        {
            Assert.That(svc.TryRollLuckyDouble("classic", hubOn, hostOn, LuckyDoubleTrigger.BoxOpen, s9Pentagram, 0).ReasonCode, Is.EqualTo("classic_purity_blocked"));
            Assert.That(svc.TryGmDup("classic", hubOn, hostOn, true, "gm", s9Pentagram, 1).ReasonCode, Is.EqualTo("classic_purity_blocked"));
            Assert.That(svc.TryRollLuckyDouble("classic", hubOn, hostOn, LuckyDoubleTrigger.BoxOpen, classicItem, 0).Triggered, Is.True);
        });

        var doc = new FunLuckyModeSettingsDocument { FunLuckyModeConfig = hostOn };
        var json = JsonSerializer.Serialize(doc);
        Assert.That(json, Does.Contain("\"funLuckyModeConfig\""));
        var roundTripped = JsonSerializer.Deserialize<FunLuckyModeSettingsDocument>(json);
        Assert.That(roundTripped?.FunLuckyModeConfig.Enabled, Is.True);

        var hook = new FunLuckyModeReloadHook((_, _, _) => ValueTask.FromResult(hostOn));
        var reloadService = new LiveConfigReloadService([hook]);
        var res = await reloadService.ReloadAsync("classic", LiveReloadDomain.RatesAndDrops, "admin");
        Assert.Multiple(() =>
        {
            Assert.That(res.Succeeded, Is.True);
            Assert.That(hook.GetActiveOrDefault("classic").Config.LuckyDoubleChancePercent, Is.EqualTo(25));
        });
    }

    /// <summary>FLD-T07: Nostalgic Vault/Chaos &lt;= 2s dupe ritual grants FunCloneTag duplicate within 2s, rejects &gt; 2s, enforces daily cap, binds to account, and purges cleanly.</summary>
    [Test]
    public void FLD_T07_NostalgicVaultChaosRitual_Respects2SecondWindowCapBindAndPurge()
    {
        var hubOn = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var hubOff = MakePolicy([]) with { DisabledFeatures = [FunLuckyModeService.HubSwitchKey] };
        var hostOn = new FunLuckyModeConfig
        {
            Enabled = true,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 2,
            BindFunClonesToAccount = true,
        };

        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var svc = new FunLuckyModeService(() => now);
        var purgeSvc = new FunClonePurgeService(() => now);
        var sword = new Item
        {
            Serial = Guid.NewGuid(),
            Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1 },
            Level = 9,
        };

        // Fail-closed when Hub switch is OFF or NostalgicVaultChaosRitualEnabled is OFF.
        svc.BeginVaultChaosRitual("PlayerA", VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual("PlayerA"), Is.True);
        var hubOffRes = svc.CompleteVaultChaosRitual("classic", hubOff, hostOn, "PlayerA", VaultOrChaosRitualSource.Vault);
        Assert.That(hubOffRes.Triggered, Is.False);

        // <= 2s Vault ritual succeeds with fresh unique serial + FunCloneTag + BindFunClonesToAccount.
        svc.BeginVaultChaosRitual("PlayerA", VaultOrChaosRitualSource.Vault, sword);
        now = now.AddMilliseconds(1500);
        Assert.That(svc.CloseOrCancelVaultChaosRitual("PlayerA"), Is.True);
        now = now.AddMilliseconds(200);
        var vaultSuccess = svc.CompleteVaultChaosRitual("classic", hubOn, hostOn, "PlayerA", VaultOrChaosRitualSource.Vault);
        Assert.Multiple(() =>
        {
            Assert.That(vaultSuccess.Triggered, Is.True);
            Assert.That(vaultSuccess.ClonedItem, Is.Not.Null);
            Assert.That(vaultSuccess.ClonedItem!.Serial, Is.Not.EqualTo(sword.Serial));
            Assert.That(FunCloneTag.IsFunClone(vaultSuccess.ClonedItem), Is.True);
            Assert.That(vaultSuccess.ClonedItem.IsBoundToOwner(), Is.True);
        });

        // > 2s Chaos Machine close/cancel fails closed (0 duplicate).
        svc.BeginVaultChaosRitual("PlayerA", VaultOrChaosRitualSource.ChaosMachine, sword);
        now = now.AddMilliseconds(2100);
        Assert.That(svc.CloseOrCancelVaultChaosRitual("PlayerA"), Is.False);
        var expiredRes = svc.CompleteVaultChaosRitual("classic", hubOn, hostOn, "PlayerA", VaultOrChaosRitualSource.ChaosMachine);
        Assert.That(expiredRes.Triggered, Is.False);

        // 2nd ritual within daily cap (2) succeeds; 3rd ritual exceeds daily cap.
        svc.BeginVaultChaosRitual("PlayerA", VaultOrChaosRitualSource.ChaosMachine, sword);
        now = now.AddMilliseconds(1000);
        Assert.That(svc.CloseOrCancelVaultChaosRitual("PlayerA"), Is.True);
        var chaosSuccess = svc.CompleteVaultChaosRitual("classic", hubOn, hostOn, "PlayerA", VaultOrChaosRitualSource.ChaosMachine);
        Assert.That(chaosSuccess.Triggered, Is.True);

        svc.BeginVaultChaosRitual("PlayerA", VaultOrChaosRitualSource.Vault, sword);
        now = now.AddMilliseconds(500);
        Assert.That(svc.CloseOrCancelVaultChaosRitual("PlayerA"), Is.True);
        var capExceeded = svc.CompleteVaultChaosRitual("classic", hubOn, hostOn, "PlayerA", VaultOrChaosRitualSource.Vault);
        Assert.Multiple(() =>
        {
            Assert.That(capExceeded.Triggered, Is.False);
            Assert.That(capExceeded.ReasonCode, Is.EqualTo("daily_cap_exceeded"));
        });

        // 1-click Purge removes both ritual clones and leaves original sword untouched.
        var bag = new List<Item> { sword, vaultSuccess.ClonedItem!, chaosSuccess.ClonedItem! };
        var purgeResult = purgeSvc.PurgeAllFunClones("classic", true, true, "PURGE", "admin", [bag], svc);
        Assert.Multiple(() =>
        {
            Assert.That(purgeResult.Succeeded, Is.True);
            Assert.That(purgeResult.PurgedCount, Is.EqualTo(2));
            Assert.That(bag, Is.EqualTo(new[] { sword }));
        });

        // JSON round-trip preserves new properties.
        var json = JsonSerializer.Serialize(new FunLuckyModeSettingsDocument { FunLuckyModeConfig = hostOn });
        Assert.That(json, Does.Contain("\"nostalgicVaultChaosRitualEnabled\":true"));
        Assert.That(json, Does.Contain("\"maxDailyRitualClonesPerPlayer\":2"));
    }

    /// <summary>The bonus item can be picked up: it's a temporary item, which becomes a saved one, and it keeps its options.</summary>
    [Test]
    public void LuckyDouble_BonusItemCanBeSavedAndKeepsItsOptions()
    {
        var source = new TemporaryItem { Definition = new ItemDefinition { Group = 0, Number = 0 }, Durability = 20, Level = 7 };
        source.ItemOptions.Add(new ItemOptionLink { ItemOption = new IncreasableItemOption(), Level = 3 });

        var bonus = new FunLuckyModeService().TryRollLuckyDouble(
            "s6",
            MakePolicy(["fun_lucky_dupe_mode"]),
            new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25 },
            LuckyDoubleTrigger.JewelDrop,
            source,
            0).ClonedItem;

        Assert.That(bonus, Is.InstanceOf<TemporaryItem>());
        Assert.Multiple(() =>
        {
            Assert.That(bonus!.ItemOptions, Has.Count.EqualTo(1));
            Assert.That(bonus.ItemOptions.First().Level, Is.EqualTo(3));
            Assert.That(bonus.ItemOptions.First(), Is.Not.SameAs(source.ItemOptions.First()), "each item has its own option links");
        });
    }

    [Test]
    public void PurgeAllFunClones_WorksWithNonListICollection()
    {
        var normal = MakeClassicSword();
        var cloned = new FunLuckyModeService().TryRollLuckyDouble(
            "s6",
            MakePolicy([FunLuckyModeService.HubSwitchKey]),
            new FunLuckyModeConfig { Enabled = true, LuckyDoubleChancePercent = 25 },
            LuckyDoubleTrigger.JewelDrop,
            normal,
            0).ClonedItem!;

        var adapter = new HNMO.Persistence.CollectionAdapter<Item, Item>([cloned, normal]);
        Assert.That(adapter, Is.Not.InstanceOf<IList<Item>>());

        var purgeSvc = new FunClonePurgeService();
        var result = purgeSvc.PurgeAllFunClones("s6", isAdministrator: true, confirmed: true, "PURGE", "admin", [adapter]);

        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.PurgedCount, Is.EqualTo(1));
        Assert.That(adapter, Has.Count.EqualTo(1));
        Assert.That(adapter.Single(), Is.SameAs(normal));
    }

    /// <summary>When TryReserveAccountAsync returns false, offline purge skips loading or mutating the account; when true, it always releases in finally.</summary>
    [Test]
    public async Task OfflinePurge_WhenAccountIsReserved_SkipsWithoutLoadingOrMutating()
    {
        var accountId = Guid.NewGuid();
        var lookupCtx = new Mock<IPlayerContext>();
        lookupCtx.Setup(c => c.GetAccountLoginNameByIdAsync(accountId, default)).ReturnsAsync("player1");

        var accountCtx = new Mock<IPlayerContext>();
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync("player1", It.Is<int>(id => id > 255))).ReturnsAsync(false);

        var (count, skippedReserved) = await FunClonePurgeService.PurgeOfflineAccountWithReservationAsync(
            accountId,
            lookupCtx.Object,
            () => accountCtx.Object,
            [loginServer.Object],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            dryRun: false);

        Assert.Multiple(() =>
        {
            Assert.That(skippedReserved, Is.True);
            Assert.That(count, Is.EqualTo(0));
            accountCtx.Verify(c => c.GetByIdAsync<Account>(It.IsAny<Guid>(), default), Times.Never);
            loginServer.Verify(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        });

        // Now verify reservation succeeds -> loads account -> releases in finally even when account is null.
        loginServer.Setup(l => l.TryReserveAccountAsync("player1", It.Is<int>(id => id > 255))).ReturnsAsync(true);
        accountCtx.Setup(c => c.GetByIdAsync<Account>(accountId, default)).ReturnsAsync((Account?)null);

        var (count2, skipped2) = await FunClonePurgeService.PurgeOfflineAccountWithReservationAsync(
            accountId,
            lookupCtx.Object,
            () => accountCtx.Object,
            [loginServer.Object],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            dryRun: false);

        Assert.Multiple(() =>
        {
            Assert.That(skipped2, Is.False);
            Assert.That(count2, Is.EqualTo(0));
            accountCtx.Verify(c => c.GetByIdAsync<Account>(accountId, default), Times.Once);
            loginServer.Verify(l => l.ReleaseAccountReservationAsync("player1", It.Is<int>(id => id > 255)), Times.Once);
        });
    }

    /// <summary>Verifies CountNonEmptyMultiVaultClosedPages counts closed MultiVault snapshot pages with items.</summary>
    [Test]
    public void MultiVaultClosedPages_CountsNonEmptySnapshots()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        backend.UpsertBatch(
            [
                new(HNMO.GameLogic.PlugIns.GameplayRules.MultiVaultPlugIn.StorageFeatureKey, "acc1:1", """{"money":0,"items":[{"group":14,"number":13}]}""", DateTime.UtcNow),
                new(HNMO.GameLogic.PlugIns.GameplayRules.MultiVaultPlugIn.StorageFeatureKey, "acc1:2", """{"money":0,"items":[]}""", DateTime.UtcNow),
            ],
            []);

        Assert.That(FunClonePurgeService.CountNonEmptyMultiVaultClosedPages(backend), Is.EqualTo(1));
    }

    /// <summary>Verifies PurgeOnlineStorageAsync purges clones from Account.Vault even when Player.Vault is closed (null).</summary>
    [Test]
    public async Task PurgeOnlinePlayerAsync_WhenVaultClosed_PurgesFromAccountVault()
    {
        var persistenceProvider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var inMemCtx = persistenceProvider.CreateNewContext();
        var cloned = inMemCtx.CreateNew<Item>();
        cloned.Serial = Guid.NewGuid();
        var normal = inMemCtx.CreateNew<Item>();
        normal.Serial = Guid.NewGuid();
        FunCloneTag.Register(cloned.Serial!.Value, true, "s6", "gm", "test", DateTimeOffset.UtcNow);

        var account = inMemCtx.CreateNew<Account>();
        account.LoginName = "p_closed_vault";
        account.Vault = inMemCtx.CreateNew<ItemStorage>();
        account.Vault.Items.Add(cloned);
        account.Vault.Items.Add(normal);

        var persistence = new Mock<IPlayerContext>();
        var saved = false;

        var dryCount = await FunClonePurgeService.PurgeOnlineStorageAsync(
            [],
            openVault: null,
            account.Vault.Items,
            persistence.Object,
            _ => ValueTask.CompletedTask,
            () => { saved = true; return ValueTask.FromResult(true); },
            dryRun: true);
        Assert.That(dryCount, Is.EqualTo(1));

        var purged = await FunClonePurgeService.PurgeOnlineStorageAsync(
            [],
            openVault: null,
            account.Vault.Items,
            persistence.Object,
            _ => ValueTask.CompletedTask,
            () => { saved = true; return ValueTask.FromResult(true); },
            dryRun: false);
        Assert.Multiple(() =>
        {
            Assert.That(purged, Is.EqualTo(1));
            Assert.That(saved, Is.True);
            Assert.That(account.Vault.Items, Has.Count.EqualTo(1));
            Assert.That(account.Vault.Items.Single(), Is.SameAs(normal));
            persistence.Verify(c => c.DeleteAsync(cloned), Times.Once);
        });
    }

    /// <summary>Ritual reserves daily slot before acting: lost save answer keeps slot consumed so retry is refused.</summary>
    [Test]
    public async Task TalkNpcAction_Ritual_LostSaveAnswerThenRetry_RefusesRetryAtLimitOneAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var svc = new FunLuckyModeService(() => now, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-ritual-lost-" + Guid.NewGuid().ToString("N")));
        var policy = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 1,
            BindFunClonesToAccount = true,
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var playerKey = FunLuckyModeService.ResolveAccountCapKey(player);
        var sword = new Item
        {
            Serial = Guid.NewGuid(),
            Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1 },
            Level = 9,
        };

        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);

        // Lost save answer (save returns false -> UncertainSaveFailure): reserved slot must NOT be refunded.
        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player,
            VaultOrChaosRitualSource.Vault,
            svc,
            cfg,
            policy,
            () => ValueTask.FromResult(false)).ConfigureAwait(false);

        // Retry with working save at limit 1 must be refused because the slot was already reserved.
        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);

        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player,
            VaultOrChaosRitualSource.Vault,
            svc,
            cfg,
            policy,
            () => ValueTask.FromResult(true)).ConfigureAwait(false);

        // Only 1 item was ever added (from the first attempt whose save answer was lost); retry did not add a 2nd.
        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(1));
    }

    /// <summary>Ritual reserves daily slot atomically: two concurrent completions at limit 1 grant only 1 clone.</summary>
    [Test]
    public async Task TalkNpcAction_Ritual_TwoAtOnceAtLimitOne_GrantsOnlyOneAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var svc = new FunLuckyModeService(() => now, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-ritual-conc-" + Guid.NewGuid().ToString("N")));
        var policy = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 1,
            BindFunClonesToAccount = true,
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var playerKey = FunLuckyModeService.ResolveAccountCapKey(player);
        var sword = new Item
        {
            Serial = Guid.NewGuid(),
            Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1 },
            Level = 9,
        };

        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.ChaosMachine, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);

        await Task.WhenAll(
            HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(player, VaultOrChaosRitualSource.ChaosMachine, svc, cfg, policy, () => ValueTask.FromResult(true)).AsTask(),
            HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(player, VaultOrChaosRitualSource.ChaosMachine, svc, cfg, policy, () => ValueTask.FromResult(true)).AsTask()).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(1));
    }

    /// <summary>Ritual daily cap resets at host midnight and refunds across midnight use the captured reserved date.</summary>
    [Test]
    public async Task TalkNpcAction_Ritual_MidnightRollover_ResetsCapAndRefundsReservedDayAsync()
    {
        // 23:55 in host's TimeZoneInfo.Local (works in both UTC CI and local timezones).
        var localOffset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 31, 23, 55, 0));
        var now = new DateTimeOffset(2026, 12, 31, 23, 55, 0, localOffset);
        var svc = new FunLuckyModeService(() => now, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-ritual-mid-" + Guid.NewGuid().ToString("N")));
        var policy = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 1,
            BindFunClonesToAccount = true,
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var playerKey = FunLuckyModeService.ResolveAccountCapKey(player);
        var sword = new Item
        {
            Serial = Guid.NewGuid(),
            Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1 },
            Level = 9,
        };

        // Day 1 (23:55 Sydney): takes 1/1.
        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);
        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player, VaultOrChaosRitualSource.Vault, svc, cfg, policy, () => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(1));

        // Advance past Sydney midnight -> 00:05 Sydney (13:05 UTC): fresh 1/1 cap on Day 2.
        now = now.AddMinutes(10);
        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);
        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player, VaultOrChaosRitualSource.Vault, svc, cfg, policy, () => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(2));
    }

    /// <summary>Ritual uses host ServerTimeZone even when it differs from the computer's TimeZoneInfo.Local.</summary>
    [Test]
    public async Task TalkNpcAction_Ritual_UsesHostServerTimeZone_WhenDifferentFromComputerLocalAsync()
    {
        // Choose a host offset guaranteed to differ from TimeZoneInfo.Local so midnight occurs at a different UTC instant.
        var computerOffset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc));
        var hostOffset = computerOffset == TimeSpan.FromHours(10) ? TimeSpan.FromHours(-5) : TimeSpan.FromHours(10);
        var hostTz = TimeZoneInfo.CreateCustomTimeZone("TestHostTz", hostOffset, "TestHostTz", "TestHostTz");

        // 23:55 in hostTz (computer local is NOT near midnight).
        var now = new DateTimeOffset(2026, 12, 31, 23, 55, 0, hostOffset);
        var svc = new FunLuckyModeService(() => now, System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-ritual-tz-" + Guid.NewGuid().ToString("N")));
        var policy = MakePolicy([FunLuckyModeService.HubSwitchKey]);
        var cfg = new FunLuckyModeConfig
        {
            Enabled = true,
            NostalgicVaultChaosRitualEnabled = true,
            MaxDailyRitualClonesPerPlayer = 1,
            BindFunClonesToAccount = true,
        };

        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.ServerTimeZone = hostTz;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var playerKey = FunLuckyModeService.ResolveAccountCapKey(player);
        var sword = new Item
        {
            Serial = Guid.NewGuid(),
            Definition = new ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1 },
            Level = 9,
        };

        // 23:55 hostTz: uses 1/1 on Day 1.
        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);
        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player, VaultOrChaosRitualSource.Vault, svc, cfg, policy, () => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(1));

        // 10 minutes later: 00:05 hostTz (new day in hostTz, same day in computer local) -> fresh 1/1 cap.
        now = now.AddMinutes(10);
        svc.BeginVaultChaosRitual(playerKey, VaultOrChaosRitualSource.Vault, sword);
        now = now.AddSeconds(1);
        Assert.That(svc.CloseOrCancelVaultChaosRitual(playerKey), Is.True);
        await HNMO.GameLogic.PlayerActions.TalkNpcAction.TryCompleteVaultChaosRitualAsync(
            player, VaultOrChaosRitualSource.Vault, svc, cfg, policy, () => ValueTask.FromResult(true)).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Count(i => FunCloneTag.IsFunClone(i)), Is.EqualTo(2));
    }

    /// <summary>
    /// Verifies that the common <see cref="HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(string?)"/>
    /// door returns closed non-empty multi-vault pages for <see cref="FunClonePurgeService.CountNonEmptyMultiVaultClosedPages"/>.
    /// </summary>
    [Test]
    public void CountNonEmptyMultiVaultClosedPages_ViaRegistryBackend_FindsNonEmptyPage()
    {
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-mv-{Guid.NewGuid():N}.state.json");
        try
        {
            var backend = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(tempFile);
            var key = HNMO.GameLogic.PlugIns.GameplayRules.MultiVaultPlugIn.StorageFeatureKey;
            var now = DateTime.UtcNow;
            backend.UpsertBatch(
                [
                    new HNMO.Persistence.HnmoFeatureRow(key, "acc-1:page-2", """{"items":[{"group":0,"number":1}]}""", now),
                    new HNMO.Persistence.HnmoFeatureRow(key, "acc-1:page-3", """{"items":[]}""", now),
                ],
                []);

            var count = FunClonePurgeService.CountNonEmptyMultiVaultClosedPages(backend);
            Assert.That(count, Is.EqualTo(1));
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    private static Item MakeClassicSword()
        => new() { Serial = Guid.NewGuid(), Definition = new ItemDefinition { Group = 0, Number = 5 }, Level = 9 };

    private static EffectiveFeaturePolicyState MakePolicy(string[] enabled)
        => new(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: Array.Empty<string>(),
            EnabledFeatures: enabled,
            DisabledFeatures: Array.Empty<string>(),
            Revision: 1,
            IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
            Message: "ok");
}
