// <copyright file="BotTestEventState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// How far an event of a test run is.
/// </summary>
public enum BotTestEventState
{
    /// <summary>It has no part for the level of the bots, or needs more of them.</summary>
    NotPossible,

    /// <summary>The bots go in, and it begins soon.</summary>
    Waiting,

    /// <summary>It is played.</summary>
    Playing,

    /// <summary>It is over, as it should be.</summary>
    Finished,

    /// <summary>Something went wrong; the list of faults says what.</summary>
    Failed,
}
