// <copyright file="HelpHubCoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-31: Deep-link and global Ctrl+K command-palette coverage audit for /help-hub and AdminPanel routes.
/// </summary>
[TestFixture]
public class HelpHubCoverageTests
{
    private static readonly System.Text.RegularExpressions.Regex RazorPageRouteRegex = new(@"@page\s+""([^""]+)""", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex CsRouteAttrRegex = new(@"\[Route\(""([^""]+)""\)\]", System.Text.RegularExpressions.RegexOptions.Compiled);

    [Test]
    public void HelpHubCardsAndCtrlKPalette_ResolveToRealAdminPages_WithEnViParity()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var pagesDir = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages");
        var routes = CollectAdminPageRoutes(pagesDir);
        Assert.That(routes, Is.Not.Empty);

        foreach (var mod in HelpHub.Modules)
        {
            var normalized = NormalizeRoute(mod.TargetRoute);
            Assert.That(routes.Contains(normalized), Is.True, $"/help-hub module '{mod.Id}' target '/{normalized}' has no @page route.");
            Assert.That(AdminNavCatalog.FindByRoute(mod.TargetRoute), Is.Not.Null, $"/help-hub module '{mod.Id}' missing from AdminNavCatalog.");
            Assert.That(mod.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.DescriptionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.DescriptionVi, Is.Not.Null.And.Not.Empty);
        }

        var paletteItems = CommandPalette.Search(null, 20);
        Assert.That(paletteItems, Is.Not.Empty);
        foreach (var item in paletteItems)
        {
            Assert.That(item.Title, Is.Not.Null.And.Not.Empty);
            Assert.That(item.Preview, Is.Not.Null.And.Not.Empty);
            var normalized = NormalizeRoute(item.Route);
            Assert.That(routes.Contains(normalized), Is.True, $"Ctrl+K item '{item.Title}' route '/{normalized}' has no @page/[Route] target.");
        }

        foreach (var nav in AdminNavCatalog.Entries)
        {
            Assert.That(nav.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(nav.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(nav.DescriptionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(nav.DescriptionVi, Is.Not.Null.And.Not.Empty);
            var normalized = NormalizeRoute(nav.Route);
            Assert.That(routes.Contains(normalized), Is.True, $"Nav entry '{nav.Route}' missing @page/[Route] target.");
        }

        foreach (var faq in HostFaqCatalog.All)
        {
            Assert.That(faq.QuestionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(faq.QuestionVi, Is.Not.Null.And.Not.Empty);
            Assert.That(faq.AnswerEn, Is.Not.Null.And.Not.Empty);
            Assert.That(faq.AnswerVi, Is.Not.Null.And.Not.Empty);
            var normalized = NormalizeRoute(faq.TargetRoute);
            Assert.That(routes.Contains(normalized), Is.True, $"FAQ '{faq.Id}' target '/{normalized}' missing @page/[Route] target.");
        }
    }

    private static HashSet<string> CollectAdminPageRoutes(string pagesDir)
    {
        var routes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var razor in Directory.GetFiles(pagesDir, "*.razor", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(razor);
            foreach (System.Text.RegularExpressions.Match m in RazorPageRouteRegex.Matches(text))
            {
                routes.Add(NormalizeRoute(m.Groups[1].Value));
            }
        }

        foreach (var cs in Directory.GetFiles(pagesDir, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var text = File.ReadAllText(cs);
            foreach (System.Text.RegularExpressions.Match m in CsRouteAttrRegex.Matches(text))
            {
                routes.Add(NormalizeRoute(m.Groups[1].Value));
            }
        }

        return routes;
    }

    private static string NormalizeRoute(string route)
    {
        var clean = route.Trim().TrimStart('/');
        var paramIdx = clean.IndexOf('{', StringComparison.Ordinal);
        if (paramIdx >= 0)
        {
            clean = clean[..paramIdx].TrimEnd('/');
        }

        return clean;
    }
}
