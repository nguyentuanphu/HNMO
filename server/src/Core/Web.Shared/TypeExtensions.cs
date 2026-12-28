// <copyright file="TypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.ComponentModel.DataAnnotations;
using System.Reflection;

/// <summary>Caption and type-inspection helpers.</summary>
public static class TypeExtensions
{
    /// <summary>Gets the display caption for <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The display caption.</returns>
    public static string GetTypeCaption(this Type type) => CaptionHelper.GetTypeCaption(type);

    /// <summary>Gets the pluralized display caption for <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The pluralized display caption.</returns>
    public static string GetPluralizedTypeCaption(this Type type) => CaptionHelper.GetPluralizedTypeCaption(type);

    /// <summary>Gets the display caption for <paramref name="propertyName"/> on <paramref name="type"/>.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The property caption.</returns>
    public static string GetPropertyCaption(this Type type, string propertyName)
    {
        var prop = type.GetProperty(propertyName);
        var display = prop?.GetCustomAttribute<DisplayAttribute>();
        if (display?.GetName() is { Length: > 0 } name)
        {
            return name;
        }

        return CaptionHelper.SeparateWords(propertyName);
    }

    /// <summary>Gets the display caption for an enum value.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The enum value.</param>
    /// <returns>The caption.</returns>
    public static string GetEnumCaption<TEnum>(this TEnum value)
        where TEnum : struct, Enum
    {
        var name = value.ToString();
        var member = typeof(TEnum).GetMember(name).FirstOrDefault();
        var display = member?.GetCustomAttribute<DisplayAttribute>();
        if (display?.GetName() is { Length: > 0 } caption)
        {
            return caption;
        }

        return CaptionHelper.SeparateWords(name);
    }

    /// <summary>Returns whether <paramref name="type"/> is a configuration type.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> if configuration type.</returns>
    public static bool IsConfigurationType(this Type type)
        => type.Namespace?.Contains("Configuration", StringComparison.Ordinal) is true
           || type.Name.EndsWith("Configuration", StringComparison.Ordinal)
           || type.Name.EndsWith("Definition", StringComparison.Ordinal);

    /// <summary>Unwraps <see cref="Nullable{T}"/> to its underlying type, or returns <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The underlying or original type.</returns>
    public static Type GetTypeOfNullable(this Type type)
        => Nullable.GetUnderlyingType(type) ?? type;
}
