// <copyright file="CombatantKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What takes part in a fight.
/// </summary>
public enum CombatantKind
{
    /// <summary>Anything else.</summary>
    Other,

    /// <summary>A player.</summary>
    Player,

    /// <summary>A monster which a player summoned.</summary>
    SummonedMonster,

    /// <summary>The raven of a dark lord.</summary>
    DarkRaven,
}
