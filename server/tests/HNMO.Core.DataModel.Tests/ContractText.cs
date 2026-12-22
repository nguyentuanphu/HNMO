// <copyright file="ContractText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using System.Reflection;
using HNMO.Annotations;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>
/// Writes the public surface of a type in the form of the catalog files.
/// </summary>
internal static class ContractText
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static readonly IReadOnlyDictionary<Type, string> Keywords = new Dictionary<Type, string>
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

    private static readonly NullabilityInfoContext Nullability = new();

    public static string Header(Type type)
    {
        var name = type.FullName!["HNMO.DataModel.".Length..].Split('`')[0];
        var parents = type.GetInterfaces().Except(type.BaseType?.GetInterfaces() ?? []).Where(x => type.IsInterface || !IsForCloning(x)).ToList();
        if (type.BaseType is { } baseType && baseType != typeof(object))
        {
            parents.Insert(0, baseType);
        }

        var isRecord = IsRecord(type);
        if (isRecord)
        {
            parents.RemoveAll(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEquatable<>));
        }

        return (isRecord ? "sealed record " : type.IsInterface ? "interface " : type is { IsAbstract: true, IsSealed: true } ? "static " : string.Empty)
            + name
            + (type.IsGenericType ? $"<{string.Join(", ", type.GetGenericArguments().Select(Variance))}>" : string.Empty)
            + (parents.Count > 0 ? " : " + string.Join(", ", parents.Select(Name)) : string.Empty)
            + Constraints(type.GetGenericArguments());
    }

    /// <summary>The catalog has the attribute of cloneable types, but not the members which are generated because of it.</summary>
    public static bool IsForCloning(Type parent)
    {
        return parent == typeof(IAssignable) || (parent.IsGenericType && (parent.GetGenericTypeDefinition() == typeof(IAssignable<>) || parent.GetGenericTypeDefinition() == typeof(ICloneable<>)));
    }

    public static IEnumerable<string> Members(Type type)
    {
        var isStatic = type is { IsAbstract: true, IsSealed: true };
        return type.GetCustomAttributesData().Where(IsWritten).Select(x => $"[{Describe(x)}]")
            .Concat(type.GetFields(Declared).Where(x => x.IsPublic || x.IsFamily || x.IsFamilyOrAssembly).Select(Describe))
            .Concat(type.GetEvents(Declared).Select(x => $"event {Name(Nullability.Create(x))} {x.Name}"))
            .Concat(isStatic ? [] : type.GetConstructors(Declared & ~BindingFlags.Static).Where(IsVisible).Select(x => $"{Access(x)} {type.Name}({Parameters(x)})"))
            .Concat(type.GetProperties(Declared).Where(x => x.GetAccessors(true).Any(IsVisible)).Select(x => Describe(type, x)))
            .Concat(type.GetMethods(Declared).Where(IsPartOfContract).Select(Describe));
    }

    public static bool IsRecord(Type type) => type.GetMethod("<Clone>$") is not null;

    private static string Describe(FieldInfo field)
    {
        var text = $"{field.Name} {Name(Nullability.Create(field))}";
        return (field.IsPublic ? string.Empty : "protected ") + (field.IsLiteral ? $"const {text} = {Literal(field.GetRawConstantValue())}" : $"field {text}");
    }

    private static bool IsPartOfContract(MethodInfo method)
    {
        return IsVisible(method) && (!method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal))
            && !IsGenerated(method) && !method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false);
    }

    private static bool IsGenerated(MethodInfo method)
    {
        return method.DeclaringType!.IsDefined(typeof(CloneableAttribute), false) && method.GetParameters().LastOrDefault()?.ParameterType == typeof(GameConfiguration);
    }

    private static string Variance(Type parameter)
    {
        return ((parameter.GenericParameterAttributes & GenericParameterAttributes.VarianceMask) switch
        {
            GenericParameterAttributes.Covariant => "out ",
            GenericParameterAttributes.Contravariant => "in ",
            _ => string.Empty,
        }) + parameter.Name;
    }

    private static string Constraints(IEnumerable<Type> parameters)
    {
        return string.Concat(parameters.Select(x => (x.GenericParameterAttributes & GenericParameterAttributes.SpecialConstraintMask) switch
        {
            GenericParameterAttributes.None => string.Empty,
            GenericParameterAttributes.ReferenceTypeConstraint => $" where {x.Name} : class",
            GenericParameterAttributes.NotNullableValueTypeConstraint | GenericParameterAttributes.DefaultConstructorConstraint => $" where {x.Name} : struct",
            var other => $" where {x.Name} : {other}",
        }));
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

    /// <summary>The compiler evaluates these attributes where a method is called.</summary>
    private static bool IsForCallers(CustomAttributeData attribute)
    {
        return attribute.AttributeType == typeof(System.Runtime.CompilerServices.CallerMemberNameAttribute)
            || attribute.AttributeType.Namespace == "System.Diagnostics.CodeAnalysis";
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
        var elementNames = property.GetCustomAttribute<System.Runtime.CompilerServices.TupleElementNamesAttribute>()?.TransformNames ?? [];
        var text = new StringBuilder($"{NameOf(property)} {Name(Nullability.Create(property), elementNames)}");
        var accessor = property.GetAccessors(true)[0];
        string?[] modifiers =
        [
            accessor.IsStatic ? "static" : null,
            accessor is { IsVirtual: true, IsFinal: false } && !type.IsInterface ? "virtual" : null,
            AccessorOf(property.GetMethod, "get") switch { null => "writeonly", "get" => null, var getter => getter },
            SetterOf(property),
        ];
        foreach (var modifier in modifiers.OfType<string>())
        {
            text.Append($" {modifier}");
        }

        if (!accessor.IsStatic && property is { CanRead: true, CanWrite: true } && type.GetConstructor(Type.EmptyTypes) is not null && Default(type, property) is { } defaultValue)
        {
            text.Append(" = ").Append(defaultValue);
        }

        foreach (var attribute in property.GetCustomAttributesData().Where(IsWritten).Select(Describe).Order(StringComparer.Ordinal))
        {
            text.Append($" [{attribute}]");
        }

        return text.ToString();
    }

    private static string NameOf(PropertyInfo property)
    {
        var parameters = property.GetIndexParameters();
        return parameters.Length == 0 ? property.Name : $"this[{string.Join(", ", parameters.Select(x => $"{Name(Nullability.Create(x))} {x.Name}"))}]";
    }

    private static string? Default(Type type, PropertyInfo property)
    {
        var value = property.GetValue(Activator.CreateInstance(type));
        return value switch
        {
            null => null,
            DateTime { Kind: DateTimeKind.Utc } time when (DateTime.UtcNow - time).Duration() < TimeSpan.FromMinutes(1) => "<now, UTC>",
            _ when property.PropertyType.IsValueType && value.Equals(Activator.CreateInstance(property.PropertyType)) => null,
            _ => Literal(value),
        };
    }

    private static string Describe(MethodInfo method)
    {
        var modifiers = method.DeclaringType!.IsInterface ? string.Empty : Access(method) + " "
            + (method.IsStatic ? "static " : method.GetBaseDefinition() != method ? "override " : method.IsVirtual ? "virtual " : string.Empty);
        var name = method.Name switch
        {
            "op_Equality" => "operator ==",
            "op_Inequality" => "operator !=",
            _ => method.Name,
        };
        var typeParameters = method.IsGenericMethod ? $"<{string.Join(", ", method.GetGenericArguments().Select(x => x.Name))}>" : string.Empty;
        return $"{modifiers}{Name(Nullability.Create(method.ReturnParameter))} {name}{typeParameters}({Parameters(method)}){Constraints(method.GetGenericArguments())}"
            + string.Concat(method.GetCustomAttributesData().Where(IsForCallers).Select(x => $" [{Describe(x)}]"));
    }

    private static string Parameters(MethodBase method)
    {
        var isExtension = method.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false);
        return string.Join(", ", method.GetParameters().Select(x =>
            (isExtension && x.Position == 0 ? "this " : string.Empty)
            + string.Concat(x.GetCustomAttributesData().Where(IsForCallers).Select(a => $"[{Describe(a)}] "))
            + $"{Name(Nullability.Create(x))} {x.Name}"
            + (x.HasDefaultValue ? " = " + Literal(x.DefaultValue) : string.Empty)));
    }

    private static string Name(NullabilityInfo info, IList<string?>? elementNames = null)
    {
        var type = info.Type;
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return Name(underlying) + "?";
        }

        var name = info.ElementType is { } element
            ? Name(element, elementNames) + "[]"
            : type.IsAssignableTo(typeof(System.Runtime.CompilerServices.ITuple))
                ? $"({string.Join(", ", info.GenericTypeArguments.Select((x, i) => $"{Name(x)} {elementNames?[i]}"))})"
            : type.IsGenericType
                ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", info.GenericTypeArguments.Select(x => Name(x)))}>"
                : Name(type);

        // A type parameter without constraint always counts as nullable.
        var isOpen = type.IsGenericParameter && type.GenericParameterAttributes == GenericParameterAttributes.None;
        return !type.IsValueType && !isOpen && info.ReadState == NullabilityState.Nullable ? name + "?" : name;
    }

    private static string Name(Type type)
    {
        return type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GenericTypeArguments.Select(Name))}>"
            : Keywords.GetValueOrDefault(type, type.Name);
    }

    private static string Literal(object? value) => value switch
    {
        null => "null",
        bool flag => flag ? "true" : "false",
        string text => $"\"{text}\"",
        LocalizedString text => $"\"{text.Value}\"",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };
}
