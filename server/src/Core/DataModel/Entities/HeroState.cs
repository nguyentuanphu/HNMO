// <copyright file="HeroState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The hero states of a character.
/// </summary>
public enum HeroState
{
    /// <summary>New.</summary>
    New = 0,

    /// <summary>Hero.</summary>
    Hero = 1,

    /// <summary>Light hero.</summary>
    LightHero = 2,

    /// <summary>Normal.</summary>
    Normal = 3,

    /// <summary>Player kill warning.</summary>
    PlayerKillWarning = 4,

    /// <summary>Player killer, first stage.</summary>
    PlayerKiller1stStage = 5,

    /// <summary>Player killer, second stage.</summary>
    PlayerKiller2ndStage = 6,
}
