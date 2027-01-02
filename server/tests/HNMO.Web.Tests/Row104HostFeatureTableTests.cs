// <copyright file="Row104HostFeatureTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HNMO.Integrity;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Regression tests for Rows 104/105: read-only /licence table names, real @page routes, and Explain() == IsAllowed() parity.</summary>
[TestFixture]
public class Row104HostFeatureTableTests
{
    /// <summary>Every HostFeatureRules.All item has friendly EN/VI names and every non-null Route matches an active @page directive.</summary>
    [Test]
    public void DisplayCatalog_CoversEveryFeature_AndEveryRouteExistsAsRazorPage()
    {
        var pagesDir = FindAdminPanelPagesDir();
        var activeRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pageRegex = new Regex(@"^\s*@page\s+""/([^""]+)""", RegexOptions.Compiled);

        foreach (var file in Directory.EnumerateFiles(pagesDir, "*.razor"))
        {
            foreach (var line in File.ReadLines(file))
            {
                var match = pageRegex.Match(line);
                if (match.Success)
                {
                    activeRoutes.Add(match.Groups[1].Value);
                }
            }
        }

        foreach (var feature in HostFeatureRules.All)
        {
            var meta = HostFeatureDisplayCatalog.Describe(feature.Key);
            Assert.That(meta.LabelEn, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(feature.Key), $"Missing EN label for {feature.Key}");
            Assert.That(meta.LabelVi, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(feature.Key), $"Missing VI label for {feature.Key}");
            if (meta.Route is not null)
            {
                Assert.That(activeRoutes, Does.Contain(meta.Route), $"Route '/{meta.Route}' for feature '{feature.Key}' does not match any active @page directive.");
            }
        }
    }

    /// <summary>Explain(key).Allowed equals IsAllowed(key) for every feature key across every decision layer.</summary>
    [Test]
    public void Explain_MatchesIsAllowedAcrossAllKeysAndLayers()
    {
        var now = DateTimeOffset.UtcNow;
        var scenarios = new[]
        {
            new HostFeatureRules(isLinked: true, noticeEndsUtc: null, nowUtc: now),
            new HostFeatureRules(isLinked: false, noticeEndsUtc: null, nowUtc: now),
            new HostFeatureRules(isLinked: false, noticeEndsUtc: now.AddDays(5), nowUtc: now),
            new HostFeatureRules(
                isLinked: true,
                noticeEndsUtc: null,
                nowUtc: now,
                kindSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.WebMarket] = false, [HostFeatureKeys.Rates] = false }),
                hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.CashShop] = false, [HostFeatureKeys.Rates] = true })),
        };

        foreach (var rules in scenarios)
        {
            foreach (var feature in HostFeatureRules.All)
            {
                var (allowed, source) = rules.Explain(feature.Key);
                Assert.That(allowed, Is.EqualTo(rules.IsAllowed(feature.Key)), $"Mismatch for key '{feature.Key}' (source={source}).");
                Assert.That(source, Is.AnyOf("default", "hub", "host", "notice"));
            }
        }

        Assert.That(scenarios[3].Explain(HostFeatureKeys.CashShop), Is.EqualTo((false, "host")));
        Assert.That(scenarios[3].Explain(HostFeatureKeys.Rates), Is.EqualTo((true, "host")));
        Assert.That(scenarios[3].Explain(HostFeatureKeys.WebMarket), Is.EqualTo((false, "hub")));
        Assert.That(scenarios[2].Explain(HostFeatureKeys.CashShop), Is.EqualTo((true, "notice")));
    }

    private static string FindAdminPanelPagesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        Assert.Fail("Could not locate server/src/Web/AdminPanel/Pages from " + AppContext.BaseDirectory);
        return string.Empty;
    }
}
