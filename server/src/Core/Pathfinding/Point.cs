// <copyright file="Point.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Runtime.InteropServices;

/// <summary>
/// Represents a 2D grid coordinate with 8-bit unsigned components (0..255).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1, Size = 2)]
public struct Point : IEquatable<Point>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Point"/> struct.
    /// </summary>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    public Point(byte x, byte y)
    {
        this.X = x;
        this.Y = y;
    }

    /// <summary>
    /// Gets or sets the X coordinate.
    /// </summary>
    public byte X { get; set; }

    /// <summary>
    /// Gets or sets the Y coordinate.
    /// </summary>
    public byte Y { get; set; }

    /// <summary>
    /// Adds two points component-wise using wrapping byte arithmetic.
    /// </summary>
    /// <param name="left">The first point.</param>
    /// <param name="right">The second point.</param>
    /// <returns>The wrapped component-wise sum.</returns>
    public static Point operator +(Point left, Point right)
        => new(unchecked((byte)(left.X + right.X)), unchecked((byte)(left.Y + right.Y)));

    /// <summary>
    /// Subtracts the second point from the first component-wise using wrapping byte arithmetic.
    /// </summary>
    /// <param name="left">The minuend.</param>
    /// <param name="right">The subtrahend.</param>
    /// <returns>The wrapped component-wise difference.</returns>
    public static Point operator -(Point left, Point right)
        => new(unchecked((byte)(left.X - right.X)), unchecked((byte)(left.Y - right.Y)));

    /// <summary>
    /// Divides both coordinates by an integer divisor and truncates to <see cref="byte"/>.
    /// </summary>
    /// <param name="left">The dividend point.</param>
    /// <param name="divisor">The integer divisor.</param>
    /// <returns>The wrapped component-wise quotient.</returns>
    public static Point operator /(Point left, int divisor)
        => new(unchecked((byte)(left.X / divisor)), unchecked((byte)(left.Y / divisor)));

    /// <summary>
    /// Determines whether two points have equal coordinates.
    /// </summary>
    /// <param name="left">The first point.</param>
    /// <param name="right">The second point.</param>
    /// <returns><c>true</c> if both coordinates match; otherwise, <c>false</c>.</returns>
    public static bool operator ==(Point left, Point right)
        => left.X == right.X && left.Y == right.Y;

    /// <summary>
    /// Determines whether two points have different coordinates.
    /// </summary>
    /// <param name="left">The first point.</param>
    /// <param name="right">The second point.</param>
    /// <returns><c>true</c> if either coordinate differs; otherwise, <c>false</c>.</returns>
    public static bool operator !=(Point left, Point right)
        => !(left == right);

    /// <summary>
    /// Computes the Euclidean distance to another point.
    /// </summary>
    /// <param name="other">The target point.</param>
    /// <returns>The IEEE 754 Euclidean distance.</returns>
    public readonly double EuclideanDistanceTo(Point other)
    {
        double squaredSpan = this.EuclideanDistanceSquaredTo(other);
        return Math.Sqrt(squaredSpan);
    }

    /// <summary>
    /// Computes the squared Euclidean distance to another point.
    /// </summary>
    /// <param name="other">The target point.</param>
    /// <returns>The squared distance <c>dx*dx + dy*dy</c>.</returns>
    public readonly int EuclideanDistanceSquaredTo(Point other)
    {
        int horizontalSpan = other.X - this.X;
        int verticalSpan = other.Y - this.Y;
        return (horizontalSpan * horizontalSpan) + (verticalSpan * verticalSpan);
    }

    /// <inheritdoc />
    public readonly bool Equals(Point other)
        => this.X == other.X && this.Y == other.Y;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj)
        => obj is Point other && this.Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode()
        => (this.X << 8) | this.Y;

    /// <inheritdoc />
    public override readonly string ToString()
        => $"{this.X}, {this.Y}";
}
