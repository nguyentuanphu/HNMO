// <copyright file="GameServerDefinitionRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;

/// <summary>Loads the definitions of the game servers with their whole configuration.</summary>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="loader">The loader.</param>
/// <remarks>Unconfirmed: the spec has only the name of this repository.</remarks>
public class GameServerDefinitionRepository(NonCachingRepositoryProvider provider, JsonObjectLoader loader) : GenericRepository<GameServerDefinition>(provider, loader)
{
    /// <inheritdoc />
    protected override async ValueTask CompleteAsync(IReadOnlyList<GameServerDefinition> items, CancellationToken cancellationToken)
    {
        // The maps of a server belong to the configuration of the game, so that comes first.
        var configurations = this.Provider.GetRepository(typeof(GameConfiguration))!;
        foreach (var group in items.Where(x => x.GameConfigurationId is not null).GroupBy(x => x.GameConfigurationId!.Value))
        {
            var configuration = (GameConfiguration?)await configurations.GetByIdAsync(group.Key, cancellationToken).ConfigureAwait(false);
            foreach (var item in group)
            {
                item.RawGameConfiguration = configuration;
            }
        }

        var serverConfigurations = this.Provider.GetRepository(typeof(GameServerConfiguration))!;
        foreach (var group in items.Where(x => x.ServerConfigurationId is not null).GroupBy(x => x.ServerConfigurationId!.Value))
        {
            var configuration = (GameServerConfiguration?)await serverConfigurations.GetByIdAsync(group.Key, cancellationToken).ConfigureAwait(false);
            foreach (var item in group)
            {
                item.RawServerConfiguration = configuration;
                ConnectMaps(item);
            }
        }
    }

    /// <summary>Takes the maps from the configuration of the game. Without a context, both were loaded alone and don't know each other.</summary>
    private static void ConnectMaps(GameServerDefinition server)
    {
        var maps = server.RawGameConfiguration?.RawMaps.ToDictionary(x => x.Id) ?? [];
        foreach (var entry in server.RawServerConfiguration?.JoinedMaps ?? [])
        {
            if (maps.TryGetValue(entry.GameMapDefinitionId, out var map) && !ReferenceEquals(entry.GameMapDefinition, map))
            {
                entry.GameMapDefinition = map;
            }
        }
    }
}
