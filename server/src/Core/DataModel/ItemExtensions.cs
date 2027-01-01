// <copyright file="ItemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Rules which follow from an item and its definition alone.
/// </summary>
public static class ItemExtensions
{
    private static readonly int[] IconLevelMapping = [0, 0, 0, 3, 3, 5, 5, 7, 7, 9, 9, 11, 11, 13, 13, 15, 15];

    /// <summary>
    /// Gets or sets a function which gives the size of a full stack of an item, or <c>null</c> to use the durability of its definition.
    /// It applies to the whole process.
    /// </summary>
    public static Func<Item, int?>? StackLimit { get; set; }

    /// <summary>Determines whether an item is a pair of wings.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsWing(this Item item) => item.Definition is { } definition && definition.IsWing();

    /// <summary>Determines whether a definition describes a pair of wings.</summary>
    /// <param name="itemDefinition">The definition.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsWing(this ItemDefinition itemDefinition)
    {
        return itemDefinition is { Group: 12 or 13, Width: >= 2, Height: >= 2, MaximumItemLevel: >= 11, Durability: >= 200, ItemSlot.ItemSlots.Count: > 0 };
    }

    /// <summary>Determines whether an item is a pet which gains experience.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsTrainablePet(this Item item) => item.Definition is { } definition && definition.IsTrainablePet();

    /// <summary>Determines whether a definition describes a pet which gains experience.</summary>
    /// <param name="itemDefinition">The definition.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsTrainablePet(this ItemDefinition itemDefinition) => itemDefinition is { PetExperienceFormula: not null };

    /// <summary>Determines whether an item is a dark raven.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsDarkRaven(this Item item) => item.Definition is { Group: 13, Number: 5 };

    /// <summary>Gets the leadership which a dark raven requires.</summary>
    /// <param name="item">The dark raven.</param>
    /// <param name="petLevel">The level of the dark raven.</param>
    /// <returns>The required leadership.</returns>
    public static int GetDarkRavenLeadershipRequirement(this Item item, int petLevel) => (petLevel * 15) + 185;

    /// <summary>Determines whether an item can have a skill.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it can.</returns>
    public static bool CanHaveSkill(this Item item) => item.IsWearable() && item.Definition is { Skill: not null, QualifiedCharacters.Count: > 0 };

    /// <summary>Determines whether an item can be worn.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it can.</returns>
    public static bool IsWearable(this Item item) => item.Definition?.ItemSlot is not null;

    /// <summary>Determines whether an item can be repaired. The durability of other items is their number of pieces.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it can.</returns>
    public static bool CanBeRepaired(this Item item) => item.IsWearable() && item.Definition is { IsRepairable: true };

    /// <summary>Determines whether several pieces of an item fit on one stack.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if they do.</returns>
    public static bool IsStackable(this Item item) => item.IsStackable(null);

    /// <summary>Determines whether several pieces of an item fit on one stack using an optional limit override.</summary>
    /// <param name="item">The item.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns><c>true</c> if they do.</returns>
    public static bool IsStackable(this Item item, int? stackLimitOverride)
        => item.ExpiresAtUtc is null && CanStackByRule(item, stackLimitOverride);

    /// <summary>Gets the size of a full stack, from 1 to 255.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The number of pieces.</returns>
    public static int MaximumStackSize(this Item item) => item.MaximumStackSize(null);

    /// <summary>Gets the size of a full stack, from 1 to 255, using an optional limit override.</summary>
    /// <param name="item">The item.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns>The number of pieces.</returns>
    public static int MaximumStackSize(this Item item, int? stackLimitOverride)
    {
        if (item.ExpiresAtUtc is not null || item.Definition is not { } definition || IsNonStackableItem(definition))
        {
            return 1;
        }

        var ownLimit = Math.Clamp((int)definition.Durability, 1, byte.MaxValue);
        if (IsTransformingTicketPart(definition))
        {
            return ownLimit;
        }

        if (stackLimitOverride is { } overrideLimit)
        {
            return Math.Clamp(Math.Max(overrideLimit, definition.Durability), 1, byte.MaxValue);
        }

        if (StackLimit?.Invoke(item) is { } configuredLimit)
        {
            return Math.Clamp(configuredLimit, 1, byte.MaxValue);
        }

        if (ownLimit <= 1 && item.Durability > 1)
        {
            return Math.Clamp((int)item.Durability, 1, byte.MaxValue);
        }

        return ownLimit;
    }

    /// <summary>Determines whether all pieces of an item fit on the stack of another one.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="otherItem">The stack which takes the pieces.</param>
    /// <returns><c>true</c> if they do.</returns>
    public static bool CanCompletelyStackOn(this Item item, Item otherItem) => item.CanCompletelyStackOn(otherItem, null);

    /// <summary>Determines whether an item completely fits on the stack of another one using an optional limit override.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="otherItem">The stack which takes the pieces.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns><c>true</c> if they do.</returns>
    public static bool CanCompletelyStackOn(this Item item, Item otherItem, int? stackLimitOverride)
    {
        return item.ExpiresAtUtc is null
            && otherItem.ExpiresAtUtc is null
            && CanStackByRule(otherItem, stackLimitOverride)
            && item.IsSameItemAs(otherItem)
            && item.Durability + otherItem.Durability <= otherItem.MaximumStackSize(stackLimitOverride);
    }

    /// <summary>Determines whether at least a part of an item fits on the stack of another one.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="otherItem">The stack which takes the pieces.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool CanPartiallyStackOn(this Item item, Item otherItem) => item.CanPartiallyStackOn(otherItem, null);

    /// <summary>Determines whether at least a part of an item fits on the stack of another one using an optional limit override.</summary>
    /// <param name="item">The moved item.</param>
    /// <param name="otherItem">The stack which takes the pieces.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool CanPartiallyStackOn(this Item item, Item otherItem, int? stackLimitOverride)
    {
        return item.ExpiresAtUtc is null
            && otherItem.ExpiresAtUtc is null
            && CanStackByRule(otherItem, stackLimitOverride)
            && item.IsSameItemAs(otherItem)
            && otherItem.Durability < otherItem.MaximumStackSize(stackLimitOverride);
    }

    /// <summary>Determines whether two items have the same definition and level.</summary>
    /// <param name="item">The first item.</param>
    /// <param name="otherItem">The second item.</param>
    /// <returns><c>true</c> if they have.</returns>
    public static bool IsSameItemAs(this Item item, Item otherItem) => item.Definition == otherItem.Definition && item.Level == otherItem.Level;

    /// <summary>Determines whether the level of an item can be raised.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it can.</returns>
    public static bool CanLevelBeUpgraded(this Item item)
    {
        return !item.IsDarkRaven()
            && item.Definition is { ItemSlot.ItemSlots: { } slots } definition
            && slots.Any(slot => slot <= InventoryConstants.WingsSlot)
            && item.Level < definition.MaximumItemLevel;
    }

    /// <summary>
    /// Gets the durability in whole points, as the client shows it. It is rounded up, so that an item only shows 0 when nothing is left.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The durability, at most 255.</returns>
    public static byte Durability(this Item item) => (byte)Math.Min(byte.MaxValue, Math.Ceiling(item.Durability));

    /// <summary>Lowers the durability of an item, but not below 0.</summary>
    /// <param name="item">The item.</param>
    /// <param name="decrement">The lost durability.</param>
    /// <returns><c>true</c> if the durability which the client shows has changed.</returns>
    public static bool DecreaseDurability(this Item item, double decrement)
    {
        var previous = item.Durability();
        item.Durability = Math.Max(item.Durability - decrement, 0.0);
        return item.Durability() != previous;
    }

    /// <summary>Computes the relative icon path for an item described by primitive metadata and flags.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number within its group.</param>
    /// <param name="level">The item upgrade level.</param>
    /// <param name="isWing">Whether the item definition is a wing.</param>
    /// <param name="isWearable">Whether the item is wearable.</param>
    /// <param name="hasAncient">Whether the item carries an ancient option or set.</param>
    /// <param name="hasExcellent">Whether the item carries an excellent option.</param>
    /// <param name="leadingSlash">Whether to prefix the returned path with <c>/</c>.</param>
    /// <returns>The relative item icon URL.</returns>
    public static string BuildIconPath(
        byte group,
        short number,
        byte level,
        bool isWing,
        bool isWearable,
        bool hasAncient,
        bool hasExcellent,
        bool leadingSlash = false)
    {
        var isWingOrMount = isWing || (group == 13 && number is 4 or 5 or 37);
        var effectLevel = isWingOrMount
            ? 0
            : isWearable
                ? IconLevelMapping[Math.Clamp((int)level, 0, 16)]
                : level;
        var suffix = hasAncient ? "_a" : hasExcellent && group < 12 ? "_e" : string.Empty;
        var prefix = leadingSlash ? "/" : string.Empty;
        return $"{prefix}item-icons/items/item_{group}_{number}_{effectLevel}{suffix}.png";
    }

    /// <summary>Computes the relative icon path for a live <see cref="Item"/> entity.</summary>
    /// <param name="item">The item.</param>
    /// <param name="leadingSlash">Whether to prefix the returned path with <c>/</c>.</param>
    /// <returns>The relative item icon URL.</returns>
    public static string GetIconPath(this Item item, bool leadingSlash = false)
    {
        ArgumentNullException.ThrowIfNull(item);
        var def = item.Definition;
        if (def is null)
        {
            return leadingSlash ? "/item-icons/items/item_0_0_0.png" : "item-icons/items/item_0_0_0.png";
        }

        var hasAncient = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.AncientBonus
                                                   || o.ItemOption?.OptionType == ItemOptionTypes.AncientOption);
        var hasExcellent = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent);
        return BuildIconPath(def.Group, def.Number, item.Level, def.IsWing(), item.IsWearable(), hasAncient, hasExcellent, leadingSlash);
    }

    private static bool CanStackByRule(Item item, int? stackLimitOverride)
    {
        if (item.IsWearable() || item.Definition is not { } definition || IsNonStackableItem(definition))
        {
            return false;
        }

        var ownLimit = Math.Clamp((int)definition.Durability, 1, byte.MaxValue);
        if (IsTransformingTicketPart(definition))
        {
            return ownLimit > 1;
        }

        if (stackLimitOverride is { } overrideLimit)
        {
            return Math.Clamp(Math.Max(overrideLimit, definition.Durability), 1, byte.MaxValue) > 1;
        }

        if (StackLimit?.Invoke(item) is { } configuredLimit)
        {
            return Math.Clamp(configuredLimit, 1, byte.MaxValue) > 1;
        }

        return ownLimit > 1;
    }

    private static bool IsNonStackableItem(ItemDefinition definition)
        => definition.Group == 13 && definition.Number == 70;

    private static bool IsTransformingTicketPart(ItemDefinition definition)
        => definition.Group == 14 && definition.Number is 29 or 101 or 110;
}
