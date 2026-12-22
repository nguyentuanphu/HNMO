// <copyright file="ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.Annotations;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Properties;
using HNMO.Interfaces;

/// <summary>
/// Compares every public type with the catalog files, on which databases and generated code depend.
/// </summary>
[TestFixture]
internal class ContractTests
{
    private const string MissingMark = "  << ";

    private const string TextPrefix = "Properties.Resources.";

    private static readonly IReadOnlyDictionary<string, string[]> Types = ReadCatalog("types.contract");

    private static readonly IReadOnlyDictionary<string, string[]> Enums = ReadCatalog("enums.contract");

    private static IEnumerable<string> TypeHeaders => Types.Keys;

    private static IEnumerable<string> EnumHeaders => Enums.Keys;

    private static IEnumerable<string> AwaitedTypes => Awaited.Where(x => !x.StartsWith(TextPrefix, StringComparison.Ordinal));

    private static IEnumerable<string> AwaitedTexts => Awaited.Where(x => x.StartsWith(TextPrefix, StringComparison.Ordinal)).Select(x => x[TextPrefix.Length..]);

    private static IEnumerable<string> Awaited => Types.Values
        .SelectMany(x => x)
        .Where(x => x.Contains(MissingMark))
        .SelectMany(x => x[(x.IndexOf(MissingMark, StringComparison.Ordinal) + MissingMark.Length)..].Split(", "))
        .Distinct();

    [Test]
    public void CatalogsListExactlyThePublicTypes()
    {
        var types = typeof(Item).Assembly.GetExportedTypes();

        Assert.That(types.Where(x => !x.IsEnum).Select(ContractText.Header), Is.EquivalentTo(Types.Keys));
        Assert.That(types.Where(x => x.IsEnum).Select(EnumHeader), Is.EquivalentTo(Enums.Keys));
    }

    /// <summary>DM-059 for the attributes and the slot numbers. The marks of the secret properties wait for their attribute.</summary>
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
            "ClientLanguage", "GuildPosition", "IConnectServerSettings", "IGameClientVersion", "Interfaces.Guild", "IpResolverType",
            "LetterHeader", "PlugInConfiguration", "SecretAttribute",
        }));
    }

    /// <summary>Each missing text has a missing property. A misspelled text would never appear.</summary>
    [Test]
    public void MarksNameKnownTexts()
    {
        Assert.That(AwaitedTexts, Is.EquivalentTo(Types["Properties.Resources"].Where(x => x.Contains(MissingMark)).Select(x => x.Split(' ')[0])));
        Assert.That(AwaitedTexts.Count(), Is.EqualTo(38));
    }

    /// <summary>When this fails, the members which waited for the text can be added and their marks removed.</summary>
    /// <param name="key">The key of the text.</param>
    [TestCaseSource(nameof(AwaitedTexts))]
    public void AwaitedTextIsStillMissing(string key)
    {
        Assert.That(Resources.ResourceManager.GetString(key, CultureInfo.InvariantCulture), Is.Null);
        Assert.That(Resources.ResourceManager.GetString(key, new("vi")), Is.Null);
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

    [Test]
    public void AttributesCannotBeInherited()
    {
        var attributes = typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsAssignableTo(typeof(Attribute))).ToList();
        Assert.That(attributes.Select(x => x.Name), Does.Contain("TransientAttribute"));
        Assert.That(attributes.Where(x => !x.IsSealed), Is.Empty);
    }

    /// <summary>A class which inherits from a marked one is marked too.</summary>
    [Test]
    public void InheritedClassesAreAggregateRootsToo()
    {
        Assert.That(typeof(TestConfiguration).IsDefined(typeof(AggregateRootAttribute), true), Is.True);
        Assert.That(typeof(TestMonster).IsDefined(typeof(AggregateRootAttribute), true), Is.False);

        var roots = typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsDefined(typeof(AggregateRootAttribute), false)).Select(x => x.Namespace!.Split('.')[^1]);
        Assert.That((roots.Count(x => x == "Configuration"), roots.Count(x => x == "Entities")), Is.EqualTo((7, 15)));
    }

    [TestCaseSource(nameof(EnumHeaders))]
    public void EnumMembersMatchTheCatalog(string header)
    {
        var type = FindType(header);
        var actual = type.GetFields().Where(x => x.IsLiteral).Select(x => $"{x.Name}={Convert.ToInt64(x.GetRawConstantValue())}");
        Assert.That(actual, Is.EqualTo(Enums[header].SelectMany(x => x.Split(' '))));
    }

    /// <summary>Only the base class of the endpoints and the class of the texts cannot be created.</summary>
    [Test]
    public void ModelClassesCanBeInheritedAndCreated()
    {
        var types = typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsClass && !typeof(Attribute).IsAssignableFrom(x) && !(x.IsAbstract && x.IsSealed) && !ContractText.IsRecord(x) && x != typeof(ServerEndpoint) && x != typeof(Resources)).ToList();

        Assert.That(types, Has.Count.EqualTo(111));
        Assert.That(types.Where(x => x.IsSealed || x.IsAbstract || x.GetConstructor(Type.EmptyTypes) is null), Is.Empty);
    }

    [Test]
    public void OnlyMarkedTypesCanBeCloned()
    {
        foreach (var type in typeof(Item).Assembly.GetExportedTypes().Where(x => x is { IsClass: true, IsEnum: false }))
        {
            Type[] expected = type.IsDefined(typeof(CloneableAttribute), false)
                ? [typeof(IAssignable), typeof(IAssignable<>).MakeGenericType(type), typeof(ICloneable<>).MakeGenericType(type)]
                : [];
            var inherited = type.BaseType!.GetInterfaces();
            Assert.That(type.GetInterfaces().Except(inherited).Where(ContractText.IsForCloning).Where(x => x != typeof(IAssignable<object>)), Is.EquivalentTo(expected.Except(inherited)), type.Name);
        }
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
        Assert.That((InventoryConstants.FirstStoreItemSlotIndex, InventoryConstants.PentagramSlot), Is.EqualTo((204, 236)));
        var arena = new TestConfiguration { DuelConfiguration = new() };
        arena.Maps.Add(new() { BattleZone = new() });
        Assert.That(new GameServerDefinition { PvpEnabled = false }.PvpEnabled, Is.False);
        Assert.That(new object?[] { arena.DuelConfiguration, arena.Maps.Single().BattleZone }, Has.None.Null);
        Assert.That(new Item(), Has.Property(nameof(Item.PentagramElement)).EqualTo(0).And.Property(nameof(Item.PentagramErrtels)).Null);
    }

    /// <summary>
    /// DM-060 for the filter of the versions. The model has no filter of its own, but these types need both values for it.
    /// </summary>
    /// <param name="ceiling">The highest version of the realm.</param>
    /// <param name="expected">The expected names.</param>
    [TestCase(GameVersion.Season6Episode3, "No version, Classic, After classic, Last")]
    [TestCase(GameVersion.Version097d, "No version, Classic")]
    public void RealmsFilterByVersionAndActivity(GameVersion ceiling, string expected)
    {
        (string Name, GameVersion Version, bool IsActive)[] rows =
        [
            ("No version", GameVersion.Unknown, true), ("Classic", GameVersion.Version097d, true), ("Inactive", GameVersion.Version097d, false),
            ("After classic", GameVersion.Version097p, true), ("Last", GameVersion.Season6Episode3, true),
        ];
        Check(rows.Select(x => new CharacterClass { Name = x.Name, IntroducedIn = x.Version, IsActive = x.IsActive }), x => x.IntroducedIn, x => x.IsActive, x => x.Name);
        Check(rows.Select(x => new GameMapDefinition { Name = x.Name, IntroducedIn = x.Version, IsActive = x.IsActive }), x => x.IntroducedIn, x => x.IsActive, x => x.Name);
        Check(rows.Select(x => new ItemDefinition { Name = x.Name, IntroducedIn = x.Version, IsActive = x.IsActive }), x => x.IntroducedIn, x => x.IsActive, x => x.Name);
        Check(rows.Select(x => new MonsterDefinition { Designation = x.Name, IntroducedIn = x.Version, IsActive = x.IsActive }), x => x.IntroducedIn, x => x.IsActive, x => x.Designation);
        Check(rows.Select(x => new MiniGameDefinition { Name = x.Name, IntroducedIn = x.Version, IsActive = x.IsActive }), x => x.IntroducedIn, x => x.IsActive, x => x.Name);

        void Check<T>(IEnumerable<T> all, Func<T, GameVersion> version, Func<T, bool> isActive, Func<T, LocalizedString> name)
        {
            Assert.That(string.Join(", ", all.Where(x => isActive(x) && version(x) <= ceiling).Select(x => name(x).Value)), Is.EqualTo(expected));
        }
    }

    private static Type FindType(string header)
    {
        return typeof(Item).Assembly.GetExportedTypes().Single(x => (x.IsEnum ? EnumHeader(x) : ContractText.Header(x)) == header);
    }

    private static string EnumHeader(Type type)
    {
        return $"{type.FullName!["HNMO.DataModel.".Length..]} : {ContractText.Keywords[Enum.GetUnderlyingType(type)]}{(type.IsDefined(typeof(FlagsAttribute), false) ? " [Flags]" : string.Empty)}";
    }

    /// <summary>The order of attributes has no meaning.</summary>
    private static string Normalize(string line)
    {
        var attributes = Regex.Matches(line, @" \[[^\]]+\]").Select(x => x.Value).Order(StringComparer.Ordinal);
        return Regex.Replace(line, @" \[[^\]]+\]", string.Empty) + string.Concat(attributes);
    }

    internal static Dictionary<string, string[]> ReadCatalog(string name)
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
