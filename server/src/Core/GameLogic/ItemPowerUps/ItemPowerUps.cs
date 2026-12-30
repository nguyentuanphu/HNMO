// <copyright file="ItemPowerUps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Finds out what worn items add to the attributes of a character.
/// </summary>
public static class ItemPowerUps
{
    private const int ThirdWingGroup = 12;
    private const int CapeOfLordGroup = 13;
    private const int CapeOfLordNumber = 30;
    private const int BrownPandaRingNumber = 77;
    private const float BrownPandaMoneyRate = 1.5f;
    private const float BrownPandaBaseDamage = 30f;
    private const float BrownPandaCurseDamage = 30f;
    private const float BrownPandaBonusExpRate = 0.30f;
    private const float CapeOfLordBaseAbsorption = 0.10f;
    private const float CapeOfLordAbsorptionPerLevel = 0.01f;
    private const int DarkHorseNumber = 4;
    private const float AncientElementDamage = 5;

    private static readonly HashSet<int> ThirdWings = [36, 37, 38, 39, 40, 43, 50];

    private static readonly HashSet<AttributeDefinition> DurabilityDependentValues =
    [
        Stats.DefenseBase,
        Stats.DefenseShield,
        Stats.DefenseRatePvm,
        Stats.MinimumPhysBaseDmgByWeapon,
        Stats.MaximumPhysBaseDmgByWeapon,
        Stats.StaffRise,
        Stats.ScepterRise,
        Stats.BookRise,
    ];

    /// <summary>Gets what a single item adds, in a fixed order.</summary>
    /// <param name="item">The item.</param>
    /// <param name="attributes">The attributes of the character, from which some values are calculated.</param>
    /// <returns>The values; none for a broken item or one outside the equipment slots.</returns>
    /// <remarks>The bonuses of third wings only exist while the attribute behind them is above 0. When one of these changes, the item has to be evaluated again.</remarks>
    public static IReadOnlyList<ItemPowerUp> GetPowerUps(IPowerUpItem item, IAttributeSystem attributes)
    {
        if (item.Durability <= 0 || item.Slot > EquipmentSlots.Ring2Slot)
        {
            return [];
        }

        var factor = ItemDurability.GetCurrentFactor(item);
        return
        [
            .. GetBaseValues(item, factor),
            .. GetOptions(item, factor, attributes),
            .. GetBonuses(item, factor),
            .. GetPetLevel(item),
            .. GetWingBonuses(item, attributes),
            .. GetCapeBonuses(item),
            .. GetBrownPandaRingBonuses(item),
        ];
    }

    /// <summary>Gets what the sets and combinations of the worn items add. Their options don't depend on durability.</summary>
    /// <param name="sets">The bonuses of the sets.</param>
    /// <param name="combinationBonuses">The effects of the combinations which apply.</param>
    /// <param name="attributes">The attributes of the character, from which some values are calculated.</param>
    /// <returns>The values, in a fixed order.</returns>
    /// <remarks>
    /// The attribute system replaces an attribute which has lost all its elements. A value which follows such an attribute
    /// doesn't change any more, so the sets have to be evaluated again then.
    /// </remarks>
    public static IReadOnlyList<ItemPowerUp> GetSetPowerUps(SetBonuses<PowerUpEffect> sets, IEnumerable<PowerUpEffect> combinationBonuses, IAttributeSystem attributes)
    {
        var result = sets.Options.Concat(combinationBonuses).SelectMany(effect => Create(effect, 1, effect.AggregateType, attributes)).ToList();
        if (sets.HasCompleteArmorSet)
        {
            result.Add(Follow(Stats.ArmorSetDefenseBonus, Stats.DefenseFinal, AggregateType.AddFinal, attributes));
        }

        return result;
    }

    /// <summary>Creates the elements of an effect.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="factor">The factor for the constant value.</param>
    /// <param name="aggregateType">How it's added.</param>
    /// <param name="attributes">The attributes which the related values follow.</param>
    /// <returns>The elements. They have to be disposed.</returns>
    internal static IEnumerable<ItemPowerUp> Create(PowerUpEffect effect, float factor, AggregateType aggregateType, IAttributeSystem attributes)
    {
        // A constant of 0 next to related values only says that there is none. As a factor it would cancel everything.
        if (effect.Constant != 0 || effect.RelatedValues.Count == 0)
        {
            yield return new(effect.Target, new ConstantElement(effect.Constant * factor, aggregateType));
        }

        foreach (var relationship in effect.RelatedValues)
        {
            var input = attributes.GetOrCreateAttribute(relationship.GetInputAttribute());
            var element = new AttributeRelationshipElement([input], relationship.GetOperandElement(attributes), relationship.InputOperator)
            {
                AggregateType = aggregateType,
            };
            yield return new(effect.Target, element);
        }
    }

    private static bool Has(IPowerUpItem item, AttributeDefinition attribute) => item.BasePowerUps.Any(value => value.Target == attribute);

    private static bool HasRightHandValues(IPowerUpItem item)
        => item.Slot == EquipmentSlots.RightHandSlot && (Has(item, Stats.DoubleWieldWeaponCount) || Has(item, Stats.IsOneHandedStaffEquipped));

    private static AttributeDefinition ToRightHand(AttributeDefinition attribute)
        => attribute == Stats.MinimumPhysBaseDmgByWeapon ? Stats.MinPhysBaseDmgByRightWeapon
            : attribute == Stats.MaximumPhysBaseDmgByWeapon ? Stats.MaxPhysBaseDmgByRightWeapon
            : attribute;

    private static IEnumerable<ItemPowerUp> GetBaseValues(IPowerUpItem item, float factor)
    {
        var hasRightHandValues = HasRightHandValues(item);
        foreach (var value in item.BasePowerUps.Where(value => !hasRightHandValues || value.Target != Stats.StaffRise))
        {
            var valueFactor = DurabilityDependentValues.Contains(value.Target) ? factor : 1;
            var total = (value.Value * valueFactor) + (value.GetLevelBonus(item.Level) * valueFactor);
            yield return new(hasRightHandValues ? ToRightHand(value.Target) : value.Target, new ConstantElement(total, value.AggregateType));
        }
    }

    private static PowerUpEffect? GetEffect(IPowerUpItem item, PowerUpOption option)
        => OptionEffects.Select(option.OwnEffect, option.Levels, option.FollowsItemLevel ? item.Level : option.Level, item.Level, option.Kind == PowerUpOptionKind.Normal);

    private static IEnumerable<ItemPowerUp> GetOptions(IPowerUpItem item, float factor, IAttributeSystem attributes)
    {
        foreach (var option in item.Options)
        {
            if (GetEffect(item, option) is not { } effect
                || (item.Slot == EquipmentSlots.RightHandSlot && option.Kind == PowerUpOptionKind.Normal && effect.Target == Stats.WizardryBaseDmg))
            {
                continue;
            }

            var dependsOnDurability = option.Kind == PowerUpOptionKind.AncientBonus
                || (option.Kind == PowerUpOptionKind.Normal && effect.Target != Stats.HealthRecoveryMultiplier && !item.IsJewelry);
            foreach (var powerUp in Create(effect, dependsOnDurability ? factor : 1, GetAggregateType(item, option, effect), attributes))
            {
                yield return powerUp;
            }
        }
    }

    private static AggregateType GetAggregateType(IPowerUpItem item, PowerUpOption option, PowerUpEffect effect)
    {
        if (option.Kind != PowerUpOptionKind.Excellent)
        {
            return effect.AggregateType;
        }

        return item.Slot == EquipmentSlots.PendantSlot && effect.Target == Stats.PhysicalBaseDmg ? AggregateType.AddFinal
            : effect.Target == Stats.PhysicalBaseDmgIncrease && Has(item, Stats.DoubleWieldWeaponCount) ? AggregateType.AddRaw
            : effect.AggregateType;
    }

    private static IEnumerable<ItemPowerUp> GetBonuses(IPowerUpItem item, float factor)
    {
        var profile = item.BonusProfile;
        var isRightHand = HasRightHandValues(item);
        AttributeDefinition[] damage = [Stats.MinimumPhysBaseDmgByWeapon, Stats.MaximumPhysBaseDmgByWeapon];
        return
        [
            .. item.IsArmorPart ? GetBonus(item, factor, Stats.DefenseBase, profile.ArmorDefense) : [],
            .. item.IsShield ? GetBonus(item, factor, Stats.DefenseRatePvm, profile.ShieldDefenseRate) : [],
            .. item.IsShield ? GetBonus(item, factor, Stats.DefenseShield, profile.ShieldDefense) : [],
            .. GetBonus(item, factor, Stats.MinimumPhysBaseDmgByWeapon, profile.WeaponDamage, isRightHand ? [.. damage.Select(ToRightHand)] : damage, item.FixedExcellentBonus),
            .. GetDamageIncreaseCorrection(item),
            .. item.Slot == EquipmentSlots.LeftHandSlot ? GetRise(item, factor, Stats.StaffRise, profile.StaffRise) : [],
            .. GetRise(item, factor, Stats.ScepterRise, profile.ScepterRise),
            .. GetRise(item, factor, Stats.BookRise, profile.BookRise),
            .. GetElementDamage(item, factor),
        ];
    }

    private static IEnumerable<ItemPowerUp> GetRise(IPowerUpItem item, float factor, AttributeDefinition attribute, BaseBonusTerms terms)
        => GetBonus(item, factor, attribute, terms, [attribute], item.FixedExcellentBonus, true);

    private static IEnumerable<ItemPowerUp> GetBonus(IPowerUpItem item, float factor, AttributeDefinition attribute, BaseBonusTerms terms)
        => GetBonus(item, factor, attribute, terms, [attribute], 0);

    private static IEnumerable<ItemPowerUp> GetBonus(IPowerUpItem item, float factor, AttributeDefinition attribute, BaseBonusTerms terms, AttributeDefinition[] targets, int fixedExcellentBonus, bool isRise = false)
    {
        if (item.BasePowerUps.FirstOrDefault(value => value.Target == attribute) is not { } baseValue)
        {
            return [];
        }

        var input = new BaseBonusInput
        {
            BaseValue = baseValue.Value,
            LevelBonus = baseValue.GetLevelBonus(item.Level),
            DropLevel = item.DropLevel,
            AncientDropLevelBonus = item.BonusProfile.AncientDropLevelBonus,
            FixedExcellentBonus = fixedExcellentBonus,
            IsExcellent = item.IsExcellent,
            IsAncient = item.IsAncient,
            IsRise = isRise,
        };
        var bonuses = BaseBonuses.Calculate(input, terms);
        return new[] { bonuses.Excellent, bonuses.Ancient }.OfType<int>()
            .SelectMany(bonus => targets.Select(target => new ItemPowerUp(target, new ConstantElement(bonus * factor))));
    }

    private static IEnumerable<ItemPowerUp> GetDamageIncreaseCorrection(IPowerUpItem item)
    {
        // The increase of such a weapon is added instead of multiplied, and this offset belongs to it.
        if (item.IsExcellent && Has(item, Stats.DoubleWieldWeaponCount) && item.Options.Any(option => GetEffect(item, option)?.Target == Stats.PhysicalBaseDmgIncrease))
        {
            yield return new(Stats.PhysicalBaseDmgIncrease, new ConstantElement(-1));
        }
    }

    private static IEnumerable<ItemPowerUp> GetElementDamage(IPowerUpItem item, float factor)
    {
        if (!item.IsAncient || !item.IsJewelry)
        {
            yield break;
        }

        foreach (var value in item.BasePowerUps)
        {
            if (Stats.ElementResistanceToDamageBonus.TryGetValue(value.Target, out var damageBonus))
            {
                yield return new(damageBonus, new ConstantElement(AncientElementDamage * factor));
            }
        }
    }

    private static IEnumerable<ItemPowerUp> GetPetLevel(IPowerUpItem item)
    {
        if (item.IsTrainablePet)
        {
            yield return new(item.Number == DarkHorseNumber ? Stats.HorseLevel : Stats.RavenLevel, new ConstantElement(item.Level));
        }
    }

    private static IEnumerable<ItemPowerUp> GetWingBonuses(IPowerUpItem item, IAttributeSystem attributes)
    {
        if (item.Group != ThirdWingGroup || !ThirdWings.Contains(item.Number))
        {
            yield break;
        }

        if (attributes[Stats.MasterWingDefenseBonus] > 0)
        {
            yield return Follow(Stats.MasterWingDefenseBonus, Stats.DefenseFinal, AggregateType.AddFinal, attributes);
        }

        if (attributes[Stats.MasterWingAttackBonus] > 0)
        {
            foreach (var target in GetWingDamage(item.Number))
            {
                yield return Follow(Stats.MasterWingAttackBonus, target, AggregateType.AddRaw, attributes);
            }
        }

        if (attributes[Stats.MasterWingAbsorbBonus] > 0)
        {
            yield return Follow(Stats.MasterWingAbsorbBonus, Stats.DamageReceiveDecrement, AggregateType.Multiplicate, attributes, value => Math.Max(0, 1 - value));
        }
    }

    private static IEnumerable<ItemPowerUp> GetCapeBonuses(IPowerUpItem item)
    {
        if (item.Group != CapeOfLordGroup || item.Number != CapeOfLordNumber || Has(item, Stats.DamageReceiveDecrement))
        {
            yield break;
        }

        var absorption = CapeOfLordBaseAbsorption + (CapeOfLordAbsorptionPerLevel * item.Level);
        yield return new(Stats.DamageReceiveDecrement, new ConstantElement(Math.Max(0f, 1f - absorption), AggregateType.Multiplicate));
    }

    private static IEnumerable<ItemPowerUp> GetBrownPandaRingBonuses(IPowerUpItem item)
    {
        if (item.Group != CapeOfLordGroup || item.Number != BrownPandaRingNumber)
        {
            yield break;
        }

        if (!Has(item, Stats.TransformationSkin))
        {
            yield return new(Stats.TransformationSkin, new ConstantElement((float)CharacterTransformationSkin.BrownPanda, AggregateType.AddRaw));
        }

        if (!Has(item, Stats.MoneyAmountRate))
        {
            yield return new(Stats.MoneyAmountRate, new ConstantElement(BrownPandaMoneyRate, AggregateType.Multiplicate));
        }

        if (!Has(item, Stats.BaseDamageBonus))
        {
            yield return new(Stats.BaseDamageBonus, new ConstantElement(BrownPandaBaseDamage, AggregateType.AddRaw));
        }

        if (!Has(item, Stats.CurseBaseDmg))
        {
            yield return new(Stats.CurseBaseDmg, new ConstantElement(BrownPandaCurseDamage, AggregateType.AddRaw));
        }

        if (!Has(item, Stats.BonusExperienceRate))
        {
            yield return new(Stats.BonusExperienceRate, new ConstantElement(BrownPandaBonusExpRate, AggregateType.AddRaw));
        }

        if (!Has(item, Stats.IsBrownPandaRingEquipped))
        {
            yield return new(Stats.IsBrownPandaRingEquipped, new ConstantElement(1f, AggregateType.AddRaw));
        }
    }

    private static AttributeDefinition[] GetWingDamage(int wingNumber) =>
    [
        Stats.MinimumPhysBaseDmg,
        Stats.MaximumPhysBaseDmg,
        .. wingNumber is 37 or 39 or 43 ? [Stats.MinimumWizBaseDmg, Stats.MaximumWizBaseDmg] : Array.Empty<AttributeDefinition>(),
        .. wingNumber is 43 ? [Stats.MinimumCurseBaseDmg, Stats.MaximumCurseBaseDmg] : Array.Empty<AttributeDefinition>(),
    ];

    private static ItemPowerUp Follow(AttributeDefinition source, AttributeDefinition target, AggregateType aggregateType, IAttributeSystem attributes, Func<float, float>? calculate = null)
        => new(target, new FollowingElement(attributes.GetOrCreateAttribute(source), aggregateType, calculate));
}
