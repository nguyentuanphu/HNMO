// <copyright file="CastleSiegeCrownAccessState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The states of taking the crown.
/// </summary>
public enum CastleSiegeCrownAccessState : byte
{
    /// <summary>The attempt has begun.</summary>
    Attempt = 0,

    /// <summary>It succeeded.</summary>
    Success = 1,

    /// <summary>It failed.</summary>
    Fail = 2,
}
