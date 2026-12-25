// <copyright file="SettingsHaveReadersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HNMO.PlugIns;

/// <summary>
/// A host may only see settings which do something: every setting of a plug-in which the general editor of the admin panel
/// shows has to be read by the server or the website. A page which only shows and saves it doesn't count.
/// The compiled code is searched, so two settings with the same name are not mixed up.
/// </summary>
[TestFixture]
public class SettingsHaveReadersTests
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    // Read by their own page of the panel only, and that is all they are for.
    private static readonly string[] ForThePanel =
    [
        "ChaosRecipeOverride.RecipeName", // the host recognises the row by it, as with the names below
        "ClassDamageRateEntry.NameEn",
        "ClassDamageRateEntry.NameVi",
        "MapRuleEntry.MapName",
        "S6ExchangeTier.LabelEn",
        "S6ExchangeTier.LabelVi",
        "TalismanDefinitionConfig.NameEn",
        "TalismanDefinitionConfig.NameVi",
        "MonsterAttributeScalerConfiguration.ScaleAllPercentage", // sets all the other percentages, which are read
        "SeasonPlanConfiguration.TimeZone", // in which the page shows the dates of the stages
    ];

    /// <summary>
    /// Every visible setting has a reader. One without must get a reader, or <c>[Browsable(false)]</c>: then it isn't shown,
    /// and a saved value stays.
    /// </summary>
    [Test]
    public void EveryVisibleSettingIsRead()
    {
        var types = GetHnmoTypes();
        var settings = types
            .SelectMany(type => type.GetInterfaces())
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ISupportCustomConfiguration<>))
            .Select(type => type.GenericTypeArguments[0])
            .Distinct()
            .Aggregate(new HashSet<Type>(), Collect);
        Assert.That(settings, Has.Count.GreaterThan(50), "the settings are found");

        var read = types
            .Where(type => type.Namespace is not { } name
                           || !(name.StartsWith("HNMO.Web.AdminPanel.Pages", StringComparison.Ordinal) || name.StartsWith("HNMO.Persistence.Initialization", StringComparison.Ordinal)))
            .SelectMany(GetReadGetters)
            .ToHashSet();
        var unread = settings
            .Where(type => type.Assembly.GetName().Name!.StartsWith("HNMO", StringComparison.Ordinal))
            .SelectMany(type => VisibleProperties(type).Where(property => !IsRead(type, property, read)).Select(property => $"{type.Name}.{property.Name}"))
            .Except(ForThePanel)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.That(unread, Is.Empty, string.Join(Environment.NewLine, unread));
    }

    /// <summary>
    /// The same for the game data, whose objects have a general editor, too. The persistence copies every value and doesn't count.
    /// </summary>
    [Test]
    public void EveryVisibleValueOfTheGameDataIsRead()
    {
        var types = GetHnmoTypes();
        var read = types
            .Where(type => type.Namespace is not { } name
                           || !(name.StartsWith("HNMO.Web.AdminPanel.Pages", StringComparison.Ordinal) || name.StartsWith("HNMO.Persistence", StringComparison.Ordinal)))
            .SelectMany(GetReadGetters)
            .ToHashSet();
        // Not in the list: the installed updates (read by the persistence), a type which nothing uses, and the terms of the item
        // tables, which are read where new game data is made.
        var unread = types
            .Where(type => type.IsClass && type.IsPublic && type.Namespace?.StartsWith("HNMO.DataModel.Configuration", StringComparison.Ordinal) is true)
            .Where(type => type != typeof(DataModel.Configuration.ConfigurationUpdate) && type != typeof(DataModel.Configuration.LevelDependentDamage) && type != typeof(DataModel.Configuration.Items.ItemStatTerms))
            .SelectMany(type => VisibleProperties(type).Where(property => property.DeclaringType == type && !IsRead(type, property, read)).Select(property => $"{type.Name}.{property.Name}"))
            .Where(name => !name.EndsWith(".Name", StringComparison.Ordinal) && !name.EndsWith(".Description", StringComparison.Ordinal) && name != "ItemOptionCombinationBonus.Number")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.That(unread, Is.Empty, string.Join(Environment.NewLine, unread));
    }

    private static List<Type> GetHnmoTypes() => Directory.GetFiles(AppContext.BaseDirectory, "HNMO*.dll")
        .Where(file => !Path.GetFileName(file).Contains("Tests", StringComparison.Ordinal) && !Path.GetFileName(file).Contains("DesignTime", StringComparison.Ordinal))
        .Select(TryLoad)
        .OfType<Assembly>()
        .SelectMany(GetTypes)
        .ToList();

    private static HashSet<Type> Collect(HashSet<Type> found, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsArray)
        {
            return Collect(found, type.GetElementType()!);
        }

        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
        {
            return type.GenericTypeArguments.Aggregate(found, Collect);
        }

        // The game data (items, maps, monsters) is no setting of a plug-in.
        if (type.IsEnum || type.Namespace?.StartsWith("HNMO", StringComparison.Ordinal) is not true || type.Namespace.StartsWith("HNMO.DataModel", StringComparison.Ordinal) || !found.Add(type))
        {
            return found;
        }

        return VisibleProperties(type).Aggregate(found, (all, property) => Collect(all, property.PropertyType));
    }

    private static IEnumerable<PropertyInfo> VisibleProperties(Type type) => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.GetMethod is not null && property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0)
        .Where(property => property.GetCustomAttribute<BrowsableAttribute>()?.Browsable ?? true);

    private static bool IsRead(Type type, PropertyInfo property, HashSet<MethodBase> read)
    {
        var getter = property.GetMethod!;
        if (read.Contains(Definition(getter)))
        {
            return true;
        }

        // Read through an interface of the settings.
        return type.GetInterfaces().Any(contract =>
        {
            var map = type.GetInterfaceMap(contract);
            var index = Array.IndexOf(map.TargetMethods, getter);
            return index >= 0 && read.Contains(Definition(map.InterfaceMethods[index]));
        });
    }

    private static MethodBase Definition(MethodInfo method) => method.GetBaseDefinition() is { DeclaringType: { IsGenericType: true, IsGenericTypeDefinition: false } generic } definition
        ? generic.GetGenericTypeDefinition().Module.ResolveMethod(definition.MetadataToken)!
        : method.Module.ResolveMethod(method.GetBaseDefinition().MetadataToken) is { } own && method.GetBaseDefinition().Module == method.Module ? own : method.GetBaseDefinition();

    private static IEnumerable<MethodBase> GetReadGetters(Type type)
    {
        const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)))
        {
            // These copy, compare or print every property (some are made by the compiler).
            if (method.Name is "AssignValuesOf" or "Clone" or "PrintMembers" or "Equals" or "GetHashCode" or "ToString" || method.GetMethodBody()?.GetILAsByteArray() is not { } code)
            {
                continue;
            }

            var typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
            var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            foreach (var token in GetMethodTokens(code))
            {
                MethodInfo? called;
                try
                {
                    called = type.Module.ResolveMember(token, typeArguments, methodArguments) as MethodInfo;
                }
                catch (Exception exception) when (exception is ArgumentException or IOException or TypeLoadException or MissingMemberException)
                {
                    continue;
                }

                if (called is not null && called.Name.StartsWith("get_", StringComparison.Ordinal) && called.DeclaringType?.Namespace?.StartsWith("HNMO", StringComparison.Ordinal) is true)
                {
                    yield return Definition(called);
                }
            }
        }
    }

    private static IEnumerable<int> GetMethodTokens(byte[] code)
    {
        for (var i = 0; i < code.Length;)
        {
            var operation = code[i] == 0xFE ? OpCodesByValue[unchecked((short)(0xFE00 | code[i + 1]))] : OpCodesByValue[code[i]];
            i += operation.Size;
            if (operation.OperandType is OperandType.InlineMethod or OperandType.InlineTok)
            {
                yield return BitConverter.ToInt32(code, i);
            }

            i += operation.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, i)),
                _ => 4,
            };
        }
    }

    private static Assembly? TryLoad(string file)
    {
        try
        {
            return Assembly.LoadFrom(file);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static IEnumerable<Type> GetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }
}
