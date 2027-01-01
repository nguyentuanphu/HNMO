// <copyright file="S6S9QuirksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Interfaces.LiveReload;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Deterministic acceptance tests for <c>S69-AE-01</c> (<c>S69-T01..T10</c>):
/// 2-layer fail-closed gating, <c>s6</c>/<c>s9</c> scoping, <c>s9</c>-only Pentagram rule,
/// Classic/Arena isolation, JSON round-trip, and <see cref="ILiveConfigReloadService"/> hot-reload.
/// </summary>
[TestFixture]
public sealed class S6S9QuirksTests
{
    /// <summary>S69-T01: LegacyManaShieldAndSwellLifeUncapped enforces finite sanity clamp and isolates Classic/Arena.</summary>
    [Test]
    public void S69_T01_LegacyManaShieldAndSwellLifeUncapped_ClampsFiniteAndIsolatesClassicArena()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hubOff = MakePolicy([]) with { DisabledFeatures = [S6S9QuirksEvaluator.HubSwitchKey] };
        var hostOn = new S6S9QuirksConfig { LegacyManaShieldAndSwellLifeUncapped = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("s6", hubOff, hostOn, 0.85f), Is.EqualTo(0.50f).Within(0.0001f));
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("s6", hubOn, hostOn, 0.85f), Is.EqualTo(0.85f).Within(0.0001f));
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("s9", hubOn, hostOn, 1.50f), Is.EqualTo(0.95f).Within(0.0001f));
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("s9", hubOn, hostOn, float.NaN), Is.EqualTo(0f));
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("classic", hubOn, hostOn, 0.85f), Is.EqualTo(0.50f).Within(0.0001f));
            Assert.That(S6S9QuirksEvaluator.EvaluateManaShieldReduction("arena", hubOn, hostOn, 0.85f), Is.EqualTo(0.50f).Within(0.0001f));

            Assert.That(S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s6", hubOff, hostOn, 1000, 4.0d), Is.EqualTo(3000));
            Assert.That(S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s6", hubOn, hostOn, 1000, 4.0d), Is.EqualTo(5000));
            Assert.That(S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s9", hubOn, hostOn, 1_000_000_000, 10.0d), Is.EqualTo(S6S9QuirksEvaluator.SwellLifeHpSanityMax));
            Assert.That(S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s9", hubOn, hostOn, 1000, double.NaN), Is.EqualTo(1000));
        });
    }

    /// <summary>S69-T02: LegacyAgilityBreakpoints applies DW/DL/Elf/MG bands with zero tick hang.</summary>
    [Test]
    public void S69_T02_LegacyAgilityBreakpoints_AppliesBoundedCadence()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { LegacyAgilityBreakpoints = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s6", hubOn, S6S9QuirksConfig.CreateDefault(), 8000, 9, 10), Is.EqualTo(10));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s6", hubOn, hostOn, 5800, 9, 10), Is.EqualTo(13));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s6", hubOn, hostOn, 5800, 9, 10, isMountedOnDinorantOrUniria: true), Is.EqualTo(10));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s9", hubOn, hostOn, 5500, 78, 10), Is.EqualTo(12));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s9", hubOn, hostOn, 5500, 78, 10, isMountedOnDinorantOrUniria: true), Is.EqualTo(10));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s6", hubOn, hostOn, 8000, 9, 10), Is.EqualTo(8));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s9", hubOn, hostOn, 7500, 78, 10), Is.EqualTo(8));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("s6", hubOn, hostOn, 7000, 24, 1), Is.GreaterThanOrEqualTo(1));
            Assert.That(S6S9QuirksEvaluator.EvaluateAgilityBreakpointCadence("classic", hubOn, hostOn, 8000, 9, 10), Is.EqualTo(10));
        });
    }

    /// <summary>S69-T03: LegacyReflectStunlock bounds recoil interval to prevent permanent soft-lock.</summary>
    [Test]
    public void S69_T03_LegacyReflectStunlock_BoundsRecoilInterval()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { LegacyReflectStunlock = true };
        var t0 = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("s6", hubOn, S6S9QuirksConfig.CreateDefault(), t0, t0.AddSeconds(1)), Is.False);
            Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("s6", hubOn, hostOn, t0, t0.AddMilliseconds(100)), Is.False);
            Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("s6", hubOn, hostOn, t0, t0.AddMilliseconds(250)), Is.True);
            Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("arena", hubOn, hostOn, t0, t0.AddSeconds(1)), Is.False);
        });
    }

    /// <summary>S69-T04: LegacyDwTeleportNoCooldown removes cooldown while preserving mana and destination checks.</summary>
    [Test]
    public void S69_T04_LegacyDwTeleportNoCooldown_PreservesManaAndSafezoneChecks()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { LegacyDwTeleportNoCooldown = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.CanBypassDwTeleportCooldown("s9", hubOn, S6S9QuirksConfig.CreateDefault(), true, true), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanBypassDwTeleportCooldown("s9", hubOn, hostOn, hasRequiredMana: false, isDestinationValid: true), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanBypassDwTeleportCooldown("s9", hubOn, hostOn, hasRequiredMana: true, isDestinationValid: false), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanBypassDwTeleportCooldown("s9", hubOn, hostOn, hasRequiredMana: true, isDestinationValid: true), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanBypassDwTeleportCooldown("classic", hubOn, hostOn, true, true), Is.False);
        });
    }

    /// <summary>S69-T05: LegacyRfAndSummonerPvpRules restores RF range and unreduced Summoner Sleep PvP duration.</summary>
    [Test]
    public void S69_T05_LegacyRfAndSummonerPvpRules_RestoresRangeAndSleepDuration()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { LegacyRfAndSummonerPvpRules = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.EvaluateRfSkillRange("s6", hubOn, S6S9QuirksConfig.CreateDefault(), 263, 4), Is.EqualTo(4));
            Assert.That(S6S9QuirksEvaluator.EvaluateRfSkillRange("s6", hubOn, hostOn, 263, 4), Is.EqualTo(8));
            Assert.That(S6S9QuirksEvaluator.EvaluateRfSkillRange("s9", hubOn, hostOn, 264, 4), Is.EqualTo(8));
            Assert.That(S6S9QuirksEvaluator.EvaluateSummonerSleepPvpDuration("s6", hubOn, hostOn, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8)), Is.EqualTo(TimeSpan.FromSeconds(8)));
            Assert.That(S6S9QuirksEvaluator.EvaluateSummonerSleepPvpDuration("arena", hubOn, hostOn, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8)), Is.EqualTo(TimeSpan.FromSeconds(3)));
        });
    }

    /// <summary>S69-T06: AllowAncientPlusExcellent allows new rolls when ON and keeps existing items loadable when OFF.</summary>
    [Test]
    public void S69_T06_AllowAncientPlusExcellent_SafeRoundTripWhenOff()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { AllowAncientPlusExcellent = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("s6", hubOn, S6S9QuirksConfig.CreateDefault(), isExistingItemLoad: false), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("s6", hubOn, S6S9QuirksConfig.CreateDefault(), isExistingItemLoad: true), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("s6", hubOn, hostOn, isExistingItemLoad: false), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("classic", hubOn, hostOn, isExistingItemLoad: false), Is.False);
        });
    }

    /// <summary>S69-T07: AllowExcellentPlusSocket enforces max 5 sockets and safe round-trip when OFF.</summary>
    [Test]
    public void S69_T07_AllowExcellentPlusSocket_EnforcesMax5Sockets()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { AllowExcellentPlusSocket = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s9", hubOn, S6S9QuirksConfig.CreateDefault(), 3, isExistingItemLoad: false), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s9", hubOn, S6S9QuirksConfig.CreateDefault(), 5, isExistingItemLoad: true), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s9", hubOn, hostOn, 5, isExistingItemLoad: false), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s9", hubOn, hostOn, 6, isExistingItemLoad: false), Is.False);
        });
    }

    /// <summary>S69-T08: AllowHarmonyOnAncient enforces valid option bounds for the item group.</summary>
    [Test]
    public void S69_T08_AllowHarmonyOnAncient_EnforcesOptionBounds()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { AllowHarmonyOnAncient = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.CanApplyHarmonyOnAncient("s6", hubOn, S6S9QuirksConfig.CreateDefault(), 1, 7), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanApplyHarmonyOnAncient("s6", hubOn, hostOn, 3, 7), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanApplyHarmonyOnAncient("s6", hubOn, hostOn, -1, 7), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanApplyHarmonyOnAncient("s6", hubOn, hostOn, 8, 7), Is.False);
        });
    }

    /// <summary>S69-T09: PentagramUnlimitedTrades is strictly s9-only, defaults to unlimited (even for unconfigured legacy false), holds without Hub, and enforces limit 5 when configured OFF.</summary>
    [Test]
    public void S69_T09_PentagramUnlimitedTrades_S9Only()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hubOff = MakePolicy([]) with { DisabledFeatures = [S6S9QuirksEvaluator.HubSwitchKey] };
        var legacyUnconfiguredFalse = new S6S9QuirksConfig { PentagramUnlimitedTrades = false, PentagramTradeLimitConfigured = false };
        var hostLimitOn = new S6S9QuirksConfig { PentagramUnlimitedTrades = false, PentagramTradeLimitConfigured = true };
        var hostUnlimited = new S6S9QuirksConfig { PentagramUnlimitedTrades = true, PentagramTradeLimitConfigured = true };

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOn, S6S9QuirksConfig.CreateDefault(), 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOn, legacyUnconfiguredFalse, 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOn, hostLimitOn, 5), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOff, hostLimitOn, 5), Is.False);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOn, hostUnlimited, 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOff, hostUnlimited, 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", hubOn, hostLimitOn, 5), Is.False, "S9 with host limit on refuses 6th trade");
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s6", hubOn, hostUnlimited, 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("classic", hubOn, hostUnlimited, 5), Is.True);
            Assert.That(S6S9QuirksEvaluator.CanTradePentagram("arena", hubOn, hostUnlimited, 5), Is.True);
        });
    }

    /// <summary>S69-T10: PkRedDropItemsOnDeath drops normal items for Murderers, excludes bound/[Fun/Clone] items, round-trips JSON, and hot-reloads.</summary>
    [Test]
    public async Task S69_T10_PkRedDropItemsOnDeath_ExcludesBoundAndFunCloneAndHotReloads()
    {
        var hubOn = MakePolicy([S6S9QuirksEvaluator.HubSwitchKey]);
        var hostOn = new S6S9QuirksConfig { PkRedDropItemsOnDeath = true, PkRedDropChancePercent = 50 };

        var normalItem = new Item { Serial = Guid.NewGuid(), Definition = new ItemDefinition { Group = 0, Number = 5 } };
        var funCloneItem = new Item { Serial = Guid.NewGuid(), Definition = new ItemDefinition { Group = 0, Number = 5 } };
        FunCloneTag.Register(funCloneItem.Serial!.Value, bindToAccount: false, "GmDup", "gm", "test", DateTimeOffset.UtcNow);
        var boundGiftItem = new Item { Serial = Guid.NewGuid(), Definition = new ItemDefinition { Group = 0, Number = 5 } };
        GiftItemRegistry.Register(new GiftItemTag(boundGiftItem.Serial!.Value, true, true, Guid.NewGuid(), "GiftBox", "admin", "gift", DateTimeOffset.UtcNow));

        Assert.Multiple(() =>
        {
            Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", hubOn, S6S9QuirksConfig.CreateDefault(), true, normalItem, 10), Is.False);
            Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", hubOn, hostOn, isMurderer: false, normalItem, 10), Is.False);
            Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", hubOn, hostOn, isMurderer: true, normalItem, 10), Is.True);
            Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", hubOn, hostOn, isMurderer: true, funCloneItem, 10), Is.False);
            Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", hubOn, hostOn, isMurderer: true, boundGiftItem, 10), Is.False);
        });

        var doc = new S6S9QuirksSettingsDocument { S6S9QuirksConfig = hostOn };
        var json = JsonSerializer.Serialize(doc);
        Assert.That(json, Does.Contain("\"s6s9QuirksConfig\""));
        var roundTripped = JsonSerializer.Deserialize<S6S9QuirksSettingsDocument>(json);
        Assert.That(roundTripped?.S6S9QuirksConfig.PkRedDropItemsOnDeath, Is.True);

        var hook = new S6S9QuirksReloadHook((_, _, _) => ValueTask.FromResult(new S6S9QuirksConfig { PentagramUnlimitedTrades = true, PkRedDropItemsOnDeath = true }));
        var reloadService = new LiveConfigReloadService([hook]);
        var s6Result = await reloadService.ReloadAsync("s6", LiveReloadDomain.PvpAndSecurity, "admin");
        var s9Result = await reloadService.ReloadAsync("s9", LiveReloadDomain.PvpAndSecurity, "admin");
        Assert.Multiple(() =>
        {
            Assert.That(s6Result.Succeeded, Is.True);
            Assert.That(s9Result.Succeeded, Is.True);
            Assert.That(hook.GetActiveOrDefault("s6").Config.PentagramUnlimitedTrades, Is.False);
            Assert.That(hook.GetActiveOrDefault("s9").Config.PentagramUnlimitedTrades, Is.True);
        });
    }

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
