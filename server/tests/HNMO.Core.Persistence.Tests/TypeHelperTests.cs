// <copyright file="TypeHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.Reflection;
using System.Reflection.Emit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>Tests the <see cref="TypeHelper"/> with the vectors TYP-01 and TYP-02. TYP-03 is in the <see cref="StoredCloneTests"/>.</summary>
[TestFixture]
public class TypeHelperTests
{
    /// <summary>TYP-01: Which types belong to the configuration.</summary>
    /// <param name="type">The type.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(typeof(GameConfiguration), true)]
    [TestCase(typeof(ItemDefinition), true)]
    [TestCase(typeof(QuestDefinition), true)]
    [TestCase(typeof(DataModel.Configuration.ItemCrafting.ItemCrafting), true)]
    [TestCase(typeof(AttributeDefinition), true)]
    [TestCase(typeof(AttributeRelationship), true)]
    [TestCase(typeof(ConstValueAttribute), true)]
    [TestCase(typeof(StatAttribute), false)]
    [TestCase(typeof(PowerUpDefinition), true)]
    [TestCase(typeof(PowerUpDefinitionValue), true)]
    [TestCase(typeof(Account), false)]
    [TestCase(typeof(Character), false)]
    [TestCase(typeof(Item), false)]
    [TestCase(typeof(DataModel.Statistics.MiniGameRankingEntry), false)]
    [TestCase(typeof(Interfaces.Friend), false)]
    [TestCase(typeof(Interfaces.LetterHeader), false)]
    [TestCase(typeof(Stored.CharacterClass), true, Description = "The type below belongs to it.")]
    [TestCase(typeof(Stored.StatAttribute), false)]
    [TestCase(typeof(Stored.ConstValueAttribute), true)]
    [TestCase(typeof(Stored.PlugInConfiguration), true, Description = "Only the name counts.")]
    [TestCase(typeof(Stored.PlugInConfigurationExtra), false)]
    [TestCase(typeof(BasicModel.MonsterDefinition), true)]
    [TestCase(typeof(BasicModel.ConstValueAttribute), true)]
    [TestCase(typeof(BasicModel.StatAttribute), false)]
    [TestCase(typeof(BasicModel.CharacterClass), true)]
    [TestCase(typeof(CharacterClassOfTests), false, Description = "Only the type directly below counts.")]
    public void ConfigurationTypes(Type type, bool expected) => Assert.That(type.IsConfigurationType(), Is.EqualTo(expected));

    /// <summary>The stored type is the one whose direct base is the type of the model.</summary>
    [Test]
    public void StoredTypeIsFoundInItsAssembly()
    {
        var origin = typeof(TypeHelperTests).Assembly;
        Assert.That(TypeHelper.GetPersistentTypeOf(origin, typeof(CharacterClass)), Is.EqualTo(typeof(Stored.CharacterClass)));
        Assert.That(TypeHelper.GetPersistentTypeOf(origin, typeof(Stored.CharacterClass)), Is.EqualTo(typeof(Stored.CharacterClass)));
        Assert.That(TypeHelper.GetPersistentTypeOf(origin, typeof(Uri)), Is.Null);
    }

    /// <summary>TYP-02: Each assembly has its own stored types.</summary>
    [Test]
    public void AssembliesAreSeparate()
    {
        var first = CreateAssembly("First", null);
        var second = CreateAssembly("Second", null);
        for (var i = 0; i < 2; i++)
        {
            Assert.That(TypeHelper.GetPersistentTypeOf(first, typeof(Thing)), Is.EqualTo(first.GetType("First.Thing")).And.Not.Null);
            Assert.That(TypeHelper.GetPersistentTypeOf(second, typeof(Thing)), Is.EqualTo(second.GetType("Second.Thing")).And.Not.Null);
        }
    }

    /// <summary>TYP-02: Each assembly has its own registry.</summary>
    [Test]
    public void RegistriesAreSeparate()
    {
        var first = CreateAssembly("FirstWithRegistry", typeof(Registry));
        var second = CreateAssembly("SecondWithRegistry", typeof(OtherRegistry));
        for (var i = 0; i < 2; i++)
        {
            Assert.That(TypeHelper.GetPersistentTypeOf(first, typeof(Thing)), Is.EqualTo(typeof(Stored.Thing)));
            Assert.That(TypeHelper.GetPersistentTypeOf(second, typeof(Thing)), Is.EqualTo(typeof(Other.Thing)));
        }
    }

    /// <summary>The first of several stored types counts.</summary>
    [Test]
    public void FirstOfSeveralTypesCounts()
    {
        var assembly = CreateAssembly("WithSeveral", null, "Thing", "SecondThing", "ThirdThing");
        Assert.That(TypeHelper.GetPersistentTypeOf(assembly, typeof(Thing)), Is.EqualTo(assembly.GetTypes().First()).And.Property("Name").EqualTo("Thing"));
    }

    /// <summary>A type which is further below isn't a stored type.</summary>
    [Test]
    public void OnlyTheDirectBaseCounts()
    {
        Assert.That(TypeHelper.GetPersistentTypeOf(typeof(TypeHelperTests).Assembly, typeof(DataModel.Entities.Account)), Is.Null);
        Assert.That(typeof(AccountOfTests).BaseType!.BaseType, Is.EqualTo(typeof(DataModel.Entities.Account)));
    }

    /// <summary>The factory of a registry has no arguments, so it isn't used when there are some.</summary>
    [Test]
    public void ArgumentsAreNotLostWithARegistry()
    {
        var assembly = CreateAssembly("WithArguments", typeof(ValueRegistry));
        var definition = new AttributeDefinition(Guid.NewGuid(), "Level", string.Empty);
        Assert.That(((ConstValueAttribute)TypeHelper.CreateNew(assembly, typeof(ConstValueAttribute), 2.5f, definition)).Value, Is.EqualTo(2.5f));
    }

    /// <summary>The registry of the assembly is asked before its types are searched.</summary>
    [Test]
    public void RegistryIsAskedFirst()
    {
        var assembly = CreateAssembly("WithRegistry", typeof(Registry));
        Assert.That(TypeHelper.GetPersistentTypeOf(assembly, typeof(Thing)), Is.EqualTo(typeof(Stored.Thing)));
        Assert.That(TypeHelper.GetPersistentTypeOf(assembly, typeof(CharacterClass)), Is.Null);
        Assert.That(TypeHelper.CreateNew(assembly, typeof(Thing)), Is.SameAs(Registry.Created));
    }

    /// <summary>New objects are of the stored type, and their constructor gets the arguments.</summary>
    [Test]
    public void NewObjectsAreOfTheStoredType()
    {
        var origin = typeof(TypeHelperTests).Assembly;
        Assert.That(TypeHelper.CreateNew(origin, typeof(CharacterClass)), Is.TypeOf<Stored.CharacterClass>());
        Assert.That(TypeHelper.CreateNew<CharacterClass>(origin), Is.TypeOf<Stored.CharacterClass>());
        var definition = new AttributeDefinition(Guid.NewGuid(), "Level", "Character level");
        var value = (Stored.ConstValueAttribute)TypeHelper.CreateNew(origin, typeof(ConstValueAttribute), 1.5f, definition);
        Assert.That(value.Value, Is.EqualTo(1.5f));
        Assert.That(value.Definition, Is.SameAs(definition));
        Assert.That(() => TypeHelper.CreateNew(origin, typeof(Uri)), Throws.ArgumentException);
    }

    private static Assembly CreateAssembly(string name, Type? registry, params string[] types)
    {
        var builder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
        if (registry is not null)
        {
            builder.SetCustomAttribute(new CustomAttributeBuilder(typeof(PersistentTypeRegistryAttribute).GetConstructors()[0], [registry]));
        }

        var module = builder.DefineDynamicModule(name);
        foreach (var type in types.DefaultIfEmpty("Thing"))
        {
            module.DefineType($"{name}.{type}", TypeAttributes.Public | TypeAttributes.Class, typeof(Thing)).CreateType();
        }

        return builder;
    }

    /// <summary>A registry which knows only one type.</summary>
    public sealed class Registry : IPersistentTypeRegistry
    {
        /// <summary>Gets the created object.</summary>
        public static Stored.Thing Created { get; } = new();

        /// <inheritdoc />
        public IReadOnlyList<PersistentType> Types { get; } = [new PersistentType<Stored.Thing>(() => Created)];
    }

    /// <summary>The registry of another assembly.</summary>
    public sealed class OtherRegistry : IPersistentTypeRegistry
    {
        /// <inheritdoc />
        public IReadOnlyList<PersistentType> Types { get; } = [new PersistentType<Other.Thing>(() => new Other.Thing())];
    }

    /// <summary>A registry with a type whose factory gives another value.</summary>
    public sealed class ValueRegistry : IPersistentTypeRegistry
    {
        /// <inheritdoc />
        public IReadOnlyList<PersistentType> Types { get; } = [new PersistentType<Stored.ConstValueAttribute>(() => new Stored.ConstValueAttribute(1, new AttributeDefinition()))];
    }

    /// <summary>Is two steps above the model.</summary>
    public class CharacterClassOfTests : BasicModel.CharacterClass;

    /// <summary>Is two steps above the model.</summary>
    public class AccountOfTests : BasicModel.Account;
}
