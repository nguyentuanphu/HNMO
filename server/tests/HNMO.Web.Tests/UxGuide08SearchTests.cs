// <copyright file="UxGuide08SearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HNMO.Web.AdminPanel.Services;

/// <summary>Verifies UX-GUIDE-08 symptom and host-FAQ search in EN and VI, zero broken routes, and 0 GitHub links.</summary>
[TestFixture]
public sealed class UxGuide08SearchTests
{
    /// <summary>Verifies every real-world EN and VI host symptom query matches its expected FAQ entry and target route.</summary>
    [Test]
    public void SymptomAndHostFaqQueriesMatchInBothEnAndVi()
    {
        var cases = new (string Query, string ExpectedId, string ExpectedRoute)[]
        {
            ("đồ nguyên bản +0", "npc-shop-plus0", "merchants"),
            ("plain +0 shop items", "npc-shop-plus0", "merchants"),
            ("cloudflare tunnel", "online-3way-guide", "online-guide"),
            ("mở online", "online-3way-guide", "online-guide"),
            ("google expired", "google-clock-skew", "login"),
            ("clock skew", "google-clock-skew", "login"),
            ("rename season A", "brand-rename", "brand"),
            ("server name", "brand-rename", "brand"),
            ("khóa camera", "camera-lock-reset", "gameplay-rules"),
            ("lock camera", "camera-lock-reset", "gameplay-rules"),
            ("port conflict", "server-ports", "servers"),
            ("restore backup", "backup-restore-undo", "db-log-retention"),
            ("hoàn tác", "backup-restore-undo", "db-log-retention"),
            ("shared coins", "shared-coins", "coins-currencies"),
            ("stripe toggle", "stripe-toggle", "stripe"),
            ("canary test host", "canary-test-host", "updates"),
        };

        foreach (var (query, expectedId, expectedRoute) in cases)
        {
            var results = HostFaqCatalog.Search(query, limit: 5);
            Assert.That(results.Select(r => r.Id), Does.Contain(expectedId), $"Query '{query}' did not match '{expectedId}'.");
            var match = results.First(r => r.Id == expectedId);
            Assert.That(match.TargetRoute, Is.EqualTo(expectedRoute), $"Route mismatch for '{expectedId}'.");
            Assert.That(match.AnswerEn, Is.Not.Empty);
            Assert.That(match.AnswerVi, Is.Not.Empty);
        }
    }

    /// <summary>Verifies all HostFaqCatalog target routes resolve to real AdminPanel @page routes and have 0 GitHub links.</summary>
    [Test]
    public void AllFaqRoutesExistInAdminPanelAndHaveZeroHygieneHits()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var pagesDir = Path.Combine(webRoot, "Pages");
        var validRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var razor in Directory.GetFiles(pagesDir, "*.razor"))
        {
            var content = File.ReadAllText(razor);
            foreach (Match m in Regex.Matches(content, @"@page\s+""/([^""]*)"""))
            {
                validRoutes.Add(m.Groups[1].Value.TrimStart('/'));
            }
        }

        // Also check ConfigurationSearch.razor renders both answer preview and route jump badge
        var searchRazor = File.ReadAllText(Path.Combine(webRoot, "Components", "Layout", "ConfigurationSearch.razor"));
        Assert.That(searchRazor, Does.Contain("@result.Path"));
        Assert.That(searchRazor, Does.Contain("@result.Url"));

        foreach (var entry in HostFaqCatalog.All)
        {
            var route = entry.TargetRoute.TrimStart('/');
            Assert.That(validRoutes, Does.Contain(route), $"Broken TargetRoute '{entry.TargetRoute}' in HostFaqCatalog entry '{entry.Id}'.");
            Assert.That(
                Regex.IsMatch($"{entry.QuestionEn} {entry.QuestionVi} {entry.AnswerEn} {entry.AnswerVi}", @"github\.com|githubusercontent\.com", RegexOptions.IgnoreCase),
                Is.False,
                $"Unexpected GitHub link in '{entry.Id}'.");
        }
    }
}
