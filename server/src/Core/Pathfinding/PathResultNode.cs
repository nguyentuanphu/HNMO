// <copyright file="PathResultNode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Represents a single step in a computed path together with the preceding point.
/// </summary>
public struct PathResultNode : IEquatable<PathResultNode>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PathResultNode"/> struct.
    /// </summary>
    /// <param name="point">The destination coordinate of this step.</param>
    /// <param name="previousPoint">The preceding coordinate on the path.</param>
    public PathResultNode(Point point, Point previousPoint)
    {
        this.Point = point;
        this.PreviousPoint = previousPoint;
    }

    /// <summary>
    /// Gets or sets the destination point of this step.
    /// </summary>
    public Point Point { get; set; }

    /// <summary>
    /// Gets or sets the preceding point on the path.
    /// </summary>
    public Point PreviousPoint { get; set; }

    /// <summary>
    /// Gets the X coordinate of <see cref="Point"/>.
    /// </summary>
    public readonly byte X => this.Point.X;

    /// <summary>
    /// Gets the Y coordinate of <see cref="Point"/>.
    /// </summary>
    public readonly byte Y => this.Point.Y;

    /// <summary>
    /// Compares two path nodes for equality.
    /// </summary>
    /// <param name="left">The first node.</param>
    /// <param name="right">The second node.</param>
    /// <returns><c>true</c> if both points match; otherwise, <c>false</c>.</returns>
    public static bool operator ==(PathResultNode left, PathResultNode right)
        => left.Equals(right);

    /// <summary>
    /// Compares two path nodes for inequality.
    /// </summary>
    /// <param name="left">The first node.</param>
    /// <param name="right">The second node.</param>
    /// <returns><c>true</c> if either point differs; otherwise, <c>false</c>.</returns>
    public static bool operator !=(PathResultNode left, PathResultNode right)
        => !left.Equals(right);

    /// <inheritdoc />
    public readonly bool Equals(PathResultNode other)
        => this.Point == other.Point && this.PreviousPoint == other.PreviousPoint;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj)
        => obj is PathResultNode other && this.Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
        => HashCode.Combine(this.Point, this.PreviousPoint);

    /// <inheritdoc />
    public override readonly string ToString()
        => $"{this.PreviousPoint} -> {this.Point}";
}
