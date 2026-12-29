// <copyright file="RealmTelemetryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations.Telemetry;

/// <summary>Tests bandwidth rate calculations, counter resets, freshness, and the in-memory telemetry provider.</summary>
[TestFixture]
internal sealed class RealmTelemetryTests
{
    [Test]
    public async Task BuilderComputesRatesHandlesCounterResetAndTracksFreshness()
    {
        var clock = new AdvanceableTimeProvider(new DateTimeOffset(2026, 12, 29, 2, 0, 0, TimeSpan.Zero));
        var builder = new RealmTelemetrySnapshotBuilder(TimeSpan.FromSeconds(30), clock);
        var provider = new InMemoryRealmTelemetryProvider();

        // First sample establishes baseline (rates are 0).
        var first = builder.BuildSnapshot(
            "s6",
            isConnected: true,
            lastHeartbeatUtc: clock.GetUtcNow(),
            [new ServerTrafficCounterSample(0, 1000, 500, 12, 3), new ServerTrafficCounterSample(1, 2000, 800, 8, 2)]);

        Assert.That(first.Heartbeat.Freshness, Is.EqualTo(RealmFreshness.Fresh));
        Assert.That(first.TotalOutboundBytesPerSecond, Is.Zero);
        Assert.That(first.TotalInboundBytesPerSecond, Is.Zero);
        Assert.That(first.TotalActiveConnections, Is.EqualTo(20));
        Assert.That(first.TotalActiveSpectators, Is.EqualTo(5));

        // 10 seconds later: server 0 advances normally; server 1 resets counters.
        var lastHb = clock.GetUtcNow();
        clock.Advance(TimeSpan.FromSeconds(10));
        var second = builder.BuildSnapshot(
            "s6",
            isConnected: true,
            lastHeartbeatUtc: lastHb,
            [new ServerTrafficCounterSample(0, 3500, 1500, 14, 4), new ServerTrafficCounterSample(1, 100, 50, 1, 0)]);

        Assert.That(second.Heartbeat.Freshness, Is.EqualTo(RealmFreshness.Fresh));
        Assert.That(second.Servers[0].OutboundBytesPerSecond, Is.EqualTo(250).Within(0.001));
        Assert.That(second.Servers[0].InboundBytesPerSecond, Is.EqualTo(100).Within(0.001));
        Assert.That(second.Servers[1].OutboundBytesPerSecond, Is.Zero);
        Assert.That(second.Servers[1].InboundBytesPerSecond, Is.Zero);
        Assert.That(second.TotalOutboundBytesPerSecond, Is.EqualTo(250).Within(0.001));
        Assert.That(second.TotalInboundBytesPerSecond, Is.EqualTo(100).Within(0.001));
        Assert.That(second.TotalActiveConnections, Is.EqualTo(15));
        Assert.That(second.TotalActiveSpectators, Is.EqualTo(4));

        // Advance past staleness threshold.
        clock.Advance(TimeSpan.FromSeconds(25));
        var stale = builder.BuildSnapshot("s6", isConnected: true, lastHeartbeatUtc: lastHb, []);
        Assert.That(stale.Heartbeat.Freshness, Is.EqualTo(RealmFreshness.Stale));
        Assert.That(stale.Heartbeat.Age, Is.EqualTo(TimeSpan.FromSeconds(35)));

        // Disconnected realm is Offline.
        var offline = builder.BuildSnapshot("s9", isConnected: false, lastHeartbeatUtc: clock.GetUtcNow(), []);
        Assert.That(offline.Heartbeat.Freshness, Is.EqualTo(RealmFreshness.Offline));

        provider.SetRealm(stale);
        provider.SetRealm(offline);
        Assert.That((await provider.GetRealmTelemetryAsync("S6").ConfigureAwait(false))?.Heartbeat.Freshness, Is.EqualTo(RealmFreshness.Stale));
        Assert.That((await provider.GetAllRealmsTelemetryAsync().ConfigureAwait(false)).Select(x => x.Heartbeat.RealmId), Is.EqualTo(new[] { "s6", "s9" }));
        Assert.That(provider.RemoveRealm("s9"), Is.True);
        Assert.That(await provider.GetRealmTelemetryAsync("s9").ConfigureAwait(false), Is.Null);
    }

    private sealed class AdvanceableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow += delta;
    }
}
