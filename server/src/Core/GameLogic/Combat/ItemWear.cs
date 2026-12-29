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
    private const double PetHits = 800;
    private const double PetWearPerDamage = 0.02;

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
    /// <returns>The slot. Without two weapons it is always the left hand, also when only the right hand holds one.</returns>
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
    public static double GetWeaponLoss(int petDamage, float reductionFactor) => GetWeaponLoss(petDamage, reductionFactor, 0);

    /// <summary>Gets how much durability the weapon loses, accounting for weapon/armor duration increase bonuses.</summary>
    /// <param name="petDamage">The damage from <see cref="HitInfo.PetDamage"/>.</param>
    /// <param name="reductionFactor">The value of <see cref="CombatAttribute.DurabilityReductionFactor"/>.</param>
    /// <param name="durationIncrease">Combined weapon and weapon/armor duration increase bonus.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetWeaponLoss(int petDamage, float reductionFactor, float durationIncrease)
        => petDamage / (DamagePerDurability + Math.Max(0, durationIncrease)) * reductionFactor;

    /// <summary>Gets how much durability the attacking pet loses.</summary>
    /// <param name="petDamage">The damage from <see cref="HitInfo.PetDamage"/>.</param>
    /// <param name="hitsPerDurability">The setting of the server; without one it's the usual number.</param>
    /// <param name="durationIncrease">How much longer the pets of the owner last.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    /// <remarks>The specifications differ: the one of the fights says a hundredth of the damage. Here the vector of the pets counts, which knows the longer duration.</remarks>
    public static double GetPetLoss(int petDamage, double hitsPerDurability, float durationIncrease)
        => petDamage * PetWearPerDamage / (((hitsPerDurability > 0 ? hitsPerDurability : HitsPerDurability) * (PetHits / HitsPerDurability)) + Math.Max(0, durationIncrease));

    /// <summary>Scales a pet durability loss by the owner's pet duration increase bonus.</summary>
    /// <param name="loss">The base durability loss.</param>
    /// <param name="durationIncrease">How much longer the pets of the owner last.</param>
    /// <returns>The adjusted loss.</returns>
    public static double ApplyPetDurationIncrease(double loss, float durationIncrease)
        => durationIncrease > 0 ? loss * PetHits / (PetHits + durationIncrease) : loss;

    /// <summary>Gets how much durability an armor part loses by a hit.</summary>
    /// <param name="reductionFactor">The value of <see cref="CombatAttribute.DurabilityReductionFactor"/>.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetArmorLoss(float reductionFactor) => GetArmorLoss(reductionFactor, 0);

    /// <summary>Gets how much durability an armor part loses by a hit, accounting for weapon/armor duration increase bonuses.</summary>
    /// <param name="reductionFactor">The value of <see cref="CombatAttribute.DurabilityReductionFactor"/>.</param>
    /// <param name="durationIncrease">The weapon/armor duration increase bonus.</param>
    /// <returns>The loss, to be added to the losses before.</returns>
    public static double GetArmorLoss(float reductionFactor, float durationIncrease)
        => 1.0 / (HitsPerDurability + Math.Max(0, durationIncrease)) * reductionFactor;
}
