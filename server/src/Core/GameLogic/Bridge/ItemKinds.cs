// <copyright file="ItemKinds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Tells kinds of items, options and requirements apart.
/// </summary>
internal static class ItemKinds
{
    private const int ShieldGroup = 6;

    private static readonly Dictionary<Guid, ItemOptionKind> OptionKinds = new()
    {
        [ItemOptionTypes.Option.Id] = ItemOptionKind.Option,
        [ItemOptionTypes.Luck.Id] = ItemOptionKind.Luck,
        [ItemOptionTypes.Excellent.Id] = ItemOptionKind.Excellent,
        [ItemOptionTypes.Wing.Id] = ItemOptionKind.Wing,
        [ItemOptionTypes.AncientBonus.Id] = ItemOptionKind.AncientBonus,
        [ItemOptionTypes.GuardianOption.Id] = ItemOptionKind.Guardian,
        [ItemOptionTypes.HarmonyOption.Id] = ItemOptionKind.Harmony,
        [ItemOptionTypes.SocketOption.Id] = ItemOptionKind.Socket,
    };

    private static readonly Dictionary<Guid, ItemRequirementKind> RequirementKinds = new()
    {
        [Stats.Level.Id] = ItemRequirementKind.Level,
        [Stats.TotalStrength.Id] = ItemRequirementKind.Strength,
        [Stats.TotalStrengthRequirementValue.Id] = ItemRequirementKind.Strength,
        [Stats.TotalAgility.Id] = ItemRequirementKind.Agility,
        [Stats.TotalAgilityRequirementValue.Id] = ItemRequirementKind.Agility,
        [Stats.TotalVitality.Id] = ItemRequirementKind.Vitality,
        [Stats.TotalVitalityRequirementValue.Id] = ItemRequirementKind.Vitality,
        [Stats.TotalEnergy.Id] = ItemRequirementKind.Energy,
        [Stats.TotalEnergyRequirementValue.Id] = ItemRequirementKind.Energy,
        [Stats.TotalLeadership.Id] = ItemRequirementKind.Leadership,
        [Stats.TotalLeadershipRequirementValue.Id] = ItemRequirementKind.Leadership,
    };

    private static readonly Dictionary<Guid, ItemRequirementKind> ReductionKinds = new()
    {
        [Stats.RequiredStrengthReduction.Id] = ItemRequirementKind.Strength,
        [Stats.RequiredAgilityReduction.Id] = ItemRequirementKind.Agility,
        [Stats.RequiredVitalityReduction.Id] = ItemRequirementKind.Vitality,
        [Stats.RequiredEnergyReduction.Id] = ItemRequirementKind.Energy,
        [Stats.RequiredLeadershipReduction.Id] = ItemRequirementKind.Leadership,
    };

    /// <summary>Gets the kind of an option.</summary>
    /// <param name="option">The option.</param>
    /// <returns>The kind.</returns>
    public static ItemOptionKind GetKind(this ItemOption? option)
        => option?.OptionType is { } type ? OptionKinds.GetValueOrDefault(type.Id, ItemOptionKind.Other) : ItemOptionKind.Other;

    /// <summary>Gets what an attribute means as a requirement.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <returns>The kind of requirement.</returns>
    public static ItemRequirementKind GetRequirementKind(AttributeDefinition? attribute)
        => attribute is null ? ItemRequirementKind.Other : RequirementKinds.GetValueOrDefault(attribute.Id, ItemRequirementKind.Other);

    /// <summary>Gets the attribute of a character which is compared with a requirement.</summary>
    /// <param name="attribute">The attribute of the requirement.</param>
    /// <returns>The attribute of the character.</returns>
    /// <remarks>Most items name a value of their own for the calculation. No character has it, it stands for the whole stat.</remarks>
    public static AttributeDefinition GetComparedAttribute(AttributeDefinition attribute) => GetRequirementKind(attribute) switch
    {
        ItemRequirementKind.Strength => Stats.TotalStrength,
        ItemRequirementKind.Agility => Stats.TotalAgility,
        ItemRequirementKind.Vitality => Stats.TotalVitality,
        ItemRequirementKind.Energy => Stats.TotalEnergy,
        ItemRequirementKind.Leadership => Stats.TotalLeadership,
        _ => attribute,
    };

    /// <summary>Gets the requirement which an attribute lowers.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <returns>The kind of requirement; <c>null</c> if it lowers none.</returns>
    public static ItemRequirementKind? GetReducedRequirement(AttributeDefinition? attribute)
        => attribute is not null && ReductionKinds.TryGetValue(attribute.Id, out var kind) ? kind : null;

    /// <summary>Determines whether a set is an ancient one.</summary>
    /// <param name="set">The set.</param>
    /// <returns><c>true</c>, if it has an ancient option.</returns>
    public static bool IsAncient(this ItemSetGroup? set) => set?.Options?.PossibleOptions.Any(x => x.OptionType == ItemOptionTypes.AncientOption) is true;

    /// <summary>Determines whether items are shields.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they are.</returns>
    public static bool IsShield(this ItemDefinition definition) => definition.Group == ShieldGroup;

    /// <summary>Determines whether items are weapons, which includes staffs.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they are.</returns>
    /// <remarks>Unconfirmed: that the group decides.</remarks>
    public static bool IsWeapon(this ItemDefinition definition) => definition is { Group: < ShieldGroup, IsAmmunition: false };

    /// <summary>Determines whether items are armor, which includes shields.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they are.</returns>
    public static bool IsArmor(this ItemDefinition definition) => definition.IsShield() || definition.IsArmorPart();

    /// <summary>Determines whether items fit a slot from the helm to the boots.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they do.</returns>
    /// <remarks>Unconfirmed: that the slots decide, and not the group.</remarks>
    public static bool IsArmorPart(this ItemDefinition definition) => definition.FitsSlot(x => x is >= EquipmentSlots.HelmSlot and <= EquipmentSlots.BootsSlot);

    /// <summary>Determines whether items are pendants or rings.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they are.</returns>
    /// <remarks>Unconfirmed: that the slots decide.</remarks>
    public static bool IsJewelry(this ItemDefinition definition) => definition.FitsSlot(x => x is >= EquipmentSlots.PendantSlot and <= EquipmentSlots.Ring2Slot);

    /// <summary>Determines whether items transform the character who wears them.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns><c>true</c>, if they do.</returns>
    /// <remarks>Unconfirmed: that their value decides.</remarks>
    public static bool IsTransformationRing(this ItemDefinition definition) => definition.BasePowerUpAttributes.Any(x => x.TargetAttribute == Stats.TransformationSkin);

    /// <summary>Determines whether items fit a slot.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <param name="condition">The condition for the slot.</param>
    /// <returns><c>true</c>, if one of their slots fulfills the condition.</returns>
    public static bool FitsSlot(this ItemDefinition definition, Func<int, bool> condition) => definition.ItemSlot?.ItemSlots.Any(condition) is true;
}
