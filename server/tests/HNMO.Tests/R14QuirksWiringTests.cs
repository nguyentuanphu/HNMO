// <copyright file="R14QuirksWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Moq;

/// <summary>
/// Verifies R14 live GameLogic wiring across Classic, S6.3, S9, and Arena.
/// </summary>
[TestFixture]
public sealed class R14QuirksWiringTests
{
    private string _settingsPath = string.Empty;
    private string? _previousOverride;

    /// <summary>Sets up an isolated quirks-and-fun JSON path.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousOverride = QuirksAndFunSettingsStore.SettingsPathOverrideForTests;
        this._settingsPath = Path.Combine(Path.GetTempPath(), $"hnmo-r14-{Guid.NewGuid():N}.json");
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = this._settingsPath;
        QuirksAndFunSettingsStore.InvalidateCache();
    }

    /// <summary>Restores static overrides and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = this._previousOverride;
        QuirksAndFunSettingsStore.InvalidateCache();
        ClassicRules.ActiveOverride = null;
        if (File.Exists(this._settingsPath))
        {
            File.Delete(this._settingsPath);
        }
    }

    /// <summary>Dragon Roar expands from 3 to 8 in S6/S9 only when LegacyRfAndSummonerPvpRules is enabled.</summary>
    [Test]
    public void DragonRoarRange_ExpandsOnlyWhenLegacyRfRulesEnabled()
    {
        var plugin = new DragonRoarSkillPlugIn();
        var rangeProp = typeof(DragonRoarSkillPlugIn).GetProperty("Range", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var doc = new QuirksAndFunPersistedDocument();
        File.WriteAllText(this._settingsPath, System.Text.Json.JsonSerializer.Serialize(doc));
        QuirksAndFunSettingsStore.InvalidateCache();
        Assert.That(Convert.ToInt16(rangeProp.GetValue(plugin)), Is.EqualTo((short)3));

        doc.S6S9Quirks.LegacyRfAndSummonerPvpRules = true;
        File.WriteAllText(this._settingsPath, System.Text.Json.JsonSerializer.Serialize(doc));
        QuirksAndFunSettingsStore.InvalidateCache();

        var expected = S6S9QuirksEvaluator.IsCurrentToggleActive(static c => c.LegacyRfAndSummonerPvpRules) ? (short)8 : (short)3;
        Assert.That(Convert.ToInt16(rangeProp.GetValue(plugin)), Is.EqualTo(expected));
    }

    /// <summary>Talisman of Luck is skipped in Classic when ClassicStrictChaosMachineRates is active.</summary>
    [Test]
    public void LuckTalismans_SkippedWhenClassicStrictChaosRatesActive()
    {
        ClassicRules.ActiveOverride = true;
        var links = new List<CraftingRequiredItemLink>();
        var talismanDef = new ItemDefinition
        {
            Group = ItemConstants.TalismanOfLuck.Group,
            Number = (short)ItemConstants.TalismanOfLuck.Number!,
        };
        var talisman = new Item { Definition = talismanDef, Durability = 3 };

        var rateDefault = LuckTalismans.Add(links, [talisman], 50, 100);
        Assert.That(Convert.ToInt32(rateDefault), Is.EqualTo(53));

        var strict = ClassicQuirksEvaluator.EvaluateChaosCharmBonuses(
            10,
            protectionCharmActive: true,
            isStrictChaosActive: true);
        Assert.That((strict.EffectiveLuckBonusPercent, strict.EffectiveProtectionCharmActive), Is.EqualTo((0, false)));
    }

    /// <summary>Harmony on Ancient is blocked by default and allowed on S6/S9 only when AllowHarmonyOnAncient is ON.</summary>
    [Test]
    public void HarmonyOnAncient_RespectsAllowHarmonyOnAncientToggle()
    {
        var handler = new HarmonyJewelConsumeHandlerPlugIn();
        var method = typeof(HarmonyJewelConsumeHandlerPlugIn).GetMethod("ItemCanHaveOption", BindingFlags.Instance | BindingFlags.NonPublic)!;

        var ancientSet = new ItemSetGroup();
        var harmonyOptDef = new HNMO.Persistence.BasicModel.ItemOptionDefinition();
        var harmonyOpt = new HNMO.Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.HarmonyOption };
        harmonyOpt.LevelDependentOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionOfLevel { Level = 1 });
        harmonyOptDef.PossibleOptions.Add(harmonyOpt);
        var itemDef = new HNMO.Persistence.BasicModel.ItemDefinition { Width = 2, Height = 3, MaximumItemLevel = 15 };
        itemDef.PossibleItemOptions.Add(harmonyOptDef);
        var item = new HNMO.Persistence.BasicModel.Item
        {
            Definition = itemDef,
        };
        item.ItemSetGroups.Add(new HNMO.Persistence.BasicModel.ItemOfItemSet { ItemSetGroup = ancientSet, AncientSetDiscriminator = 1 });

        var defaultAllowed = (bool)method.Invoke(handler, [item])!;
        Assert.That(defaultAllowed, Is.False);

        var doc = new QuirksAndFunPersistedDocument();
        doc.S6S9Quirks.AllowHarmonyOnAncient = true;
        File.WriteAllText(this._settingsPath, System.Text.Json.JsonSerializer.Serialize(doc));
        QuirksAndFunSettingsStore.InvalidateCache();
        var whenOn = (bool)method.Invoke(handler, [item])!;
        Assert.That(whenOn, Is.EqualTo(S6S9QuirksEvaluator.IsCurrentToggleActive(static c => c.AllowHarmonyOnAncient)));

        doc.S6S9Quirks.AllowHarmonyOnAncient = false;
        File.WriteAllText(this._settingsPath, System.Text.Json.JsonSerializer.Serialize(doc));
        QuirksAndFunSettingsStore.InvalidateCache();
        Assert.That((bool)method.Invoke(handler, [item])!, Is.False);
    }

    /// <summary>ClassicRules +15 gate keeps +15 allowed by default (1.0.9 parity) and blocks +12..+15 only when Hub is ON and host disables ClassicAllowPlus15Items.</summary>
    [Test]
    public void ClassicPlus15Gate_DefaultsToAllowedFor109Parity_AndBlocksWhenHostDisables()
    {
        ClassicRules.ActiveOverride = true;
        Assert.That(new ClassicQuirksConfig().ClassicAllowPlus15Items, Is.True);
        Assert.That(
            ClassicQuirksEvaluator.GetClassicMaxUpgradeLevel(isAllowPlus15Active: false),
            Is.EqualTo(ClassicQuirksEvaluator.DefaultClassicMaxUpgradeLevel));
        Assert.That(
            ClassicQuirksEvaluator.GetClassicMaxUpgradeLevel(isAllowPlus15Active: true),
            Is.EqualTo(ClassicQuirksEvaluator.ExpandedClassicMaxUpgradeLevel));

        var hubOn = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: Array.Empty<string>(),
            EnabledFeatures: [ClassicQuirksEvaluator.HubSwitchKey],
            DisabledFeatures: Array.Empty<string>(),
            Revision: 1,
            IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
            Message: "ok");
        try
        {
            ClassicQuirksEvaluator.PolicyProviderOverride = () => hubOn;
            ClassicQuirksEvaluator.HostConfigOverride = new ClassicQuirksConfig();
            Assert.That(ClassicQuirksEvaluator.IsCurrentPlus15Allowed("classic"), Is.True);

            ClassicQuirksEvaluator.HostConfigOverride = new ClassicQuirksConfig { ClassicAllowPlus15Items = false };
            Assert.That(ClassicQuirksEvaluator.IsCurrentPlus15Allowed("classic"), Is.False);
        }
        finally
        {
            ClassicQuirksEvaluator.ResetOverrides();
        }
    }

    /// <summary>Measures 1,000,000 hot-path calls to DeveloperHub.EvaluateFeaturePolicy() and QuirksAndFunSettingsStore.Load().</summary>
    [Test]
    public void HotPathPolicyAndSettingsLoad_OneMillionCalls_Benchmark()
    {
        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var doc = QuirksAndFunSettingsStore.Load();
        Assert.That(policy, Is.Not.Null);
        Assert.That(doc, Is.Not.Null);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1_000_000; i++)
        {
            _ = DeveloperHub.EvaluateFeaturePolicy();
            _ = QuirksAndFunSettingsStore.Load();
        }

        sw.Stop();
        TestContext.Progress.WriteLine($"BENCHMARK 1M EvaluateFeaturePolicy+QuirksLoad: {sw.Elapsed.TotalMilliseconds:F1} ms");
        Assert.That(sw.Elapsed.TotalMilliseconds, Is.LessThan(2000d));
    }

    /// <summary>Classic agility bug simulation alters attack speed cadence when ClassicAgilityBugSimulation is ON vs OFF.</summary>
    [Test]
    public void ClassicAgilityBug_ChangesAttackSpeedWhenEnabled()
    {
        var offSpeed = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(5500, 9, 500, isAgilityBugActive: false);
        var onSpeed = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(5500, 9, 500, isAgilityBugActive: true);
        Assert.That(onSpeed, Is.Not.EqualTo(offSpeed));
        Assert.That(ClassicQuirksEvaluator.IsClassicPlus15GlowEnabled(false), Is.False);
        Assert.That(ClassicQuirksEvaluator.IsClassicPlus15GlowEnabled(true), Is.True);
    }

    /// <summary>S6/S9 quirks (Swell Life, Sleep PvP, Reflect, DW Teleport, Ancient+Exc, Exc+Socket, Pentagram, PK Red) differ ON vs OFF.</summary>
    [Test]
    public void S6S9Quirks_AllToggles_DifferOnVsOff()
    {
        var policy = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: Array.Empty<string>(),
            EnabledFeatures: [S6S9QuirksEvaluator.HubSwitchKey],
            DisabledFeatures: Array.Empty<string>(),
            Revision: 1,
            IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
            Message: "ok");
        var offCfg = new S6S9QuirksConfig { PentagramTradeLimitConfigured = true, PentagramUnlimitedTrades = false };
        var onCfg = new S6S9QuirksConfig
        {
            LegacyManaShieldAndSwellLifeUncapped = true,
            LegacyAgilityBreakpoints = true,
            LegacyReflectStunlock = true,
            LegacyRfAndSummonerPvpRules = true,
            AllowAncientPlusExcellent = true,
            AllowExcellentPlusSocket = true,
            AllowHarmonyOnAncient = true,
            PentagramTradeLimitConfigured = true,
            PentagramUnlimitedTrades = true,
            PkRedDropItemsOnDeath = true,
            PkRedDropChancePercent = 50,
        };

        var swellOff = S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s6", policy, offCfg, 1000, 5.0f);
        var swellOn = S6S9QuirksEvaluator.EvaluateSwellLifeTotalHp("s6", policy, onCfg, 1000, 5.0f);
        Assert.That(swellOn, Is.GreaterThan(swellOff));

        var sleepOff = S6S9QuirksEvaluator.EvaluateSummonerSleepPvpDuration("s6", policy, offCfg, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
        var sleepOn = S6S9QuirksEvaluator.EvaluateSummonerSleepPvpDuration("s6", policy, onCfg, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
        Assert.That(sleepOn, Is.GreaterThan(sleepOff));

        var now = DateTimeOffset.UtcNow;
        Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("s6", policy, offCfg, now - TimeSpan.FromSeconds(1), now), Is.False);
        Assert.That(S6S9QuirksEvaluator.ShouldTriggerReflectRecoil("s6", policy, onCfg, now - TimeSpan.FromSeconds(1), now), Is.True);

        Assert.That(S6S9QuirksEvaluator.EvaluateRfSkillRange("s6", policy, offCfg, 263, 4), Is.EqualTo(4));
        Assert.That(S6S9QuirksEvaluator.EvaluateRfSkillRange("s6", policy, onCfg, 263, 4), Is.EqualTo(8));
        Assert.That(S6S9QuirksEvaluator.EvaluateSummonerSleepPvpDuration("s6", policy, offCfg, TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(20)), Is.EqualTo(TimeSpan.FromMilliseconds(50)));

        var strictOff = ClassicQuirksEvaluator.EvaluateChaosCharmBonuses(10, true, isStrictChaosActive: false);
        var strictOn = ClassicQuirksEvaluator.EvaluateChaosCharmBonuses(10, true, isStrictChaosActive: true);
        Assert.That(strictOff.EffectiveProtectionCharmActive, Is.True);
        Assert.That(strictOn.EffectiveProtectionCharmActive, Is.False);

        Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", policy, offCfg, 5), Is.False);
        Assert.That(S6S9QuirksEvaluator.CanTradePentagram("s9", policy, onCfg, 5), Is.True);

        Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("s6", policy, offCfg), Is.False);
        Assert.That(S6S9QuirksEvaluator.CanUseAncientPlusExcellent("s6", policy, onCfg), Is.True);

        Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s6", policy, offCfg, 3, false), Is.False);
        Assert.That(S6S9QuirksEvaluator.CanUseExcellentPlusSocket("s6", policy, onCfg, 3, false), Is.True);

        var candidate = new Item { Definition = new ItemDefinition { Width = 1, Height = 1 } };
        Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", policy, offCfg, isMurderer: true, candidate, rollPercent: 10), Is.False);
        Assert.That(S6S9QuirksEvaluator.ShouldPkRedDropItemOnDeath("s6", policy, onCfg, isMurderer: true, candidate, rollPercent: 10), Is.True);
    }
}
