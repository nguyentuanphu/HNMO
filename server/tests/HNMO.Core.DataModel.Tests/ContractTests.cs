// <copyright file="ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// Compares every public type with the catalog files, on which databases and generated code depend.
/// </summary>
[TestFixture]
internal class ContractTests
{
    private const string MissingMark = "  << ";

    private static readonly IReadOnlyDictionary<string, string[]> Types = ReadCatalog("types.contract");

    private static readonly IReadOnlyDictionary<string, string[]> Enums = ReadCatalog("enums.contract");

    private static IEnumerable<string> TypeHeaders => Types.Keys;

    private static IEnumerable<string> EnumHeaders => Enums.Keys;

    private static IEnumerable<string> AwaitedTypes => Types.Values
        .SelectMany(x => x)
        .Where(x => x.Contains(MissingMark))
        .Select(x => x[(x.IndexOf(MissingMark, StringComparison.Ordinal) + MissingMark.Length)..])
        .Distinct();

    [Test]
    public void CatalogsListExactlyThePublicTypes()
    {
        var types = typeof(Item).Assembly.GetExportedTypes();

        Assert.That(types.Where(x => !x.IsEnum).Select(ContractText.Header), Is.EquivalentTo(Types.Keys));
        Assert.That(types.Where(x => x.IsEnum).Select(EnumHeader), Is.EquivalentTo(Enums.Keys));
    }

    /// <summary>DM-059 for the attributes and the slot numbers; the other parts of the vector wait for missing members.</summary>
    /// <param name="header">The first line of the type in the catalog.</param>
    [TestCaseSource(nameof(TypeHeaders))]
    public void MembersMatchTheCatalog(string header)
    {
        var expected = Types[header].Where(x => !x.Contains(MissingMark)).Select(Normalize);
        Assert.That(ContractText.Members(FindType(header)).Select(Normalize), Is.EquivalentTo(expected));
    }

    /// <summary>A misspelled type would never appear, and its members would be forgotten.</summary>
    [Test]
    public void MarksNameKnownTypes()
    {
        Assert.That(AwaitedTypes, Is.EquivalentTo(new[]
        {
            "AggregateType", "AreaSkillSettings", "AttributeDefinition", "AttributeRelationship", "CharacterQuestState", "CloneableAttribute",
            "ConstantElement", "ConstValueAttribute", "DropItemGroup", "GameMapDefinition", "IAttributeSystem", "IElement", "ItemDropItemGroup",
            "ItemPriceDefinition", "LetterHeader", "LocalizedString", "MagicEffectDefinition", "MasterSkillDefinition", "Properties.Resources",
            "SimpleElement", "SkillComboDefinition", "StatAttribute",
        }));
    }

    /// <summary>When this fails, the members which waited for the type can be added and their marks removed.</summary>
    /// <param name="awaited">The end of the full name of the type.</param>
    [TestCaseSource(nameof(AwaitedTypes))]
    public void AwaitedTypeIsStillMissing(string awaited)
    {
        // The folder also has the projects on which the data model depends.
        var types = Directory.GetFiles(AppContext.BaseDirectory, "HNMO.*.dll")
            .Select(Assembly.LoadFrom)
            .Where(x => x != typeof(ContractTests).Assembly)
            .SelectMany(x => x.GetExportedTypes())
            .ToList();

        Assert.That(types, Does.Contain(typeof(Item)));
        Assert.That(types.Where(x => x.FullName!.EndsWith("." + awaited, StringComparison.Ordinal)), Is.Empty);
    }

    [TestCaseSource(nameof(EnumHeaders))]
    public void EnumMembersMatchTheCatalog(string header)
    {
        var type = FindType(header);
        var actual = type.GetFields().Where(x => x.IsLiteral).Select(x => $"{x.Name}={Convert.ToInt64(x.GetRawConstantValue())}");
        Assert.That(actual, Is.EqualTo(Enums[header].SelectMany(x => x.Split(' '))));
    }

    [Test]
    public void ModelClassesCanBeInheritedAndCreated()
    {
        var types = typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsClass && !typeof(Attribute).IsAssignableFrom(x) && !(x.IsAbstract && x.IsSealed)).ToList();

        Assert.That(types, Has.Count.EqualTo(29));
        Assert.That(types.Where(x => x.IsSealed || x.IsAbstract || x.GetConstructor(Type.EmptyTypes) is null), Is.Empty);
    }

    /// <summary>
    /// DM-060, as far as the types decide it. The realms share all types. Their content differs by data, active flags, versions and plug-ins.
    /// </summary>
    [Test]
    public void RealmsShareVersionsAndSlots()
    {
        Assert.That((int)GameVersion.Version097d, Is.EqualTo(9704));
        Assert.That((int)GameVersion.Season6Episode3, Is.EqualTo(603000));
        Assert.That(Enum.GetValues<GameVersion>().Max(), Is.EqualTo(GameVersion.Season6Episode3));
        Assert.That(InventoryConstants.PentagramSlot, Is.EqualTo(236));
        Assert.That(new Item(), Has.Property(nameof(Item.PentagramElement)).EqualTo(0).And.Property(nameof(Item.PentagramErrtels)).Null);
    }

    private static Type FindType(string header)
    {
        var name = Regex.Match(header, @"^(?:static )?([\w.]+)").Groups[1].Value;
        return typeof(Item).Assembly.GetType("HNMO.DataModel." + name, throwOnError: true)!;
    }

    private static string EnumHeader(Type type)
    {
        var underlying = Enum.GetUnderlyingType(type) == typeof(byte) ? "byte" : Enum.GetUnderlyingType(type) == typeof(int) ? "int" : "?";
        return $"{type.FullName!["HNMO.DataModel.".Length..]} : {underlying}{(type.IsDefined(typeof(FlagsAttribute), false) ? " [Flags]" : string.Empty)}";
    }

    /// <summary>The order of attributes has no meaning.</summary>
    private static string Normalize(string line)
    {
        var attributes = Regex.Matches(line, @" \[[^\]]+\]").Select(x => x.Value).Order(StringComparer.Ordinal);
        return Regex.Replace(line, @" \[[^\]]+\]", string.Empty) + string.Concat(attributes);
    }

    private static Dictionary<string, string[]> ReadCatalog(string name)
    {
        using var reader = new StreamReader(typeof(ContractTests).Assembly.GetManifestResourceStream(name)!);
        var result = new Dictionary<string, List<string>>();
        List<string> members = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line[0] == ' ')
            {
                members.Add(line.Trim());
            }
            else
            {
                result.Add(line, members = []);
            }
        }

        return result.ToDictionary(x => x.Key, x => x.Value.ToArray());
    }
}
