// <copyright file="PostgresCastleSiegeLeaderLease.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.GameLogic.CastleSiege;
using HNMO.Persistence.EntityFramework;

/// <summary>PostgreSQL session advisory-lock implementation of <see cref="ICastleSiegeLeaderLease"/>.</summary>
public sealed class PostgresCastleSiegeLeaderLease : ICastleSiegeLeaderLease
{
    private readonly PostgresAdvisoryLockLease _inner;

    /// <summary>Initializes a new instance of the <see cref="PostgresCastleSiegeLeaderLease"/> class.</summary>
    /// <param name="connectionString">The PostgreSQL connection string for the realm database.</param>
    /// <param name="fallbackScope">Optional fallback scope when host or database is missing from the connection string.</param>
    public PostgresCastleSiegeLeaderLease(string connectionString, string? fallbackScope = null)
        => this._inner = new PostgresAdvisoryLockLease(connectionString, fallbackScope);

    /// <inheritdoc />
    public event Action? LeaseLost
    {
        add => this._inner.LeaseLost += value;
        remove => this._inner.LeaseLost -= value;
    }

    /// <inheritdoc />
    public bool IsHeld => this._inner.IsHeld;

    /// <inheritdoc />
    public bool TryAcquire() => this._inner.TryAcquire();

    /// <inheritdoc />
    public void Release() => this._inner.Release();

    /// <inheritdoc />
    public void Dispose() => this._inner.Dispose();
}
