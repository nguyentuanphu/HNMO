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
            HostBotLimit: null,
            ForbiddenMapNumbers: [6, 34]));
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
            HostBotLimit: null,
            ForbiddenMapNumbers: [6]));
        Assert.That(b1100.IsWithinCapacityRule, Is.True);
        Assert.That(b1100.EstimatedCpuCores, Is.EqualTo(1.7).Within(0.01));
        Assert.That(b1100.EstimatedRamMb, Is.EqualTo(1228.8).Within(1.0));
        Assert.That(b1100.MissingRecommendedForbiddenMaps, Is.EqualTo(new[] { "Crywolf Fortress" }));
        Assert.That(b1100.WarningsVi, Has.Some.Contains("Crywolf"));

        // 3. Unlinked host requesting 50 bots -> capped at 10 + over-capacity check
        var unlinked = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(
            BotAccounts: 50,
            CharsPerAccount: 1,
            MaxPlayers: 100,
            BotCapacityPct: 20,
            HostBotLimit: 10,
            ForbiddenMapNumbers: null));
        Assert.That(unlinked.IsWithinCapacityRule, Is.False);
        Assert.That(unlinked.IsUnlinkedCapApplied, Is.True);
        Assert.That(unlinked.EffectiveAllowedBots, Is.EqualTo(10));
        Assert.That(unlinked.MissingRecommendedForbiddenMaps, Is.EqualTo(new[] { "Arena", "Crywolf Fortress" }));
    }

    /// <summary>What the computer carries is calculated from its cores and memory, and more bots than that give a warning.</summary>
    /// <param name="cores">The CPU cores.</param>
    /// <param name="ramMb">The memory.</param>
    /// <param name="expected">The bots which half of it carries.</param>
    /// <param name="isTooMuch">Whether 300 bots are too many.</param>
    [TestCase(1, 64000, 344, false)]
    [TestCase(64, 1520, 250, true)]
    [TestCase(64, 760, 125, true)]
    [TestCase(64, 2457.6, 1100, false)]
    public void ComputerIsComparedWithTheBots(int cores, double ramMb, int expected, bool isTooMuch)
    {
        var result = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(300, 1, 1000, 60, null, [6, 34], null, cores, ramMb));
        Assert.That(result.ComputerCanCarry, Is.EqualTo(expected).Within(1));
        Assert.That(result.WarningsEn.Any(w => w.Contains("than this computer can carry")), Is.EqualTo(isTooMuch));
        Assert.That(result.WarningsVi, Has.Count.EqualTo(result.WarningsEn.Count));
    }

    /// <summary>The bots above the limit stay offline, so they are not counted and need no CPU and memory.</summary>
    [Test]
    public void BotsAboveTheLimitAreNotCounted()
    {
        var result = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(1000, 5, 1000, 25, null, [6, 34]));
        Assert.That(result.RequestedBots, Is.EqualTo(5000));
        Assert.That(result.EffectiveAllowedBots, Is.EqualTo(250));
        Assert.That(result.EstimatedRamMb, Is.EqualTo(760).Within(1));
        Assert.That(result.GuidanceEn, Does.StartWith("Bots: 250/250 "));
    }

    /// <summary>The limit is the one of the host, and only whole accounts come online.</summary>
    /// <param name="limit">The limit of the host.</param>
    /// <param name="expected">The bots which come online.</param>
    [TestCase(25, 24)]
    [TestCase(10, 8)]
    [TestCase(0, 0)]
    public void TheLimitOfTheHostCounts(int limit, int expected)
    {
        var result = BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(50, 4, 1000, 60, limit, [6, 34]));
        Assert.That(result.EffectiveAllowedBots, Is.EqualTo(expected));
        Assert.That(result.IsUnlinkedCapApplied, Is.True);
        Assert.That(result.WarningsEn.Single(), Does.Contain($"up to {limit} bots"));
    }

    /// <summary>The maps are found by number, and a map which the server doesn't have (Classic has no Crywolf) is not missed.</summary>
    [Test]
    public void MapsAreFoundByNumber()
    {
        IReadOnlyList<string> Missing(short[] forbidden, short[]? server)
            => BotPopulationCapacityAdvisor.Evaluate(new BotCapacityAdvisorInput(1, 1, 1000, 60, null, forbidden, server)).MissingRecommendedForbiddenMaps;

        Assert.That(Missing([6, 34], [0, 6, 34]), Is.Empty);
        Assert.That(Missing([6], [0, 6, 34]), Is.EqualTo(new[] { "Crywolf Fortress" }));
        Assert.That(Missing([6], [0, 6]), Is.Empty);
    }
}
