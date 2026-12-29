// <copyright file="UxGuide33OpenOnlineDecisionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-33: Verifies Open Online Interactive Decision Card EN/VI parity, valid routes, checklist, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide33OpenOnlineDecisionTests
{
    [Test]
    public void OnlineTopologyOptions_CoverLanCloudflareAndVps_WithBilingualParityAndValidRoutes()
    {
        var options = OpenOnlineDecisionCard.Options;
        Assert.That(options, Has.Count.EqualTo(3));
        Assert.That(options.Select(o => o.Id), Is.EquivalentTo(new[] { "lan", "cloudflare-tunnel", "vps" }));

        foreach (var opt in options)
        {
            Assert.That(opt.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.BestForEn, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.BestForVi, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.PortForwardRuleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.PortForwardRuleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.PortsAndWssEn, Is.Not.Null.And.Not.Empty);
            Assert.That(opt.PortsAndWssVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(opt.PrimaryRoute), Is.Not.Null, $"Route '{opt.PrimaryRoute}' must exist.");
            Assert.That(AdminNavCatalog.FindByRoute(opt.SecondaryRoute), Is.Not.Null, $"Route '{opt.SecondaryRoute}' must exist.");
        }

        var enChecklist = OpenOnlineDecisionCard.BuildChecklistText(false);
        var viChecklist = OpenOnlineDecisionCard.BuildChecklistText(true);
        Assert.That(enChecklist, Does.Contain("WSS"));
        Assert.That(viChecklist, Does.Contain("WSS"));
        Assert.That(enChecklist, Does.Contain("Cloudflare Tunnel"));
        Assert.That(viChecklist, Does.Contain("Cloudflare Tunnel"));
    }

    [Test]
    public void OpenOnlineDecisionSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "OpenOnlineDecisionCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("open-online-decision-card"));
    }
}
