// <copyright file="TerrainBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Builds terrain data tile by tile.
/// </summary>
internal sealed class TerrainBuilder
{
    private readonly byte[] _data = new byte[3 + (256 * 256)];

    public static TerrainBuilder Filled(byte flags)
    {
        var builder = new TerrainBuilder();
        builder._data.AsSpan(3).Fill(flags);
        return builder;
    }

    public TerrainBuilder Set(int x, int y, byte flags)
    {
        this._data[3 + (y * 256) + x] = flags;
        return this;
    }

    public GameMapTerrain Build() => new(this._data);
}
