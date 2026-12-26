// <copyright file="MapPlaceTerrain.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.EasyForm;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Web.Shared.Components.GamePictures;

/// <summary>
/// The terrain of a map for choosing a place on it: the same picture as in the map editor, and the same walk rules as
/// in the game. It is read once for each terrain, because a page can have many places on the same map.
/// </summary>
public sealed class MapPlaceTerrain
{
    private static readonly ConditionalWeakTable<byte[], MapPlaceTerrain> Known = new();

    private readonly GameMapTerrain _terrain;
    private readonly Lazy<string> _picture;

    private MapPlaceTerrain(byte[] terrainData)
    {
        this._terrain = new GameMapTerrain(terrainData);
        this._picture = new Lazy<string>(() => this._terrain.ToPngDataUrl());
    }

    /// <summary>Gets the picture of the map as data url. X runs from the top to the bottom, Y from the left to the right.</summary>
    public string Picture => this._picture.Value;

    /// <summary>Gets the game's top-down picture for <paramref name="mapNumber"/> when available, otherwise the generated terrain picture.</summary>
    /// <param name="mapNumber">The map number.</param>
    /// <returns>The image URL.</returns>
    public string PictureFor(int mapNumber) =>
        GamePictureSheets.MapFileNumber(mapNumber) is { } file
            ? FormattableString.Invariant($"_content/HNMO.Web.Shared/img/game/map_{file}.webp")
            : this.Picture;

    /// <summary>Gets the terrain of a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The terrain; <see langword="null"/> when the game data has none for this map.</returns>
    public static MapPlaceTerrain? Of(GameMapDefinition? map) =>
        map?.TerrainData is { Length: > 3 } data ? Known.GetValue(data, terrainData => new MapPlaceTerrain(terrainData)) : null;

    /// <summary>Gets what is on a field.</summary>
    /// <param name="x">The first number.</param>
    /// <param name="y">The second number.</param>
    /// <returns>The state.</returns>
    public MapFieldState GetState(byte x, byte y)
    {
        if (this._terrain.WalkMap[x, y])
        {
            return this._terrain.SafezoneMap[x, y] ? MapFieldState.SafeZone : MapFieldState.Free;
        }

        var attributes = this._terrain.AttributeMap[x, y];
        if ((attributes & (byte)TerrainAttributeType.NoGround) != 0)
        {
            return MapFieldState.NoGround;
        }

        return (attributes & (byte)TerrainAttributeType.Water) != 0 ? MapFieldState.Water : MapFieldState.Wall;
    }

    /// <summary>Determines whether a field can be chosen.</summary>
    /// <param name="x">The first number.</param>
    /// <param name="y">The second number.</param>
    /// <param name="allowSafeZone">Whether the safe zone counts.</param>
    /// <returns><see langword="true"/>, if it can be chosen.</returns>
    public bool IsAllowed(byte x, byte y, bool allowSafeZone) =>
        this.GetState(x, y) is var state && (state == MapFieldState.Free || (allowSafeZone && state == MapFieldState.SafeZone));

    /// <summary>Determines whether an area has at least one field which can be chosen.</summary>
    /// <param name="area">The area.</param>
    /// <param name="allowSafeZone">Whether the safe zone counts.</param>
    /// <returns><see langword="true"/>, if there is one.</returns>
    public bool HasAllowedField(MapPlace area, bool allowSafeZone)
    {
        var sorted = area.Sorted;
        for (int x = sorted.X; x <= sorted.X2; x++)
        {
            for (int y = sorted.Y; y <= sorted.Y2; y++)
            {
                if (this.IsAllowed((byte)x, (byte)y, allowSafeZone))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
