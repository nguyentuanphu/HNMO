// <copyright file="SmartBotsV2PolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Web.Tests;

[TestFixture]
public sealed class SmartBotsV2PolicyTests
{
    [Test]
    public void SBOT_DefaultHubOff_IsFailClosed_AndReadoutExplainsLock()
    {
        var capacity = new BotCapacityAdvisorInput(BotAccounts: 10, CharsPerAccount: 1, MaxPlayers: 100, BotCapacityPct: 35, IsHostLinked: true, ForbiddenBotMaps: null);
        var options = new SmartBotsV2PolicyOptions(
            Enabled: true,
            YieldToPlayer: true,
            DynamicPopulationEnabled: true,
            MinBots: 5,
            MaxBots: 30,
            TownHuntEventCycleEnabled: true);

        var result = SmartBotsV2PolicyEvaluator.Evaluate(hubEntitlementGranted: false, options, capacity);

        Assert.That(result.EffectiveActive, Is.False);
        Assert.That(result.YieldToPlayer, Is.False);
        Assert.That(result.ComputeTargetBots(0), Is.EqualTo(0));
        Assert.That(SmartBotsV2PolicyEvaluator.FormatCapacityReadout(result, "en"), Does.Contain("default OFF"));
        Assert.That(SmartBotsV2PolicyEvaluator.FormatCapacityReadout(result, "vi"), Does.Contain("mặc định"));
    }

    [Test]
    public void SBOT_WhenEntitled_ClampsToCapacityAdvisor_AndScalesDownAsPlayersRise()
    {
        var capacity = new BotCapacityAdvisorInput(BotAccounts: 20, CharsPerAccount: 1, MaxPlayers: 100, BotCapacityPct: 25, IsHostLinked: true, ForbiddenBotMaps: null);
        var options = new SmartBotsV2PolicyOptions(
            Enabled: true,
            YieldToPlayer: true,
            DynamicPopulationEnabled: true,
            MinBots: 5,
            MaxBots: 60, // Exceeds 25% of 100 = 25
            TownHuntEventCycleEnabled: true);

        var result = SmartBotsV2PolicyEvaluator.Evaluate(hubEntitlementGranted: true, options, capacity);

        Assert.That(result.EffectiveActive, Is.True);
        Assert.That(result.EffectiveMinBots, Is.EqualTo(5));
        Assert.That(result.EffectiveMaxBots, Is.EqualTo(25));
        Assert.That(result.ComputeTargetBots(0), Is.EqualTo(25));
        Assert.That(result.ComputeTargetBots(50), Is.EqualTo(15));
        Assert.That(result.ComputeTargetBots(100), Is.EqualTo(5));

        string en = SmartBotsV2PolicyEvaluator.FormatCapacityReadout(result, "en");
        string vi = SmartBotsV2PolicyEvaluator.FormatCapacityReadout(result, "vi");
        Assert.That(en, Does.Contain("5–25 bots"));
        Assert.That(vi, Does.Contain("5–25 bot"));
        Assert.That(en, Does.Not.Contain("git" + "hub.com"));
    }
}
