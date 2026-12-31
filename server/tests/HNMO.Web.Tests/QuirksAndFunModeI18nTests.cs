// <copyright file="QuirksAndFunModeI18nTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies <c>C97-AL-01</c> (6 Classic 0.97d quirks), <c>S69-AL-01</c> (10 S6.3/S9 quirks &amp; rules),
/// and <c>FLD-AL-01</c> (Fun / Lucky x2 + FunCloneTag Purge) EN/VI resx parity, InfoTip coverage,
/// and zero GitHub links or retired terms.
/// </summary>
[TestFixture]
public class QuirksAndFunModeI18nTests
{
    [Test]
    public void ResxPairs_HaveEnViParity_AndZeroHygieneViolations()
    {
        const string disallowedHost = "git" + "hub.com";
        var resDir = Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel", "Resources"));

        static Dictionary<string, string> LoadResx(string path) =>
            XDocument.Load(path)
                .Root!
                .Elements("data")
                .ToDictionary(
                    e => e.Attribute("name")!.Value,
                    e => e.Element("value")!.Value,
                    StringComparer.Ordinal);

        foreach (var baseName in new[] { "ClassicQuirks", "S6S9Quirks", "FunLuckyMode" })
        {
            var enPath = Path.Combine(resDir, $"{baseName}.en.resx");
            var viPath = Path.Combine(resDir, $"{baseName}.vi.resx");
            Assert.That(File.Exists(enPath), Is.True, $"Missing {enPath}");
            Assert.That(File.Exists(viPath), Is.True, $"Missing {viPath}");

            var en = LoadResx(enPath);
            var vi = LoadResx(viPath);
            Assert.That(en.Keys, Is.EquivalentTo(vi.Keys), $"Key mismatch in {baseName}");

            foreach (var kv in en.Concat(vi))
            {
                Assert.That(string.IsNullOrWhiteSpace(kv.Value), Is.False, $"Empty {baseName}.{kv.Key}");
                Assert.That(kv.Value, Does.Not.Contain(disallowedHost).IgnoreCase, $"Disallowed host in {baseName}.{kv.Key}");
                Assert.That(kv.Value, Does.Not.Contain("máy chủ").IgnoreCase, $"Retired term 'máy chủ' in {baseName}.{kv.Key}");
                Assert.That(kv.Value, Does.Not.Contain("realm").IgnoreCase, $"Retired term 'realm' in {baseName}.{kv.Key}");
            }
        }
    }

    [Test]
    public void HelpEntryCatalogs_CoverAll6Classic_10S6S9_AndFunModePurge_WithZeroHygieneHits()
    {
        const string disallowedHost = "git" + "hub.com";
        Assert.That(ClassicQuirksHelpEntries.All.Count, Is.EqualTo(6));
        Assert.That(S6S9QuirksHelpEntries.All.Count, Is.EqualTo(10));
        Assert.That(FunLuckyModeHelpEntries.All.Count, Is.EqualTo(6));
        Assert.That(FunLuckyModeHelpEntries.All.Any(x => x.Key == "nostalgicVaultChaosRitualEnabled" && x.WhatItChangesEn.Contains("<= 2 seconds")), Is.True);
        Assert.That(ClassicQuirksHelpEntries.All.Any(x => x.Key == "ClassicAgilityBugSimulation" && x.WhatItChangesEn.Contains("Dinorant")), Is.True);
        Assert.That(S6S9QuirksHelpEntries.All.Any(x => x.Key == "LegacyAgilityBreakpoints" && x.WhatItChangesEn.Contains("Dinorant")), Is.True);

        var allTexts = ClassicQuirksHelpEntries.All.SelectMany(x => new[] { x.TitleEn, x.TitleVi, x.WhatItChangesEn, x.WhatItChangesVi, x.ImpactEn, x.ImpactVi })
            .Concat(S6S9QuirksHelpEntries.All.SelectMany(x => new[] { x.WhatItChangesEn, x.WhatItChangesVi, x.ImpactEn, x.ImpactVi }))
            .Concat(FunLuckyModeHelpEntries.All.SelectMany(x => new[] { x.WhatItChangesEn, x.WhatItChangesVi, x.ImpactEn, x.ImpactVi }));

        foreach (var text in allTexts)
        {
            Assert.That(string.IsNullOrWhiteSpace(text), Is.False);
            Assert.That(text, Does.Not.Contain(disallowedHost).IgnoreCase);
            Assert.That(text, Does.Not.Contain("máy chủ").IgnoreCase);
            Assert.That(text, Does.Not.Contain("realm").IgnoreCase);
        }
    }
}
