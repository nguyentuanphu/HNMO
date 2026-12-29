// <copyright file="RealmHeartbeatStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Connection freshness status for one realm based on its latest heartbeat.</summary>
/// <param name="RealmId">The realm identifier (e.g. <c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
/// <param name="LastHeartbeatUtc">The latest observed UTC heartbeat timestamp, if any.</param>
/// <param name="IsConnected">Whether the realm reports an active connection.</param>
/// <param name="Freshness">The evaluated freshness classification.</param>
/// <param name="Age">Elapsed time since <paramref name="LastHeartbeatUtc"/>, clamped to non-negative values.</param>
public sealed record RealmHeartbeatStatus(
    string RealmId,
    DateTimeOffset? LastHeartbeatUtc,
    bool IsConnected,
    RealmFreshness Freshness,
    TimeSpan? Age)
{
    /// <summary>Evaluates realm freshness against a configured staleness threshold.</summary>
    /// <param name="realmId">The realm identifier.</param>
    /// <param name="lastHeartbeatUtc">The latest observed UTC heartbeat timestamp, if any.</param>
    /// <param name="isConnected">Whether the realm is connected.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="staleAfter">The maximum age considered <see cref="RealmFreshness.Fresh"/>.</param>
    /// <returns>The evaluated heartbeat status.</returns>
    public static RealmHeartbeatStatus Evaluate(
        string realmId,
        DateTimeOffset? lastHeartbeatUtc,
        bool isConnected,
        DateTimeOffset nowUtc,
        TimeSpan staleAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(realmId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(staleAfter, TimeSpan.Zero);

        TimeSpan? age = lastHeartbeatUtc is { } heartbeat
            ? (nowUtc > heartbeat ? nowUtc - heartbeat : TimeSpan.Zero)
            : null;

        var freshness = !isConnected || age is null
            ? RealmFreshness.Offline
            : age.Value <= staleAfter
                ? RealmFreshness.Fresh
                : RealmFreshness.Stale;

        return new RealmHeartbeatStatus(realmId, lastHeartbeatUtc, isConnected, freshness, age);
    }
}
