// <copyright file="ChatServerAddress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.Net;
using System.Net.Sockets;
using HNMO.Network;

/// <summary>
/// Decides which address of the chat server a client gets.
/// </summary>
public static class ChatServerAddress
{
    /// <summary>Selects the address.</summary>
    /// <param name="host">The address which is configured, or a name.</param>
    /// <param name="echo">The address over which the client came, if it has to use this one.</param>
    /// <param name="client">The address of the client, if it's known.</param>
    /// <param name="isGatewayMode">Whether the clients come over a gateway.</param>
    /// <returns>The address; <c>null</c> if the client must not know it.</returns>
    /// <remarks>Unconfirmed: a client without a known address counts as one from outside, and a name isn't looked up.</remarks>
    public static string? Select(string host, IPAddress? echo, IPAddress? client, bool isGatewayMode)
    {
        if ((echo ?? (IPAddress.TryParse(host, out var configured) ? configured : null)) is not { } address)
        {
            return string.IsNullOrWhiteSpace(host) ? null : host;
        }

        if (isGatewayMode && !IsPublic(address) && (client is null || !AdvertisedAddressPolicy.IsPrivateNetworkAddress(client)))
        {
            return null;
        }

        return address.ToString();
    }

    private static bool IsPublic(IPAddress address)
    {
        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (normalized.Equals(IPAddress.Any) || normalized.Equals(IPAddress.IPv6Any) || AdvertisedAddressPolicy.IsPrivateNetworkAddress(normalized))
        {
            return false;
        }

        // Providers use these addresses inside their networks.
        var bytes = normalized.GetAddressBytes();
        return normalized.AddressFamily != AddressFamily.InterNetwork || bytes[0] != 100 || (bytes[1] & 0xC0) != 64;
    }
}
