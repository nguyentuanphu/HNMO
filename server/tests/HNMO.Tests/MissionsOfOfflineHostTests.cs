// <copyright file="MissionsOfOfflineHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Integrity;

/// <summary>Tests for the daily check-in and the coin quests of a host without a linked account.</summary>
[TestFixture]
[NonParallelizable]
public class MissionsOfOfflineHostTests
{
    /// <summary>Nothing is held back for the other tests.</summary>
    [TearDown]
    public void TearDown() => HostFeatureSource.Use(null);

    /// <summary>
    /// Without a linked account no coins are earned by playing and the calendar is closed; quests with zen or items go on,
    /// and the saved settings aren't changed. Once the host links an account, the same plug-in gives everything again.
    /// </summary>
    [Test]
    public void OfflineHostKeepsQuestsWithoutCoins()
    {
        var saved = new MissionsConfiguration { FileName = string.Empty };
        var mixed = new MissionDefinition { Id = "mixed", TitleEn = "Mixed", Reward = new() { Zen = 1000, Coins = 5 } };
        var onlyCoins = new MissionDefinition { Id = "coins", TitleEn = "Coins", Reward = new() { Coins = 5 } };
        saved.Missions = [mixed, onlyCoins];
        saved.StreakBonus = new() { Zen = 1000, Coins = 50 };
        var before = JsonSerializer.Serialize(saved);
        var plugIn = new MissionsPlugIn { Configuration = saved };
        Assert.That(plugIn.GetEngine().Configuration, Is.SameAs(saved), "without rules nothing changes");

        var isLinked = false;
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked, null, now));
        var engine = plugIn.GetEngine();
        var held = engine.Configuration;

        Assert.That(held.Enabled(MissionPeriod.Daily).Select(m => m.Id), Is.EqualTo(new[] { "mixed" }));
        Assert.That(held.Missions.Sum(m => m.Reward.Coins) + held.StreakBonus.Coins, Is.Zero);
        Assert.That(held.Missions.First().Reward.Zen, Is.EqualTo(1000));
        Assert.That(new[] { held.OnlineTime.Enabled, held.Milestones.Enabled, held.Invite.Enabled, held.LoginCalendar.Enabled }, Is.All.False);
        Assert.That(engine.ClaimCalendar("ann", DateTime.UtcNow, out var grant), Is.Not.EqualTo(MissionClaimResult.Ok));
        Assert.That(grant, Is.Null);
        Assert.That(plugIn.GetEngine(), Is.SameAs(engine), "the engine isn't built again for every kill");
        Assert.That(JsonSerializer.Serialize(saved), Is.EqualTo(before), "the settings of the host stay");

        isLinked = true;
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked, null, now));
        Assert.That(plugIn.GetEngine().Configuration, Is.SameAs(saved));
        Assert.That(plugIn.GetEngine().ClaimCalendar("ann", DateTime.UtcNow, out _), Is.EqualTo(MissionClaimResult.Ok));
    }

    /// <summary>The hub can switch each of the two functions on its own.</summary>
    [Test]
    public void EachFunctionHasItsOwnSwitch()
    {
        var saved = new MissionsConfiguration();
        Assert.That(saved.For(true, false).LoginCalendar.Enabled, Is.True);
        Assert.That(saved.For(true, false).OnlineTime.Enabled, Is.False);
        Assert.That(saved.For(false, true).LoginCalendar.Enabled, Is.False);
        Assert.That(saved.For(false, true).OnlineTime.Enabled, Is.True);
    }
}
