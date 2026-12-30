// <copyright file="BotPresetsAndAntiKsPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="BotPresetsAndAntiKsPolicy"/> (<c>HVR-110-BOTS-PRESETS-AND-ANTIKS</c>).
/// </summary>
[TestFixture]
public sealed class BotPresetsAndAntiKsPolicyTests
{
    /// <summary>Verifies all 3 presets, day/night curve scaling, capacity bounds, and Anti-KS yield behavior.</summary>
    [Test]
    public void PresetsAndAntiKs_EnforceSafeBoundsDayNightCurveAndYieldBehavior()
    {
        var fresh = BotPresetsAndAntiKsPolicy.GetPreset(BotPopulationPresetId.FreshLaunch);
        var lively = BotPresetsAndAntiKsPolicy.GetPreset(BotPopulationPresetId.LivelyTownFarm);
        var endgame = BotPresetsAndAntiKsPolicy.GetPreset(BotPopulationPresetId.EndgamePvpBoss);

        Assert.That(fresh.Key, Is.EqualTo("fresh_launch"));
        Assert.That(lively.Key, Is.EqualTo("lively_town_farm"));
        Assert.That(endgame.Key, Is.EqualTo("endgame_pvp_boss"));
        Assert.That(fresh.Enabled, Is.False);
        Assert.That(fresh.ForbidExceedingAdvisorCeiling, Is.True);
        Assert.That(BotPresetsAndAntiKsPolicy.CanSavePolicy(lively, maxPlayers: 1000, isHostLinked: true), Is.True);
        Assert.That(BotPresetsAndAntiKsPolicy.CanSavePolicy(endgame, maxPlayers: 500, isHostLinked: true), Is.False);

        // Peak vs off-peak curve within linked capacity
        var (peakBots, peakCap) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(lively, hourUtc: 13, maxPlayers: 1000, isHostLinked: true);
        var (offPeakBots, _) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(lively, hourUtc: 3, maxPlayers: 1000, isHostLinked: true);
        Assert.That(peakCap.IsWithinCapacityRule, Is.True);
        Assert.That(peakBots, Is.EqualTo(200));
        Assert.That(offPeakBots, Is.LessThan(peakBots));

        // Unlinked host cap (<= 10) respected even on endgame preset
        var (unlinkedBots, unlinkedCap) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(endgame, hourUtc: 14, maxPlayers: 2000, isHostLinked: false);
        Assert.That(unlinkedCap.IsUnlinkedCapApplied, Is.True);
        Assert.That(unlinkedBots, Is.LessThanOrEqualTo(BotPopulationCapacityAdvisor.UnlinkedHostBotCap));

        // Anti-KS yield toggle, radius, and grace period
        Assert.That(fresh.AntiKs.ShouldYieldSpot(distanceTiles: 5, playerDwellSeconds: 3), Is.True);
        Assert.That(fresh.AntiKs.ShouldYieldSpot(distanceTiles: 5, playerDwellSeconds: 1), Is.False);
        Assert.That(fresh.AntiKs.ShouldYieldSpot(distanceTiles: 10, playerDwellSeconds: 5), Is.False);

        var disabledAntiKs = new BotAntiKsConfig(Enabled: false, YieldRadiusTiles: 10, GracePeriodSeconds: 1);
        Assert.That(disabledAntiKs.ShouldYieldSpot(distanceTiles: 2, playerDwellSeconds: 10), Is.False);
    }
}
