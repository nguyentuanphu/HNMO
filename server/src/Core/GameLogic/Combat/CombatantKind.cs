// <copyright file="CombatantKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The kinds of attackers and defenders, as far as the rules of hits differ.
/// </summary>
public enum CombatantKind
{
    /// <summary>A player.</summary>
    Player,

    /// <summary>A pet which attacks for its owner, such as the dark raven.</summary>
    Pet,

    /// <summary>A monster which a player summoned.</summary>
    SummonedMonster,

    /// <summary>Any other monster. Unconfirmed: also guards and everything else which none of the other kinds describes.</summary>
    Monster,

    /// <summary>A trap.</summary>
    Trap,

    /// <summary>A gate or a statue of the castle siege.</summary>
    SiegeStructure,
}
