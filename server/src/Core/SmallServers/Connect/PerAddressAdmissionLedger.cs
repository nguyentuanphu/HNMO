// <copyright file="PerAddressAdmissionLedger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ConnectServer;

using System.Net;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Tracks active connections per normalized client <see cref="IPAddress"/> with idempotent slot release.
/// </summary>
internal sealed class PerAddressAdmissionLedger
{
    private readonly Lock _gate = new();
    private readonly Dictionary<IPAddress, int> _activeByAddress = [];

    public int TrackedAddressCount
    {
        get
        {
            lock (this._gate)
            {
                return this._activeByAddress.Count;
            }
        }
    }

    public int GetConnectionCount(IPAddress address)
    {
        var normalized = NormalizeAddress(address);
        lock (this._gate)
        {
            return this._activeByAddress.TryGetValue(normalized, out var count) ? count : 0;
        }
    }

    public bool TryAcquireAddressSlot(
        EndPoint? remoteEndPoint,
        int maximumPerAddress,
        ILogger logger,
        out Action? releaseCallback)
    {
        if (remoteEndPoint is not IPEndPoint ipEndPoint)
        {
            logger.LogDebug("Allowing connection without an IPEndPoint ({RemoteEndPoint}).", remoteEndPoint);
            releaseCallback = null;
            return true;
        }

        var normalized = NormalizeAddress(ipEndPoint.Address);
        lock (this._gate)
        {
            this._activeByAddress.TryGetValue(normalized, out var current);
            if (current >= maximumPerAddress)
            {
                releaseCallback = null;
                return false;
            }

            this._activeByAddress[normalized] = current + 1;
        }

        var releasedOnce = 0;
        releaseCallback = () =>
        {
            if (Interlocked.Exchange(ref releasedOnce, 1) == 0)
            {
                this.ReleaseSlot(normalized);
            }
        };
        return true;
    }

    private static IPAddress NormalizeAddress(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private void ReleaseSlot(IPAddress normalizedAddress)
    {
        lock (this._gate)
        {
            if (!this._activeByAddress.TryGetValue(normalizedAddress, out var current))
            {
                return;
            }

            if (current <= 1)
            {
                this._activeByAddress.Remove(normalizedAddress);
            }
            else
            {
                this._activeByAddress[normalizedAddress] = current - 1;
            }
        }
    }
}
