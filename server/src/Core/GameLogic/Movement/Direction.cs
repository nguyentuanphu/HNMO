// <copyright file="Direction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The directions of the isometric view.
/// </summary>
public enum Direction
{
    /// <summary>No direction.</summary>
    Undefined,

    /// <summary>X and Y decrease.</summary>
    West,

    /// <summary>Y decreases.</summary>
    SouthWest,

    /// <summary>X increases and Y decreases.</summary>
    South,

    /// <summary>X increases.</summary>
    SouthEast,

    /// <summary>X and Y increase.</summary>
    East,

    /// <summary>Y increases.</summary>
    NorthEast,

    /// <summary>X decreases and Y increases.</summary>
    North,

    /// <summary>X decreases.</summary>
    NorthWest,
}
