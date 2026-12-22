// <copyright file="MoveType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// The ways of moving.
/// </summary>
public enum MoveType
{
    /// <summary>Walking step by step.</summary>
    Walk,

    /// <summary>Moving at once.</summary>
    Instant,

    /// <summary>Teleporting.</summary>
    Teleport,
}
