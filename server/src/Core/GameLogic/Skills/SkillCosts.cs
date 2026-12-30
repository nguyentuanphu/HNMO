// <copyright file="SkillCosts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>What some skills take from players.</summary>
public static class SkillCosts
{
    /// <summary>Gets the health of a party member after an Electric Spike nearby, preserving at least 1 HP so alive members never enter a sub-1 limbo.</summary>
    /// <param name="health">The health before.</param>
    /// <returns>The health after it.</returns>
    public static float GetHealthAfterElectricSpike(float health) => health <= 1f ? health : Math.Max(1f, health * 0.8f);

    /// <summary>Gets the mana of a party member after an Electric Spike nearby.</summary>
    /// <param name="mana">The mana before.</param>
    /// <returns>The mana after it.</returns>
    public static float GetManaAfterElectricSpike(float mana) => mana * 0.95f;

    /// <summary>Gets what a stronger Soul Barrier adds to the mana for each hit.</summary>
    /// <param name="maximumMana">The maximum mana.</param>
    /// <param name="strengthenerLevel">The level of the strengthener, also for the skill which follows it.</param>
    /// <returns>The additional mana.</returns>
    public static float GetSoulBarrierToll(float maximumMana, int strengthenerLevel) => maximumMana * (strengthenerLevel * 0.001f);
}
