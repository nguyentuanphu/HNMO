// <copyright file="ClassicQuirksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces.LiveReload;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Deterministic acceptance tests for <c>C97-AE-01</c> (<c>C97-T01..T06</c>):
/// 2-layer fail-closed gating, all 6 Classic 0.97d toggles, season isolation,
/// JSON round-trip, and <see cref="ILiveConfigReloadService"/> hot-reload.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicQuirksTests
{
    private bool? _priorClassicOverride;

    /// <summary>Captures prior static overrides before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._priorClassicOverride = ClassicRules.ActiveOverride;
        ClassicQuirksEvaluator.ResetOverrides();
    }

    /// <summary>Restores prior static overrides after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = this._priorClassicOverride;
        ClassicQuirksEvaluator.ResetOverrides();
    }

    /// <summary>C97-T01: ClassicLegacyManaShield preserves 50% cap by default, removes cap safely (&lt; 100%) when both ON, and leaves s6/s9/arena unaffected.</summary>
    [Test]
    public void C97_T01_ClassicLegacyManaShield_EnforcesTwoLayerGateAndSafeClamp()
    {
        ClassicRules.ActiveOverride = true;
        var offConfig = ClassicQuirksConfig.CreateDefault();
        Assert.That(offConfig.ClassicLegacyManaShield, Is.False);

        var hubOn = MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);
        var hubOff = MakePolicy(enabled: []) with { DisabledFeatures = [ClassicQuirksEvaluator.HubSwitchKey] };
        var hostOn = new ClassicQuirksConfig { ClassicLegacyManaShield = true };

        // Default OFF or Hub OFF preserves 50% cap.
        Assert.Multiple(() =>
        {
            Assert.That(ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, offConfig, static c => c.ClassicLegacyManaShield), Is.False);
            Assert.That(ClassicQuirksEvaluator.IsToggleActive("classic", hubOff, hostOn, static c => c.ClassicLegacyManaShield), Is.False);
            Assert.That(ClassicQuirksEvaluator.EvaluateManaShieldReduction(0.85f, isLegacyManaShieldActive: false), Is.EqualTo(0.50f).Within(0.0001f));
        });

        // Both ON removes 50% cap with safe < 100% clamp (0.95f) and guards NaN/negative.
        var active = ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, hostOn, static c => c.ClassicLegacyManaShield);
        Assert.Multiple(() =>
        {
            Assert.That(active, Is.True);
            Assert.That(ClassicQuirksEvaluator.EvaluateManaShieldReduction(0.80f, active), Is.EqualTo(0.80f).Within(0.0001f));
            Assert.That(ClassicQuirksEvaluator.EvaluateManaShieldReduction(1.50f, active), Is.EqualTo(0.95f).Within(0.0001f));
            Assert.That(ClassicQuirksEvaluator.EvaluateManaShieldReduction(float.NaN, active), Is.EqualTo(0f));
            Assert.That(ClassicQuirksEvaluator.EvaluateManaShieldReduction(-0.5f, active), Is.EqualTo(0f));
            Assert.That(ClassicQuirksEvaluator.ApplyManaShieldDamage(1000, 1.50f, active), Is.EqualTo(50));
        });

        // s6, s9, arena are unaffected.
        Assert.Multiple(() =>
        {
            Assert.That(ClassicQuirksEvaluator.IsToggleActive("s6", hubOn, hostOn, static c => c.ClassicLegacyManaShield), Is.False);
            Assert.That(ClassicQuirksEvaluator.IsToggleActive("s9", hubOn, hostOn, static c => c.ClassicLegacyManaShield), Is.False);
            Assert.That(ClassicQuirksEvaluator.IsToggleActive("arena", hubOn, hostOn, static c => c.ClassicLegacyManaShield), Is.False);
        });
    }

    /// <summary>C97-T02: ClassicAgilityBugSimulation uses standard speed by default and activates bounded breakpoint bands when both ON.</summary>
    [Test]
    public void C97_T02_ClassicAgilityBugSimulation_AppliesBoundedBreakpointsWithoutLoopOrCrash()
    {
        ClassicRules.ActiveOverride = true;
        var hubOn = MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);
        var hostOn = new ClassicQuirksConfig { ClassicAgilityBugSimulation = true };

        var active = ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, hostOn, static c => c.ClassicAgilityBugSimulation);
        Assert.That(active, Is.True);

        // Default OFF returns standard cadence.
        Assert.Multiple(() =>
        {
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(5800, 9, 10, isAgilityBugActive: false), Is.EqualTo(10));
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(5800, 9, 10, active), Is.EqualTo(13)); // Evil Spirit stall band
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(5800, 9, 10, active, isMountedOnDinorantOrUniria: true), Is.EqualTo(10)); // Dinorant/Uniria bypasses stall
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(4200, 41, 10, active), Is.EqualTo(12)); // Twisting Slash stall band
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(4200, 41, 10, active, isMountedOnDinorantOrUniria: true), Is.EqualTo(10)); // Dinorant/Uniria bypasses stall
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(3500, 41, 10, active), Is.EqualTo(9)); // Twisting Slash fast band
            Assert.That(ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(4000, 0, 1, active), Is.GreaterThanOrEqualTo(ClassicQuirksEvaluator.MinSafeCadenceTicks));
        });
    }

    /// <summary>C97-T03: ClassicAllowPlus15Items caps Classic upgrades at +11 by default, allows +15 and glow when both ON, and preserves existing items when OFF.</summary>
    [Test]
    public void C97_T03_ClassicAllowPlus15Items_RaisesCeilingTo15AndLeavesExistingIntactWhenOff()
    {
        ClassicRules.ActiveOverride = true;
        var hubOn = MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);
        var hostOn = new ClassicQuirksConfig { ClassicAllowPlus15Items = true };
        var active = ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, hostOn, static c => c.ClassicAllowPlus15Items);

        Assert.Multiple(() =>
        {
            Assert.That(ClassicQuirksEvaluator.GetClassicMaxUpgradeLevel(isAllowPlus15Active: false), Is.EqualTo(11));
            Assert.That(ClassicQuirksEvaluator.CanUpgradeClassicItemToLevel(12, isAllowPlus15Active: false), Is.False);
            Assert.That(ClassicQuirksEvaluator.IsClassicPlus15GlowEnabled(isAllowPlus15Active: false), Is.False);

            Assert.That(active, Is.True);
            Assert.That(ClassicQuirksEvaluator.GetClassicMaxUpgradeLevel(active), Is.EqualTo(15));
            Assert.That(ClassicQuirksEvaluator.CanUpgradeClassicItemToLevel(15, active), Is.True);
            Assert.That(ClassicQuirksEvaluator.CanUpgradeClassicItemToLevel(16, active), Is.False);
            Assert.That(ClassicQuirksEvaluator.IsClassicPlus15GlowEnabled(active), Is.True);
        });
    }

    /// <summary>C97-T04: ClassicAllowMuHelperAutoPlay keeps Classic AutoPlay locked OFF by default, permits when both ON, and re-locks fail-closed when Hub flips OFF.</summary>
    [Test]
    public void C97_T04_ClassicAllowMuHelperAutoPlay_RelocksImmediatelyWhenHubFlipsOff()
    {
        ClassicRules.ActiveOverride = true;
        var hubOn = MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);
        var hubOff = MakePolicy(enabled: []) with { DisabledFeatures = [ClassicQuirksEvaluator.HubSwitchKey] };
        var hostOn = new ClassicQuirksConfig { ClassicAllowMuHelperAutoPlay = true };

        Assert.Multiple(() =>
        {
            Assert.That(ClassicQuirksEvaluator.IsClassicMuHelperAllowed(
                ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, ClassicQuirksConfig.CreateDefault(), static c => c.ClassicAllowMuHelperAutoPlay)), Is.False);

            Assert.That(ClassicQuirksEvaluator.IsClassicMuHelperAllowed(
                ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, hostOn, static c => c.ClassicAllowMuHelperAutoPlay)), Is.True);

            // Flipping Hub switch OFF immediately re-locks fail-closed.
            Assert.That(ClassicQuirksEvaluator.IsClassicMuHelperAllowed(
                ClassicQuirksEvaluator.IsToggleActive("classic", hubOff, hostOn, static c => c.ClassicAllowMuHelperAutoPlay)), Is.False);
        });
    }

    /// <summary>C97-T05: ClassicAllowPost097dSkillsAndCombo unlocks Decay, Ice Storm, Nova, and DK Combo while keeping post-0.97d classes, ML, and maps &gt; 16 blocked.</summary>
    [Test]
    public void C97_T05_ClassicAllowPost097dSkillsAndCombo_UnlocksSkillsAndComboWithoutBreakingPurity()
    {
        ClassicRules.ActiveOverride = true;

        // Default OFF blocks Decay (38), Ice Storm (39), Nova (40), and DK Combo.
        Assert.Multiple(() =>
        {
            Assert.That(ClassicRules.IsSkillAllowed(38), Is.False);
            Assert.That(ClassicRules.IsSkillAllowed(39), Is.False);
            Assert.That(ClassicRules.IsSkillAllowed(40), Is.False);
            Assert.That(ClassicRules.IsSkillComboAllowed, Is.False);
        });

        // Hub ON + Host ON enables them.
        ClassicQuirksEvaluator.PolicyProviderOverride = () => MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);
        ClassicQuirksEvaluator.HostConfigOverride = new ClassicQuirksConfig { ClassicAllowPost097dSkillsAndCombo = true };

        Assert.Multiple(() =>
        {
            Assert.That(ClassicRules.IsSkillAllowed(38), Is.True); // Decay
            Assert.That(ClassicRules.IsSkillAllowed(39), Is.True); // Ice Storm
            Assert.That(ClassicRules.IsSkillAllowed(40), Is.True); // Nova
            Assert.That(ClassicRules.IsSkillComboAllowed, Is.True);

            // Post-0.97d classes (Dark Lord 16, Summoner 20, RF 24), Master Level, and maps > 16 remain blocked.
            Assert.That(ClassicRules.IsClassAllowed(16), Is.False);
            Assert.That(ClassicRules.IsClassAllowed(20), Is.False);
            Assert.That(ClassicRules.IsClassAllowed(24), Is.False);
            Assert.That(ClassicRules.MaximumMasterLevel, Is.EqualTo(0));
            Assert.That(ClassicRules.IsMapAllowed(30), Is.False);
        });
    }

    /// <summary>C97-T06: ClassicStrictChaosMachineRates disables Luck Charm and Protection Charm bonuses, round-trips JSON, and hot-reloads via ILiveConfigReloadService.</summary>
    [Test]
    public async Task C97_T06_ClassicStrictChaosMachineRates_DisablesCharmsAndHotReloadsCleanly()
    {
        ClassicRules.ActiveOverride = true;
        var hubOn = MakePolicy(enabled: [ClassicQuirksEvaluator.HubSwitchKey]);

        // Default OFF preserves charm bonuses.
        var defaultCharms = ClassicQuirksEvaluator.EvaluateChaosCharmBonuses(25, true, isStrictChaosActive: false);
        Assert.That(defaultCharms, Is.EqualTo((25, true)));

        // Both ON disables Luck Charm and Protection Charm bonuses.
        var hostOn = new ClassicQuirksConfig { ClassicStrictChaosMachineRates = true };
        var active = ClassicQuirksEvaluator.IsToggleActive("classic", hubOn, hostOn, static c => c.ClassicStrictChaosMachineRates);
        Assert.That(ClassicQuirksEvaluator.EvaluateChaosCharmBonuses(25, true, active), Is.EqualTo((0, false)));

        // JSON round-trip preserves exact property names.
        var doc = new ClassicQuirksSettingsDocument { ClassicQuirksConfig = hostOn };
        var json = JsonSerializer.Serialize(doc);
        Assert.That(json, Does.Contain("\"classicQuirksConfig\""));
        Assert.That(json, Does.Contain("\"classicStrictChaosMachineRates\":true"));
        var roundTripped = JsonSerializer.Deserialize<ClassicQuirksSettingsDocument>(json);
        Assert.That(roundTripped?.ClassicQuirksConfig.ClassicStrictChaosMachineRates, Is.True);

        // ILiveConfigReloadService hot-reload swaps snapshot atomically.
        var hook = new ClassicQuirksReloadHook((_, _, _) => ValueTask.FromResult(hostOn));
        var reloadService = new LiveConfigReloadService([hook]);
        var reloadResult = await reloadService.ReloadAsync("classic", LiveReloadDomain.PvpAndSecurity, "admin");
        Assert.Multiple(() =>
        {
            Assert.That(reloadResult.Succeeded, Is.True);
            Assert.That(hook.GetActiveOrDefault("classic").Config.ClassicStrictChaosMachineRates, Is.True);
        });
    }

    private static EffectiveFeaturePolicyState MakePolicy(string[] enabled, FeaturePolicyStatus status = FeaturePolicyStatus.Valid, bool isVerified = true)
        => new(
            status,
            isVerified,
            EnforceFeatureGates: true,
            GlobalDisable: Array.Empty<string>(),
            EnabledFeatures: enabled,
            DisabledFeatures: Array.Empty<string>(),
            Revision: 1,
            IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
            Message: "ok");
}
