// <copyright file="ConfigurationTypeRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Gives objects of the configuration from the memory, or from the database if the used context isn't a <see cref="CachingEntityFrameworkContext"/>.</summary>
/// <remarks>Only the configuration itself can be got without a context.</remarks>
/// <typeparam name="T">The stored type.</typeparam>
/// <param name="contextStack">Knows the context which is used.</param>
/// <param name="cached">Has the objects in the memory.</param>
/// <param name="database">Loads the objects.</param>
/// <param name="hasConfiguration">Tells if there's a configuration of a game. Without one there are no objects which belong to it.</param>
internal sealed class ConfigurationTypeRepository<T>(IContextStack contextStack, CachedRepository<T> cached, IRepository<T> database, Func<bool> hasConfiguration) : RepositoryBase<T>(contextStack)
    where T : class, IIdentifiable
{
    private bool UsesMemory => this.CurrentContext switch
    {
        null when typeof(T) != typeof(GameConfiguration) => throw new InvalidOperationException($"There's no current context which could give objects of {typeof(T).Name}."),
        null or CachingEntityFrameworkContext => true,
        _ => false,
    };

    /// <inheritdoc />
    public override async ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!this.UsesMemory)
        {
            return await database.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        }

        var item = await cached.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        this.CheckConfiguration();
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
        this.CheckConfiguration();
        await this.AttachAsync(items, cancellationToken).ConfigureAwait(false);
        return items;
    }

    private void CheckConfiguration()
    {
        if (typeof(T) != typeof(GameConfiguration) && !hasConfiguration())
        {
            throw new InvalidOperationException("There's no configuration of a game.");
        }
    }

    private ValueTask AttachAsync(IEnumerable<T> items, CancellationToken cancellationToken)
        => this.CurrentContext?.Context is { ChangeTracker.QueryTrackingBehavior: QueryTrackingBehavior.TrackAll } context && context.Model.FindEntityType(typeof(T)) is not null
            ? new ObjectGraph(context, true, _ => null).AttachAsync(items, cancellationToken)
            : ValueTask.CompletedTask;
}
