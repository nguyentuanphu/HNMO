// <copyright file="RegenerationRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The base rates for <see cref="RegenerationRule"/>.
/// </summary>
/// <param name="Multiplier">The share of the maximum.</param>
/// <param name="Absolute">The additional amount.</param>
public readonly record struct RegenerationRates(float Multiplier, float Absolute = 0)
{
    /// <summary>Gets the rates for mana.</summary>
    /// <param name="isResting">Whether the player rests.</param>
    /// <returns>The rates.</returns>
    public static RegenerationRates ForMana(bool isResting) => new(isResting ? 0.037f + 0.03f : 0.037f);

    /// <summary>Gets the rates for health.</summary>
    /// <param name="isResting">Whether the player rests.</param>
    /// <returns>The rates.</returns>
    public static RegenerationRates ForHealth(bool isResting) => new(isResting ? 0.03f : 0);

    /// <summary>Gets the rates for ability.</summary>
    /// <param name="family">The class family.</param>
    /// <param name="isInSafezone">Whether the player is in a safe zone.</param>
    /// <returns>The rates.</returns>
    public static RegenerationRates ForAbility(CharacterFamily family, bool isInSafezone)
        => new(family == CharacterFamily.DarkKnight ? 0.05f : 0.03f, isInSafezone ? 5 : 2);

    /// <summary>Gets the rates for the shield. They have no effect on a character whose maximum shield is 0.</summary>
    /// <param name="hiatus">The seconds without a disturbance of the shield recovery.</param>
    /// <returns>The rates.</returns>
    public static RegenerationRates ForShield(float hiatus) => new(100f * (1f / 75000f) * ShieldRecoveryCounter.GetRampFactor(hiatus));
}
