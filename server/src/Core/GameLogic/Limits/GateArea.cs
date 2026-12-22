// <copyright file="GateArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.Pathfinding;

/// <summary>The entrance of a gate.</summary>
/// <param name="X1">The lowest x-coordinate.</param>
/// <param name="Y1">The lowest y-coordinate.</param>
/// <param name="X2">The highest x-coordinate.</param>
/// <param name="Y2">The highest y-coordinate.</param>
public readonly record struct GateArea(byte X1, byte Y1, byte X2, byte Y2)
{
    private const int Tolerance = 12;

    /// <summary>Determines whether a position is near enough to enter the gate.</summary>
    /// <param name="position">The position which the client sent.</param>
    /// <returns><c>true</c>, if the gate can be entered from there.</returns>
    public bool IsInReach(Point position)
        => position.X >= this.X1 - Tolerance && position.X <= this.X2 + Tolerance
            && position.Y >= this.Y1 - Tolerance && position.Y <= this.Y2 + Tolerance;
}
