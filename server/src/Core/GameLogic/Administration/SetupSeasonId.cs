// <copyright file="SetupSeasonId.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Selectable server seasons in the host setup wizard.</summary>
public enum SetupSeasonId
{
    /// <summary>Season 6 Episode 3 (playable).</summary>
    Season63 = 0,

    /// <summary>Season 9 (playable; requires Season 9 data pack).</summary>
    Season9 = 1,

    /// <summary>Classic mode (playable; locks auto-play off).</summary>
    Classic = 2,

    /// <summary>Arena mode (requires another playable season).</summary>
    Arena = 3,
}
