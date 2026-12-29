// <copyright file="SpectatingAndTelemetryContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

/// <summary>Tests the freshness evaluation contract for realm telemetry.</summary>
[TestFixture]
internal sealed class SpectatingAndTelemetryContractTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void HeartbeatFreshnessClassifiesFreshStaleAndOffline()
    {
        var threshold = TimeSpan.FromSeconds(30);

        var fresh = RealmHeartbeatStatus.Evaluate("s6", BaseTime.AddSeconds(-10), true, BaseTime, threshold);
        Assert.That(fresh.Freshness, Is.EqualTo(RealmFreshness.Fresh));
        Assert.That(fresh.Age, Is.EqualTo(TimeSpan.FromSeconds(10)));

        var boundary = RealmHeartbeatStatus.Evaluate("s6", BaseTime.AddSeconds(-30), true, BaseTime, threshold);
        Assert.That(boundary.Freshness, Is.EqualTo(RealmFreshness.Fresh));

        var stale = RealmHeartbeatStatus.Evaluate("s9", BaseTime.AddSeconds(-31), true, BaseTime, threshold);
        Assert.That(stale.Freshness, Is.EqualTo(RealmFreshness.Stale));
        Assert.That(stale.Age, Is.EqualTo(TimeSpan.FromSeconds(31)));

        var disconnected = RealmHeartbeatStatus.Evaluate("arena", BaseTime.AddSeconds(-5), false, BaseTime, threshold);
        Assert.That(disconnected.Freshness, Is.EqualTo(RealmFreshness.Offline));
        Assert.That(disconnected.Age, Is.EqualTo(TimeSpan.FromSeconds(5)));

        var neverSeen = RealmHeartbeatStatus.Evaluate("classic", null, true, BaseTime, threshold);
        Assert.That(neverSeen.Freshness, Is.EqualTo(RealmFreshness.Offline));
        Assert.That(neverSeen.Age, Is.Null);
    }

    [Test]
    public void HeartbeatAgeClampsFutureSkewToZeroAndRejectsInvalidArguments()
    {
        var future = RealmHeartbeatStatus.Evaluate("s6", BaseTime.AddSeconds(5), true, BaseTime, TimeSpan.FromSeconds(30));
        Assert.That(future.Freshness, Is.EqualTo(RealmFreshness.Fresh));
        Assert.That(future.Age, Is.EqualTo(TimeSpan.Zero));

        Assert.Throws<ArgumentException>(() => RealmHeartbeatStatus.Evaluate(" ", BaseTime, true, BaseTime, TimeSpan.FromSeconds(10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RealmHeartbeatStatus.Evaluate("s6", BaseTime, true, BaseTime, TimeSpan.Zero));
    }
}
