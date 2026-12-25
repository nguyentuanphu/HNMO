// <copyright file="GameConfigurationRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Loading;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Loads the configuration by one request with a query for each table, or by one large query if the switch <see cref="GameConfigurationLoader.DisableSwitch"/> is set.</summary>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="loader">The loader with the large query.</param>
/// <remarks>A context which has objects already always uses the large query, because it brings these objects together with the loaded ones.</remarks>
public class GameConfigurationRepository(NonCachingRepositoryProvider provider, JsonObjectLoader loader) : GenericRepository<GameConfiguration>(provider, loader)
{
    /// <summary>Loads all configurations with everything which belongs to them.</summary>
    /// <param name="context">The context whose connection is used. It doesn't get the objects.</param>
    /// <param name="loader">The loader with the large query.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The configurations.</returns>
    public static async ValueTask<IReadOnlyList<GameConfiguration>> LoadAllAsync(DbContext context, JsonObjectLoader loader, CancellationToken cancellationToken = default)
        => GameConfigurationLoader.IsEnabled
            ? await GameConfigurationLoader.LoadAllAsync(context, cancellationToken).ConfigureAwait(false)
            : await loader.LoadAllObjectsAsync<GameConfiguration>(context, new CachingReferenceHandler(), cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    private protected override async ValueTask<List<GameConfiguration>> ReadAsync(DbContext context, ObjectGraph graph, Guid? id, CancellationToken cancellationToken)
        => GameConfigurationLoader.IsEnabled && !context.ChangeTracker.Entries().Any()
            ? [.. (await GameConfigurationLoader.LoadAllAsync(context, cancellationToken).ConfigureAwait(false)).Where(x => id is null || x.Id == id)]
            : await base.ReadAsync(context, graph, id, cancellationToken).ConfigureAwait(false);
}
