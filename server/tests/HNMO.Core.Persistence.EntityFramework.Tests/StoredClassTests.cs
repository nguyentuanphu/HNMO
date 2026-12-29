// <copyright file="StoredClassTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.AttributeSystem;
using HNMO.Persistence.EntityFramework.Model;
using HNMO.Persistence.SourceGenerator;
using DataModelItem = HNMO.DataModel.Entities.Item;
using Definition = HNMO.AttributeSystem.AttributeDefinition;

/// <summary>Tests the stored classes without a database.</summary>
[TestFixture]
public class StoredClassTests
{
    private static readonly Type[] StoredTypes = [.. typeof(Account).Assembly.GetTypes().Where(x => x.IsDefined(typeof(TableAttribute), false))];

    private static IEnumerable<PropertyInfo> References
        => StoredTypes.SelectMany(x => x.GetProperties().Where(property => property.Name.StartsWith("Raw", StringComparison.Ordinal) && StoredTypes.Contains(property.PropertyType) && x.GetProperty(property.Name[3..]) is { SetMethod.IsPublic: true }));

    /// <summary>The files in the project are the ones which the generator writes now.</summary>
    [Test]
    public void FilesInTheProjectAreUpToDate()
    {
        var project = Directory.GetFiles(Path.Combine(SourceFolder(), "Model"), "*.Generated.cs").ToDictionary(x => Path.GetFileName(x)!, File.ReadAllText);
        var written = new EntityModelGenerator().GenerateSources().ToDictionary(x => $"{x.Name}.Generated.cs", x => x.Source);
        Assert.That(project.Keys, Is.EquivalentTo(written.Keys));
        Assert.That(written.Where(x => project[x.Key].Replace("\r\n", "\n", StringComparison.Ordinal) != x.Value.Replace("\r\n", "\n", StringComparison.Ordinal)).Select(x => x.Key), Is.Empty);
    }

    /// <summary>The program writes the same files.</summary>
    [Test]
    public void ProgramKnowsTheProject()
    {
        var target = Directory.CreateTempSubdirectory();
        try
        {
            Assert.That(Program.Main("HNMO.Persistence.EntityFramework", target.FullName), Is.Zero);
            Assert.That(target.GetFiles("*.Generated.cs"), Has.Length.EqualTo(134));
        }
        finally
        {
            target.Delete(true);
        }
    }

    /// <summary>A reference has the identifier of its object, also when the object isn't a stored one.</summary>
    [Test]
    public void ReferencesHaveTheIdentifierOfTheirObject()
    {
        Assert.That(References.Count(), Is.GreaterThan(80));
        foreach (var raw in References)
        {
            var owner = Activator.CreateInstance(raw.ReflectedType!)!;
            var property = raw.ReflectedType!.GetProperty(raw.Name[3..])!;
            var id = raw.ReflectedType.GetProperty(property.Name + "Id")!;
            var value = (IIdentifiable)Activator.CreateInstance(raw.PropertyType)!;
            property.SetValue(owner, value);
            Assert.That((raw.GetValue(owner), id.GetValue(owner)), Is.EqualTo(((object)value, (object?)null)), $"{raw}: it has no identifier yet.");
            value.Id = Guid.NewGuid();
            property.SetValue(owner, value);
            Assert.That(id.GetValue(owner), Is.EqualTo(value.Id), raw.ToString());
            property.SetValue(owner, null);
            Assert.That((raw.GetValue(owner), id.GetValue(owner)), Is.EqualTo(((object?)null, (object?)null)), raw.ToString());
        }

        var plain = new Definition(Guid.NewGuid(), "Level", null);
        var requirement = new AttributeRequirement { Attribute = plain };
        Assert.That((requirement.RawAttribute, requirement.AttributeId, requirement.Attribute), Is.EqualTo(((Model.AttributeDefinition?)null, (Guid?)plain.Id, plain)));
    }

    /// <summary>Also a constructor gives a reference the identifier of its object. Without it, the stats of a new character would be stored without their names.</summary>
    [Test]
    public void ConstructorsKeepTheIdentifiers()
    {
        var checkedTypes = new HashSet<string>();
        foreach (var constructor in StoredTypes.SelectMany(x => x.GetConstructors()))
        {
            var parameters = constructor.GetParameters();
            var values = parameters.Select(x => StoredTypes.SingleOrDefault(type => type.Name == x.ParameterType.Name && type.IsAssignableTo(x.ParameterType)) is { } stored ? Activator.CreateInstance(stored)
                : x.ParameterType.IsValueType ? Activator.CreateInstance(x.ParameterType) : null).ToArray();
            Array.ForEach(values, x => (x as IIdentifiable)?.Id = Guid.NewGuid());
            var owner = constructor.Invoke(values);
            foreach (var (parameter, value) in parameters.Zip(values).Where(x => x.Second is IIdentifiable))
            {
                var id = constructor.DeclaringType!.GetProperties().Single(x => string.Equals(x.Name, parameter.Name + "Id", StringComparison.OrdinalIgnoreCase));
                Assert.That(id.GetValue(owner), Is.EqualTo(((IIdentifiable)value!).Id), $"{constructor}: {parameter.Name}");
                checkedTypes.Add(constructor.DeclaringType.Name);
            }
        }

        Assert.That(checkedTypes, Is.EquivalentTo(new[] { "AttributeRelationship", "ConstValueAttribute", "StatAttribute", "StatAttributeDefinition" }));
    }

    /// <summary>What is put into a collection is stored, and a new object has all its collections.</summary>
    [Test]
    public void CollectionsAreNeverMissing()
    {
        foreach (var raw in StoredTypes.SelectMany(x => x.GetProperties()).Where(x => x.PropertyType.IsGenericType && x.PropertyType.GetGenericArguments() is [var element] && StoredTypes.Contains(element)))
        {
            var owner = Activator.CreateInstance(raw.ReflectedType!)!;
            var isJoin = raw.Name.StartsWith("Joined", StringComparison.Ordinal);
            var wrapper = raw.ReflectedType!.GetProperty(raw.Name[(isJoin ? 6 : 3)..])!;
            var values = (IEnumerable)wrapper.GetValue(owner)!;
            Assert.That(values, Is.Empty, raw.ToString());
            Assert.That(wrapper.GetValue(owner), Is.SameAs(values));
            var element = wrapper.PropertyType.GetGenericArguments()[0];
            var stored = StoredTypes.Single(x => element.IsAssignableFrom(x) && x.Name == element.Name);
            object[] added = [Activator.CreateInstance(stored)!, Activator.CreateInstance(stored)!];
            var add = typeof(ICollection<>).MakeGenericType(element).GetMethod("Add")!;
            Array.ForEach(added, x => add.Invoke(values, [x]));
            Assert.That(values.Cast<object>().Select((x, i) => ReferenceEquals(x, added[i])), Is.EqualTo(new[] { true, true }), raw.ToString());
            Assert.That(((IEnumerable)raw.GetValue(owner)!).Cast<object>().Count(), Is.EqualTo(2));
            wrapper.SetMethod?.Invoke(owner, [Array.CreateInstance(element, 0)]);
            Assert.That(raw.GetValue(owner), Is.Empty);
        }
    }

    /// <summary>The collection over the entries between two tables behaves like the others.</summary>
    [Test]
    public void SharedObjectsAreInTheirEntries()
    {
        var item = new ItemDefinition { Id = Guid.NewGuid() };
        var first = new CharacterClass { Id = Guid.NewGuid() };
        var second = new CharacterClass { Id = Guid.NewGuid() };
        var changes = new List<(NotifyCollectionChangedAction, int)>();
        ((INotifyCollectionChanged)item.QualifiedCharacters).CollectionChanged += (_, e) => changes.Add((e.Action, (e.NewItems ?? e.OldItems)!.Count));
        item.QualifiedCharacters.Add(first);
        item.QualifiedCharacters.Add(second);
        item.QualifiedCharacters.Add(new CharacterClass { Id = first.Id });
        Assert.That(item.JoinedQualifiedCharacters.Select(x => (x.ItemDefinition, x.ItemDefinitionId, x.CharacterClass, x.CharacterClassId)), Is.EqualTo(new[] { (item, item.Id, first, first.Id), (item, item.Id, second, second.Id) }));
        Assert.That((item.QualifiedCharacters.Count, item.QualifiedCharacters.IsReadOnly), Is.EqualTo((2, false)));
        Assert.That(item.QualifiedCharacters.Contains(new CharacterClass { Id = second.Id }), Is.True);
        Assert.That(item.QualifiedCharacters.Contains(new CharacterClass()), Is.False);
        var array = new HNMO.DataModel.Configuration.CharacterClass[3];
        item.QualifiedCharacters.CopyTo(array, 1);
        Assert.That(array, Is.EqualTo(new[] { null, first, second }));
        Assert.That(item.QualifiedCharacters.Remove(new CharacterClass { Id = Guid.NewGuid() }), Is.False);
        Assert.That(item.QualifiedCharacters.Remove(first), Is.True);
        Assert.That(item.JoinedQualifiedCharacters.Single().CharacterClass, Is.SameAs(second));
        item.QualifiedCharacters.Clear();
        item.QualifiedCharacters.Clear();
        Assert.That(changes, Is.EqualTo(new[] { (NotifyCollectionChangedAction.Add, 1), (NotifyCollectionChangedAction.Add, 1), (NotifyCollectionChangedAction.Remove, 1), (NotifyCollectionChangedAction.Remove, 1) }));
        Assert.That(() => item.QualifiedCharacters.Add(new HNMO.DataModel.Configuration.CharacterClass()), Throws.ArgumentException);
        Assert.That(() => item.QualifiedCharacters.Add(null!), Throws.ArgumentException);
        Assert.That(item.JoinedQualifiedCharacters, Is.Empty);
    }

    /// <summary>The slots are stored as a text, and both ways lead to the same values.</summary>
    [Test]
    public void SlotsAreAText()
    {
        var slots = new ItemSlotType();
        Assert.That((slots.RawItemSlots, slots.ItemSlots.Count), Is.EqualTo(((string?)null, 0)));
        slots.ItemSlots.Add(3);
        slots.ItemSlots.Add(12);
        Assert.That(slots.RawItemSlots, Is.EqualTo("3;12"));
        slots.RawItemSlots = "7;8;9";
        Assert.That(slots.ItemSlots, Is.EqualTo(new[] { 7, 8, 9 }));
    }

    /// <summary>The two hand-written classes for values.</summary>
    [Test]
    public void ValuesKeepTheirPrecisionAndDefinition()
    {
        var value = new PowerUpDefinitionValue { Value = 1, AggregateType = AggregateType.Maximum };
        var element = value.ConstantValue;
        value.Value = 1.000001f;
        Assert.That((value.ConstantValue.Value, value.ConstantValue.AggregateType), Is.EqualTo((1.000001f, AggregateType.Maximum)));
        Assert.That(value.ConstantValue, Is.Not.SameAs(element));
        element = value.ConstantValue;
        value.Value = 1.000001f;
        value.AggregateType = AggregateType.AddFinal;
        Assert.That((value.ConstantValue, value.AggregateType), Is.EqualTo((element, AggregateType.AddFinal)));

        var definition = new Model.AttributeDefinition(Guid.NewGuid(), "Level", null);
        var constant = new Model.ConstValueAttribute(4, definition);
        Assert.That((constant.DefinitionId, constant.RawDefinition, constant.Value, constant.AggregateType), Is.EqualTo(((Guid?)definition.Id, definition, 4f, AggregateType.AddRaw)));
        constant.DefinitionId = definition.Id;
        Assert.That(constant.RawDefinition, Is.SameAs(definition));
        var other = Guid.NewGuid();
        constant.DefinitionId = other;
        Assert.That((constant.DefinitionId, constant.RawDefinition), Is.EqualTo(((Guid?)other, (Model.AttributeDefinition?)null)));
        constant.RawDefinition = definition;
        Assert.That(constant.DefinitionId, Is.EqualTo(definition.Id));
    }

    /// <summary>A copy of an item has options of its own.</summary>
    [Test]
    public void ItemCanBeCopied()
    {
        var item = new Item { Id = Guid.NewGuid(), Level = 9 };
        item.ItemOptions.Add(new ItemOptionLink { Id = Guid.NewGuid(), Level = 2 });
        item.ItemOptions.Add(new ItemOptionLink { Id = Guid.NewGuid(), Level = 3 });
        var copy = new Item();
        copy.AssignValues(item);
        Assert.That((copy.Level, string.Join(';', copy.ItemOptions.Select(x => x.Level))), Is.EqualTo(((byte)9, "2;3")));
        Assert.That(copy.RawItemOptions.Concat(item.RawItemOptions).Select(x => x.Id).Append(Guid.Empty).Distinct().Count(), Is.EqualTo(5));
        Assert.That(((DataModelItem)item).Equals(new Item { Id = item.Id }), Is.True);
    }

    private static string SourceFolder([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "Core", "Persistence.EntityFramework"));
}
