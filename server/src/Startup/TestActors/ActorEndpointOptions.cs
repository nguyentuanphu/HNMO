// <copyright file="ActorEndpointOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.TestActors;

using System.Net;

/// <summary>
/// The options of the actor control endpoint.
/// </summary>
/// <param name="EndPoint">The address and port to listen on.</param>
/// <param name="Token">The secret which a client sends as its first line.</param>
public sealed record ActorEndpointOptions(IPEndPoint EndPoint, string Token)
{
    /// <summary>The shortest accepted token.</summary>
    public const int MinimumTokenLength = 32;

    /// <summary>
    /// Parses the values of the environment variables: the port and the token, which together enable
    /// the endpoint, and the optional address to bind. Without an address the IPv4 loopback address
    /// is bound; another address than one of this computer itself is refused.
    /// </summary>
    /// <param name="port">The port variable's value.</param>
    /// <param name="address">The address variable's value, or <c>null</c> when it is unset.</param>
    /// <param name="token">The token variable's value.</param>
    /// <returns>The options, or <c>null</c> when the port is unset or a value is invalid.</returns>
    public static ActorEndpointOptions? TryParse(string? port, string? address, string? token)
    {
        if (string.IsNullOrWhiteSpace(port)
            || !int.TryParse(port.Trim(), out var portNumber)
            || portNumber is <= 0 or > 65535
            || token?.Trim() is not { Length: >= MinimumTokenLength } secret)
        {
            return null;
        }

        var bindAddress = IPAddress.Loopback;
        if (!string.IsNullOrWhiteSpace(address) && !IPAddress.TryParse(address.Trim(), out bindAddress))
        {
            return null;
        }

        return IPAddress.IsLoopback(bindAddress) ? new ActorEndpointOptions(new IPEndPoint(bindAddress, portNumber), secret) : null;
    }
}
