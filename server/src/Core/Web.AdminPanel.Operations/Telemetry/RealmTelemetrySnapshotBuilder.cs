// <copyright file="RealmTelemetrySnapshotBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.Telemetry;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Builds <see cref="RealmHealthTelemetry"/> snapshots from cumulative traffic counters and
/// heartbeat timestamps using a configurable staleness threshold and <see cref="TimeProvider"/>.
/// </summary>
public sealed class RealmTelemetrySnapshotBuilder
{
    /// <summary>The default staleness threshold used when none is provided.</summary>
    public static readonly TimeSpan DefaultStaleThreshold = TimeSpan.FromSeconds(30);

    private readonly Lock _sync = new();
    private readonly Dictionary<(string RealmId, int ServerId), PreviousSample> _previous = new(RealmServerKeyComparer.Instance);
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new instance of the <see cref="RealmTelemetrySnapshotBuilder"/> class.</summary>
    /// <param name="staleThreshold">Maximum heartbeat age considered <see cref="RealmFreshness.Fresh"/>.</param>
    /// <param name="timeProvider">Optional clock used for sampling timestamps and age calculation.</param>
    public RealmTelemetrySnapshotBuilder(TimeSpan? staleThreshold = null, TimeProvider? timeProvider = null)
    {
        var threshold = staleThreshold ?? DefaultStaleThreshold;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(threshold, TimeSpan.Zero);

        this.StaleThreshold = threshold;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the configured staleness threshold.</summary>
    public TimeSpan StaleThreshold { get; }

    /// <summary>Computes a realm telemetry snapshot from the latest heartbeat and server counter samples.</summary>
    /// <param name="realmId">The realm identifier.</param>
    /// <param name="isConnected">Whether the realm connection is currently active.</param>
    /// <param name="lastHeartbeatUtc">The latest observed heartbeat timestamp in UTC, if any.</param>
    /// <param name="samples">Per-server cumulative counter samples.</param>
    /// <returns>The computed realm telemetry snapshot.</returns>
    public RealmHealthTelemetry BuildSnapshot(
        string realmId,
        bool isConnected,
        DateTimeOffset? lastHeartbeatUtc,
        IReadOnlyList<ServerTrafficCounterSample> samples)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realmId);
        ArgumentNullException.ThrowIfNull(samples);

        var nowUtc = this._timeProvider.GetUtcNow();
        var heartbeat = RealmHeartbeatStatus.Evaluate(realmId, lastHeartbeatUtc, isConnected, nowUtc, this.StaleThreshold);
        var serverSnapshots = new List<ServerBandwidthSnapshot>(samples.Count);

        double totalOutRate = 0;
        double totalInRate = 0;
        int totalConnections = 0;
        int totalSpectators = 0;

        lock (this._sync)
        {
            foreach (var sample in samples)
            {
                var key = (realmId, sample.ServerId);
                double outRate = 0;
                double inRate = 0;

                if (this._previous.TryGetValue(key, out var previous))
                {
                    var elapsedSeconds = (nowUtc - previous.SampledAtUtc).TotalSeconds;
                    if (elapsedSeconds > 0)
                    {
                        outRate = ComputeRate(previous.OutboundBytesTotal, sample.OutboundBytesTotal, elapsedSeconds);
                        inRate = ComputeRate(previous.InboundBytesTotal, sample.InboundBytesTotal, elapsedSeconds);
                    }
                }

                this._previous[key] = new PreviousSample(sample.OutboundBytesTotal, sample.InboundBytesTotal, nowUtc);
                serverSnapshots.Add(new ServerBandwidthSnapshot(
                    sample.ServerId,
                    sample.OutboundBytesTotal,
                    sample.InboundBytesTotal,
                    outRate,
                    inRate,
                    sample.ActiveConnections,
                    sample.ActiveSpectators,
                    nowUtc));

                totalOutRate += outRate;
                totalInRate += inRate;
                totalConnections += sample.ActiveConnections;
                totalSpectators += sample.ActiveSpectators;
            }
        }

        return new RealmHealthTelemetry(
            heartbeat,
            serverSnapshots,
            totalOutRate,
            totalInRate,
            totalConnections,
            totalSpectators,
            nowUtc);
    }

    private static double ComputeRate(long previousBytes, long currentBytes, double elapsedSeconds)
        => currentBytes >= previousBytes ? (currentBytes - previousBytes) / elapsedSeconds : 0d;

    private readonly record struct PreviousSample(long OutboundBytesTotal, long InboundBytesTotal, DateTimeOffset SampledAtUtc);

    private sealed class RealmServerKeyComparer : IEqualityComparer<(string RealmId, int ServerId)>
    {
        public static RealmServerKeyComparer Instance { get; } = new();

        public bool Equals((string RealmId, int ServerId) x, (string RealmId, int ServerId) y)
            => x.ServerId == y.ServerId && StringComparer.OrdinalIgnoreCase.Equals(x.RealmId, y.RealmId);

        public int GetHashCode((string RealmId, int ServerId) obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RealmId), obj.ServerId);
    }
}
