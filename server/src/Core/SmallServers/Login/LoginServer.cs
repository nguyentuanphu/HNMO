// <copyright file="LoginServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.LoginServer;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// In-memory single-realm login coordinator that serializes online session tracking and short-lived administrative account leases.
/// </summary>
public class LoginServer : ILoginServer
{
    private static readonly TimeSpan ReservationDuration = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, ActiveSessionRecord> _activeSessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReservationLease> _heldLeases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="LoginServer"/> class using the system clock.
    /// </summary>
    public LoginServer()
        : this(TimeProvider.System)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LoginServer"/> class using the supplied clock.
    /// </summary>
    /// <param name="timeProvider">The clock used to evaluate reservation expiration.</param>
    public LoginServer(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this._clock = timeProvider;
    }

    /// <summary>Gets or sets a value indicating whether the same account may be logged in across different seasons simultaneously. Defaults to <c>true</c>.</summary>
    public bool AllowSameAccountAcrossSeasons { get; set; } = true;

    /// <inheritdoc />
    public ValueTask<bool> TryReserveAccountAsync(string accountName, int reservationId)
    {
        ArgumentNullException.ThrowIfNull(accountName);
        if (reservationId <= byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(reservationId), reservationId, "Reservation token must be greater than 255.");
        }

        return this.AcquireReservationCoreAsync(accountName, reservationId);
    }

    /// <inheritdoc />
    public async ValueTask ReleaseAccountReservationAsync(string accountName, int reservationId)
    {
        ArgumentNullException.ThrowIfNull(accountName);
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._heldLeases.TryGetValue(accountName, out var existing) && existing.OwnerToken == reservationId)
            {
                this._heldLeases.Remove(accountName);
            }
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> TryLoginAsync(string accountName, byte serverId)
    {
        ArgumentNullException.ThrowIfNull(accountName);
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._activeSessions.ContainsKey(accountName))
            {
                return false;
            }

            var instant = this._clock.GetUtcNow();
            if (this._heldLeases.TryGetValue(accountName, out var lease))
            {
                if (lease.DeadlineUtc > instant)
                {
                    return false;
                }

                this._heldLeases.Remove(accountName);
            }

            this._activeSessions[accountName] = new ActiveSessionRecord(accountName, serverId);
            return true;
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask LogOffAsync(string accountName, byte serverId)
    {
        ArgumentNullException.ThrowIfNull(accountName);
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._activeSessions.TryGetValue(accountName, out var record) && record.RealmNodeId == serverId)
            {
                this._activeSessions.Remove(accountName);
            }
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<Dictionary<string, byte>> GetSnapshotAsync()
    {
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var copy = new Dictionary<string, byte>(this._activeSessions.Count);
            foreach (var entry in this._activeSessions.Values)
            {
                copy[entry.OriginalLogin] = entry.RealmNodeId;
            }

            return copy;
        }
        finally
        {
            this._gate.Release();
        }
    }

    private async ValueTask<bool> AcquireReservationCoreAsync(string accountName, int ownerToken)
    {
        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._activeSessions.ContainsKey(accountName))
            {
                return false;
            }

            var instant = this._clock.GetUtcNow();
            if (this._heldLeases.TryGetValue(accountName, out var currentLease) && currentLease.DeadlineUtc > instant)
            {
                if (currentLease.OwnerToken != ownerToken)
                {
                    return false;
                }

                this._heldLeases[accountName] = new ReservationLease(ownerToken, instant + ReservationDuration);
                return true;
            }

            this._heldLeases[accountName] = new ReservationLease(ownerToken, instant + ReservationDuration);
            return true;
        }
        finally
        {
            this._gate.Release();
        }
    }

    private readonly record struct ActiveSessionRecord(string OriginalLogin, byte RealmNodeId);

    private readonly record struct ReservationLease(int OwnerToken, DateTimeOffset DeadlineUtc);
}
