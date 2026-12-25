// <copyright file="GenericRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using Microsoft.EntityFrameworkCore;

/// <summary>Loads objects with everything which belongs to them from the database.</summary>
/// <typeparam name="T">The stored type.</typeparam>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="loader">The loader.</param>
/// <remarks>Without a context, or in one without this type, the objects aren't tracked.</remarks>
public class GenericRepository<T>(NonCachingRepositoryProvider provider, JsonObjectLoader loader) : RepositoryBase<T>(provider.ContextStack)
    where T : class, IIdentifiable
{
    /// <summary>Gets the provider of the repositories.</summary>
    protected NonCachingRepositoryProvider Provider { get; } = provider;

    /// <inheritdoc />
    public override async ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => (await this.LoadAsync(id, cancellationToken).ConfigureAwait(false)).FirstOrDefault();

    /// <inheritdoc />
    public override async ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default)
        => await this.LoadAsync(null, cancellationToken).ConfigureAwait(false);

    /// <summary>Completes loaded objects.</summary>
    /// <param name="items">The objects.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask CompleteAsync(IReadOnlyList<T> items, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private async ValueTask<List<T>> LoadAsync(Guid? id, CancellationToken cancellationToken)
    {
        var current = this.CurrentContext;
        await using var own = current is null ? this.Provider.CreateContext() : null;
        var context = current?.Context ?? own!;
        var isTracking = current is not null && context.ChangeTracker.QueryTrackingBehavior is QueryTrackingBehavior.TrackAll && context.Model.FindEntityType(typeof(T)) is not null;
        var findShared = await this.Provider.GetSharedObjectsAsync(current, cancellationToken).ConfigureAwait(false);
        var graph = new ObjectGraph(context, isTracking, findShared);
        List<T> result;
        if (id is null)
        {
            result = await loader.LoadAllObjectsAsync<T>(context, graph, graph.FindComplete<T>, cancellationToken).ConfigureAwait(false);
        }
        else if (graph.FindComplete<T>(id.Value) is { } known)
        {
            return [known];
        }
        else
        {
            result = await loader.LoadObjectAsync<T>(context, id.Value, graph, cancellationToken).ConfigureAwait(false) is { } item ? [item] : [];
        }

        await graph.AttachAsync(result, cancellationToken).ConfigureAwait(false);
        await this.CompleteAsync(result, cancellationToken).ConfigureAwait(false);
        return result;
    }
}
