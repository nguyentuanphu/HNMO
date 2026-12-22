// <copyright file="TestModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402

namespace HNMO.DataModel.Tests;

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
