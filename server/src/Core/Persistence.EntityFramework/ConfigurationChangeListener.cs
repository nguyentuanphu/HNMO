// <copyright file="ConfigurationChangeListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Brings stored changes of the configuration into the memory, and then tells them to the servers.</summary>
/// <param name="provider">Has the configuration in the memory.</param>
/// <param name="publisher">Tells the servers.</param>
public class ConfigurationChangeListener(CacheAwareRepositoryProvider provider, IConfigurationChangePublisher publisher) : IConfigurationChangeListener
{
    /// <inheritdoc />
    public async ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent)
    {
        provider.RefreshCacheEntryForType(type, id, configuration);
        await publisher.ConfigurationChangedAsync(type, id, configuration).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>Without any configuration of a game there's nobody who could use the object.</remarks>
    public async ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, INavigationBase? parentCollectionNavigation)
    {
        await provider.EnsureCachesAsync().ConfigureAwait(false);
        if (provider.LoadedGameConfiguration is not null)
        {
            provider.ChangePart(type, id, configuration, parent, parentCollectionNavigation);
            await publisher.ConfigurationAddedAsync(type, id, configuration).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">There's no configuration of a game (BUG-EF-05, kept as it is).</exception>
    public async ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, INavigationBase? parentCollectionNavigation)
    {
        await provider.EnsureCachesAsync().ConfigureAwait(false);
        if (provider.LoadedGameConfiguration is null)
        {
            throw new InvalidOperationException("There's no configuration of a game.");
        }

        provider.ChangePart(type, id, null, parent, parentCollectionNavigation);
        await publisher.ConfigurationRemovedAsync(type, id).ConfigureAwait(false);
    }
}
