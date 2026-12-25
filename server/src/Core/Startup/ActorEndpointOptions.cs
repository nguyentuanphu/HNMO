// <copyright file="ActorEndpointOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Globalization;
using System.Net;

/// <summary>Where the control of test actors listens.</summary>
/// <param name="Address">The address.</param>
/// <param name="Port">The port.</param>
public sealed record ActorEndpointOptions(IPAddress Address, int Port)
{
    /// <summary>Reads the settings.</summary>
    /// <param name="port">The port; without a valid one, nothing listens.</param>
    /// <param name="address">The address; by default only this machine can connect.</param>
    /// <returns>The settings, or <see langword="null"/> if nothing should listen.</returns>
    public static ActorEndpointOptions? TryParse(string? port, string? address)
    {
        if (!int.TryParse(port, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number is < 1 or > IPEndPoint.MaxPort)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return new(IPAddress.Loopback, number);
        }

        return IPAddress.TryParse(address.Trim(), out var parsed) ? new(parsed, number) : null;
    }
}
