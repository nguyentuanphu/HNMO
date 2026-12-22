// <copyright file="StopVerdict.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What follows when a client reports where its character stopped.
/// </summary>
public enum StopVerdict
{
    /// <summary>Nothing changes.</summary>
    Ignore,

    /// <summary>The walk ends at the reported tile. The others are told, but not the player.</summary>
    TakeOver,

    /// <summary>A walk ends where the server sees the character. Everybody is told, also the player.</summary>
    CorrectClient,
}
