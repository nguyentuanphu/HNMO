// <copyright file="StoredCloneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using HNMO.Annotations;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Tests the stored classes with their hand-written parts, and clones of them.</summary>
[TestFixture]
public class StoredCloneTests
{
    private static readonly Type[] CloneableTypes = [.. typeof(BasicModel.Account).Assembly.GetTypes().Where(x => x.Namespace == "HNMO.Persistence.BasicModel" && x.BaseType!.IsDefined(typeof(CloneableAttribute), false))];

    /// <summary>A clone of each type is stored and has all values, and a copy takes over the identifier, also if the target has one.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(CloneableTypes))]
    public void CloneHasAllValues(Type type)
    {
        var values = type.GetProperties().Where(x => x.SetMethod is { IsPublic: true } && IsValue(x.PropertyType)).ToList();
        Assert.That(values.Select(x => x.Name), Does.Contain("Id"));
        var source = Activator.CreateInstance(type)!;
        var seed = 0;
        values.ForEach(x => x.SetValue(source, CreateValue(x.PropertyType, ++seed)));
        var configuration = new BasicModel.GameConfiguration();

        var clone = type.GetMethod("Clone", [typeof(GameConfiguration)])!.Invoke(source, [configuration])!;
        var target = Activator.CreateInstance(type)!;
        ((IIdentifiable)target).Id = Guid.NewGuid();
        type.GetMethod("AssignValuesOf", [type.BaseType!, typeof(GameConfiguration)])!.Invoke(target, [source, configuration]);
        Assert.That(clone, Is.TypeOf(type).And.Not.SameAs(source));
        foreach (var property in values)
        {
            Assert.That(property.GetValue(source), Is.EqualTo(CreateValue(property.PropertyType, values.IndexOf(property) + 1)), property.Name);
            Assert.That(property.GetValue(clone), Is.EqualTo(property.GetValue(source)), property.Name);
            Assert.That(property.GetValue(target), Is.EqualTo(property.GetValue(source)), property.Name);
        }
    }

    /// <summary>Copied options are own objects with own identifiers, so that none is lost when the copy is cloned.</summary>
    [Test]
    public void CopiedOptionsStayApart()
    {
        var source = new BasicModel.Item();
        source.ItemOptions.Add(new BasicModel.ItemOptionLink { Id = Guid.NewGuid(), Level = 1 });
        source.ItemOptions.Add(new BasicModel.ItemOptionLink { Id = Guid.NewGuid(), Level = 2 });
        var copy = new BasicModel.Item();
        copy.AssignValues(source);
        var identifiers = copy.RawItemOptions.Concat(source.RawItemOptions).Select(x => x.Id).ToList();
        Assert.That(identifiers, Is.Unique.And.None.EqualTo(Guid.Empty));
        Assert.That(copy.Clone(new BasicModel.GameConfiguration()).ItemOptions.Select(x => x.Level), Is.EqualTo(new[] { 1, 2 }));
        copy.ItemOptions.Remove(copy.ItemOptions.Last());
        Assert.That(copy.ItemOptions.Single().Level, Is.EqualTo(1));
    }

    /// <summary>A relationship can be created without the arguments which have a default.</summary>
    [Test]
    public void ArgumentsWithADefaultCanBeLeftOut()
    {
        var origin = typeof(BasicModel.Account).Assembly;
        var target = new BasicModel.AttributeDefinition { Id = Guid.NewGuid() };
        var input = new BasicModel.AttributeDefinition { Id = Guid.NewGuid() };
        var operand = new BasicModel.AttributeDefinition { Id = Guid.NewGuid() };
        Check([target, 2f, input], target, null, 2f, InputOperator.Multiply, AggregateType.AddRaw);
        Check([target, operand, input], target, operand, null, InputOperator.Multiply, AggregateType.AddRaw);
        Check([input, 2f], null, null, 2f, InputOperator.Multiply, AggregateType.AddRaw);
        Check([target, 2f, input, InputOperator.Add], target, null, 2f, InputOperator.Add, AggregateType.AddRaw);
        Check([target, operand, input, InputOperator.Add], target, operand, null, InputOperator.Add, AggregateType.AddRaw);
        Check([input, 2f, InputOperator.Add], null, null, 2f, InputOperator.Add, AggregateType.AddRaw);
        Check([target, 2f, input, InputOperator.Add, AggregateType.Multiplicate], target, null, 2f, InputOperator.Add, AggregateType.Multiplicate);

        void Check(object[] args, AttributeDefinition? expectedTarget, AttributeDefinition? expectedOperand, float? number, InputOperator inputOperator, AggregateType aggregateType)
        {
            var relationship = (BasicModel.AttributeRelationship)origin.CreateNew(typeof(AttributeRelationship), args);
            Assert.That(relationship.TargetAttribute, Is.SameAs(expectedTarget));
            Assert.That(relationship.InputAttribute, Is.SameAs(input));
            Assert.That(relationship.OperandAttribute, Is.SameAs(expectedOperand));
            Assert.That((relationship.InputOperator, relationship.AggregateType), Is.EqualTo((inputOperator, aggregateType)));
            if (number is { } value)
            {
                Assert.That(relationship.InputOperand, Is.EqualTo(value));
            }
        }
    }

    /// <summary>The member of a guild has the identifier which its constructor gets.</summary>
    [Test]
    public void ConstructorHandsItsArgumentOn()
    {
        var id = Guid.NewGuid();
        Assert.That(new BasicModel.GuildMember(id).Id, Is.EqualTo(id));
    }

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

    private static bool IsValue(Type type) => type.IsValueType || type == typeof(string) || type == typeof(byte[]);

    private static object CreateValue(Type type, int seed)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type switch
        {
            _ when type == typeof(Guid) => new Guid(seed, 0, 0, new byte[8]),
            _ when type == typeof(string) => $"text {seed}",
            _ when type == typeof(LocalizedString) => new LocalizedString($"text {seed}"),
            _ when type == typeof(bool) => true,
            _ when type == typeof(DateTime) => new DateTime(2026, 1, 1).AddDays(seed),
            _ when type == typeof(DateOnly) => new DateOnly(2026, 1, 1).AddDays(seed),
            _ when type == typeof(TimeOnly) => new TimeOnly(seed),
            _ when type == typeof(TimeSpan) => TimeSpan.FromSeconds(seed),
            _ when type == typeof(byte[]) => new[] { (byte)seed },
            _ when type.IsEnum => Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!,
            _ => Convert.ChangeType(seed, type, System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
