// <copyright file="WarpLevelRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The level which a character needs for a warp.
/// </summary>
public static class WarpLevelRules
{
    /// <summary>The reduction in percent for magic gladiators, dark lords and rage fighters.</summary>
    public const int SpecialClassReduction = 33;

    private const int FixedRequirement = 400;

    /// <summary>Gets the reduction of a class family.</summary>
    /// <param name="family">The class family.</param>
    /// <returns>The reduction in percent.</returns>
    public static int GetReduction(CharacterFamily family)
        => family is CharacterFamily.MagicGladiator or CharacterFamily.DarkLord or CharacterFamily.RageFighter ? SpecialClassReduction : 0;

    /// <summary>Gets the level which a character really needs. A requirement of exactly 400 is never reduced.</summary>
    /// <param name="requirement">The level requirement of the warp.</param>
    /// <param name="reduction">The reduction in percent.</param>
    /// <returns>The needed level.</returns>
    public static int GetEffectiveRequirement(int requirement, int reduction)
        => requirement == FixedRequirement || reduction <= 0 ? requirement : requirement * (100 - reduction) / 100;
}
