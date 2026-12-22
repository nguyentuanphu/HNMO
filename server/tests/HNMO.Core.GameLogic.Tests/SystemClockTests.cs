// <copyright file="SystemClockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// Tests the clock of the operating system.
/// </summary>
[TestFixture]
internal class SystemClockTests
{
    [Test]
    public void TimeIsUtc()
    {
        var before = DateTime.UtcNow;
        var now = SystemClock.Instance.UtcNow;

        Assert.That(now, Is.InRange(before, DateTime.UtcNow));
        Assert.That(now.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [Test]
    public async Task DelayTakesAtLeastItsTimeAsync()
    {
        var start = SystemClock.Instance.GetTimestamp();
        await SystemClock.Instance.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start, SystemClock.Instance.GetTimestamp());

        Assert.That(elapsed.TotalMilliseconds, Is.GreaterThan(40));
    }

    [Test]
    public void DelayCanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        var delay = SystemClock.Instance.Delay(TimeSpan.FromMinutes(5), cancellation.Token);
        cancellation.Cancel();

        Assert.That(async () => await delay.ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
    }
}
