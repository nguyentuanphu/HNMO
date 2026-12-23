// <copyright file="MeterCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

/// <summary>
/// Exposes OpenTelemetry meter names emitted by the network core.
/// </summary>
public static class Metrics
{
    /// <summary>Gets the meter names registered by this library.</summary>
    public static IEnumerable<string> Meters
    {
        get
        {
            yield return Connection.MeterName;
        }
    }
}
