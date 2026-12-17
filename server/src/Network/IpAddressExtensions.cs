// <copyright file="IpAddressExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;

/// <summary>
/// Extensions for <see cref="IPAddress"/>.
/// </summary>
public static class IpAddressExtensions
{
    private static readonly long CacheTtlMs = 60_000;
    private static readonly object CacheLock = new();
    private static volatile LocalAddressCache? _cache;
    private static int _networkChangeHooked;

    /// <summary>
    /// Determines whether the address is on the same (this) host.
    /// Uses a 60-second TTL cache invalidated immediately on network interface changes.
    /// </summary>
    /// <param name="address">The candidate IP address.</param>
    /// <returns>
    ///   <c>true</c> if the specified address is on the same host as this machine; otherwise, <c>false</c>.
    /// </returns>
    public static bool IsOnSameHost([NotNullWhen(true)] this IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(normalized))
        {
            return true;
        }

        var local = GetLocalAddresses();
        return local.Contains(normalized) || local.Contains(address);
    }

    /// <summary>Clears the cached host interface addresses so the next check re-enumerates NICs.</summary>
    internal static void InvalidateLocalAddressCache()
    {
        _cache = null;
    }

    private static HashSet<IPAddress> GetLocalAddresses()
    {
        EnsureNetworkChangeSubscribed();

        var now = Environment.TickCount64;
        var current = _cache;
        if (current is not null && now < current.ExpiresAtMs)
        {
            return current.Addresses;
        }

        lock (CacheLock)
        {
            current = _cache;
            if (current is not null && Environment.TickCount64 < current.ExpiresAtMs)
            {
                return current.Addresses;
            }

            var resolved = ResolveHostAddresses();
            _cache = new LocalAddressCache(resolved, Environment.TickCount64 + CacheTtlMs);
            return resolved;
        }
    }

    private static void EnsureNetworkChangeSubscribed()
    {
        if (Interlocked.Exchange(ref _networkChangeHooked, 1) != 0)
        {
            return;
        }

        try
        {
            NetworkChange.NetworkAddressChanged += (_, _) => _cache = null;
        }
        catch
        {
            // Ignore in constrained environments without network-change notifications.
        }
    }

    private static HashSet<IPAddress> ResolveHostAddresses()
    {
        var set = new HashSet<IPAddress>();
        try
        {
            foreach (var addr in Dns.GetHostAddresses(Dns.GetHostName()))
            {
                set.Add(addr.IsIPv4MappedToIPv6 ? addr.MapToIPv4() : addr);
                set.Add(addr);
            }
        }
        catch
        {
            // Fallback gracefully to NIC enumeration below.
        }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    var addr = uni.Address;
                    set.Add(addr.IsIPv4MappedToIPv6 ? addr.MapToIPv4() : addr);
                    set.Add(addr);
                }
            }
        }
        catch
        {
            // Ignore interface enumeration errors cleanly.
        }

        return set;
    }

    private sealed record LocalAddressCache(HashSet<IPAddress> Addresses, long ExpiresAtMs);
}
