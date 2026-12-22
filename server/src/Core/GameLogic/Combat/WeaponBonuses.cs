// <copyright file="WeaponBonuses.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Selects the bonus damage which master skills give for the worn weapon. The first weapon which is worn counts.
/// </summary>
internal static class WeaponBonuses
{
    /// <summary>Gets the bonus which is added before the buffs.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <returns>The bonus.</returns>
    public static int GetEarly(ICombatAttributes attacker) => (int)SelectFirst(
        attacker,
        (CombatAttribute.IsBowEquipped, CombatAttribute.BowStrBonusDamage),
        (CombatAttribute.IsCrossBowEquipped, CombatAttribute.CrossBowStrBonusDamage),
        (CombatAttribute.IsTwoHandedSwordEquipped, CombatAttribute.TwoHandedSwordStrBonusDamage));

    /// <summary>Gets the bonus which is added after the buffs. A sword together with a mace gives the average of both.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <returns>The bonus.</returns>
    public static int GetLate(ICombatAttributes attacker)
    {
        var hasLargeWeapon = attacker[CombatAttribute.IsSpearEquipped] > 0
            || attacker[CombatAttribute.IsScepterEquipped] > 0
            || attacker[CombatAttribute.IsGloveWeaponEquipped] > 0;
        if (!hasLargeWeapon && attacker[CombatAttribute.IsOneHandedSwordEquipped] > 0 && attacker[CombatAttribute.IsMaceEquipped] > 0)
        {
            return (int)((attacker[CombatAttribute.OneHandedSwordBonusDamage] + attacker[CombatAttribute.MaceBonusDamage]) / 2);
        }

        return (int)SelectFirst(
            attacker,
            (CombatAttribute.IsSpearEquipped, CombatAttribute.SpearBonusDamage),
            (CombatAttribute.IsScepterEquipped, CombatAttribute.ScepterStrBonusDamage),
            (CombatAttribute.IsGloveWeaponEquipped, CombatAttribute.GloveWeaponBonusDamage),
            (CombatAttribute.IsOneHandedSwordEquipped, CombatAttribute.OneHandedSwordBonusDamage),
            (CombatAttribute.IsMaceEquipped, CombatAttribute.MaceBonusDamage));
    }

    /// <summary>Gets the bonus against players.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <returns>The bonus.</returns>
    public static int GetPvp(ICombatAttributes attacker) => (int)SelectFirst(
        attacker,
        (CombatAttribute.IsTwoHandedSwordEquipped, CombatAttribute.TwoHandedSwordMasteryBonusDamage),
        (CombatAttribute.IsTwoHandedStaffEquipped, CombatAttribute.TwoHandedStaffMasteryBonusDamage),
        (CombatAttribute.IsCrossBowEquipped, CombatAttribute.CrossBowMasteryBonusDamage),
        (CombatAttribute.IsStickEquipped, CombatAttribute.StickMasteryBonusDamage),
        (CombatAttribute.IsScepterEquipped, CombatAttribute.ScepterMasteryBonusDamage));

    private static float SelectFirst(ICombatAttributes attacker, params ReadOnlySpan<(CombatAttribute IsWorn, CombatAttribute Bonus)> weapons)
    {
        foreach (var (isWorn, bonus) in weapons)
        {
            if (attacker[isWorn] > 0)
            {
                return attacker[bonus];
            }
        }

        return 0;
    }
}
