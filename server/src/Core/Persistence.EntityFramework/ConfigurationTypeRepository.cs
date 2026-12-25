// <copyright file="ConfigurationTypeRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using Microsoft.EntityFrameworkCore;

/// <summary>Gives objects of the configuration from the memory, or from the database if the used context isn't a <see cref="CachingEntityFrameworkContext"/>.</summary>
/// <typeparam name="T">The stored type.</typeparam>
/// <param name="contextStack">Knows the context which is used.</param>
/// <param name="cached">Has the objects in the memory.</param>
/// <param name="database">Loads the objects.</param>
/// <remarks>Unconfirmed: without a context the objects come from the memory, too.</remarks>
internal sealed class ConfigurationTypeRepository<T>(IContextStack contextStack, CachedRepository<T> cached, IRepository<T> database) : RepositoryBase<T>(contextStack)
    where T : class, IIdentifiable
{
    private bool UsesMemory => this.CurrentContext is null or CachingEntityFrameworkContext;

    /// <inheritdoc />
    public override async ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!this.UsesMemory)
        {
            return await database.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        var item = await cached.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        await this.AttachAsync(item is null ? [] : [item], cancellationToken).ConfigureAwait(false);
        return item;
    }

    /// <inheritdoc />
    public override async ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (!this.UsesMemory)
        {
            return await database.GetAllAsync(cancellationToken).ConfigureAwait(false);
        }

        var items = await cached.GetAllAsync(cancellationToken).ConfigureAwait(false);
        await this.AttachAsync(items, cancellationToken).ConfigureAwait(false);
        return items;
    }

    private ValueTask AttachAsync(IEnumerable<T> items, CancellationToken cancellationToken)
        => this.CurrentContext?.Context is { ChangeTracker.QueryTrackingBehavior: QueryTrackingBehavior.TrackAll } context && context.Model.FindEntityType(typeof(T)) is not null
            ? new ObjectGraph(context, true, _ => null).AttachAsync(items, cancellationToken)
            : ValueTask.CompletedTask;
}
