// <copyright file="EndgameSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

/// <summary>Identifies optional endgame progression systems gated behind explicit realm configuration.</summary>
public enum EndgameSystem
{
    /// <summary>Runes progression system.</summary>
    Runes = 0,

    /// <summary>Talents progression system.</summary>
    Talents = 1,

    /// <summary>Crowns progression system.</summary>
    Crowns = 2,

    /// <summary>Rebirth progression system.</summary>
    Rebirth = 3,
}
