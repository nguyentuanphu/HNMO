// <copyright file="DuelStartResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>
/// The results of asking for a duel.
/// </summary>
public enum DuelStartResult
{
    /// <summary>No result.</summary>
    Undefined,

    /// <summary>The duel starts.</summary>
    Success,

    /// <summary>The other player has refused.</summary>
    Refused,

    /// <summary>It failed.</summary>
    FailedByError,

    /// <summary>The level of a player is too low.</summary>
    FailedByTooLowLevel,

    /// <summary>There is no free room.</summary>
    FailedByNoFreeRoom,

    /// <summary>A player has too little money.</summary>
    FailedByNotEnoughMoney,
}
