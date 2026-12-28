// <copyright file="BotHourReportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.Pathfinding;

/// <summary>
/// Tests for <see cref="BotHourReport"/>.
/// </summary>
[TestFixture]
public class BotHourReportTests
{
    private readonly ManualClock _clock = new();

    /// <summary>
    /// The line comes once an hour with the numbers of that hour, for each map.
    /// </summary>
    [Test]
    public void OneLineForEachHour()
    {
        var report = new BotHourReport(this._clock);
        var noria = new GameMapDefinition { Name = new("Noria") };
        var devias = new GameMapDefinition { Name = new("Devias") };
        report.AddDeath(noria);
        report.AddDeath(devias);
        report.AddDeath(devias);
        report.AddStuck(noria);
        this._clock.Now += BotHourReport.Interval - TimeSpan.FromSeconds(1);
        Assert.That(report.TakeIfDue(5), Is.Null);

        this._clock.Now += TimeSpan.FromSeconds(1);
        Assert.That(report.TakeIfDue(5), Is.EqualTo("5 online, 3 (Devias 2, Noria 1) killed by monsters, 1 (Noria 1) times stuck"));
        Assert.That(report.TakeIfDue(5), Is.Null);

        this._clock.Now += BotHourReport.Interval;
        Assert.That(report.TakeIfDue(4), Is.EqualTo("4 online, 0 killed by monsters, 0 times stuck"));
    }

    /// <summary>
    /// A server without bots writes nothing, and the hour begins when the first bot comes.
    /// </summary>
    [Test]
    public void NothingWithoutBots()
    {
        var report = new BotHourReport(this._clock);
        this._clock.Now += BotHourReport.Interval * 3;
        Assert.That(report.TakeIfDue(0), Is.Null);
        Assert.That(report.TakeIfDue(1), Is.Null);
    }

    /// <summary>
    /// A healthy party follower holding formation next to its leader is not counted as stuck,
    /// whereas a bot that genuinely fails to move or attack past the stuck timeout is still reported.
    /// </summary>
    /// <param name="realm">The realm key representing each of the four realms.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task FollowerInFormationDoesNotCountAsStuck_AndTrulyStuckDoes_AcrossAllRealmsAsync(string realm)
    {
        var (bot, leader, map) = await BotTeamPlayTests.CreatePartyAsync(teamPlay: true).ConfigureAwait(false);
        var mapName = realm switch
        {
            "s6" => "Noria",
            "s9" => "Devias",
            "arena" => "Arena",
            _ => "Lorencia",
        };
        map.Definition.Name = new(mapName);

        var clock = new ManualClock();
        var report = BotHourReport.CreateForTest(bot.GameContext, clock);
        var navigator = new BotNavigator(bot, clock);
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);

        // Part 1: healthy follower within PartyRegroupDistance holding position while >12s pass without attacking.
        bot.LastAttackUtc = DateTime.UtcNow - TimeSpan.FromSeconds(15);
        clock.Now += TimeSpan.FromSeconds(15);
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);

        clock.Now += BotHourReport.Interval;
        Assert.That(report.TakeIfDue(1), Is.EqualTo("1 online, 0 killed by monsters, 0 times stuck"));

        // Part 2: truly stuck bot (monsters nearby, no movement or attack for > StuckWithMonstersTimeout) still counts.
        leader.SetCurrentMapSilently(null);
        await BotTeamPlayTests.AddMonsterAsync(bot.GameContext, map, new Point(101, 100)).ConfigureAwait(false);
        bot.LastAttackUtc = DateTime.UtcNow - TimeSpan.FromSeconds(40);
        clock.Now += TimeSpan.FromSeconds(35);
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);

        clock.Now += BotHourReport.Interval;
        Assert.That(
            report.TakeIfDue(1),
            Is.EqualTo($"1 online, 0 killed by monsters, 1 ({mapName} 1) times stuck"));
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
