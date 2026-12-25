// <copyright file="GameConfigurationJsonQueryBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Collections.Generic;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Builds the query for a configuration. The maps come last, because they refer to the monsters.</summary>
public class GameConfigurationJsonQueryBuilder : JsonQueryBuilder
{
    /// <inheritdoc />
    public override IEnumerable<INavigation> GetNavigations(IEntityType type)
        => type.ClrType == typeof(GameConfiguration)
            ? base.GetNavigations(type).OrderBy(x => x.Name == nameof(GameConfiguration.RawMaps))
            : base.GetNavigations(type);
}
