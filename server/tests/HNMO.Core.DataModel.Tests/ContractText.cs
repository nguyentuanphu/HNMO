// <copyright file="ContractText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using System.Reflection;

/// <summary>
/// Writes the public surface of a type in the form of the catalog files.
/// </summary>
internal static class ContractText
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly NullabilityInfoContext Nullability = new();

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(bool)] = "bool",
        [typeof(byte)] = "byte",
        [typeof(short)] = "short",
        [typeof(int)] = "int",
        [typeof(long)] = "long",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(string)] = "string",
        [typeof(object)] = "object",
        [typeof(void)] = "void",
    };

    public static string Header(Type type)
    {
        var name = type.FullName!["HNMO.DataModel.".Length..];
        var parents = type.GetInterfaces().Except(type.BaseType?.GetInterfaces() ?? []).ToList();
        if (type.BaseType != typeof(object))
        {
            parents.Insert(0, type.BaseType!);
        }

        return (type is { IsAbstract: true, IsSealed: true } ? "static " : string.Empty)
            + name
            + (parents.Count > 0 ? " : " + string.Join(", ", parents.Select(x => x.Name)) : string.Empty);
    }

    public static IEnumerable<string> Members(Type type)
    {
        var isStatic = type is { IsAbstract: true, IsSealed: true };
        return type.GetCustomAttributesData().Where(IsWritten).Select(x => $"[{Describe(x)}]")
            .Concat(type.GetFields(Declared).Where(x => x.IsPublic || x.IsFamily || x.IsFamilyOrAssembly).Select(x => $"{(x.IsPublic ? string.Empty : "protected ")}field {x.Name} {Name(Nullability.Create(x))}"))
            .Concat(type.GetEvents(Declared).Select(x => $"event {Name(Nullability.Create(x))} {x.Name}"))
            .Concat(isStatic ? [] : type.GetConstructors(Declared & ~BindingFlags.Static).Where(IsVisible).Select(x => $"{Access(x)} {type.Name}({Parameters(x)})"))
            .Concat(type.GetProperties(Declared).Where(x => x.GetAccessors(true).Any(IsVisible)).Select(x => Describe(type, x)))
            .Concat(type.GetMethods(Declared).Where(IsPartOfContract).Select(Describe));
    }

    private static bool IsPartOfContract(MethodInfo method)
    {
        return IsVisible(method) && (!method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal));
    }

    /// <summary>Protected members count as well, because generated classes inherit from the types.</summary>
    private static bool IsVisible(MethodBase method) => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

    private static string Access(MethodBase method) => method.IsPublic ? "public" : "protected";

    private static string? AccessorOf(MethodInfo? accessor, string name) => accessor switch
    {
        null => null,
        { IsPublic: true } => name,
        _ when IsVisible(accessor) => "protected-" + name,
        _ => "hidden-" + name,
    };

    private static bool IsInit(MethodInfo? setter)
    {
        return setter?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)) is true;
    }

    private static string? SetterOf(PropertyInfo property) => AccessorOf(property.SetMethod, IsInit(property.SetMethod) ? "init" : "set") switch
    {
        null => "readonly",
        "set" => null,
        var setter => setter,
    };

    private static bool IsWritten(CustomAttributeData attribute)
    {
        return attribute.AttributeType.Namespace != "System.Runtime.CompilerServices" && attribute.AttributeType != typeof(DefaultMemberAttribute);
    }

    private static string Describe(CustomAttributeData attribute)
    {
        var arguments = attribute.ConstructorArguments.Select(x => x.ArgumentType.IsEnum ? Enum.ToObject(x.ArgumentType, x.Value!).ToString()! : Literal(x.Value))
            .Concat(attribute.NamedArguments.Select(x => $"{x.MemberName} = {Literal(x.TypedValue.Value)}"))
            .ToList();
        return attribute.AttributeType.Name[..^"Attribute".Length] + (arguments.Count > 0 ? $"({string.Join(", ", arguments)})" : string.Empty);
    }

    private static string Describe(Type type, PropertyInfo property)
    {
        var text = new StringBuilder($"{property.Name} {Name(Nullability.Create(property))}");
        var accessor = property.GetAccessors(true)[0];
        string?[] modifiers =
        [
            accessor.IsStatic ? "static" : null,
            accessor.IsVirtual ? "virtual" : null,
            AccessorOf(property.GetMethod, "get") switch { null => "writeonly", "get" => null, var getter => getter },
            SetterOf(property),
        ];
        foreach (var modifier in modifiers.OfType<string>())
        {
            text.Append($" {modifier}");
        }

        if (!accessor.IsStatic && property.CanRead && Default(type, property) is { } defaultValue)
        {
            text.Append(" = ").Append(defaultValue);
        }

        foreach (var attribute in property.GetCustomAttributesData().Where(IsWritten).Select(Describe).Order(StringComparer.Ordinal))
        {
            text.Append($" [{attribute}]");
        }

        return text.ToString();
    }

    private static string? Default(Type type, PropertyInfo property)
    {
        var value = property.GetValue(Activator.CreateInstance(type));
        return value switch
        {
            null => null,
            DateTime { Kind: DateTimeKind.Utc } time when (DateTime.UtcNow - time).Duration() < TimeSpan.FromMinutes(1) => "DateTime.UtcNow",
            _ when property.PropertyType.IsValueType && value.Equals(Activator.CreateInstance(property.PropertyType)) => null,
            _ => Literal(value),
        };
    }

    private static string Describe(MethodInfo method)
    {
        var modifiers = Access(method) + " "
            + (method.IsStatic ? "static " : method.GetBaseDefinition() != method ? "override " : method.IsVirtual ? "virtual " : string.Empty);
        var name = method.Name switch
        {
            "op_Equality" => "operator ==",
            "op_Inequality" => "operator !=",
            _ => method.Name,
        };
        return $"{modifiers}{Name(Nullability.Create(method.ReturnParameter))} {name}({Parameters(method)})";
    }

    private static string Parameters(MethodBase method)
    {
        var isExtension = method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false);
        return string.Join(", ", method.GetParameters().Select(x =>
            (isExtension && x.Position == 0 ? "this " : string.Empty)
            + $"{Name(Nullability.Create(x))} {x.Name}"
            + (x.HasDefaultValue ? " = " + Literal(x.DefaultValue) : string.Empty)));
    }

    private static string Name(NullabilityInfo info)
    {
        var type = info.Type;
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return Name(underlying) + "?";
        }

        var name = info.ElementType is { } element
            ? Name(element) + "[]"
            : type.IsGenericType
                ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", info.GenericTypeArguments.Select(Name))}>"
                : Name(type);
        return !type.IsValueType && info.ReadState == NullabilityState.Nullable ? name + "?" : name;
    }

    private static string Name(Type type) => Keywords.GetValueOrDefault(type, type.Name);

    private static string Literal(object? value) => value switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        string text => $"\"{text}\"",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };
}
