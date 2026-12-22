// <copyright file="ModelBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bridge;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Makes objects of the stored classes.
/// </summary>
internal static class ModelBuilder
{
    /// <summary>Makes a kind of item.</summary>
    /// <param name="slots">The slots where it can be worn; none for an item which can't be worn.</param>
    /// <returns>The kind of item.</returns>
    public static Model.ItemDefinition Definition(params int[] slots)
    {
        var definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Durability = 40, DropLevel = 30, MaximumItemLevel = 15, Width = 2, Height = 3 };
        if (slots.Length > 0)
        {
            definition.ItemSlot = new Model.ItemSlotType { Id = Guid.NewGuid() };
            foreach (var slot in slots)
            {
                definition.ItemSlot.ItemSlots.Add(slot);
            }
        }

        return definition;
    }

    /// <summary>Makes an item with full durability.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <param name="level">The level.</param>
    /// <param name="options">The options with their levels.</param>
    /// <returns>The item.</returns>
    public static Model.Item Item(ItemDefinition definition, byte level = 0, params (IncreasableItemOption Option, int Level)[] options)
    {
        var item = new Model.Item { Id = Guid.NewGuid(), Definition = definition, Level = level, Durability = 255 };
        foreach (var (option, optionLevel) in options)
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = optionLevel });
        }

        return item;
    }

    /// <summary>Makes an option.</summary>
    /// <param name="type">The type.</param>
    /// <param name="target">The attribute which it changes, if any.</param>
    /// <param name="value">The value.</param>
    /// <param name="levels">The levels with their values; <c>null</c> for one without its own effect.</param>
    /// <returns>The option.</returns>
    public static Model.IncreasableItemOption Option(ItemOptionType type, AttributeDefinition? target = null, float value = 0, params (int Level, float? Value)[] levels)
    {
        // A stored type is another object than the known one, with the same identifier.
        var option = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = new Model.ItemOptionType { Id = type.Id } };
        if (target is not null)
        {
            option.PowerUpDefinition = PowerUp(target, value);
        }

        foreach (var (level, levelValue) in levels)
        {
            option.LevelDependentOptions.Add(new Model.ItemOptionOfLevel
            {
                Id = Guid.NewGuid(),
                Level = level,
                PowerUpDefinition = levelValue is { } number ? PowerUp(target!, number) : null,
            });
        }

        return option;
    }

    /// <summary>Makes an effect.</summary>
    /// <param name="target">The attribute.</param>
    /// <param name="value">The value.</param>
    /// <param name="aggregateType">How the value is added.</param>
    /// <returns>The effect.</returns>
    public static Model.PowerUpDefinition PowerUp(AttributeDefinition target, float value, AggregateType aggregateType = AggregateType.AddRaw)
    {
        var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        boost.ConstantValue.Value = value;
        boost.ConstantValue.AggregateType = aggregateType;
        return new Model.PowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = Stored(target), Boost = boost };
    }

    /// <summary>Makes options of a kind of item.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The options with their settings.</returns>
    public static Model.ItemOptionDefinition Options(params Model.IncreasableItemOption[] options)
    {
        var result = new Model.ItemOptionDefinition { Id = Guid.NewGuid(), AddChance = 0.25f, MaximumOptionsPerItem = 1, AddsRandomly = true };
        Array.ForEach(options, result.PossibleOptions.Add);
        return result;
    }

    /// <summary>Makes a set and adds it to its items.</summary>
    /// <param name="items">The items.</param>
    /// <param name="options">The options, which get their numbers in this order.</param>
    /// <returns>The set.</returns>
    public static Model.ItemSetGroup Set(ItemDefinition[] items, params Model.IncreasableItemOption[] options)
    {
        var set = new Model.ItemSetGroup { Id = Guid.NewGuid(), MinimumItemCount = 2, Options = Options(options) };
        for (var i = 0; i < options.Length; i++)
        {
            options[i].Number = i + 1;
        }

        foreach (var definition in items)
        {
            set.Items.Add(new Model.ItemOfItemSet { Id = Guid.NewGuid(), ItemSetGroup = set, ItemDefinition = definition });
            definition.PossibleItemSetGroups.Add(set);
        }

        return set;
    }

    /// <summary>Makes a value which every item of a kind gives.</summary>
    /// <param name="target">The attribute.</param>
    /// <param name="value">The value.</param>
    /// <param name="bonuses">The bonuses by item level.</param>
    /// <returns>The value.</returns>
    public static Model.ItemBasePowerUpDefinition BaseValue(AttributeDefinition target, float value, params (int Level, float Bonus)[] bonuses)
    {
        var result = new Model.ItemBasePowerUpDefinition { Id = Guid.NewGuid(), TargetAttribute = Stored(target), BaseValue = value };
        if (bonuses.Length > 0)
        {
            result.BonusPerLevelTable = new Model.ItemLevelBonusTable { Id = Guid.NewGuid() };
            foreach (var (level, bonus) in bonuses)
            {
                result.BonusPerLevelTable.BonusPerLevel.Add(new Model.LevelBonus { Id = Guid.NewGuid(), Level = level, AdditionalValue = bonus });
            }
        }

        return result;
    }

    /// <summary>Makes a requirement.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">The value.</param>
    /// <param name="minimumItemLevel">The item level from which it counts, if there is one.</param>
    /// <returns>The requirement.</returns>
    public static Model.AttributeRequirement Requirement(AttributeDefinition attribute, int value, byte? minimumItemLevel = null)
        => new() { Id = Guid.NewGuid(), Attribute = Stored(attribute), MinimumValue = value, MinimumItemLevel = minimumItemLevel };

    /// <summary>Makes the stored form of an attribute, which is another object with the same identifier.</summary>
    /// <param name="attribute">The attribute.</param>
    /// <returns>The stored form.</returns>
    public static Model.AttributeDefinition Stored(AttributeDefinition attribute)
        => new() { Id = attribute.Id, Designation = attribute.Designation, MaximumValue = attribute.MaximumValue };
}
