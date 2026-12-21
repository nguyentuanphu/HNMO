// <copyright file="DiscordLocalization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Resources;

/// <summary>
/// Resolves localized EN and VI strings for Discord embeds, slash commands, and in-game player notices.
/// Ships EN and VI resources only (OQ-6).
/// </summary>
public static class DiscordLocalization
{
    private static readonly ResourceManager DiscordResourceManager =
        new("HNMO.Core.Discord.Resources.DiscordMessages", typeof(DiscordLocalization).Assembly);

    private static readonly ResourceManager PlayerResourceManager =
        new("HNMO.Core.Discord.Resources.PlayerMessages", typeof(DiscordLocalization).Assembly);

    /// <summary>
    /// Resolves a configured language tag to a <see cref="CultureInfo"/>, falling back to <see cref="CultureInfo.InvariantCulture"/> when invalid.
    /// </summary>
    /// <param name="language">Language tag such as <c>en</c> or <c>vi</c>.</param>
    /// <returns>The resolved culture (invariant culture on unknown or invalid tags).</returns>
    public static CultureInfo ResolveCulture(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return CultureInfo.InvariantCulture;
        }

        try
        {
            var culture = CultureInfo.GetCultureInfo(language.Trim());
            if (culture.LCID == 0x1000)
            {
                return CultureInfo.InvariantCulture;
            }

            return culture;
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>
    /// Looks up a Discord string resource for <paramref name="culture"/>, falling back to neutral EN.
    /// </summary>
    /// <param name="key">Resource key.</param>
    /// <param name="culture">Target culture.</param>
    /// <returns>The localized template.</returns>
    public static string Get(string key, CultureInfo culture)
    {
        var effectiveCulture = string.Equals(culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? culture
            : CultureInfo.InvariantCulture;
        return DiscordResourceManager.GetString(key, effectiveCulture)
            ?? DiscordResourceManager.GetString(key, CultureInfo.InvariantCulture)
            ?? key;
    }

    /// <summary>
    /// Formats a Discord string resource for <paramref name="culture"/>.
    /// </summary>
    /// <param name="key">Resource key.</param>
    /// <param name="culture">Target culture.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The formatted localized string.</returns>
    public static string Format(string key, CultureInfo culture, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key, culture), args);

    /// <summary>
    /// Looks up an in-game player message resource for <paramref name="culture"/>.
    /// </summary>
    /// <param name="key">Resource key.</param>
    /// <param name="culture">Target culture.</param>
    /// <returns>The localized template.</returns>
    public static string GetPlayerMessage(string key, CultureInfo culture)
    {
        var effectiveCulture = string.Equals(culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase)
            ? culture
            : CultureInfo.InvariantCulture;
        return PlayerResourceManager.GetString(key, effectiveCulture)
            ?? PlayerResourceManager.GetString(key, CultureInfo.InvariantCulture)
            ?? key;
    }

    /// <summary>
    /// Formats an in-game player message resource for <paramref name="culture"/>.
    /// </summary>
    /// <param name="key">Resource key.</param>
    /// <param name="culture">Target culture.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>The formatted localized message.</returns>
    public static string FormatPlayerMessage(string key, CultureInfo culture, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, GetPlayerMessage(key, culture), args);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="culture"/> selects Vietnamese.
    /// </summary>
    /// <param name="culture">Culture to check.</param>
    /// <returns>Whether the two-letter ISO language code is <c>vi</c>.</returns>
    public static bool IsVietnamese(CultureInfo culture) =>
        string.Equals(culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
}
