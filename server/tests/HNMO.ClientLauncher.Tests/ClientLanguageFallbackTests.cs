// <copyright file="ClientLanguageFallbackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using NUnit.Framework;

/// <summary>
/// Row 162: verifies removed Portuguese/Spanish, empty, and unknown language keys fall back cleanly to English.
/// </summary>
[TestFixture]
public sealed class ClientLanguageFallbackTests
{
    /// <summary>Por, Spn, empty, and unknown keys map to Eng when written back to registry/config.</summary>
    [TestCase("Eng")]
    [TestCase("Por")]
    [TestCase("Spn")]
    [TestCase("")]
    [TestCase("Unknown")]
    public void RemovedAndUnknownLanguages_FallBackToEnglish(string savedKey)
    {
        var parsed = savedKey.GetLanguage();
        Assert.That(parsed.GetString(), Is.EqualTo("Eng"));
    }
}
