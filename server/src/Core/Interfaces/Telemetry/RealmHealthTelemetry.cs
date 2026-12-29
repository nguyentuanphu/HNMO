// <copyright file="RealmHealthTelemetry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Aggregated freshness, bandwidth, and spectator telemetry for one realm.</summary>
/// <param name="Heartbeat">The evaluated connection freshness status.</param>
/// <param name="Servers">Per-server bandwidth and connection snapshots.</param>
/// <param name="TotalOutboundBytesPerSecond">Aggregate outbound throughput in bytes per second.</param>
/// <param name="TotalInboundBytesPerSecond">Aggregate inbound throughput in bytes per second.</param>
/// <param name="TotalActiveConnections">Aggregate active client connections.</param>
/// <param name="TotalActiveSpectators">Aggregate active event spectator viewers.</param>
/// <param name="CapturedAtUtc">The UTC timestamp when this telemetry snapshot was assembled.</param>
public sealed record RealmHealthTelemetry(
    RealmHeartbeatStatus Heartbeat,
    IReadOnlyList<ServerBandwidthSnapshot> Servers,
    double TotalOutboundBytesPerSecond,
    double TotalInboundBytesPerSecond,
    int TotalActiveConnections,
    int TotalActiveSpectators,
    DateTimeOffset CapturedAtUtc);
