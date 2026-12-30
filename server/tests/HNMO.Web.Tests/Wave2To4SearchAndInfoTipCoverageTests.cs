// <copyright file="Wave2To4SearchAndInfoTipCoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies full EN/VI Admin Search Index &amp; InfoTip coverage for all Wave 2/3/4 feature pages,
/// with zero missing keys and zero broken <see cref="AdminNavCatalog"/> route links.
/// </summary>
[TestFixture]
public class Wave2To4SearchAndInfoTipCoverageTests
{
    private static readonly Regex DisallowedUrlRegex = new(
        @"(github\.com|github\.io|githubusercontent\.com|gist\.github\.com|github\.dev|git\.io|gitlab\.com)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    [Test]
    public void Wave2To4HelpIndex_CoversAllEightAreas_WithValidRoutesAndEnViCopy()
    {
        var expectedTopics = new[]
        {
            "cross-host-giao-luu",
            "engagement-suite",
            "host-referral",
            "custom-branding",
            "server-presets",
            "bots-ai",
            "streamline-setup",
            "cloudflare-tunnel",
        };

        Assert.That(Wave2To4HelpIndex.All.Count, Is.EqualTo(8));

        foreach (var topicId in expectedTopics)
        {
            var entry = Wave2To4HelpIndex.All.FirstOrDefault(e => e.TopicId == topicId);
            Assert.That(entry, Is.Not.Null, $"Missing Wave 2-4 topic {topicId}");
            Assert.That(entry!.TitleEn, Is.Not.Empty);
            Assert.That(entry.TitleVi, Is.Not.Empty);
            Assert.That(entry.WhatItChangesEn, Is.Not.Empty);
            Assert.That(entry.WhatItChangesVi, Is.Not.Empty);
            Assert.That(entry.ImpactEn, Is.Not.Empty);
            Assert.That(entry.ImpactVi, Is.Not.Empty);
            Assert.That(entry.SearchKeywords, Is.Not.Empty);

            Assert.That(AdminNavCatalog.FindByRoute(entry.Route), Is.Not.Null, $"Broken route '{entry.Route}' on {topicId}");

            foreach (var text in new[] { entry.TitleEn, entry.TitleVi, entry.WhatItChangesEn, entry.WhatItChangesVi, entry.ImpactEn, entry.ImpactVi })
            {
                Assert.That(DisallowedUrlRegex.IsMatch(text), Is.False, $"Disallowed URL in {topicId}");
            }
        }

        Assert.That(Wave2To4HelpIndex.Search("Giao Lưu").Any(e => e.TopicId == "cross-host-giao-luu"), Is.True);
        Assert.That(Wave2To4HelpIndex.Search("Off-Store").Any(e => e.TopicId == "engagement-suite"), Is.True);
        Assert.That(Wave2To4HelpIndex.Search("Cloudflare Tunnel").Any(e => e.TopicId == "cloudflare-tunnel"), Is.True);
    }

    [Test]
    public void AdminGuideCatalog_HasMatchingWave2To4Articles_WithZeroBrokenRelatedRoutes()
    {
        var expectedArticleIds = new[]
        {
            "w2w4-cross-host-giao-luu",
            "w2w4-engagement-suite",
            "w2w4-host-referral",
            "w2w4-custom-branding",
            "w2w4-server-presets",
            "w2w4-bots-ai",
            "w2w4-streamline-setup",
            "w2w4-cloudflare-tunnel",
        };

        foreach (var id in expectedArticleIds)
        {
            var article = AdminGuideCatalog.Articles.FirstOrDefault(a => a.Id == id);
            Assert.That(article, Is.Not.Null, $"Missing AdminGuideCatalog article {id}");
            Assert.That(article!.RelatedRoutes, Is.Not.Empty);
            foreach (var route in article.RelatedRoutes)
            {
                Assert.That(AdminNavCatalog.FindByRoute(route), Is.Not.Null, $"Broken RelatedRoute '{route}' in {id}");
            }
        }

        Assert.That(AdminGuideCatalog.Search("Equalized").Any(a => a.Id == "w2w4-cross-host-giao-luu"), Is.True);
        Assert.That(AdminGuideCatalog.Search("Cloudflare Tunnel").Any(a => a.Id == "w2w4-cloudflare-tunnel"), Is.True);
    }
}
