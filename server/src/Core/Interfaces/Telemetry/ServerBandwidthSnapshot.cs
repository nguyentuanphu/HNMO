// <copyright file="ServerBandwidthSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Lightweight bandwidth, connection, and spectator counts for one server instance.</summary>
/// <param name="ServerId">The server identifier.</param>
/// <param name="OutboundBytesTotal">Cumulative outbound bytes observed.</param>
/// <param name="InboundBytesTotal">Cumulative inbound bytes observed.</param>
/// <param name="OutboundBytesPerSecond">Computed outbound throughput in bytes per second.</param>
/// <param name="InboundBytesPerSecond">Computed inbound throughput in bytes per second.</param>
/// <param name="ActiveConnections">The current active client connections.</param>
/// <param name="ActiveSpectators">The current active event spectator viewers.</param>
/// <param name="SampledAtUtc">The UTC timestamp when the rates were sampled.</param>
public sealed record ServerBandwidthSnapshot(
    int ServerId,
    long OutboundBytesTotal,
    long InboundBytesTotal,
    double OutboundBytesPerSecond,
    double InboundBytesPerSecond,
    int ActiveConnections,
    int ActiveSpectators,
    DateTimeOffset SampledAtUtc);
