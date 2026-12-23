// <copyright file="DuelState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The states of a duel.</summary>
/// <remarks>Unconfirmed: the order of the names, and whether there are more.</remarks>
public enum DuelState
{
    /// <summary>No state.</summary>
    Undefined,

    /// <summary>The other player was asked.</summary>
    DuelRequested,

    /// <summary>The other player has refused.</summary>
    DuelRefused,

    /// <summary>The other player has accepted, and the fight begins soon.</summary>
    DuelAccepted,

    /// <summary>The duel couldn't start.</summary>
    DuelStartFailed,

    /// <summary>The two are fighting.</summary>
    DuelStarted,

    /// <summary>The duel has ended before somebody could win.</summary>
    DuelCancelled,

    /// <summary>Somebody has won.</summary>
    DuelFinished,
}
