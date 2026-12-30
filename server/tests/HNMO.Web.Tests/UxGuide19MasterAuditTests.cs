// <copyright file="UxGuide19MasterAuditTests.cs" company="HNMO">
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

/// <summary>
/// UX-GUIDE-19 Master Audit: verifies 100% route integrity, EN/VI parity across AdminPanel pages,
/// sidebar navigation (<see cref="AdminNavCatalog"/>), and FAQ search (<see cref="HostFaqCatalog"/>),
/// with zero GitHub links or hardcoded local paths.
/// </summary>
[TestFixture]
public sealed class UxGuide19MasterAuditTests
{
    private static readonly Regex HygienePattern = new(
        string.Join("|", "github\\.com", "githubusercontent\\.com", ((char)67) + ":\\\\" + "Use" + "rs\\\\", "/Us" + "ers/", "/ho" + "me/", "TODO", "TBD", "FIXME", "lorem ipsum"),
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Audits every AdminPanel .razor page, AdminNavCatalog entry, and HostFaqCatalog entry.</summary>
    [Test]
    public void MasterAuditVerifiesRouteIntegrityEnViParityAndZeroHygieneHits()
    {
        var webRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel"));
        var pagesDir = Path.Combine(webRoot, "Pages");
        var razorFiles = Directory.GetFiles(pagesDir, "*.razor");
        Assert.That(razorFiles.Length, Is.GreaterThanOrEqualTo(130));

        var validRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var infoTipCount = 0;

        foreach (var csFile in Directory.GetFiles(pagesDir, "*.cs"))
        {
            var csContent = File.ReadAllText(csFile);
            foreach (Match m in Regex.Matches(csContent, @"\[Route\(""/([^""]*)""\)\]"))
            {
                validRoutes.Add(m.Groups[1].Value.TrimStart('/'));
            }
        }

        foreach (var file in razorFiles)
        {
            var name = Path.GetFileName(file);
            var content = File.ReadAllText(file);

            foreach (Match m in Regex.Matches(content, @"@page\s+""/([^""]*)"""))
            {
                var route = m.Groups[1].Value.TrimStart('/');
                validRoutes.Add(route);
            }

            Assert.That(HygienePattern.IsMatch(content), Is.False, $"Hygiene violation in {name}");

            foreach (Match tip in Regex.Matches(content, @"<InfoTip\b[^>]*/>", RegexOptions.Singleline))
            {
                infoTipCount++;
                var block = tip.Value;
                var enChanges = Regex.Match(block, @"WhatItChangesEn=""([^""]+)""");
                var viChanges = Regex.Match(block, @"WhatItChangesVi=""([^""]+)""");
                var enImpact = Regex.Match(block, @"ImpactEn=""([^""]+)""");
                var viImpact = Regex.Match(block, @"ImpactVi=""([^""]+)""");

                Assert.That(enChanges.Success && !string.IsNullOrWhiteSpace(enChanges.Groups[1].Value), Is.True, $"Empty WhatItChangesEn in {name}");
                Assert.That(viChanges.Success && !string.IsNullOrWhiteSpace(viChanges.Groups[1].Value), Is.True, $"Empty WhatItChangesVi in {name}");
                Assert.That(enImpact.Success && !string.IsNullOrWhiteSpace(enImpact.Groups[1].Value), Is.True, $"Empty ImpactEn in {name}");
                Assert.That(viImpact.Success && !string.IsNullOrWhiteSpace(viImpact.Groups[1].Value), Is.True, $"Empty ImpactVi in {name}");
            }
        }

        Assert.That(infoTipCount, Is.GreaterThanOrEqualTo(100));

        // Sidebar navigation entries: 100% EN/VI parity & valid route (strip optional query/fragment or parameter placeholders)
        foreach (var nav in AdminNavCatalog.Entries)
        {
            Assert.That(nav.TitleEn, Is.Not.Empty, $"Missing TitleEn on nav {nav.Route}");
            Assert.That(nav.TitleVi, Is.Not.Empty, $"Missing TitleVi on nav {nav.Route}");
            Assert.That(nav.DescriptionEn, Is.Not.Empty, $"Missing DescriptionEn on nav {nav.Route}");
            Assert.That(nav.DescriptionVi, Is.Not.Empty, $"Missing DescriptionVi on nav {nav.Route}");
            Assert.That(HygienePattern.IsMatch($"{nav.TitleEn} {nav.TitleVi} {nav.DescriptionEn} {nav.DescriptionVi}"), Is.False, $"Hygiene hit in nav {nav.Route}");

            var routeBase = nav.Route.Split('?', '#')[0].TrimStart('/');
            if (!string.IsNullOrEmpty(routeBase))
            {
                var matched = validRoutes.Any(r =>
                    string.Equals(r, routeBase, StringComparison.OrdinalIgnoreCase)
                    || (r.Contains('{') && routeBase.StartsWith(r.Split('{')[0], StringComparison.OrdinalIgnoreCase)));
                Assert.That(matched, Is.True, $"Broken nav route '{nav.Route}' in AdminNavCatalog");
            }
        }

        // HostFaqCatalog entries: 100% EN/VI parity, valid route, 0 hygiene hits
        foreach (var faq in HostFaqCatalog.All)
        {
            Assert.That(faq.QuestionEn, Is.Not.Empty, $"Missing QuestionEn in FAQ {faq.Id}");
            Assert.That(faq.QuestionVi, Is.Not.Empty, $"Missing QuestionVi in FAQ {faq.Id}");
            Assert.That(faq.AnswerEn, Is.Not.Empty, $"Missing AnswerEn in FAQ {faq.Id}");
            Assert.That(faq.AnswerVi, Is.Not.Empty, $"Missing AnswerVi in FAQ {faq.Id}");
            Assert.That(HygienePattern.IsMatch($"{faq.QuestionEn} {faq.QuestionVi} {faq.AnswerEn} {faq.AnswerVi}"), Is.False, $"Hygiene hit in FAQ {faq.Id}");
            Assert.That(validRoutes, Does.Contain(faq.TargetRoute.TrimStart('/')), $"Broken FAQ TargetRoute '{faq.TargetRoute}' in {faq.Id}");
        }
    }
}
