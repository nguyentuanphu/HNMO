// <copyright file="GameMapTerrain.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The walkable, safe and sight-blocking tiles of a map of 256 x 256 tiles.
/// </summary>
public class GameMapTerrain
{
    /// <summary>The number of tiles along each side of a map.</summary>
    public const int SideLength = 256;

    private const int HeaderLength = 3;
    private const int OpenTilesWithoutData = 32_767;
    private const byte SafezoneFlag = 0x01;
    private const byte WallFlag = 0x04;
    private const byte UncoveredTile = 0x02;
    private const byte WalkableGridValue = 0x01;
    private const byte SafezoneGridValue = 0x80;

    private readonly bool[,] _blocksSight = new bool[SideLength, SideLength];
    private (byte X, byte Y)[] _openTiles = [];
    private (byte X, byte Y)? _firstSafeTile;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameMapTerrain"/> class.
    /// </summary>
    /// <param name="terrainData">The content of the terrain file; <c>null</c> opens about the first half of the map.</param>
    public GameMapTerrain(byte[]? terrainData)
    {
        this.LoadTerrainData(terrainData);
    }

    /// <summary>Gets the safezone tiles, indexed by X and Y.</summary>
    public bool[,] SafezoneMap { get; } = new bool[SideLength, SideLength];

    /// <summary>Gets the walkable tiles, indexed by X and Y.</summary>
    public bool[,] WalkMap { get; } = new bool[SideLength, SideLength];

    /// <summary>
    /// Gets the grid for path finding, indexed by X and Y: 1 for a walkable tile, plus 128 for a safezone tile.
    /// </summary>
    public byte[,] AIgrid { get; } = new byte[SideLength, SideLength];

    /// <summary>Replaces the terrain.</summary>
    /// <param name="terrainData">
    /// The content of the terrain file: a header of 3 bytes, then one byte per tile, row by row. Tiles without a byte are
    /// neither walkable nor safe, but they don't block sight. Surplus bytes start again at the first tile and replace it.
    /// <c>null</c> opens the first 32,767 tiles.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">The data is shorter than its header. The terrain stays as it was.</exception>
    public void LoadTerrainData(byte[]? terrainData)
    {
        var tiles = terrainData is null ? new byte[OpenTilesWithoutData] : terrainData.AsSpan(HeaderLength);
        var flags = new byte[SideLength * SideLength];
        Array.Fill(flags, UncoveredTile);
        for (var i = 0; i < tiles.Length; i++)
        {
            flags[i % flags.Length] = tiles[i];
        }

        var openTiles = new List<(byte X, byte Y)>();
        this._firstSafeTile = null;
        for (var x = 0; x < SideLength; x++)
        {
            for (var y = 0; y < SideLength; y++)
            {
                var tile = flags[(y * SideLength) + x];
                var isSafe = tile == SafezoneFlag;
                var isWalkable = (tile & ~SafezoneFlag) == 0;
                this.SafezoneMap[x, y] = isSafe;
                this.WalkMap[x, y] = isWalkable;
                this.AIgrid[x, y] = (byte)((isWalkable ? WalkableGridValue : 0) | (isSafe ? SafezoneGridValue : 0));
                this._blocksSight[x, y] = (tile & WallFlag) != 0;
                if (isSafe)
                {
                    this._firstSafeTile ??= ((byte)x, (byte)y);
                }
                else if (isWalkable)
                {
                    openTiles.Add(((byte)x, (byte)y));
                }
            }
        }

        this._openTiles = openTiles.ToArray();
    }

    /// <summary>Selects a random walkable tile outside of the safezone.</summary>
    /// <param name="randomizer">The random source; by default the static one.</param>
    /// <returns>The tile, or <c>null</c> (without a draw) when there is none.</returns>
    public (byte X, byte Y)? RandomWalkableCoordinate(IRandomizer? randomizer = null)
    {
        return this._openTiles.Length == 0 ? null : this._openTiles.SelectRandom(randomizer);
    }

    /// <summary>
    /// Gets the first walkable tile, ordered by X and then Y. Tiles in the safezone are preferred.
    /// </summary>
    /// <returns>The tile, or <c>null</c> when no tile is walkable.</returns>
    public (byte X, byte Y)? AnyWalkableCoordinate()
    {
        return this._firstSafeTile ?? (this._openTiles.Length == 0 ? null : this._openTiles[0]);
    }

    /// <summary>Determines whether walls block the straight line between two tiles.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The second tile.</param>
    /// <returns><c>true</c> if one tile can be seen from the other. The order of the tiles does not matter.</returns>
    public bool HasLineOfSight((byte X, byte Y) from, (byte X, byte Y) to)
    {
        if (Math.Abs(to.X - from.X) <= 1 && Math.Abs(to.Y - from.Y) <= 1)
        {
            return true;
        }

        // Always walk the line in the same direction, because rounding could select other tiles on the way back.
        var ((x, y), target) = to.X < from.X ? (((int X, int Y))to, from) : (from, to);
        var width = target.X - x;
        var height = Math.Abs(target.Y - y);
        var stepY = Math.Sign(target.Y - y);
        var error = width - height;
        while (true)
        {
            var (previousX, previousY) = (x, y);
            var doubledError = 2 * error;
            if (doubledError >= -height)
            {
                error -= height;
                x++;
            }

            if (doubledError <= width)
            {
                error += width;
                y += stepY;
            }

            var isDiagonal = x != previousX && y != previousY;
            if (isDiagonal && this._blocksSight[previousX, y] && this._blocksSight[x, previousY])
            {
                return false;
            }

            if (x == target.X && y == target.Y)
            {
                return true;
            }

            if (this._blocksSight[x, y])
            {
                return false;
            }
        }
    }
}
