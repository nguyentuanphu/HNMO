// <copyright file="CastleSiegeCommandType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The commands of a guild master in the castle siege.
/// </summary>
public enum CastleSiegeCommandType : byte
{
    /// <summary>Attack a place.</summary>
    Attack = 0,

    /// <summary>Defend a place.</summary>
    Defend = 1,

    /// <summary>Wait at a place.</summary>
    Wait = 2,
}
