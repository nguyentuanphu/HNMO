// <copyright file="ItemWear.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Calculates how attacks wear off items and use up ammunition.
/// </summary>
public static class ItemWear
{
    private const double DamagePerDurability = 69;
    private const double HitsPerDurability = 564;
    private const double DamagePerPetDurability = 100;

    /// <summary>Gets the ammunition which is left after an attack. Reflected damage uses none.</summary>
    /// <param name="attacker">The attributes of the attacker.</param>
    /// <param name="attributes">Describes the hit.</param>
    /// <returns>The amount.</returns>
    public static float GetRemainingAmmunition(ICombatAttributes attacker, DamageAttributes attributes)
    {
        var amount = attacker[CombatAttribute.AmmunitionAmount];
        var consumption = attacker[CombatAttribute.AmmunitionConsumptionRate];
        return consumption > 0 && (attributes & DamageAttributes.Reflected) == 0 ? amount - consumption : amount;
    }

    /// <summary>Selects the weapon which wears off. Only two weapons cost a draw.</summary>
    /// <param name="hasTwoWeapons">Whether both hands hold a weapon.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The slot. With one weapon it is the left hand, so a caller with a weapon only in the right hand has to take that one.</returns>
    public static byte SelectWeaponSlot(bool hasTwoWeapons, IRandomizer random)
    {
        return hasTwoWeapons && random.NextInt(0, 2) == 1 ? EquipmentSlots.RightHandSlot : EquipmentSlots.LeftHandSlot;
    }

    /// <summary>Selects the armor part which wears off when a player is hit, with one draw. The slot can be empty.</summary>
    /// <param name="random">The random source.</param>
    /// <returns>The slot.</returns>
    public static byte SelectArmorSlot(IRandomizer random) => (byte)random.NextInt(EquipmentSlots.HelmSlot, EquipmentSlots.BootsSlot + 1);

    /// <summary>Gets how much durability the weapon loses.</summary>
    /// <param name="petDamage">The damage from <see cref="HitInfo.PetDamage"/>.</param>
    /// <param name="reductionFactor">The value of <see cref="CombatAttribute.DurabilityReductionFactor"/>.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetWeaponLoss(int petDamage, float reductionFactor) => petDamage / DamagePerDurability * reductionFactor;

    /// <summary>Gets how much durability the attacking pet loses.</summary>
    /// <param name="petDamage">The damage from <see cref="HitInfo.PetDamage"/>.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetPetLoss(int petDamage) => petDamage / DamagePerPetDurability;

    /// <summary>Gets how much durability an armor part loses by a hit.</summary>
    /// <param name="reductionFactor">The value of <see cref="CombatAttribute.DurabilityReductionFactor"/>.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetArmorLoss(float reductionFactor) => 1.0 / HitsPerDurability * reductionFactor;
}
