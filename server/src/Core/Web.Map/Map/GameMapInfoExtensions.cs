// <copyright file="GameMapInfoExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.Map;

using System.IO;
using HNMO.GameLogic;
using HNMO.Web.Shared;

/// <summary>Terrain stream and data-URL helpers for <see cref="IGameMapInfo"/> and <see cref="GameMap"/>.</summary>
public static class GameMapInfoExtensions
{
    /// <summary>Gets the PNG terrain stream for <paramref name="mapInfo"/>.</summary>
    /// <param name="mapInfo">The map info.</param>
    /// <returns>The PNG stream.</returns>
    public static Stream GetTerrainStream(this IGameMapInfo mapInfo)
    {
        ArgumentNullException.ThrowIfNull(mapInfo);
        var terrain = new GameMapTerrain(mapInfo.TerrainData);
        return terrain.ToPngStream();
    }

    /// <summary>Gets the PNG terrain stream for <paramref name="map"/>.</summary>
    /// <param name="map">The game map.</param>
    /// <returns>The PNG stream.</returns>
    public static Stream GetTerrainStream(this GameMap map)
        => Shared.GameMapTerrainExtensions.GetTerrainStream(map);

    /// <summary>Gets the base64 PNG data URL for <paramref name="mapInfo"/>.</summary>
    /// <param name="mapInfo">The map info.</param>
    /// <returns>The data URL.</returns>
    public static string GetTerrainString(this IGameMapInfo mapInfo)
    {
        ArgumentNullException.ThrowIfNull(mapInfo);
        var terrain = new GameMapTerrain(mapInfo.TerrainData);
        return terrain.ToPngDataUrl();
    }
}
