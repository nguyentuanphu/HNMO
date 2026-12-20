// <copyright file="ClientIpNormalization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Net;
using System.Net.Sockets;

/// <summary>
/// Normalizes client IP addresses for rate-limit and abuse partitioning.
/// </summary>
public static class ClientIpNormalization
{
    /// <summary>
    /// Normalizes <paramref name="address"/> to a stable rate-limit key, unwrapping IPv4-mapped IPv6
    /// addresses and aggregating non-loopback IPv6 addresses to their <c>/64</c> prefix.
    /// </summary>
    /// <param name="address">The remote client IP address, if known.</param>
    /// <returns>The normalized client key string, or <c>"unknown"</c> if absent.</returns>
    public static string NormalizeClientIp(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(address))
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written) || written != 16)
        {
            return address.ToString();
        }

        bytes[8..].Clear();
        return string.Concat(new IPAddress(bytes).ToString(), "/64");
    }
}
