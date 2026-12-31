// <copyright file="BossDamageRewardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for Row 19 (boss reward by damage done: off by default, proportional split, leavers excluded,
/// party total split equally among members in range, no extra for last hit).
/// </summary>
[TestFixture]
public sealed class BossDamageRewardTests
{
    /// <summary>BossDamageRewardEnabled defaults to false (OFF).</summary>
    [Test]
    public void BossDamageReward_DefaultsToOff()
    {
        Assert.That(new MonsterAiConfiguration().BossDamageRewardEnabled, Is.False);
        Assert.That(MonsterAiPlugIn.Off.BossDamageRewardEnabled, Is.False);
    }

    /// <summary>Proportional solo split gives zero extra for last hit and excludes leavers.</summary>
    [Test]
    public async Task ComputeBossDamageRewards_ExcludesLeavers_AndSplitsProportionallyWithoutLastHitBonusAsync()
    {
        var p1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var p2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var leaver = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var bossMap = p1.CurrentMap!;
        p2.CurrentMap = bossMap;
        leaver.CurrentMap = new GameMap(new GameMapDefinition { Number = 2, TerrainData = new byte[65538] }, TimeSpan.FromSeconds(10), 8);

        var damagers = new List<KeyValuePair<Player, long>>
        {
            new(p1, 750),
            new(p2, 250),
            new(leaver, 1000), // Left the map -> excluded; remaining 750+250 = 1000 -> 75 / 25
        };

        var payouts = MonsterAiPlugIn.ComputeBossDamageRewards(damagers, bossMap, 100);

        Assert.That(payouts, Has.Count.EqualTo(2));
        Assert.That(payouts.Single(x => x.Player == p1).Coins, Is.EqualTo(75));
        Assert.That(payouts.Single(x => x.Player == p2).Coins, Is.EqualTo(25));
        Assert.That(payouts.Any(x => x.Player == leaver), Is.False);
    }

    /// <summary>Party damage is pooled and split equally among party members in range on the boss map.</summary>
    [Test]
    public async Task ComputeBossDamageRewards_PoolsPartyDamage_AndSplitsEquallyAmongMembersInRangeAsync()
    {
        var leader = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var healer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var solo = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var bossMap = leader.CurrentMap!;
        healer.CurrentMap = bossMap;
        solo.CurrentMap = bossMap;
        leader.Position = new Point(100, 100);
        healer.Position = new Point(102, 100); // In range (<= 15 tiles)

        var party = new Party(leader.GameContext.PartyManager, 5, new NullLogger<Party>());
        await party.AddAsync(leader).ConfigureAwait(false);
        await party.AddAsync(healer).ConfigureAwait(false);

        // Party dealt 600 (leader 600, healer 0), solo dealt 400 -> 60 coins for party (30 each), 40 for solo.
        var damagers = new List<KeyValuePair<Player, long>>
        {
            new(leader, 600),
            new(solo, 400),
        };

        var payouts = MonsterAiPlugIn.ComputeBossDamageRewards(damagers, bossMap, 100);

        Assert.That(payouts, Has.Count.EqualTo(3));
        Assert.That(payouts.Single(x => x.Player == leader).Coins, Is.EqualTo(30));
        Assert.That(payouts.Single(x => x.Player == healer).Coins, Is.EqualTo(30));
        Assert.That(payouts.Single(x => x.Player == solo).Coins, Is.EqualTo(40));
    }
}
