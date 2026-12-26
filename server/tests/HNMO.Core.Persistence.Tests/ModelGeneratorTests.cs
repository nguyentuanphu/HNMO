// <copyright file="ModelGeneratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Json;
using HNMO.Persistence.SourceGenerator;

/// <summary>Tests the generator of the stored classes and the classes which it made (section 2.5 of the generators-and-telemetry spec).</summary>
[TestFixture]
[NonParallelizable]
public class ModelGeneratorTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private static readonly Type[] StoredTypes = [.. typeof(BasicModel.Account).Assembly.GetTypes().Where(x => x.Namespace == "HNMO.Persistence.BasicModel" && x.IsPublic && x.IsAssignableTo(typeof(IIdentifiable)))];

    /// <summary>The first cases of PSG-007.</summary>
    /// <param name="expected">The expected exit code.</param>
    /// <param name="args">The arguments.</param>
    [TestCase(1)]
    [TestCase(1, "HNMO.Persistence")]
    [TestCase(2, "HNMO.Unknown", "out")]
    [TestCase(2, "HNMO.Unknown", "out", "more")]
    [TestCase(2, "hnmo.persistence", "out")]
    [TestCase(2, "HNMO.Persistence.InMemory", "out")]
    public void WrongArgumentsHaveTheirExitCode(int expected, params string[] args)
    {
        var (code, output) = Run(args);
        Assert.That(code, Is.EqualTo(expected));
        Assert.That(output, expected == 2 ? Is.EqualTo($"No generator found for target assembly '{args[0]}'.{Environment.NewLine}") : Is.Not.Empty);
    }

    /// <summary>PSG-007 for the memory. The files in the project are the ones which the generator writes now.</summary>
    [Test]
    public void FilesInTheProjectAreUpToDate()
    {
        var target = Directory.CreateTempSubdirectory();
        try
        {
            Assert.That(Run("HNMO.Persistence", target.FullName).Code, Is.Zero);
            var written = target.GetFiles().ToDictionary(x => x.Name, x => File.ReadAllBytes(x.FullName));
            var project = Directory.GetFiles(Path.Combine(SourceFolder(), "BasicModel"), "*.Generated.cs").ToDictionary(x => Path.GetFileName(x)!, File.ReadAllText);
            Assert.That(written.Keys, Is.EquivalentTo(StoredTypes.Select(x => $"{x.Name}.Generated.cs")));
            Assert.That(project.Keys, Is.EquivalentTo(written.Keys));
            Assert.That(written.Where(x => project[x.Key].Replace("\r\n", "\n", StringComparison.Ordinal) != System.Text.Encoding.UTF8.GetString(x.Value).Replace("\r\n", "\n", StringComparison.Ordinal)).Select(x => x.Key), Is.Empty);
            Assert.That(written.Values.All(x => x[0] != 0xEF), Is.True, "The files have no byte order mark.");
        }
        finally
        {
            target.Delete(true);
        }
    }

    /// <summary>There is a class for each type of the data model which everybody can create, and for some types of other projects.</summary>
    [Test]
    public void EachTypeHasItsStoredClass()
    {
        var expected = typeof(GameConfiguration).Assembly.GetExportedTypes()
            .Where(x => x is { IsClass: true, IsAbstract: false, IsSealed: false } && x.GetConstructor(Type.EmptyTypes) is not null)
            .Concat([typeof(AttributeSystem.AttributeDefinition), typeof(AttributeSystem.StatAttribute), typeof(AttributeSystem.ConstValueAttribute), typeof(AttributeSystem.AttributeRelationship), typeof(Interfaces.LetterHeader), typeof(Interfaces.Friend), typeof(Core.PlugIns.PlugInConfiguration)]).ToList();
        Assert.That(expected, Has.Count.EqualTo(118));
        Assert.That(StoredTypes.Select(x => x.BaseType), Is.EquivalentTo(expected));
    }

    /// <summary>The types of other projects come last, in the order of section 2.5.2.</summary>
    [Test]
    public void TypesOfOtherProjectsComeLast()
        => Assert.That(new BasicModelGenerator().GenerateSources().Select(x => x.Name).TakeLast(7), Is.EqualTo(new[] { "AttributeDefinition", "StatAttribute", "ConstValueAttribute", "AttributeRelationship", "LetterHeader", "Friend", "PlugInConfiguration" }));

    /// <summary>The general shape, and PSG-008.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(StoredTypes))]
    public void StoredClassHasTheShapeOfTheContract(Type type)
    {
        var model = type.BaseType!;
        Assert.That(type.Name, Is.EqualTo(model.Name));
        Assert.That(type.IsAssignableTo(typeof(IConvertibleTo<>).MakeGenericType(type)), Is.True);
        Assert.That(type.GetProperty("Id", Declared) is not null, Is.EqualTo(model.GetProperty("Id") is null));
        Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null);
        foreach (var constructor in model.GetConstructors())
        {
            var stored = type.GetConstructor([.. constructor.GetParameters().Select(x => x.ParameterType)]);
            Assert.That(stored, Is.Not.Null, constructor.ToString());
            Assert.That(stored!.GetParameters().Select(x => x.RawDefaultValue), Is.EqualTo(constructor.GetParameters().Select(x => x.RawDefaultValue)));
        }

        foreach (var property in model.GetProperties())
        {
            var isWrapped = property.GetMethod is { IsVirtual: true, IsFinal: false } && !property.PropertyType.IsValueType && !property.PropertyType.IsArray
                && !(property.PropertyType.IsGenericType && property.PropertyType.GetGenericArguments()[0].IsPrimitive);
            var raw = type.GetProperty("Raw" + property.Name, Declared);
            Assert.That(raw is not null, Is.EqualTo(isWrapped), property.Name);
            if (raw is null)
            {
                continue;
            }

            var wrapper = type.GetProperty(property.Name, Declared)!;
            Assert.That(wrapper.PropertyType, Is.EqualTo(property.PropertyType));
            Assert.That((wrapper.IsDefined(typeof(JsonIgnoreAttribute)), raw.IsDefined(typeof(JsonIgnoreAttribute))), Is.EqualTo((true, false)));
            Assert.That(raw.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name, Is.EqualTo(char.ToLowerInvariant(property.Name[0]) + property.Name[1..]));
            Assert.That((wrapper.SetMethod?.IsPublic, wrapper.SetMethod?.IsFamily), Is.EqualTo((property.SetMethod?.IsPublic, property.SetMethod?.IsFamily)));
            if (property.PropertyType.IsGenericType)
            {
                Assert.That(raw.PropertyType.GetGenericTypeDefinition(), Is.EqualTo(property.PropertyType.GetGenericTypeDefinition()));
                Assert.That(raw.PropertyType.GetGenericArguments()[0].BaseType, Is.EqualTo(property.PropertyType.GetGenericArguments()[0]));
                Assert.That(raw.CanWrite, Is.False);
            }
            else
            {
                Assert.That((raw.PropertyType.Name, raw.PropertyType.IsAssignableTo(property.PropertyType)), Is.EqualTo((property.PropertyType.Name, true)));
                Assert.That(raw.CanWrite, Is.EqualTo(property.CanWrite));
            }
        }
    }

    /// <summary>No collection of a new object is missing, and what is put into it is stored.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(StoredTypes))]
    public void NewObjectsHaveTheirCollectionsAndReferences(Type type)
    {
        var stored = Activator.CreateInstance(type)!;
        foreach (var property in type.GetProperties(Declared).Where(x => x.Name.StartsWith("Raw", StringComparison.Ordinal)))
        {
            var wrapper = type.GetProperty(property.Name[3..], Declared)!;
            if (property.PropertyType.IsGenericType)
            {
                var element = Activator.CreateInstance(property.PropertyType.GetGenericArguments()[0]);
                var collection = wrapper.GetValue(stored)!;
                typeof(ICollection<>).MakeGenericType(wrapper.PropertyType.GetGenericArguments()).GetMethod("Add")!.Invoke(collection, [element]);
                Assert.That(((System.Collections.IEnumerable)property.GetValue(stored)!).Cast<object>().Single(), Is.SameAs(element));
                Assert.That(wrapper.GetValue(stored), Is.SameAs(collection));
                if (wrapper.SetMethod is { } setter)
                {
                    var other = Activator.CreateInstance(property.PropertyType.GetGenericArguments()[0]);
                    var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(wrapper.PropertyType.GetGenericArguments()))!;
                    list.Add(other);
                    list.Add(element);
                    list.Add(other);
                    setter.Invoke(stored, [list]);
                    var values = ((System.Collections.IEnumerable)property.GetValue(stored)!).Cast<object>().ToList();
                    Assert.That((values.Count, ReferenceEquals(values[0], other), ReferenceEquals(values[1], element), ReferenceEquals(values[2], other)), Is.EqualTo((3, true, true, true)));
                    setter.Invoke(stored, [wrapper.GetValue(stored)]);
                    Assert.That(((System.Collections.IEnumerable)property.GetValue(stored)!).Cast<object>().Count(), Is.EqualTo(3), "It can be set to itself.");
                }
            }
            else if (wrapper.SetMethod is not null)
            {
                var value = Activator.CreateInstance(property.PropertyType);
                wrapper.SetMethod.Invoke(stored, [value]);
                Assert.That(property.GetValue(stored), Is.SameAs(value));
                property.SetValue(stored, null);
                Assert.That(wrapper.GetValue(stored), Is.Null);
                wrapper.SetMethod.Invoke(stored, [value]);
                wrapper.SetMethod.Invoke(stored, [null]);
                Assert.That(property.GetValue(stored), Is.Null);

                // An object which can't be stored is visible only for the data model.
                var plain = Activator.CreateInstance(wrapper.PropertyType);
                wrapper.SetMethod.Invoke(stored, [plain]);
                Assert.That(wrapper.GetValue(stored), Is.SameAs(plain));
                Assert.That(property.GetValue(stored), Is.Null);
            }
        }

        foreach (var property in type.GetProperties().Where(x => x.PropertyType.IsGenericType && x.PropertyType.IsAssignableTo(typeof(System.Collections.IEnumerable)) && !x.IsDefined(typeof(TransientAttribute))))
        {
            Assert.That(property.GetValue(stored), Is.Not.Null, property.Name);
        }
    }

    /// <summary>ADP-08.</summary>
    [Test]
    public void OnlyTheIdentifierIsCompared()
    {
        var id = new Guid("55555555-5555-7555-8555-555555555555");
        Assert.That(new BasicModel.Account { Id = id }, Is.EqualTo(new BasicModel.Account { Id = id }));
        Assert.That(new BasicModel.Account { Id = id }.GetHashCode(), Is.EqualTo(new BasicModel.Account { Id = id }.GetHashCode()).And.EqualTo(id.GetHashCode()));
        Assert.That(new BasicModel.Account().Equals(new BasicModel.Character()), Is.True, "The type isn't compared.");
        Assert.That(new BasicModel.Account().Equals(new BasicModel.Account()), Is.True, "The empty identifier is one like the others.");
        Assert.That(new BasicModel.Account { Id = id }, Is.Not.EqualTo(new BasicModel.Account()));
        Assert.That(new BasicModel.Account().Equals("text"), Is.False);
        Assert.That(new BasicModel.Account().Equals(null), Is.False);
        var account = new BasicModel.Account();
        Assert.That(account.Convert(), Is.SameAs(account));
    }

    private static (int Code, string Output) Run(params string[] args)
    {
        var previous = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            return (Program.Main(args), output.ToString());
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    private static string SourceFolder([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "Core", "Persistence"));
}
