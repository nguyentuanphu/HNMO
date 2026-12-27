// <copyright file="AdminUserAvailabilityService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Caches whether any database admin user exists for 10 seconds (§2.6).</summary>
public sealed class AdminUserAvailabilityService(IAdminUserRepository repository, TimeProvider? time = null)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(10);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _sync = new();
    private bool? _cached;
    private DateTimeOffset _expiresAt;

    /// <summary>Returns whether at least one admin user exists in persistence.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if any user exists.</returns>
    public async Task<bool> AnyUserExistsAsync(CancellationToken cancellationToken = default)
    {
        var now = this._time.GetUtcNow();
        lock (this._sync)
        {
            if (this._cached is { } cached && now < this._expiresAt)
            {
                return cached;
            }
        }

        var users = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var exists = users.Count > 0;

        lock (this._sync)
        {
            this._cached = exists;
            this._expiresAt = this._time.GetUtcNow().Add(CacheDuration);
        }

        return exists;
    }

    /// <summary>Marks that an admin user was created.</summary>
    public void NotifyUserCreated()
    {
        lock (this._sync)
        {
            this._cached = true;
            this._expiresAt = this._time.GetUtcNow().Add(CacheDuration);
        }
    }

    /// <summary>Invalidates the cached availability state.</summary>
    public void Invalidate()
    {
        lock (this._sync)
        {
            this._cached = null;
        }
    }
}
