// <copyright file="CastleSiegeNpcOperationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The results of buying, repairing, upgrading and using structures of the castle.
/// </summary>
public enum CastleSiegeNpcOperationResult : byte
{
    /// <summary>It failed.</summary>
    Failed = 0,

    /// <summary>It succeeded.</summary>
    Success = 1,

    /// <summary>The player isn't allowed to.</summary>
    NotAuthorized = 2,

    /// <summary>There is too little money.</summary>
    InsufficientMoney = 3,

    /// <summary>Something else is missing.</summary>
    RequirementNotMet = 4,

    /// <summary>There is no such upgrade.</summary>
    InvalidUpgradeType = 5,

    /// <summary>The upgrade can't have this level.</summary>
    InvalidUpgradeValue = 6,

    /// <summary>There is no such structure.</summary>
    NpcNotFound = 7,
}
