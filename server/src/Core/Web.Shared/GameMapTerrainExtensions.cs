// <copyright file="GameMapTerrainExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.IO;
using HNMO.GameLogic;

/// <summary>Terrain PNG rendering helpers for <see cref="GameMapTerrain"/> and <see cref="GameMap"/>.</summary>
public static class GameMapTerrainExtensions
{
    private const int MapSize = 256;

    /// <summary>Renders <paramref name="terrain"/> as a 256x256 RGB8 PNG byte array.</summary>
    /// <param name="terrain">The map terrain.</param>
    /// <returns>The PNG bytes.</returns>
    public static byte[] ToPng(this GameMapTerrain terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        var pixels = new byte[MapSize * MapSize * 3];
        var offset = 0;
        for (var y = 0; y < MapSize; y++)
        {
            for (var x = 0; x < MapSize; x++)
            {
                if (terrain.SafezoneMap[y, x])
                {
                    pixels[offset++] = 128;
                    pixels[offset++] = 128;
                    pixels[offset++] = 128;
                }
                else if (terrain.WalkMap[y, x])
                {
                    pixels[offset++] = 80;
                    pixels[offset++] = 200;
                    pixels[offset++] = 80;
                }
                else
                {
                    offset += 3;
                }
            }
        }

        return SimplePngEncoder.EncodeRgb(MapSize, MapSize, pixels);
    }

    /// <summary>Renders <paramref name="terrain"/> as a reset <see cref="MemoryStream"/> containing PNG bytes.</summary>
    /// <param name="terrain">The map terrain.</param>
    /// <returns>The PNG memory stream.</returns>
    public static MemoryStream ToPngStream(this GameMapTerrain terrain)
        => new(terrain.ToPng());

    /// <summary>Renders <paramref name="terrain"/> as a <c>data:image/png;base64,...</c> URL.</summary>
    /// <param name="terrain">The map terrain.</param>
    /// <returns>The data URL.</returns>
    public static string ToPngDataUrl(this GameMapTerrain terrain)
        => $"data:image/png;base64,{Convert.ToBase64String(terrain.ToPng())}";

    /// <summary>Gets the PNG terrain stream for <paramref name="map"/>.</summary>
    /// <param name="map">The game map.</param>
    /// <returns>The PNG stream.</returns>
    public static Stream GetTerrainStream(this GameMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return map.Terrain.ToPngStream();
    }
}
