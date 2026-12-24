// <copyright file="DoppelgangerPathArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.Pathfinding;

/// <summary>A part of the way.</summary>
/// <remarks>The lower bounds don't belong to it, the upper ones do.</remarks>
public class DoppelgangerPathArea
{
    /// <summary>Gets or sets the column before the first one.</summary>
    public byte X1 { get; set; }

    /// <summary>Gets or sets the row before the first one.</summary>
    public byte Y1 { get; set; }

    /// <summary>Gets or sets the last column.</summary>
    public byte X2 { get; set; }

    /// <summary>Gets or sets the last row.</summary>
    public byte Y2 { get; set; }

    /// <summary>Checks whether a tile belongs to it.</summary>
    /// <param name="point">The tile.</param>
    /// <returns><c>true</c> if it does.</returns>
    public bool Contains(Point point) => point.X > this.X1 && point.X <= this.X2 && point.Y > this.Y1 && point.Y <= this.Y2;

    /// <summary>Gets the tiles which belong to it.</summary>
    /// <returns>The first and the last column and row.</returns>
    public TileArea GetTiles() => new((byte)Math.Min(this.X2, this.X1 + 1), (byte)Math.Min(this.Y2, this.Y1 + 1), this.X2, this.Y2);

    /// <summary>Gets the tile to which monsters go.</summary>
    /// <param name="terrain">The terrain.</param>
    /// <returns>The middle; the first walkable tile if nobody can walk there; <c>null</c> if there is none.</returns>
    /// <remarks>The middle is the one between the two bounds, rounded down. Because the lower one doesn't belong to the area, it's a tile lower than the true middle of an odd number of tiles.</remarks>
    public Point? GetTarget(GameMapTerrain terrain)
    {
        var tiles = this.GetTiles();
        var middle = new Point((byte)(this.X1 + ((this.X2 - this.X1) / 2)), (byte)(this.Y1 + ((this.Y2 - this.Y1) / 2)));
        return terrain.WalkMap[middle.X, middle.Y] ? middle : terrain.GetWalkableCoordinate(tiles);
    }
}
