// <copyright file="GameConfigurationCopySource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;

/// <summary>
/// The data source of game settings which exist only as an object, such as those of <see cref="GameConfigurationCopy"/>.
/// It finds their parts, but it never loads or saves anything.
/// </summary>
/// <param name="configuration">The game settings.</param>
/// <param name="persistenceContextProvider">The persistence to which the settings belong.</param>
public sealed class GameConfigurationCopySource(GameConfiguration configuration, IPersistenceContextProvider persistenceContextProvider) : IDataSource<GameConfiguration>
{
    private readonly Lazy<IReadOnlyDictionary<Guid, IIdentifiable>> _parts = new(() => FindParts(configuration));

    /// <inheritdoc />
    public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(persistenceContextProvider.CreateNewContext());

    /// <inheritdoc />
    public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default) => ValueTask.FromResult(configuration);

    /// <inheritdoc />
    async ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => await this.GetOwnerAsync(ownerId, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public bool IsSupporting(Type type) => GameConfigurationHelper.Enumerables.ContainsKey(type);

    /// <inheritdoc />
    public ValueTask DiscardChangesAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask ForceDiscardChangesAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask InvalidateAsync() => ValueTask.CompletedTask;

    /// <inheritdoc />
    public IEnumerable<T> GetAll<T>() => this.GetAll(typeof(T)).OfType<T>();

    /// <inheritdoc />
    public IEnumerable GetAll(Type type)
        => GameConfigurationHelper.Enumerables.TryGetValue(type, out var getter)
            ? getter(configuration)
            : throw new ArgumentOutOfRangeException(nameof(type), type, "The type isn't a part of the game settings.");

    /// <inheritdoc />
    public IIdentifiable? Get(Guid id) => this._parts.Value.GetValueOrDefault(id);

    /// <inheritdoc />
    public void Dispose()
    {
        // Nothing is held open.
    }

    private static Dictionary<Guid, IIdentifiable> FindParts(GameConfiguration configuration)
    {
        var parts = new Dictionary<Guid, IIdentifiable>();
        foreach (var part in GameConfigurationHelper.Enumerables.Values.SelectMany(getter => getter(configuration).OfType<IIdentifiable>()))
        {
            parts.TryAdd(part.Id, part);
        }

        return parts;
    }
}
