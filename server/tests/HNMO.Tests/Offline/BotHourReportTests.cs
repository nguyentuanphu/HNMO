// <copyright file="BotHourReportTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;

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

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
