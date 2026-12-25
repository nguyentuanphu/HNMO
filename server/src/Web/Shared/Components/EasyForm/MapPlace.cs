// <copyright file="MapPlace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.EasyForm;

/// <summary>A field of a map, or an area between two of its corners.</summary>
/// <param name="X">The first number of the place, as the game shows it under the map.</param>
/// <param name="Y">The second number of the place.</param>
/// <param name="X2">The first number of the other corner; the same as <paramref name="X"/> for a single field.</param>
/// <param name="Y2">The second number of the other corner; the same as <paramref name="Y"/> for a single field.</param>
public readonly record struct MapPlace(byte X, byte Y, byte X2, byte Y2)
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MapPlace"/> struct for a single field.
    /// </summary>
    /// <param name="x">The first number.</param>
    /// <param name="y">The second number.</param>
    public MapPlace(byte x, byte y)
        : this(x, y, x, y)
    {
    }

    /// <summary>Gets the whole map.</summary>
    public static MapPlace WholeMap { get; } = new(0, 0, 255, 255);

    /// <summary>Gets the same area with the smaller numbers first.</summary>
    public MapPlace Sorted => new(Math.Min(this.X, this.X2), Math.Min(this.Y, this.Y2), Math.Max(this.X, this.X2), Math.Max(this.Y, this.Y2));

    /// <summary>Gets the number of steps from a field to this place; 0 inside of it.</summary>
    /// <param name="x">The first number of the field.</param>
    /// <param name="y">The second number of the field.</param>
    /// <returns>The steps.</returns>
    public int StepsFrom(byte x, byte y)
    {
        var area = this.Sorted;
        return Math.Max(Math.Max(area.X - x, x - area.X2), Math.Max(Math.Max(area.Y - y, y - area.Y2), 0));
    }
}
