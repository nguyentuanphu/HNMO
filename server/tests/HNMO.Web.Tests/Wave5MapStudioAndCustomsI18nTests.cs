// <copyright file="Wave5MapStudioAndCustomsI18nTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Globalization;
using System.Linq;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies Wave 5 EN/VI localization, &lt;InfoTip /&gt; hover guide parity, and Search Index entries
/// for HNMO Map Studio (Chảo lửa Lorencia / Swap Object / PK Brush), all 5 Custom Modules,
/// and Referral Time-Gate Tracking UI.
/// </summary>
[TestFixture]
public class Wave5MapStudioAndCustomsI18nTests
{
    [Test]
    public void AllEntries_HaveEnViParity_InfoTipGuides_ValidRoutes_AndZeroHygieneViolations()
    {
        const string disallowedHost = "git" + "hub.com";

        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.MapStudioEntries.Count, Is.EqualTo(3));
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.CustomModuleEntries.Count, Is.EqualTo(5));
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.ReferralTimeGateEntries.Count, Is.EqualTo(1));
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.AllEntries.Count, Is.EqualTo(9));

        foreach (var entry in Wave5MapStudioAndCustomsI18nCatalog.AllEntries)
        {
            Assert.That(AdminNavCatalog.FindByRoute(entry.Route), Is.Not.Null, $"Unknown route {entry.Route} on {entry.Key}");
            Assert.That(entry.SearchKeywords.Count, Is.GreaterThanOrEqualTo(4), $"Expected >= 4 search keywords on {entry.Key}");

            var fields = new[]
            {
                entry.TitleEn, entry.TitleVi,
                entry.SummaryEn, entry.SummaryVi,
                entry.WhatItChangesEn, entry.WhatItChangesVi,
                entry.ImpactEn, entry.ImpactVi,
            };

            foreach (var value in fields)
            {
                Assert.That(string.IsNullOrWhiteSpace(value), Is.False, $"Empty localized field on {entry.Key}");
                Assert.That(value, Does.Not.Contain(disallowedHost).IgnoreCase, $"Disallowed host on {entry.Key}");
                Assert.That(value, Does.Not.Contain("máy chủ").IgnoreCase, $"Retired term 'máy chủ' on {entry.Key}");
                Assert.That(value, Does.Not.Contain("realm").IgnoreCase, $"Retired term 'realm' on {entry.Key}");
            }
        }
    }

    [Test]
    public void SearchIndex_FindsMapStudio_5CustomModules_AndReferralTimeGate()
    {
        // Wave 5 catalog search:
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.Search("chao lua").Any(e => e.Key == "map-studio-chao-lua-lorencia"), Is.True);
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.Search("swap object").Any(e => e.Key == "map-studio-swap-object"), Is.True);
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.Search("pk brush").Any(e => e.Key == "map-studio-pk-brush"), Is.True);
        Assert.That(Wave5MapStudioAndCustomsI18nCatalog.Search("time-gate").Any(e => e.Key == "referral-time-gate-tracking"), Is.True);

        // AdminNavCatalog search integration:
        Assert.That(AdminNavCatalog.Search("chao lua").Any(e => e.Route == "world-editor"), Is.True);
        Assert.That(AdminNavCatalog.Search("swap object").Any(e => e.Route == "world-editor"), Is.True);
        Assert.That(AdminNavCatalog.Search("pk brush").Any(e => e.Route == "terrain-editor"), Is.True);

        foreach (var route in new[] { "custom-ranks", "talismans", "mounts", "marriage", "leftovers" })
        {
            Assert.That(AdminNavCatalog.Search("custom module").Any(e => e.Route == route), Is.True, $"Missing custom module search hit for {route}");
        }
    }

    [Test]
    public void ReferralTimeGateLabels_ReturnEnAndViStrings()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        var vi = CultureInfo.GetCultureInfo("vi-VN");

        foreach (var key in Wave5MapStudioAndCustomsI18nCatalog.ReferralTimeGateLabels.Keys)
        {
            var enText = Wave5MapStudioAndCustomsI18nCatalog.GetReferralLabel(key, en);
            var viText = Wave5MapStudioAndCustomsI18nCatalog.GetReferralLabel(key, vi);
            Assert.That(string.IsNullOrWhiteSpace(enText), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(viText), Is.False);
            Assert.That(enText, Is.Not.EqualTo(key));
            Assert.That(viText, Is.Not.EqualTo(key));
        }
    }
}
