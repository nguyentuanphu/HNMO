// <copyright file="ModelResourceProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;

/// <summary>
/// Provides captions and descriptions of types, properties and enums.
/// Without a culture, the one of the user interface is taken. Without a text, a caption is made from the name, and a description is empty.
/// </summary>
public static partial class ModelResourceProvider
{
    private const string ResourceName = "Properties.ModelResources";

    private const string ResourceExtension = ".resources";

    private static readonly ConcurrentDictionary<Assembly, ResourceManager?> ResourceManagers = new();

    /// <summary>Gets the caption of a type.</summary>
    /// <typeparam name="TModel">The type.</typeparam>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the type.</returns>
    public static string GetTypeCaption<TModel>(CultureInfo? cultureInfo = null)
    {
        return typeof(TModel).GetTypeCaption(cultureInfo);
    }

    /// <summary>Gets the caption of a type.</summary>
    /// <param name="modelType">The type.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the type.</returns>
    public static string GetTypeCaption(this Type modelType, CultureInfo? cultureInfo = null)
    {
        return FindText(modelType, "TypeCaption", cultureInfo) ?? SeparateWords(modelType.Name);
    }

    /// <summary>Gets the plural caption of a type.</summary>
    /// <typeparam name="TModel">The type.</typeparam>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The plural caption of the type.</returns>
    public static string GetPluralizedTypeCaption<TModel>(CultureInfo? cultureInfo = null)
    {
        return typeof(TModel).GetPluralizedTypeCaption(cultureInfo);
    }

    /// <summary>Gets the plural caption of a type.</summary>
    /// <param name="modelType">The type.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The plural caption of the type.</returns>
    public static string GetPluralizedTypeCaption(this Type modelType, CultureInfo? cultureInfo = null)
    {
        return FindText(modelType, "TypeCaptionPlural", cultureInfo) ?? SeparateWords(modelType.Name);
    }

    /// <summary>Gets the description of a type.</summary>
    /// <typeparam name="TModel">The type.</typeparam>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The description of the type.</returns>
    public static string GetTypeDescription<TModel>(CultureInfo? cultureInfo = null)
    {
        return typeof(TModel).GetTypeDescription(cultureInfo);
    }

    /// <summary>Gets the description of a type.</summary>
    /// <param name="modelType">The type.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The description of the type.</returns>
    public static string GetTypeDescription(this Type modelType, CultureInfo? cultureInfo = null)
    {
        return FindText(modelType, "TypeDescription", cultureInfo) ?? string.Empty;
    }

    /// <summary>Gets the caption of a property.</summary>
    /// <typeparam name="TModel">The type.</typeparam>
    /// <param name="propertyName">The name of the property.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the property.</returns>
    public static string GetPropertyCaption<TModel>(string propertyName, CultureInfo? cultureInfo = null)
    {
        return typeof(TModel).GetPropertyCaption(propertyName, cultureInfo);
    }

    /// <summary>Gets the caption of a property.</summary>
    /// <param name="modelType">The type.</param>
    /// <param name="propertyName">The name of the property.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the property.</returns>
    /// <remarks>Unconfirmed: the words of a name without a text are separated, as it is for types.</remarks>
    public static string GetPropertyCaption(this Type modelType, string propertyName, CultureInfo? cultureInfo = null)
    {
        return FindText(modelType, $"{propertyName}_Caption", cultureInfo) ?? SeparateWords(propertyName);
    }

    /// <summary>Gets the description of a property.</summary>
    /// <typeparam name="TModel">The type.</typeparam>
    /// <param name="propertyName">The name of the property.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The description of the property.</returns>
    public static string GetPropertyDescription<TModel>(string propertyName, CultureInfo? cultureInfo = null)
    {
        return typeof(TModel).GetPropertyDescription(propertyName, cultureInfo);
    }

    /// <summary>Gets the description of a property.</summary>
    /// <param name="modelType">The type.</param>
    /// <param name="propertyName">The name of the property.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The description of the property.</returns>
    public static string GetPropertyDescription(this Type modelType, string propertyName, CultureInfo? cultureInfo = null)
    {
        return FindText(modelType, $"{propertyName}_Description", cultureInfo) ?? string.Empty;
    }

    /// <summary>Gets the caption of a value of an enum.</summary>
    /// <typeparam name="TEnum">The type.</typeparam>
    /// <param name="enumValue">The value.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the value.</returns>
    public static string GetEnumCaption<TEnum>(this TEnum enumValue, CultureInfo? cultureInfo = null)
    {
        return GetEnumCaption(typeof(TEnum), $"{enumValue}", cultureInfo);
    }

    /// <summary>Gets the caption of a value of an enum.</summary>
    /// <param name="enumType">The type of the enum.</param>
    /// <param name="enumValue">The value.</param>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The caption of the value.</returns>
    /// <remarks>Unconfirmed: an empty text is returned as it is, like for types and properties.</remarks>
    public static string GetEnumCaption(Type enumType, Enum enumValue, CultureInfo? cultureInfo = null)
    {
        return GetEnumCaption(enumType, $"{enumValue}", cultureInfo);
    }

    private static string GetEnumCaption(Type enumType, string valueName, CultureInfo? cultureInfo)
    {
        return GetText(enumType, $"{valueName}_Caption", cultureInfo) ?? valueName;
    }

    /// <summary>Takes the first text of the type and its base types.</summary>
    private static string? FindText(Type modelType, string key, CultureInfo? cultureInfo)
    {
        for (var type = modelType; type is not null; type = type.BaseType)
        {
            if (GetText(type, key, cultureInfo) is { } text)
            {
                return text;
            }
        }

        return null;
    }

    private static string? GetText(Type type, string key, CultureInfo? cultureInfo)
    {
        return ResourceManagers.GetOrAdd(type.Assembly, CreateResourceManager)?.GetString($"{type.Name}_{key}", cultureInfo ?? CultureInfo.CurrentUICulture);
    }

    private static ResourceManager? CreateResourceManager(Assembly assembly)
    {
        return assembly.GetManifestResourceNames().FirstOrDefault(x => x.EndsWith(ResourceName + ResourceExtension, StringComparison.Ordinal)) is { } name
            ? new(name[..^ResourceExtension.Length], assembly)
            : null;
    }

    private static string SeparateWords(string name)
    {
        return WordBorder().Replace(name, " ").Replace(" Definitions", "s", StringComparison.Ordinal).Replace(" Definition", string.Empty, StringComparison.Ordinal);
    }

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex WordBorder();
}
