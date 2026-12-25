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
        var repository = this.Provider.GetRepository(typeof(GameConfiguration))!;
        foreach (var group in items.Where(x => x.GameConfigurationId is not null).GroupBy(x => x.GameConfigurationId!.Value))
        {
            var configuration = (GameConfiguration?)await repository.GetByIdAsync(group.Key, cancellationToken).ConfigureAwait(false);
            foreach (var item in group)
            {
                item.RawGameConfiguration = configuration;
            }
        }
    }
}
