// <copyright file="GameMapTerrain.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Pathfinding;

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
    private const byte WalkableGridValue = 0x01;
    private const byte SafezoneGridValue = 0x80;
    private const int AttemptsNearPoint = 21;

    private readonly bool[,] _openedSafezones = new bool[SideLength, SideLength];
    private Point[] _openTiles = [];
    private Point? _firstSafeTile;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameMapTerrain"/> class.
    /// </summary>
    /// <param name="terrainData">The content of the terrain file; <c>null</c> opens about the first half of the map.</param>
    public GameMapTerrain(byte[]? terrainData)
    {
        this.LoadTerrainData(terrainData);
    }

    /// <summary>Gets the flags of the tiles, indexed by X and Y. A tile which the data doesn't cover has none.</summary>
    public byte[,] AttributeMap { get; } = new byte[SideLength, SideLength];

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
        Array.Clear(this.AttributeMap);
        Array.Clear(this._openedSafezones);
        for (var i = 0; i < tiles.Length; i++)
        {
            this.AttributeMap[i % SideLength, (i / SideLength) % SideLength] = tiles[i];
        }

        var openTiles = new List<Point>();
        this._firstSafeTile = null;
        for (var x = 0; x < SideLength; x++)
        {
            for (var y = 0; y < SideLength; y++)
            {
                var isCovered = (y * SideLength) + x < tiles.Length;
                var isSafe = this.AttributeMap[x, y] == SafezoneFlag;
                this.SafezoneMap[x, y] = isSafe;
                this.SetWalkable(x, y, isCovered && this.HasOnlyWalkableFlags(x, y));
                if (isSafe)
                {
                    this._firstSafeTile ??= new((byte)x, (byte)y);
                }
                else if (this.WalkMap[x, y])
                {
                    openTiles.Add(new((byte)x, (byte)y));
                }
            }
        }

        this._openTiles = openTiles.ToArray();
    }

    /// <summary>Selects a random walkable tile outside of the safezone.</summary>
    /// <param name="randomizer">The random source; by default the static one.</param>
    /// <returns>The tile, or <c>null</c> (without a draw) when there is none.</returns>
    public Point? RandomWalkableCoordinate(IRandomizer? randomizer = null)
    {
        return this._openTiles.Length == 0 ? null : this._openTiles.SelectRandom(randomizer);
    }

    /// <summary>Selects a random walkable tile of an area.</summary>
    /// <remarks>Unconfirmed: one draw selects among all walkable tiles, also those of the safezone.</remarks>
    /// <param name="area">The area.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    /// <returns>The tile, or <c>null</c> (without a draw) when none of its tiles is walkable.</returns>
    public Point? RandomWalkableCoordinate(TileArea area, IRandomizer? randomizer = null)
    {
        var tiles = new List<Point>();
        for (int x = area.X1; x <= area.X2; x++)
        {
            for (int y = area.Y1; y <= area.Y2; y++)
            {
                if (this.WalkMap[x, y])
                {
                    tiles.Add(new((byte)x, (byte)y));
                }
            }
        }

        return tiles.Count == 0 ? null : tiles.SelectRandom(randomizer);
    }

    /// <summary>
    /// Gets the first walkable tile, ordered by X and then Y. Tiles in the safezone are preferred.
    /// </summary>
    /// <returns>The tile, or <c>null</c> when no tile is walkable.</returns>
    public Point? AnyWalkableCoordinate()
    {
        return this._firstSafeTile ?? (this._openTiles.Length == 0 ? null : this._openTiles[0]);
    }

    /// <summary>Gets the first walkable tile of an area, ordered by X and then Y.</summary>
    /// <param name="area">The area.</param>
    /// <returns>The tile, or <c>null</c> when there is no area or none of its tiles is walkable.</returns>
    public Point? GetWalkableCoordinate(TileArea? area)
    {
        if (area is not { } tiles)
        {
            return null;
        }

        for (int x = tiles.X1; x <= tiles.X2; x++)
        {
            for (int y = tiles.Y1; y <= tiles.Y2; y++)
            {
                if (this.WalkMap[x, y])
                {
                    return new((byte)x, (byte)y);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Selects a random walkable tile near a point. Each attempt draws X and then Y. The column and row 255 are never drawn,
    /// unless they are the lower limit.
    /// </summary>
    /// <param name="point">The point.</param>
    /// <param name="maximumRadius">The largest distance in each direction.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    /// <returns>The tile, or the point itself when no attempt finds a walkable tile.</returns>
    public Point GetRandomCoordinate(Point point, byte maximumRadius, IRandomizer? randomizer = null)
    {
        randomizer ??= Rand.GetRandomizer();
        for (var attempt = 0; attempt < AttemptsNearPoint; attempt++)
        {
            var x = DrawNear(point.X);
            var y = DrawNear(point.Y);
            if (this.WalkMap[x, y])
            {
                return new((byte)x, (byte)y);
            }
        }

        return point;

        int DrawNear(byte center)
        {
            return randomizer.NextInt(Math.Max(0, center - maximumRadius), Math.Min(SideLength - 1, center + maximumRadius + 1));
        }
    }

    /// <summary>
    /// Changes one tile while the map runs. The safezone and the tiles of <see cref="RandomWalkableCoordinate"/> and
    /// <see cref="AnyWalkableCoordinate"/> stay as they were loaded.
    /// </summary>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="flags">The flags to set or to remove.</param>
    /// <param name="isSet">Whether the flags are set.</param>
    /// <param name="opensTile">Whether a removal clears all flags except the one of the safezone.</param>
    public void ApplyTerrainAttribute(byte x, byte y, byte flags, bool isSet, bool opensTile = false)
    {
        var current = this.AttributeMap[x, y];
        this.AttributeMap[x, y] = (isSet, opensTile) switch
        {
            (true, _) => (byte)(current | flags),
            (false, true) => (byte)(current & SafezoneFlag),
            _ => (byte)(current & ~flags),
        };
        if ((current & SafezoneFlag) != (this.AttributeMap[x, y] & SafezoneFlag))
        {
            this._openedSafezones[x, y] = !isSet;
        }

        this.SetWalkable(x, y, this.HasOnlyWalkableFlags(x, y));
    }

    /// <summary>Determines whether nobody can be attacked on a tile.</summary>
    /// <param name="point">The tile.</param>
    /// <returns><c>true</c> if it was loaded as a safezone, and no event has taken that away.</returns>
    /// <remarks>Unconfirmed: that an event can take it away. Otherwise nobody could fight in a chaos castle.</remarks>
    public bool IsSafe(Point point) => this.SafezoneMap[point.X, point.Y] && !this._openedSafezones[point.X, point.Y];

    /// <summary>Determines whether walls block the straight line between two tiles.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The second tile.</param>
    /// <returns><c>true</c> if one tile can be seen from the other. The order of the tiles does not matter.</returns>
    public bool HasLineOfSight(Point from, Point to)
    {
        if (Math.Abs(to.X - from.X) <= 1 && Math.Abs(to.Y - from.Y) <= 1)
        {
            return true;
        }

        // Always walk the line in the same direction, because rounding could select other tiles on the way back.
        var (start, target) = to.X < from.X ? (to, from) : (from, to);
        int x = start.X, y = start.Y;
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
            if (isDiagonal && this.BlocksSight(previousX, y) && this.BlocksSight(x, previousY))
            {
                return false;
            }

            if (x == target.X && y == target.Y)
            {
                return true;
            }

            if (this.BlocksSight(x, y))
            {
                return false;
            }
        }
    }

    private bool BlocksSight(int x, int y) => (this.AttributeMap[x, y] & WallFlag) != 0;

    private bool HasOnlyWalkableFlags(int x, int y) => (this.AttributeMap[x, y] & ~SafezoneFlag) == 0;

    private void SetWalkable(int x, int y, bool isWalkable)
    {
        this.WalkMap[x, y] = isWalkable;
        this.AIgrid[x, y] = (byte)((isWalkable ? WalkableGridValue : 0) | (this.SafezoneMap[x, y] ? SafezoneGridValue : 0));
    }
}
