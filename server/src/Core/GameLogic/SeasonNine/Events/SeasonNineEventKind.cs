// <copyright file="SeasonNineEventKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonNine.Events;

/// <summary>The four remaining Season 9 realm events coordinated by <see cref="SeasonNineEventsPlugIn"/>.</summary>
public enum SeasonNineEventKind
{
    /// <summary>Acheron Guardian obelisk defense event (map 91).</summary>
    AcheronGuardian,

    /// <summary>Arca Battle guild obelisk conflict event.</summary>
    ArcaBattle,

    /// <summary>Chaos Castle Survival elimination event.</summary>
    ChaosCastleSurvival,

    /// <summary>Tormented Square team survival event.</summary>
    TormentedSquare,
}
