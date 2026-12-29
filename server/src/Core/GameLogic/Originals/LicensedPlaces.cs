// <copyright file="LicensedPlaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Offline;

/// <summary>Tracks active licensed player seats across realms, including offline handoff without double-counting.</summary>
public sealed class LicensedPlaces : ILicensedPlaces
{
    private readonly Lock _capLock = new();
    private readonly ConcurrentDictionary<(RealmKind Realm, string AccountKey), object> _seats = new();

    /// <summary>Gets the shared instance.</summary>
    public static LicensedPlaces Instance { get; } = new();

    /// <summary>Gets the total number of active seats across all realms.</summary>
    public int TotalActiveCount => this._seats.Count;

    /// <summary>Gets the number of active seats held in <paramref name="realm"/>.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The active seat count for that realm.</returns>
    public int GetActiveCount(RealmKind realm) => this._seats.Keys.Count(k => k.Realm == realm);

    /// <summary>Acquires or refreshes the seat for <paramref name="player"/> without double-counting the same account in a realm.</summary>
    /// <param name="player">The player.</param>
    public void Acquire(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var key = BuildKey(player);
        lock (this._capLock)
        {
            this._seats[key] = player;
        }
    }

    /// <summary>Attempts to acquire a seat for <paramref name="player"/> within an optional total cross-realm limit.</summary>
    /// <param name="player">The player.</param>
    /// <param name="maxLicensedPlaces">Optional total seat cap across realms; non-positive or <c>null</c> means unlimited.</param>
    /// <returns><c>true</c> if the seat is held; <c>false</c> if the cap is reached.</returns>
    public bool TryAcquire(Player player, int? maxLicensedPlaces)
    {
        ArgumentNullException.ThrowIfNull(player);
        var key = BuildKey(player);
        lock (this._capLock)
        {
            if (this._seats.ContainsKey(key))
            {
                this._seats[key] = player;
                return true;
            }

            if (maxLicensedPlaces is > 0 and var limit && this._seats.Count >= limit)
            {
                return false;
            }

            this._seats[key] = player;
            return true;
        }
    }

    /// <inheritdoc />
    public void TransferToOffline(Player player, OfflinePlayer offlinePlayer)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(offlinePlayer);
        var key = BuildKey(player);
        lock (this._capLock)
        {
            this._seats[key] = offlinePlayer;
        }
    }

    /// <inheritdoc />
    public void Release(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var key = BuildKey(player);
        lock (this._capLock)
        {
            this._seats.TryRemove(new KeyValuePair<(RealmKind Realm, string AccountKey), object>(key, player));
        }
    }

    /// <summary>Releases a seat previously transferred to <paramref name="offlinePlayer"/>.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="offlinePlayer">The offline player owning the seat.</param>
    public void ReleaseOffline(RealmKind realm, string loginName, OfflinePlayer offlinePlayer)
    {
        ArgumentNullException.ThrowIfNull(offlinePlayer);
        var key = (realm, NormalizeKey(loginName));
        lock (this._capLock)
        {
            this._seats.TryRemove(new KeyValuePair<(RealmKind Realm, string AccountKey), object>(key, offlinePlayer));
        }
    }

    /// <summary>Clears all tracked seats.</summary>
    public void Clear()
    {
        lock (this._capLock)
        {
            this._seats.Clear();
        }
    }

    private static (RealmKind Realm, string AccountKey) BuildKey(Player player)
        => (player.GameContext.Realm, NormalizeKey(player.Account?.LoginName ?? player.Id.ToString()));

    private static string NormalizeKey(string loginName) => loginName.Trim().ToUpperInvariant();
}
