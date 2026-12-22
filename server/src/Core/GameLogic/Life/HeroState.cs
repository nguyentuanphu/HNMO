// <copyright file="HeroState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The hero state of a character. The order matters: the states above <see cref="Normal"/> belong to outlaw points.
/// </summary>
public enum HeroState
{
    /// <summary>The state New, which does not change with time.</summary>
    New,

    /// <summary>The first hero state, which turns into <see cref="LightHero"/> with time.</summary>
    Hero,

    /// <summary>The second hero state, which turns into <see cref="Normal"/> with time.</summary>
    LightHero,

    /// <summary>The state without outlaw points.</summary>
    Normal,

    /// <summary>The first outlaw stage.</summary>
    PlayerKillWarning,

    /// <summary>The second outlaw stage.</summary>
    PlayerKiller1stStage,

    /// <summary>The third outlaw stage, a murderer.</summary>
    PlayerKiller2ndStage,
}
