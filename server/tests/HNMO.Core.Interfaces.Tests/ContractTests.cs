// <copyright file="ContractTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>Compares the public types with the list which was written from the specs.</summary>
[TestFixture]
internal class ContractTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] Texts = [typeof(LocalizedString), typeof(LocalizedStringJsonConverter), typeof(LocalizedStringResources), typeof(LocalizedStringResourceExtensions)];

    /// <summary>These aren't in the list: they are original parts of HNMO, or stand in for them.</summary>
    private static readonly string[] Originals = ["DatabaseConnectionLimits", "DatabasePoolProfile", "DeveloperHubAddress", "HnmoSeasonInstance", "HostSettings", "IIdempotentGuildScoreServer"];

    private static readonly Dictionary<string, string[]> Expected = Read();

    /// <summary>Gets the names of all types, so that none is missing and none is too much.</summary>
    [Test]
    public void AllTypesExist()
    {
        var actual = typeof(LocalizedString).Assembly.GetExportedTypes().Where(type => !type.IsNested).Except(Texts).Select(type => type.Name).Except(Originals);
        Assert.That(actual, Is.EquivalentTo(Expected.Keys.Select(NameOf)));
    }

    /// <summary>
    /// Records with only a constructor in the list have exactly the properties of its parameters. They have to be immutable and sealed,
    /// except for the base record of the events.
    /// </summary>
    /// <param name="header">The type.</param>
    [TestCaseSource(nameof(Headers))]
    public void TypeHasTheMembersOfTheContract(string header)
    {
        var type = typeof(LocalizedString).Assembly.GetType($"HNMO.Interfaces.{NameOf(header)}");
        Assert.That(type, Is.Not.Null);
        Assert.That(Describe(type), Is.EqualTo(header));
        var expected = Expected[header].ToHashSet();
        if (header.StartsWith("record", StringComparison.Ordinal))
        {
            Assert.That(type!.IsSealed || type == typeof(ServerInfo), Is.True, "A record is sealed.");
            foreach (var parameter in type.GetConstructors().Single(constructor => constructor.GetParameters().Length > 1).GetParameters())
            {
                if (type.GetProperty(parameter.Name!, Declared) is { } property && !expected.Any(line => line.Contains($" {parameter.Name} {{", StringComparison.Ordinal)))
                {
                    Assert.That(property.PropertyType, Is.EqualTo(parameter.ParameterType));
                    expected.Add($"{NameOf(property.PropertyType)} {property.Name} {{ get init }}");
                }
                else
                {
                    Assert.That(type.GetProperty(parameter.Name!), Is.Not.Null, parameter.Name);
                }
            }
        }

        Assert.That(GetMembers(type!), Is.EquivalentTo(expected));
    }

    /// <summary>What may be missing is marked, which reflection shows only with the annotations.</summary>
    [Test]
    public void OptionalValuesAreMarked()
    {
        var context = new NullabilityInfoContext();
        var actual = typeof(LocalizedString).Assembly.GetExportedTypes().Except(Texts).Where(type => !Originals.Contains(type.Name))
            .SelectMany(type => type.GetProperties(Declared).Where(property => IsOptional(context.Create(property))))
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}");
        Assert.That(
            actual,
            Is.EquivalentTo(new[]
            {
                "Guild.Name", "Guild.Logo", "Guild.Notice", "Guild.Hostility", "Guild.AllianceGuild", "GuildListEntry.PlayerName",
                "LetterHeader.SenderName", "LetterHeader.ReceiverName", "LetterHeader.Subject", "ItemSpecification.GrantedBy", "ItemSpecification.GrantReason", "GameServerAdminResult.Error",
                "MiniGameEndedEvent.WinnerName", "InvasionStartedEvent.MapName", "CastleSiegeStateChangedEvent.DefendingAllianceName",
                "MonsterItemDroppedEvent.KillerName", "ChatMessageEvent.TargetName", "CommunityHighlightEvent.SubjectName", "CommunityHighlightEvent.Detail",
                "CapabilityLeaseVerificationResult.Claims",
            }));

        var results = typeof(LocalizedString).Assembly.GetExportedTypes().Except(Texts).Where(type => !Originals.Contains(type.Name))
            .SelectMany(type => type.GetMethods(Declared).Where(method => type.IsInterface && IsOptional(context.Create(method.ReturnParameter))))
            .Select(method => method.Name);
        Assert.That(results, Is.EquivalentTo(new[] { "RegisterClientAsync", "GetGuildAsync", "GetPersistentGuildNameAsync", "GetPlayerAsync", "GetRoomSnapshot" }));
        var parameters = typeof(LocalizedString).Assembly.GetExportedTypes().Where(type => type.IsInterface && !Originals.Contains(type.Name))
            .SelectMany(type => type.GetMethods(Declared)).SelectMany(method => method.GetParameters())
            .Where(parameter => IsOptional(context.Create(parameter)))
            .Select(parameter => $"{parameter.Member.Name} {parameter.Name}");
        Assert.That(parameters, Is.EquivalentTo(new[] { "DisconnectAccountAsync reason" }));
    }

    /// <summary>Gets whether a reference may be missing, also inside of a generic type.</summary>
    private static bool IsOptional(NullabilityInfo info)
        => (!info.Type.IsValueType && info.ReadState == NullabilityState.Nullable) || info.GenericTypeArguments.Any(IsOptional);

    private static IEnumerable<string> Headers() => Expected.Keys;

    private static Dictionary<string, string[]> Read()
    {
        var result = new Dictionary<string, List<string>>();
        List<string>? members = null;
        foreach (var line in File.ReadLines(Path.Combine(TestContext.CurrentContext.TestDirectory, "Catalog", "interfaces.contract")))
        {
            if (line.StartsWith("  ", StringComparison.Ordinal))
            {
                members!.Add(line[2..]);
            }
            else if (line.Length > 0 && line[0] != '#')
            {
                result.Add(line.TrimStart('!', ' '), members = []);
            }
        }

        return result.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static string NameOf(string header) => header.Split(" : ")[0].Split(' ')[^1];

    private static string NameOf(Type type)
    {
        if (type.IsArray)
        {
            return $"{NameOf(type.GetElementType()!)}[]";
        }

        return type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>" : type.Name;
    }

    private static string Describe(Type? type)
    {
        if (type!.IsEnum)
        {
            return $"enum {type.Name}" + (Enum.GetUnderlyingType(type) == typeof(int) ? string.Empty : $" : {Enum.GetUnderlyingType(type).Name}");
        }

        var isRecord = type.GetMethod("<Clone>$") is not null;
        var modifier = type.IsInterface ? string.Empty : type is { IsAbstract: true, IsSealed: true } ? "static " : type.IsAbstract ? "abstract " : string.Empty;
        var bases = type.GetInterfaces().Except(type.GetInterfaces().SelectMany(x => x.GetInterfaces())).Except(type.BaseType?.GetInterfaces() ?? []).Where(x => !x.Name.StartsWith("IEquatable", StringComparison.Ordinal)).Select(NameOf).Order(StringComparer.Ordinal).ToList();
        if (type.BaseType is { } parent && parent != typeof(object))
        {
            bases.Insert(0, parent.Name);
        }

        return $"{modifier}{(type.IsInterface ? "interface" : isRecord ? "record" : "class")} {type.Name}{(bases.Count == 0 ? string.Empty : " : " + string.Join(", ", bases))}";
    }

    private static IEnumerable<string> GetMembers(Type type)
    {
        if (type.IsEnum)
        {
            return [string.Join(", ", Enum.GetValues(type).Cast<object>().Select(value => $"{value} = {Convert.ToInt32(value)}"))];
        }

        var constructors = type.GetConstructors(Declared | BindingFlags.NonPublic)
            .Where(constructor => !constructor.IsStatic && !constructor.IsPrivate && !constructor.IsDefined(typeof(CompilerGeneratedAttribute)) && !IsCopy(constructor))
            .Select(constructor => $"new({Parameters(constructor)})");
        var constants = type.GetFields(Declared).Select(field => $"{(field.IsLiteral ? "const" : "field")} {NameOf(field.FieldType)} {field.Name} = {field.GetRawConstantValue()}");
        var properties = type.GetProperties(Declared).Where(property => property.Name != "EqualityContract").Select(Describe);
        var methods = type.GetMethods(Declared).Where(method => !method.IsSpecialName && !method.IsDefined(typeof(CompilerGeneratedAttribute)))
            .Select(method => $"{(method.IsStatic ? "static " : string.Empty)}{NameOf(method.ReturnType)} {method.Name}({Parameters(method)})");
        return constructors.Concat(constants).Concat(properties).Concat(methods);

        bool IsCopy(ConstructorInfo constructor) => constructor.GetParameters() is [var single] && single.ParameterType == type;
    }

    private static string Describe(PropertyInfo property)
    {
        var modifier = property.GetMethod!.IsStatic ? "static " : property.GetMethod is { IsVirtual: true, IsFinal: false } && !property.DeclaringType!.IsInterface ? "virtual " : string.Empty;
        var setter = property.SetMethod is not { } method ? string.Empty : method.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? " init" : " set";
        return $"{modifier}{NameOf(property.PropertyType)} {property.Name} {{ get{setter} }}";
    }

    private static string Parameters(MethodBase method) => string.Join(", ", method.GetParameters().Select(parameter =>
        $"{NameOf(parameter.ParameterType)} {parameter.Name}" + (parameter.HasDefaultValue ? $" = {parameter.DefaultValue ?? "default"}" : string.Empty)));
}
