// <copyright file="IMapInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>Makes maps and brings the monsters and other characters to them.</summary>
public interface IMapInitializer
{
    /// <summary>Makes an empty map.</summary>
    /// <param name="definition">The stored map.</param>
    /// <returns>The map.</returns>
    GameMap CreateMap(GameMapDefinition definition);

    /// <summary>Brings everybody to the map who is always there.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The task. It doesn't fail if somebody can't come; that's logged.</returns>
    ValueTask InitializeAsync(GameMap map);
}
