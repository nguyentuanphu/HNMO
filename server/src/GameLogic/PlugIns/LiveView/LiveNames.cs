// <copyright file="LiveNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveView;

using System.Globalization;
using HNMO.Interfaces;

/// <summary>
/// Gets the names of items, maps and monsters for the live view, which shows them in both languages.
/// </summary>
public static class LiveNames
{
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi");

    /// <summary>
    /// Gets the English name.
    /// </summary>
    /// <param name="name">The name with its translations.</param>
    /// <returns>The English name.</returns>
    public static string English(LocalizedString name) => name.ValueInNeutralLanguage ?? string.Empty;

    /// <summary>
    /// Gets the Vietnamese name, or the English one if there is none.
    /// </summary>
    /// <param name="name">The name with its translations.</param>
    /// <returns>The Vietnamese name.</returns>
    public static string Vietnamese(LocalizedString name)
        => name.GetTranslation(VietnameseCulture) is { Length: > 0 } translated ? translated : English(name);
}
