// <copyright file="CastleSiegeRequestResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The results of other requests at the castle.
/// </summary>
public enum CastleSiegeRequestResult : byte
{
    /// <summary>It failed.</summary>
    Failed = 0,

    /// <summary>It succeeded.</summary>
    Success = 1,

    /// <summary>The player isn't allowed to.</summary>
    NotAuthorized = 2,
}
