// <copyright file="AdvertisedAddressPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Globalization;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// Decides which address a client is told for a server (a game server in the connect server's answer, a chat server
/// in the chat room info): the registered (advertised) address, or the address the client itself reached this computer on.
/// </summary>
/// <remarks>
/// <para>
/// Default: when the registered address is one of this computer's own (for example 127.127.127.127 of
/// <c>-resolveIP:loopback</c>), the client gets the address it reached this computer on ("echo"). That one works for it.
/// </para>
/// <para>
/// Gateway mode (<see cref="GatewayModeVariable"/>): the server is behind a router or a cloud NAT, so its public
/// address is not on any network card here and is registered as it is (<c>-resolveIP:public</c> or a host name).
/// Clients on this computer (a loopback connection, also the web bridge) and clients from a private network (LAN)
/// still get the echo, because they can't always reach the public address from inside (no hairpin NAT). Everybody
/// else gets the registered public address.
/// </para>
/// </remarks>
public static class AdvertisedAddressPolicy
{
    /// <summary>The environment variable which turns the gateway mode on ("1" or "true").</summary>
    public const string GatewayModeVariable = "HNMO_GATEWAY_MODE";

    private static readonly Lazy<bool> GatewayModeOfProcess = new(() => ParseGatewayMode(Environment.GetEnvironmentVariable(GatewayModeVariable)));

    /// <summary>
    /// Gets a value indicating whether this process runs in gateway mode (read once from <see cref="GatewayModeVariable"/>).
    /// </summary>
    public static bool GatewayMode => GatewayModeOfProcess.Value;

    /// <summary>
    /// Reads a value of <see cref="GatewayModeVariable"/>.
    /// </summary>
    /// <param name="text">The value.</param>
    /// <returns><c>true</c> for "1", "true", "yes" or "on" (any case).</returns>
    public static bool ParseGatewayMode(string? text)
    {
        var value = text?.Trim().ToLower(CultureInfo.InvariantCulture);
        return value is "1" or "true" or "yes" or "on";
    }

    /// <summary>
    /// Returns the address to tell the client instead of the registered one, or <c>null</c> to tell the registered one.
    /// </summary>
    /// <param name="registered">The registered (advertised) address of the server.</param>
    /// <param name="clientLocal">The address on this computer the client's connection arrived at.</param>
    /// <param name="clientRemote">The client's own address.</param>
    /// <param name="gatewayMode">Whether the gateway mode is on.</param>
    /// <param name="inContainer">Whether this process runs in a container (no echo, the cached address is used).</param>
    /// <returns>The address to tell, or <c>null</c> for the registered address.</returns>
    public static IPAddress? SelectEchoAddress(IPAddress? registered, IPAddress? clientLocal, IPAddress? clientRemote, bool gatewayMode, bool inContainer)
    {
        if (registered is null)
        {
            return null;
        }

        return SelectEchoAddress(registered.IsOnSameHost(), registered, clientLocal, clientRemote, gatewayMode, inContainer);
    }

    /// <summary>
    /// Returns the address to tell the client instead of the registered one, or <c>null</c> to tell the registered one.
    /// </summary>
    /// <param name="registeredIsOnThisHost">Whether the registered address is one of this computer's own.</param>
    /// <param name="registered">The registered (advertised) address of the server.</param>
    /// <param name="clientLocal">The address on this computer the client's connection arrived at.</param>
    /// <param name="clientRemote">The client's own address.</param>
    /// <param name="gatewayMode">Whether the gateway mode is on.</param>
    /// <param name="inContainer">Whether this process runs in a container (no echo, the cached address is used).</param>
    /// <returns>The address to tell, or <c>null</c> for the registered address.</returns>
    public static IPAddress? SelectEchoAddress(bool registeredIsOnThisHost, IPAddress registered, IPAddress? clientLocal, IPAddress? clientRemote, bool gatewayMode, bool inContainer)
    {
        if (clientLocal is null || inContainer)
        {
            return null;
        }

        var local = Normalize(clientLocal);
        if (local.AddressFamily != AddressFamily.InterNetwork)
        {
            // The connection info has room for an IPv4 text only.
            return null;
        }

        if (registeredIsOnThisHost)
        {
            return Equals(registered, local) ? null : local;
        }

        if (!gatewayMode)
        {
            return null;
        }

        if (IPAddress.IsLoopback(local))
        {
            return local;
        }

        return clientRemote is not null && IsPrivateNetworkAddress(clientRemote) ? local : null;
    }

    /// <summary>
    /// Determines whether an address belongs to this computer or a private network: loopback, 10/8, 172.16/12,
    /// 192.168/16, link-local 169.254/16, and their IPv6 counterparts (::1, fe80::/10, fc00::/7).
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns><c>true</c> for a loopback or private network address.</returns>
    public static bool IsPrivateNetworkAddress(IPAddress address)
    {
        var a = Normalize(address);
        if (IPAddress.IsLoopback(a))
        {
            return true;
        }

        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = a.GetAddressBytes();
            return b[0] == 10
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                   || (b[0] == 192 && b[1] == 168)
                   || (b[0] == 169 && b[1] == 254);
        }

        if (a.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = a.GetAddressBytes();
            return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC;
        }

        return false;
    }

    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
