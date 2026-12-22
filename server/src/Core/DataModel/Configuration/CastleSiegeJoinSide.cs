// <copyright file="CastleSiegeJoinSide.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The sides of the castle siege.
/// </summary>
public enum CastleSiegeJoinSide : byte
{
    /// <summary>No side.</summary>
    None = 0,

    /// <summary>The defense.</summary>
    Defense = 1,

    /// <summary>The first attack.</summary>
    Attack1 = 2,

    /// <summary>The second attack.</summary>
    Attack2 = 3,

    /// <summary>The third attack.</summary>
    Attack3 = 4,
}
