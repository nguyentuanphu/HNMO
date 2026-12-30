// <copyright file="BotPopulationCapacityAdvisorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BotPopulationCapacityAdvisor"/> (<c>HVR-110-BOTS-CAPACITY-ADVISOR</c>).
/// </summary>
[TestFixture]
public sealed class BotPopulationCapacityAdvisorTests
{
    /// <summary>Verifies 250/1100 bot footprint estimates, capacity rule, unlinked 10-bot cap, and Arena/Crywolf warnings.</summary>
    [Test]
    public void Evaluate_CoversFootprintsCapacityRuleUnlinkedCapAndForbiddenMaps()
    {
        // 1. 250 bots linked with Arena + Crywolf forbidden -> ~0.35 core / 760 MB, 0 warnings
        var b250 = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            BotAccounts: 125,
            CharsPerAccount: 2,
            MaxPlayers: 1000,
            BotCapacityPct: 30,
            IsHostLinked: true,
            ForbiddenBotMaps: new[] { "Arena", "Crywolf" }));
        Assert.That(b250.IsWithinCapacityRule, Is.True);
        Assert.That(b250.IsUnlinkedCapApplied, Is.False);
        Assert.That(b250.EstimatedCpuCores, Is.EqualTo(0.35).Within(0.01));
        Assert.That(b250.EstimatedRamMb, Is.EqualTo(760.0).Within(1.0));
        Assert.That(b250.MissingRecommendedForbiddenMaps, Is.Empty);
        Assert.That(b250.WarningsEn, Is.Empty);

        // 2. 1,100 bots linked -> ~1.7 core / ~1.2 GB (1228.8 MB), missing Crywolf warned
        var b1100 = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            BotAccounts: 550,
            CharsPerAccount: 2,
            MaxPlayers: 2000,
            BotCapacityPct: 60,
            IsHostLinked: true,
            ForbiddenBotMaps: new[] { "Arena" }));
        Assert.That(b1100.IsWithinCapacityRule, Is.True);
        Assert.That(b1100.EstimatedCpuCores, Is.EqualTo(1.7).Within(0.01));
        Assert.That(b1100.EstimatedRamMb, Is.EqualTo(1228.8).Within(1.0));
        Assert.That(b1100.MissingRecommendedForbiddenMaps, Is.EqualTo(new[] { "Crywolf" }));
        Assert.That(b1100.WarningsVi, Has.Some.Contains("Crywolf"));

        // 3. Unlinked host requesting 50 bots -> capped at 10 + over-capacity check
        var unlinked = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            BotAccounts: 50,
            CharsPerAccount: 1,
            MaxPlayers: 100,
            BotCapacityPct: 20,
            IsHostLinked: false,
            ForbiddenBotMaps: null));
        Assert.That(unlinked.IsWithinCapacityRule, Is.False);
        Assert.That(unlinked.IsUnlinkedCapApplied, Is.True);
        Assert.That(unlinked.EffectiveAllowedBots, Is.EqualTo(10));
        Assert.That(unlinked.MissingRecommendedForbiddenMaps, Is.EqualTo(new[] { "Arena", "Crywolf" }));
    }
}
