// <copyright file="PerServerScheduleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>
/// Tests for the <see cref="PerServerSchedule"/>.
/// </summary>
[TestFixture]
public class PerServerScheduleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The run of one server doesn't take the run of another one, and each waits for its own interval.
    /// </summary>
    [Test]
    public void EachServerRunsOncePerInterval()
    {
        var time = new ManualTime();
        var schedule = new PerServerSchedule(timeProvider: time);
        var servers = Enumerable.Range(0, 3).Select(_ => GameContextTestHelper.CreateGameContext()).ToList();

        Assert.That(servers.Select(s => schedule.TryStartRun(s, Interval)), Is.All.True);
        Assert.That(servers.Select(s => schedule.TryStartRun(s, Interval)), Is.All.False);

        time.Advance(Interval - TimeSpan.FromSeconds(1));
        Assert.That(servers.Select(schedule.IsDue), Is.All.False);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.That(servers.Select(schedule.IsDue), Is.All.True);
        Assert.That(servers.Select(s => schedule.TryStartRun(s, Interval)), Is.All.True);
    }

    /// <summary>
    /// Only one of several overlapping calls of a server gets the run.
    /// </summary>
    [Test]
    public void OverlappingCallsGetOneRun()
    {
        var schedule = new PerServerSchedule();
        var server = GameContextTestHelper.CreateGameContext();
        var runs = 0;

        Parallel.For(0, 200, _ =>
        {
            if (schedule.TryStartRun(server, Interval))
            {
                Interlocked.Increment(ref runs);
            }
        });

        Assert.That(runs, Is.EqualTo(1));
    }

    /// <summary>
    /// A first delay counts from the creation, also for a server which comes later. A forced start ends it and every other wait.
    /// </summary>
    [Test]
    public void FirstDelayAndForcedStart()
    {
        var time = new ManualTime();
        var schedule = new PerServerSchedule(TimeSpan.FromSeconds(20), time);
        var first = GameContextTestHelper.CreateGameContext();
        var second = GameContextTestHelper.CreateGameContext();

        Assert.That(schedule.TryStartRun(first, Interval), Is.False);
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.That(schedule.TryStartRun(first, Interval), Is.True);
        Assert.That(schedule.TryStartRun(second, Interval), Is.True);

        schedule.ForceStart();
        Assert.That(schedule.TryStartRun(first, Interval), Is.True);
        Assert.That(schedule.TryStartRun(second, Interval), Is.True);
        Assert.That(schedule.TryStartRun(first, Interval), Is.False, "a forced start is for one run");

        schedule.ScheduleNextRun(first, TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.That(schedule.IsDue(first), Is.True);
        Assert.That(schedule.IsDue(second), Is.False);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => this._now;

        /// <summary>Moves the time on.</summary>
        /// <param name="time">The time to add.</param>
        public void Advance(TimeSpan time) => this._now += time;
    }
}
