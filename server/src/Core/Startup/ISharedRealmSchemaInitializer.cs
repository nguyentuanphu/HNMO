// <copyright file="ISharedRealmSchemaInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;

/// <summary>Ensures raw-SQL runtime tables exist for a realm database or the primary shared database.</summary>
public interface ISharedRealmSchemaInitializer
{
    /// <summary>Ensures the required raw-SQL tables exist for <paramref name="season"/>.</summary>
    /// <param name="season">The realm season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task EnsureSchemaAsync(string season, CancellationToken cancellationToken = default);
}

/// <summary>PostgreSQL implementation delegating to <see cref="SharedRealmSchemaSql"/>.</summary>
/// <param name="connectionString">Connection string for the target database.</param>
public sealed class PostgresSharedRealmSchemaInitializer(string connectionString) : ISharedRealmSchemaInitializer
{
    /// <inheritdoc />
    public Task EnsureSchemaAsync(string season, CancellationToken cancellationToken = default)
        => HnmoSeasonInstance.IsPrimary(season)
            ? SharedRealmSchemaSql.EnsureSharedRealmTablesAsync(connectionString, cancellationToken)
            : SharedRealmSchemaSql.EnsureRealmFeatureTablesAsync(connectionString, cancellationToken);
}
