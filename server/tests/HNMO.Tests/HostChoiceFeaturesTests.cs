// <copyright file="HostChoiceFeaturesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Classic;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// The everyday settings (quirks, fun mode, item trail) work without a word from the hub, and stay closed on a host the hub blocked.
/// </summary>
[TestFixture]
public sealed class HostChoiceFeaturesTests
{
    private static readonly string[] Keys = [.. HostChoiceFeatures.Ids];

    /// <summary>An ordinary host without a connection, a policy which names nothing, or an old one: the host decides.</summary>
    [TestCase(FeaturePolicyStatus.Missing)]
    [TestCase(FeaturePolicyStatus.Valid)]
    [TestCase(FeaturePolicyStatus.Expired)]
    [TestCase(FeaturePolicyStatus.ClockRollback)]
    public void OrdinaryHostDecidesItself(FeaturePolicyStatus status)
    {
        var policy = Policy(status);
        AssertAll(policy, true);
        Assert.That(ClassicQuirksEvaluator.IsToggleActive("classic", policy, new ClassicQuirksConfig { ClassicLegacyManaShield = true }, static c => c.ClassicLegacyManaShield), Is.True);
        Assert.That(ClassicQuirksEvaluator.IsToggleActive("classic", policy, new ClassicQuirksConfig(), static c => c.ClassicLegacyManaShield), Is.False, "off by default");
        Assert.That(S6S9QuirksEvaluator.IsToggleActive("s6", policy, new S6S9QuirksConfig { AllowAncientPlusExcellent = true }, static c => c.AllowAncientPlusExcellent), Is.True);
        Assert.That(FunLuckyModeService.IsEnabled("s9", policy, new FunLuckyModeConfig { Enabled = true }), Is.True);
        Assert.That(FunLuckyModeService.IsEnabled("s9", policy, new FunLuckyModeConfig()), Is.False, "off by default");
    }

    /// <summary>A block stays, whether the policy is current, expired or was removed from the saved state.</summary>
    [Test]
    public void BlockedHostStaysClosed(
        [Values(FeaturePolicyStatus.Valid, FeaturePolicyStatus.Expired, FeaturePolicyStatus.Missing, FeaturePolicyStatus.ClockRollback)] FeaturePolicyStatus status,
        [Values("global", "host", "everything", "licence")] string how)
    {
        var policy = Policy(status) with
        {
            GlobalDisable = how == "global" ? Keys : how == "everything" ? ["*"] : [],
            DisabledFeatures = how == "host" ? [.. Keys.Select(k => k.ToUpperInvariant())] : [],
            EnabledFeatures = Keys,
            IsLicenceWithdrawn = how == "licence",
        };
        AssertAll(policy, false);
        Assert.That(ClassicQuirksEvaluator.IsToggleActive("classic", policy, new ClassicQuirksConfig { ClassicLegacyManaShield = true }, static c => c.ClassicLegacyManaShield), Is.False);
        Assert.That(S6S9QuirksEvaluator.IsToggleActive("s6", policy, new S6S9QuirksConfig { AllowAncientPlusExcellent = true }, static c => c.AllowAncientPlusExcellent), Is.False);
        Assert.That(FunLuckyModeService.IsEnabled("s9", policy, new FunLuckyModeConfig { Enabled = true }), Is.False);
    }

    /// <summary>A changed or foreign document closes the settings.</summary>
    [TestCase(FeaturePolicyStatus.Malformed)]
    [TestCase(FeaturePolicyStatus.InvalidSignature)]
    [TestCase(FeaturePolicyStatus.EnvelopeMismatch)]
    [TestCase(FeaturePolicyStatus.MachineMismatch)]
    [TestCase(FeaturePolicyStatus.StaleRevision)]
    public void ChangedDocumentCloses(FeaturePolicyStatus status) => AssertAll(Policy(status), false);

    /// <summary>One closed setting doesn't close the others.</summary>
    [Test]
    public void OnlyTheNamedSettingCloses()
    {
        var policy = Policy(FeaturePolicyStatus.Valid) with { DisabledFeatures = ["fun_lucky_dupe_mode"] };
        Assert.That(Keys.Where(k => HostChoiceFeatures.IsOpen(k, policy)), Is.EquivalentTo(Keys.Where(k => k != "fun_lucky_dupe_mode")));
    }

    /// <summary>Switches which need the hub's word don't open through this rule.</summary>
    /// <param name="key">The key.</param>
    [TestCase("inspect_equipment")]
    [TestCase("events_table_reminders")]
    [TestCase("dev-qa:bot-studio")]
    [TestCase("map-studio:enabled")]
    [TestCase("*")]
    [TestCase(null)]
    public void OtherSwitchesStayWithTheHub(string? key)
    {
        Assert.That(HostChoiceFeatures.IsOpen(key, Policy(FeaturePolicyStatus.Missing)), Is.False);
        Assert.That(HostChoiceFeatures.IsOpen(key, null), Is.False);
        Assert.That(new HubFeatureGate(() => Policy(FeaturePolicyStatus.Missing), subscribeToDeveloperHub: false).IsFeatureAllowed(key), Is.False);
    }

    private static void AssertAll(EffectiveFeaturePolicyState policy, bool isOpen)
    {
        var gate = new HubFeatureGate(() => policy, subscribeToDeveloperHub: false);
        Assert.Multiple(() =>
        {
            foreach (var key in Keys)
            {
                Assert.That(HostChoiceFeatures.IsOpen(key, policy), Is.EqualTo(isOpen), key);
                Assert.That(gate.IsFeatureAllowed(key), Is.EqualTo(isOpen), key + " (gate)");
            }

            Assert.That(ClassicQuirksEvaluator.IsHubSwitchEnabled(policy), Is.EqualTo(isOpen));
            Assert.That(S6S9QuirksEvaluator.IsHubSwitchEnabled(policy), Is.EqualTo(isOpen));
            Assert.That(FunLuckyModeService.IsHubSwitchEnabled(policy), Is.EqualTo(isOpen));
        });
    }

    private static EffectiveFeaturePolicyState Policy(FeaturePolicyStatus status) => new(
        status,
        IsVerified: status == FeaturePolicyStatus.Valid,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 1,
        IssuedAt: null,
        ExpiresAt: status == FeaturePolicyStatus.Expired ? DateTimeOffset.UtcNow.AddDays(-1) : null,
        Message: string.Empty);
}
