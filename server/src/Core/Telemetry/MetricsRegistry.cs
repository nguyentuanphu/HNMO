// <copyright file="MetricsRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Telemetry;

/// <summary>
/// Collects deduplicated application and network <see cref="System.Diagnostics.Metrics.Meter"/> names
/// during host startup before OpenTelemetry metrics subscription.
/// </summary>
public class MetricsRegistry
{
    private const string NetworkConnectionMeterName = "HNMO.Network.Connection";

    private readonly HashSet<string> _meterSet = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the deduplicated collection of registered meter names.
    /// </summary>
    public IEnumerable<string> Meters => this._meterSet;

    /// <summary>
    /// Registers a single meter name if it has not already been added.
    /// </summary>
    /// <param name="meterName">The meter name to subscribe.</param>
    public void AddMeter(string meterName)
    {
        this._meterSet.Add(meterName);
    }

    /// <summary>
    /// Registers a sequence of meter names in iteration order.
    /// </summary>
    /// <param name="meterNames">The meter names to subscribe.</param>
    public void AddMeters(IEnumerable<string> meterNames)
    {
        foreach (var candidate in meterNames)
        {
            this.AddMeter(candidate);
        }
    }

    /// <summary>
    /// Registers all meter names published by the network transport layer.
    /// </summary>
    public void AddNetworkMeters()
    {
        this.AddMeter(NetworkConnectionMeterName);
    }
}
