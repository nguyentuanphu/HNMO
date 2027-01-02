// <copyright file="ClientLanguageExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

/// <summary>
/// Extensions for <see cref="ClientLanguage"/>.
/// </summary>
public static class ClientLanguageExtensions
{
    /// <summary>
    /// The language keys used in the registry.
    /// </summary>
    private static readonly string[] LanguageKeys = { "Eng", "Por", "Spn" };

    /// <summary>
    /// Gets the string which should be set in the registry for the given <see cref="ClientLanguage"/>.
    /// Legacy <see cref="ClientLanguage.Portuguese"/> and <see cref="ClientLanguage.Spanish"/> values map to English.
    /// </summary>
    /// <param name="clientLanguage">The client language.</param>
    /// <returns>The string which should be set in the registry for the given <see cref="ClientLanguage"/>.</returns>
    public static string? GetString(this ClientLanguage clientLanguage)
        => clientLanguage is ClientLanguage.English or ClientLanguage.Portuguese or ClientLanguage.Spanish
            ? LanguageKeys[0]
            : null;

    /// <summary>
    /// Gets the <see cref="ClientLanguage"/> based on the given key, which is set in the registry.
    /// Legacy <c>Por</c> and <c>Spn</c> keys resolve to <see cref="ClientLanguage.English"/>.
    /// </summary>
    /// <param name="languageKey">The language key.</param>
    /// <returns>The <see cref="ClientLanguage"/> based on the given key, which is set in the registry.</returns>
    public static ClientLanguage GetLanguage(this string languageKey)
        => Array.IndexOf(LanguageKeys, languageKey) >= 0
            ? ClientLanguage.English
            : (ClientLanguage)(-1);
}