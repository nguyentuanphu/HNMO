// <copyright file="NpcObjectKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The kinds of monsters and NPCs.
/// </summary>
public enum NpcObjectKind
{
    /// <summary>A monster.</summary>
    Monster = 0,

    /// <summary>A passive NPC.</summary>
    PassiveNpc = 1,

    /// <summary>A guard.</summary>
    Guard = 2,

    /// <summary>A trap.</summary>
    Trap = 3,

    /// <summary>A gate.</summary>
    Gate = 4,

    /// <summary>A statue.</summary>
    Statue = 5,

    /// <summary>A soccer ball.</summary>
    SoccerBall = 6,

    /// <summary>A destructible object.</summary>
    Destructible = 7,
}
