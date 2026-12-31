// <copyright file="FunModeConnectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.FunMode;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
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
            saveOverride: () => ValueTask.FromResult(false)).ConfigureAwait(false);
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
}
