// <copyright file="SeasonNineEventPhase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonNine.Events;

/// <summary>Lifecycle phase for a Season 9 event instance.</summary>
public enum SeasonNineEventPhase
{
    /// <summary>Not running.</summary>
    Idle,

    /// <summary>Open for player or guild registration.</summary>
    Registering,

    /// <summary>Battle in progress.</summary>
    Active,

    /// <summary>Completed and awaiting reset or next schedule.</summary>
    Ended,
}
