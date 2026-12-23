// <copyright file="AdvertisedAddressPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Net.Sockets;

/// <summary>
/// Decides when a ConnectServer may echo the socket's local IPv4 address back to clients instead of the registered address.
/// </summary>
public static class AdvertisedAddressPolicy
{
    /// <summary>Environment variable enabling gateway echo mode.</summary>
    public const string GatewayModeVariable = "HNMO_GATEWAY_MODE";

    private static readonly Lazy<bool> ProcessGatewayMode = new(
        () => ParseGatewayMode(Environment.GetEnvironmentVariable(GatewayModeVariable)),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<bool> ProcessInContainer = new(
        () => string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Gets a value indicating whether gateway mode is enabled for the current process.</summary>
    public static bool GatewayMode => ProcessGatewayMode.Value;

    /// <summary>Parses <see cref="GatewayModeVariable"/> (<c>1/true/yes/on</c>, case-insensitive).</summary>
    /// <param name="value">Raw environment value.</param>
    /// <returns><see langword="true"/> if enabled; otherwise <see langword="false"/>.</returns>
    public static bool ParseGatewayMode(string? value)
        => value?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";

    /// <summary>Evaluates echo address selection using process-level gateway/container settings.</summary>
    /// <param name="registered">Currently registered advertised address.</param>
    /// <param name="clientLocal">Local IPv4 endpoint observed on the client socket.</param>
    /// <param name="clientRemote">Remote client endpoint.</param>
    /// <returns>Override address to echo, or <see langword="null"/> to use <paramref name="registered"/>.</returns>
    public static IPAddress? SelectEchoAddress(IPAddress? registered, IPAddress? clientLocal, IPAddress? clientRemote)
        => SelectEchoAddress(
            registered.IsOnSameHost(),
            registered,
            clientLocal,
            clientRemote,
            GatewayMode,
            ProcessInContainer.Value);

    /// <summary>Evaluates echo address selection with explicit policy flags.</summary>
    /// <param name="registeredOnHost">Whether <paramref name="registered"/> belongs to this host.</param>
    /// <param name="registered">Registered advertised address.</param>
    /// <param name="clientLocal">Local endpoint on the accepted client socket.</param>
    /// <param name="clientRemote">Remote endpoint of the accepted client socket.</param>
    /// <param name="gatewayMode">Whether gateway echo mode is active.</param>
    /// <param name="inContainer">Whether running inside a container.</param>
    /// <returns>Override IPv4 address, or <see langword="null"/> to keep <paramref name="registered"/>.</returns>
    public static IPAddress? SelectEchoAddress(
        bool registeredOnHost,
        IPAddress? registered,
        IPAddress? clientLocal,
        IPAddress? clientRemote,
        bool gatewayMode,
        bool inContainer)
    {
        if (registered is null || clientLocal is null || inContainer)
        {
            return null;
        }

        var local = clientLocal.IsIPv4MappedToIPv6 ? clientLocal.MapToIPv4() : clientLocal;
        if (local.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        var reg = registered.IsIPv4MappedToIPv6 ? registered.MapToIPv4() : registered;
        if (registeredOnHost)
        {
            return reg.Equals(local) ? null : local;
        }

        if (!gatewayMode)
        {
            return null;
        }

        if (IPAddress.IsLoopback(local))
        {
            return local;
        }

        if (clientRemote is not null && IsPrivateNetworkAddress(clientRemote))
        {
            return local;
        }

        return null;
    }

    /// <summary>Returns <see langword="true"/> for loopback, RFC 1918, link-local, site-local, and IPv6 ULA addresses.</summary>
    /// <param name="address">Address to inspect.</param>
    /// <returns><see langword="true"/> if private/internal.</returns>
    public static bool IsPrivateNetworkAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(normalized))
        {
            return true;
        }

        var bytes = normalized.GetAddressBytes();
        if (normalized.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }

        if (normalized.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var isLinkLocal = bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80;
            var isSiteLocal = bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0xC0;
            var isUla = (bytes[0] & 0xFE) == 0xFC;
            return isLinkLocal || isSiteLocal || isUla;
        }

        return false;
    }
}
