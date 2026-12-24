// <copyright file="PlayerLanguage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Frozen;
using System.Globalization;

/// <summary>Finds the language of a player by the code which is stored in the account.</summary>
/// <remarks>There are texts in English and in Vietnamese. Who speaks something else gets the English ones.</remarks>
internal static class PlayerLanguage
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    private static readonly Lazy<FrozenDictionary<string, CultureInfo>> Languages = new(() => CultureInfo.GetCultures(CultureTypes.NeutralCultures)
        .SelectMany(x => new[] { x.TwoLetterISOLanguageName, x.ThreeLetterISOLanguageName })
        .Append(Vietnamese.TwoLetterISOLanguageName)
        .Append(Vietnamese.ThreeLetterISOLanguageName)
        .Where(x => x.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToFrozenDictionary(x => x, x => IsVietnamese(x) ? Vietnamese : English, StringComparer.OrdinalIgnoreCase));

    /// <summary>Gets the languages which have texts.</summary>
    public static IReadOnlyList<CultureInfo> Supported { get; } = [English, Vietnamese];

    /// <summary>Finds the language.</summary>
    /// <param name="isoCode">The code with two or three letters.</param>
    /// <returns>The language; if there's no code or an unknown one, that of the process.</returns>
    public static CultureInfo Find(string? isoCode)
        => isoCode is not null && Languages.Value.TryGetValue(isoCode.Trim(), out var result) ? result
            : IsVietnamese(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) ? Vietnamese
            : English;

    private static bool IsVietnamese(string isoCode)
        => isoCode.Equals(Vietnamese.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)
            || isoCode.Equals(Vietnamese.ThreeLetterISOLanguageName, StringComparison.OrdinalIgnoreCase);
}
