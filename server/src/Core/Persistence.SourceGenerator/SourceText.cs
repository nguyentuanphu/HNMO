// <copyright file="SourceText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.Globalization;
using System.Reflection;

/// <summary>Writes types, parameters and names as source.</summary>
internal static class SourceText
{
    /// <summary>Gets the full name of a type.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The name.</returns>
    public static string FullName(this Type type)
    {
        if (type.IsArray)
        {
            return $"{type.GetElementType()!.FullName()}[]";
        }

        var name = $"global::{type.Namespace}.{type.Name.Split('`')[0]}";
        return type.IsGenericType ? $"{name}<{string.Join(", ", type.GetGenericArguments().Select(FullName))}>" : name;
    }

    /// <summary>Gets the parameters of a constructor.</summary>
    /// <param name="constructor">The constructor.</param>
    /// <returns>The parameters.</returns>
    public static string Parameters(this ConstructorInfo constructor)
        => string.Join(", ", constructor.GetParameters().Select(x => $"{x.ParameterType.FullName()} @{x.Name}{(x.HasDefaultValue ? $" = {Literal(x.ParameterType, x.RawDefaultValue)}" : string.Empty)}"));

    /// <summary>Gets the name of a property in JSON.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The name which starts with a small letter.</returns>
    public static string ToCamelCase(this string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string Literal(Type type, object? value) => value switch
    {
        null => "default",
        IConvertible number when type.IsEnum => $"({type.FullName()}){number.ToString(CultureInfo.InvariantCulture)}",
        _ => throw new NotSupportedException($"The default value {value} of the type {type} isn't supported."),
    };
}
