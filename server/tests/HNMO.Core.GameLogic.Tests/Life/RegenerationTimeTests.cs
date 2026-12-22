// <copyright file="RegenerationTimeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests how the time between the regenerations is measured.
/// </summary>
[TestFixture]
internal class RegenerationTimeTests
{
    [Test]
    public async Task TimeOfTheRegenerationItselfIsLostAsync()
    {
        var clock = new ThreadSafeClock();
        var timer = new RegenerationTimer(clock);
        var elapsed = new List<double>();

        clock.Advance(3);
        await timer.RunAsync(Regenerate).ConfigureAwait(false);
        clock.Advance(2);
        await timer.RunAsync(Regenerate).ConfigureAwait(false);

        Assert.That(elapsed, Is.EqualTo(new[] { 3.0, 2.0 }));

        ValueTask Regenerate(TimeSpan time)
        {
            elapsed.Add(time.TotalSeconds);
            clock.Advance(0.5);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Somebody may set the clock of the computer. That changes no elapsed time.</summary>
    [Test]
    public async Task WallClockHasNoInfluenceAsync()
    {
        var clock = new ManualClock();
        var timer = new RegenerationTimer(clock);
        var counter = new ShieldRecoveryCounter(clock, 100);
        clock.Shift = TimeSpan.FromHours(-1);
        clock.Advance(3000);
        counter.Update();
        var elapsed = TimeSpan.Zero;
        await timer.RunAsync(time =>
        {
            elapsed = time;
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        Assert.That((elapsed.TotalSeconds, counter.Hiatus), Is.EqualTo((3.0, 3f)));
    }

    [Test]
    public async Task ErrorUsesUpTheTimeAsync()
    {
        var clock = new ThreadSafeClock();
        var timer = new RegenerationTimer(clock);
        clock.Advance(3);

        Assert.That(async () => await timer.RunAsync(_ => throw new InvalidOperationException()).ConfigureAwait(false), Throws.InvalidOperationException);

        clock.Advance(1);
        await timer.RunAsync(time =>
        {
            Assert.That(time, Is.EqualTo(TimeSpan.FromSeconds(1)));
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
    }

    [Test]
    public void SecondsAreCountedAcrossTicks()
    {
        var counter = new WholeSecondCounter();
        Assert.That(new[] { 0.6, 0.6, 0.6, 3.2, 0.0 }.Select(seconds => counter.Add(TimeSpan.FromSeconds(seconds))), Is.EqualTo(new[] { 0, 1, 0, 4, 0 }));
    }

    [Test]
    public void RandomTicksLoseNoSecond()
    {
        var random = new Random(602);
        var counter = new WholeSecondCounter();
        long counted = 0;
        long milliseconds = 0;
        for (var i = 0; i < 5_000; i++)
        {
            var tick = random.Next(0, 7_000);
            milliseconds += tick;
            counted += counter.Add(TimeSpan.FromMilliseconds(tick));
            Assert.That(counted, Is.EqualTo(milliseconds / 1000));
        }
    }
}
