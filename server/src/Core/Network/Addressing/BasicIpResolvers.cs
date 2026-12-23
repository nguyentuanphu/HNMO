// <copyright file="BasicIpResolvers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

/// <summary>
/// Always resolves to <c>127.0.0.1</c>.
/// </summary>
public sealed class LoopbackIpResolver : IIpAddressResolver
{
    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async() => ValueTask.FromResult(IPAddress.Loopback);
}

/// <summary>
/// Resolves an explicit IPv4 literal or delegates DNS resolution for a hostname.
/// </summary>
public sealed class CustomIpResolver : IIpAddressResolver
{
    private readonly IPAddress? literalAddress;
    private readonly HostNameIpResolver? hostResolver;

    /// <summary>Initializes a new instance of the <see cref="CustomIpResolver"/> class.</summary>
    /// <param name="addressOrHost">IPv4 literal or DNS host name.</param>
    public CustomIpResolver(string addressOrHost)
    {
        if (string.IsNullOrWhiteSpace(addressOrHost))
        {
            throw new ArgumentException("Address or host name must not be empty.", nameof(addressOrHost));
        }

        var trimmed = addressOrHost.Trim();
        if (IPAddress.TryParse(trimmed, out var parsed))
        {
            var normalized = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
            if (normalized.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new ArgumentException("Custom literal IP must be IPv4.", nameof(addressOrHost));
            }

            this.literalAddress = normalized;
        }
        else
        {
            this.hostResolver = new HostNameIpResolver(trimmed);
        }
    }

    /// <summary>Gets a value indicating whether this resolver performs dynamic lookups and should be refreshed.</summary>
    public bool IsRefreshable => this.literalAddress is null;

    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async()
        => this.literalAddress is not null
            ? ValueTask.FromResult(this.literalAddress)
            : this.hostResolver!.ResolveIPv4Async();
}

/// <summary>
/// Resolves a DNS host name to an IPv4 address.
/// </summary>
public sealed class HostNameIpResolver : IIpAddressResolver
{
    private readonly string hostName;

    /// <summary>Initializes a new instance of the <see cref="HostNameIpResolver"/> class.</summary>
    /// <param name="hostName">DNS host name to resolve.</param>
    public HostNameIpResolver(string hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
        {
            throw new ArgumentException("Host name must not be empty.", nameof(hostName));
        }

        this.hostName = hostName.Trim();
    }

    /// <inheritdoc />
    public async ValueTask<IPAddress> ResolveIPv4Async()
    {
        var addresses = await Dns.GetHostAddressesAsync(this.hostName, AddressFamily.InterNetwork).ConfigureAwait(false);
        return addresses.Length > 0
            ? addresses[0]
            : throw new InvalidOperationException($"Host '{this.hostName}' did not resolve to any IPv4 address.");
    }
}

/// <summary>
/// Selects an active local IPv4 address, preferring non-loopback private addresses.
/// </summary>
public sealed class LocalIpResolver : IIpAddressResolver
{
    /// <inheritdoc />
    public ValueTask<IPAddress> ResolveIPv4Async()
    {
        IPAddress? fallback = null;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (var uni in ni.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(uni.Address))
                    {
                        continue;
                    }

                    if (AdvertisedAddressPolicy.IsPrivateNetworkAddress(uni.Address))
                    {
                        return ValueTask.FromResult(uni.Address);
                    }

                    fallback ??= uni.Address;
                }
            }
        }
        catch
        {
            // Fall through to loopback fallback.
        }

        return ValueTask.FromResult(fallback ?? IPAddress.Loopback);
    }
}
