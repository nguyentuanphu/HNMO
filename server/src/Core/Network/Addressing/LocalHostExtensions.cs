// <copyright file="LocalHostExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Determines whether an IP address belongs to the local host using a 60-second cache invalidated on interface changes.
/// </summary>
public static class IpAddressExtensions
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);
    private static readonly Lock CacheLock = new();

    private static HashSet<IPAddress>? cachedAddresses;
    private static long cacheTimestamp;
    private static bool subscribed;

    /// <summary>Returns <see langword="true"/> when <paramref name="address"/> matches a local interface, DNS host address, or loopback.</summary>
    /// <param name="address">Candidate address.</param>
    /// <returns><see langword="true"/> if local to this machine.</returns>
    public static bool IsOnSameHost(this IPAddress? address)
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

        var localSet = GetLocalAddresses();
        return localSet.Contains(normalized);
    }

    private static HashSet<IPAddress> GetLocalAddresses()
    {
        lock (CacheLock)
        {
            if (!subscribed)
            {
                subscribed = true;
                try
                {
                    NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
                }
                catch
                {
                    // Some restricted sandboxes disable NetworkChange notifications.
                }
            }

            if (cachedAddresses is not null && Stopwatch.GetElapsedTime(cacheTimestamp) < CacheLifetime)
            {
                return cachedAddresses;
            }

            var set = new HashSet<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    foreach (var uni in ni.GetIPProperties().UnicastAddresses)
                    {
                        var ip = uni.Address;
                        set.Add(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
                    }
                }
            }
            catch
            {
                // Ignore NIC enumeration errors.
            }

            try
            {
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    set.Add(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
                }
            }
            catch (SocketException)
            {
                // Ignore transient local DNS failure.
            }

            cachedAddresses = set;
            cacheTimestamp = Stopwatch.GetTimestamp();
            return set;
        }
    }

    private static void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        lock (CacheLock)
        {
            cachedAddresses = null;
        }
    }
}
