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
    /// Portuguese and Spanish data packs were removed in 1.1.0, so all values map to English.
    /// </summary>
    /// <param name="clientLanguage">The client language.</param>
    /// <returns>The registry language key (<c>"Eng"</c>).</returns>
    public static string? GetString(this ClientLanguage clientLanguage)
    {
        return LanguageKeys[0];
    }

    /// <summary>
    /// Gets the <see cref="ClientLanguage"/> based on the given key, which is set in the registry.
    /// Unknown, Portuguese, and Spanish keys fall back cleanly to English.
    /// </summary>
    /// <param name="languageKey">The language key.</param>
    /// <returns>The resolved <see cref="ClientLanguage"/>.</returns>
    public static ClientLanguage GetLanguage(this string languageKey)
    {
        var index = Array.IndexOf(LanguageKeys, languageKey);
        return index >= 0 ? (ClientLanguage)index : ClientLanguage.English;
    }
}
