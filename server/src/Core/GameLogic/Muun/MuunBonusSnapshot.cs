// <copyright file="MuunBonusSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Snapshot of the active continuous stat bonuses and attack skill provided by equipped Muun companions.</summary>
/// <param name="IsActive"><c>true</c> when at least one equipped Muun is active with positive energy.</param>
/// <param name="BaseDamageBonus">Additive base physical and wizardry damage bonus.</param>
/// <param name="DefenseBonus">Additive base defense bonus.</param>
/// <param name="MaxHealthBonus">Additive maximum health bonus.</param>
/// <param name="ExperienceRateBonus">Additive experience rate bonus (e.g., <c>0.05</c> for +5%).</param>
/// <param name="ZenRateBonus">Additive Zen drop rate bonus (e.g., <c>0.05</c> for +5%).</param>
/// <param name="AttackSpeedBonus">Additive attack speed bonus.</param>
/// <param name="CriticalChanceBonus">Additive critical damage chance bonus.</param>
/// <param name="PrimaryAttackSkillNumber">Optional attack skill number granted by the primary active Muun.</param>
public sealed record MuunBonusSnapshot(
    bool IsActive,
    int BaseDamageBonus,
    int DefenseBonus,
    int MaxHealthBonus,
    float ExperienceRateBonus,
    float ZenRateBonus,
    int AttackSpeedBonus,
    float CriticalChanceBonus,
    short? PrimaryAttackSkillNumber)
{
    /// <summary>Gets an empty inactive bonus snapshot.</summary>
    public static MuunBonusSnapshot None { get; } = new(false, 0, 0, 0, 0f, 0f, 0, 0f, null);
}
