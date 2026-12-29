// <copyright file="ServerTrafficCounterSample.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.Telemetry;

/// <summary>Raw cumulative traffic and occupancy counters sampled from one server instance.</summary>
/// <param name="ServerId">The server identifier.</param>
/// <param name="OutboundBytesTotal">Cumulative outbound bytes sent since start.</param>
/// <param name="InboundBytesTotal">Cumulative inbound bytes received since start.</param>
/// <param name="ActiveConnections">Current active client connections.</param>
/// <param name="ActiveSpectators">Current active event spectator viewers.</param>
public sealed record ServerTrafficCounterSample(
    int ServerId,
    long OutboundBytesTotal,
    long InboundBytesTotal,
    int ActiveConnections,
    int ActiveSpectators);
