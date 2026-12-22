// <copyright file="StoredCloneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;

/// <summary>Tests the stored classes with their hand-written parts, and clones of them.</summary>
[TestFixture]
public class StoredCloneTests
{
    /// <summary>ADP-07: The identifier is taken over.</summary>
    /// <remarks>
    /// Unconfirmed: the slot. The vector wants 0, but it seems to mean the hand-written <c>AssignValues</c>, which leaves the slot out (DM-027).
    /// The generated copy has no exception for a property of the item.
    /// </remarks>
    [Test]
    public void ItemKeepsItsIdentifier()
    {
        var source = new BasicModel.Item { Id = new("44444444-4444-7444-8444-444444444444"), Level = 13, Durability = 255, ItemSlot = 2 };
        var target = new BasicModel.Item();
        target.AssignValuesOf(source, new BasicModel.GameConfiguration());
        Assert.That((target.Id, target.Level, target.Durability, target.ItemSlot), Is.EqualTo((source.Id, (byte)13, 255d, (byte)2)));

        target = new BasicModel.Item();
        target.AssignValues(source);
        Assert.That((target.Id, target.Level, target.Durability, target.ItemSlot), Is.EqualTo((Guid.Empty, (byte)13, 255d, (byte)0)));
    }

    /// <summary>The copied options of a stored item are stored ones, too, because its list takes no others.</summary>
    [Test]
    public void OptionsOfAnItemAreStored()
    {
        var option = new BasicModel.IncreasableItemOption { Id = Guid.NewGuid() };
        var source = new BasicModel.Item();
        source.ItemOptions.Add(new BasicModel.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = 3, Index = 1 });
        var target = new BasicModel.Item();
        target.AssignValues(source);
        var link = target.RawItemOptions.Single();
        Assert.That(link, Is.Not.SameAs(source.RawItemOptions.Single()));
        Assert.That((link.Level, link.Index), Is.EqualTo((3, 1)));
        Assert.That(link.ItemOption, Is.SameAs(option));
    }

    /// <summary>TYP-03: The arguments get to the constructors.</summary>
    [Test]
    public void ConstructorsGetTheirArguments()
    {
        var origin = typeof(BasicModel.Account).Assembly;
        var id = new Guid("33333333-3333-7333-8333-333333333333");
        var definition = (BasicModel.AttributeDefinition)TypeHelper.CreateNew(origin, typeof(AttributeDefinition), id, "Level", "Character level");
        Assert.That((definition.Id, definition.Designation, definition.Description), Is.EqualTo((id, "Level", "Character level")));
        var value = (BasicModel.ConstValueAttribute)TypeHelper.CreateNew(origin, typeof(ConstValueAttribute), 1.5f, definition);
        Assert.That(value.Value, Is.EqualTo(1.5f));
        Assert.That(value.Definition, Is.SameAs(definition));
        var power = (BasicModel.PowerUpDefinitionValue)TypeHelper.CreateNew(origin, typeof(DataModel.Attributes.PowerUpDefinitionValue));
        Assert.That(power.ConstantValue, Is.TypeOf<SimpleElement>());
    }

    /// <summary>A clone is of the stored class, has the identifier of its source and shares what the configuration has.</summary>
    [Test]
    public void CloneIsStoredAndFindsItsReferences()
    {
        var map = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 3 };
        var target = new BasicModel.ExitGate { Id = Guid.NewGuid(), Map = map };
        var gate = new BasicModel.EnterGate { Id = Guid.NewGuid(), X1 = 7, Number = 9, TargetGate = target };
        map.EnterGates.Add(gate);
        map.ExitGates.Add(target);
        var configuration = new BasicModel.GameConfiguration { Id = Guid.NewGuid() };
        configuration.Maps.Add(map);

        var clone = gate.Clone(configuration);
        Assert.That(clone, Is.TypeOf<BasicModel.EnterGate>().And.Not.SameAs(gate));
        Assert.That((clone.GetId(), clone.X1, clone.Number), Is.EqualTo((gate.Id, (byte)7, (short)9)));
        Assert.That(clone.TargetGate, Is.SameAs(target));
        Assert.That(((BasicModel.EnterGate)clone).RawTargetGate, Is.SameAs(target));
    }

    /// <summary>The clone of a whole configuration has stored copies in all lists, and none of them is the original.</summary>
    [Test]
    public void ConfigurationIsClonedAsAWhole()
    {
        var source = new BasicModel.GameConfiguration { Id = Guid.NewGuid(), MaximumLevel = 400 };
        var skill = new BasicModel.Skill { Id = Guid.NewGuid(), Number = 5 };
        var definition = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Number = 1, Group = 2, Skill = skill };
        source.Skills.Add(skill);
        source.Items.Add(definition);
        var clone = (BasicModel.GameConfiguration)source.Clone(new BasicModel.GameConfiguration());

        Assert.That((clone.Id, clone.MaximumLevel), Is.EqualTo((source.Id, (short)400)));
        Assert.That(clone.RawSkills.Single(), Is.EqualTo(skill).And.Not.SameAs(skill));
        Assert.That(clone.RawItems.Single(), Is.EqualTo(definition).And.Not.SameAs(definition));
        var shared = (BasicModel.GameConfiguration)source.Clone(source);
        Assert.That(shared.RawItems.Single(), Is.SameAs(definition));
        Assert.That(shared.RawItems.Single().Skill, Is.SameAs(skill));
    }

    /// <summary>The numbers of a slot are values, so they are copied without a wrapper.</summary>
    [Test]
    public void SlotsAreCopied()
    {
        var slot = new BasicModel.ItemSlotType { Id = Guid.NewGuid() };
        slot.ItemSlots.Add(4);
        slot.ItemSlots.Add(9);
        var clone = slot.Clone(new BasicModel.GameConfiguration());
        Assert.That(clone.ItemSlots, Is.EqualTo(new[] { 4, 9 }).And.Not.SameAs(slot.ItemSlots));
    }
}
