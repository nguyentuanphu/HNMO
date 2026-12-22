// <copyright file="TestModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402

namespace HNMO.DataModel.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// An item with collections. The collections of the model types are only created by classes which inherit from them.
/// </summary>
internal class TestItem : Item
{
    public TestItem()
    {
        this.ItemOptions = [];
        this.ItemSetGroups = [];
    }

    /// <inheritdoc />
    public override Item Clone(GameConfiguration gameConfiguration)
    {
        var clone = new TestItem();
        clone.AssignValuesOf(this, gameConfiguration);
        return clone;
    }
}

/// <summary>An item definition with collections.</summary>
internal class TestItemDefinition : ItemDefinition
{
    public TestItemDefinition(params CharacterClass[] qualifiedCharacters)
    {
        this.QualifiedCharacters = qualifiedCharacters.ToList();
    }
}

/// <summary>A slot type with the given slots.</summary>
internal class TestSlotType : ItemSlotType
{
    public TestSlotType(params int[] slots)
    {
        this.ItemSlots = slots.ToList();
    }
}

/// <summary>An option with the given effects by level.</summary>
internal class TestOption : IncreasableItemOption
{
    public TestOption(params (int Level, string? Text)[] effects)
    {
        this.LevelDependentOptions = effects
            .Select(x => new ItemOptionOfLevel { Level = x.Level, PowerUpDefinition = TestPowerUp.Create(x.Text) })
            .ToList();
    }

    /// <inheritdoc />
    public override IncreasableItemOption Clone(GameConfiguration gameConfiguration)
    {
        var clone = new TestOption();
        clone.AssignValuesOf(this, gameConfiguration);
        return clone;
    }
}

/// <summary>An effect with a fixed text.</summary>
internal class TestPowerUp(string text) : PowerUpDefinition
{
    public static TestPowerUp? Create(string? text) => text is null ? null : new(text);

    /// <inheritdoc />
    public override string ToString() => text;
}

/// <summary>An option type with a fixed text.</summary>
internal class TestOptionType(string text) : ItemOptionType
{
    /// <inheritdoc />
    public override string ToString() => text;
}

internal class TestPowerUpValue : PowerUpDefinitionValue
{
    public TestPowerUpValue(SimpleElement? constant)
    {
        this.ConstantValue = constant!;
        this.RelatedValues = [];
    }
}

internal class TestCharacterClass : CharacterClass
{
    public TestCharacterClass(params StatAttributeDefinition[] stats)
    {
        this.StatAttributes = stats.ToList();
    }
}

internal class TestConfiguration : GameConfiguration
{
    public TestConfiguration()
    {
        this.Attributes = [];
        this.CharacterClasses = [];
        this.GlobalAttributeCombinations = [];
        this.GlobalBaseAttributeValues = [];
        this.ItemLevelBonusTables = [];
        this.ItemOptionCombinationBonuses = [];
        this.ItemOptions = [];
        this.ItemOptionTypes = [];
        this.Items = [];
        this.ItemSetGroups = [];
        this.ItemSlotTypes = [];
        this.ItemStatProfiles = [];
        this.Skills = [];
    }
}

internal class TestOptionDefinition : ItemOptionDefinition
{
    public TestOptionDefinition(params IncreasableItemOption[] options)
    {
        this.PossibleOptions = options.ToList();
    }
}
