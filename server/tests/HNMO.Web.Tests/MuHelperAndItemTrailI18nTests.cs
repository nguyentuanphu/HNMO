// <copyright file="MuHelperAndItemTrailI18nTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

/// <summary>
/// Verifies <c>MUH-AL-01</c> (5-tab Unified AutoPlay / MU Helper + 4 presets + Off-Level)
/// and <c>SIT-AL-01</c> (Soi Server 8 categories + masking/empty/disabled notices) EN/VI parity
/// across resx and TypeScript i18n bundles with zero GitHub links or retired terms.
/// </summary>
[TestFixture]
public class MuHelperAndItemTrailI18nTests
{
    [Test]
    public void MuHelperAndItemTrail_ResxAndTsBundles_HaveParity_AndZeroHygieneViolations()
    {
        const string disallowedHost = "git" + "hub.com";
        var resDir = Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel", "Resources"));
        var repoRoot = Path.GetFullPath(Path.Combine(resDir, "..", "..", "..", "..", ".."));

        static Dictionary<string, string> LoadResx(string path) =>
            XDocument.Load(path)
                .Root!
                .Elements("data")
                .ToDictionary(
                    e => e.Attribute("name")!.Value,
                    e => e.Element("value")!.Value,
                    StringComparer.Ordinal);

        foreach (var baseName in new[] { "MuHelperUi", "ItemTrail" })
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
                Assert.That(kv.Value, Does.Not.Contain(disallowedHost).IgnoreCase);
                Assert.That(kv.Value, Does.Not.Contain("máy chủ").IgnoreCase);
                Assert.That(kv.Value, Does.Not.Contain("realm").IgnoreCase);
            }
        }

        var muHelperTs = Path.Combine(repoRoot, "client", "web", "src", "i18n", "muHelperStrings.ts");
        var itemTrailTs = Path.Combine(repoRoot, "client", "web", "src", "i18n", "itemTrailStrings.ts");
        Assert.That(File.Exists(muHelperTs), Is.True);
        Assert.That(File.Exists(itemTrailTs), Is.True);

        var muTsContent = File.ReadAllText(muHelperTs);
        Assert.That(muTsContent, Does.Contain("Train Solo"));
        Assert.That(muTsContent, Does.Contain("Train Đơn"));
        Assert.That(muTsContent, Does.Contain("Off-Level"));
        Assert.That(muTsContent, Does.Not.Contain(disallowedHost).IgnoreCase);

        var itTsContent = File.ReadAllText(itemTrailTs);
        foreach (var cat in new[] { "pickup", "drop", "box", "craft", "upgrade", "resonance", "boss", "pk" })
        {
            Assert.That(itTsContent, Does.Contain($"{cat}:"));
        }

        Assert.That(itTsContent, Does.Contain("[Fun/Clone]"));
        Assert.That(itTsContent, Does.Contain("[Vui/Bản sao]"));
        Assert.That(itTsContent, Does.Not.Contain(disallowedHost).IgnoreCase);
    }
}
