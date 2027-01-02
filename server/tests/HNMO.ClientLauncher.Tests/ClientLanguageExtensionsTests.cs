// <copyright file="ClientLanguageExtensionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using NUnit.Framework;

/// <summary>Verifies legacy Portuguese and Spanish launcher enum values resolve to English.</summary>
[TestFixture]
public class ClientLanguageExtensionsTests
{
    /// <summary>Legacy enum values 1 (Portuguese) and 2 (Spanish) stay defined but serialize as English.</summary>
    /// <param name="language">The client language enum value.</param>
    [TestCase(ClientLanguage.English)]
    [TestCase(ClientLanguage.Portuguese)]
    [TestCase(ClientLanguage.Spanish)]
    public void LegacyLanguagesMapToEnglishRegistryKey(ClientLanguage language)
        => Assert.That(language.GetString(), Is.EqualTo("Eng"));

    /// <summary>Legacy registry keys Por and Spn resolve to English.</summary>
    /// <param name="key">The registry language key.</param>
    [TestCase("Eng")]
    [TestCase("Por")]
    [TestCase("Spn")]
    public void LegacyRegistryKeysResolveToEnglish(string key)
        => Assert.That(key.GetLanguage(), Is.EqualTo(ClientLanguage.English));
}
