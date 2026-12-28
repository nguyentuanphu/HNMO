// <copyright file="CaptionHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;

/// <summary>Provides display captions and descriptions for model types and properties.</summary>
public static partial class CaptionHelper
{
    /// <summary>Splits PascalCase words and normalizes Definition suffixes.</summary>
    /// <param name="input">The input identifier.</param>
    /// <returns>The separated display caption.</returns>
    public static string SeparateWords(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var separated = WordBoundaryRegex().Replace(input, "$1 $2");
        return separated
            .Replace(" Definitions", "s", StringComparison.InvariantCulture)
            .Replace(" Definition", "s", StringComparison.InvariantCulture);
    }

    /// <summary>Gets the display caption for <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The display name.</returns>
    public static string GetTypeCaption(Type type)
    {
        var display = type.GetCustomAttribute<DisplayAttribute>();
        if (display?.GetName() is { Length: > 0 } name)
        {
            return name;
        }

        return SeparateWords(type.Name);
    }

    /// <summary>Gets the pluralized display caption for <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The pluralized display name.</returns>
    public static string GetPluralizedTypeCaption(Type type)
    {
        var caption = GetTypeCaption(type);
        if (caption.EndsWith('s') || caption.EndsWith('S'))
        {
            return caption;
        }

        return caption + "s";
    }

    /// <summary>Gets the display description for <paramref name="type"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The description, or empty string.</returns>
    public static string GetTypeDescription(Type type)
        => type.GetCustomAttribute<DisplayAttribute>()?.GetDescription() ?? string.Empty;

    [GeneratedRegex("([a-z])([A-Z])")]
    private static partial Regex WordBoundaryRegex();
}
