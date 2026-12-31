// <copyright file="UxGuide22StatusStripTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-22 quick-health status strip and 1.1.0 What's New card EN/VI parity, secret safety, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide22StatusStripTests
{
    [Test]
    public void StatusBadgesAndWhatsNew_HaveBilingualParity_ValidRoutes_AndZeroSecretExposure()
    {
        Assert.That(HostQuickStatusStrip.BuildBadges(), Is.Empty);

        var badges = HostQuickStatusStrip.BuildBadges("6.3", "Ready", "GFS 7d/4w/3m", "LAN");
        Assert.That(badges, Has.Count.EqualTo(4));

        foreach (var badge in badges)
        {
            Assert.That(badge.LabelEn, Is.Not.Null.And.Not.Empty);
            Assert.That(badge.LabelVi, Is.Not.Null.And.Not.Empty);
            Assert.That(badge.ValueEn, Is.Not.Null.And.Not.Empty);
            Assert.That(badge.ValueVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(badge.TargetRoute), Is.Not.Null, $"Route '{badge.TargetRoute}' must exist.");

            var combined = $"{badge.LabelEn} {badge.LabelVi} {badge.ValueEn} {badge.ValueVi}".ToLowerInvariant();
            Assert.That(combined, Does.Not.Contain("password="));
            Assert.That(combined, Does.Not.Contain("connectionstring"));
            Assert.That(combined, Does.Not.Contain("secret"));
            Assert.That(combined, Does.Not.Contain("token"));
        }

        var highlights = HostQuickStatusStrip.WhatsNewHighlights;
        Assert.That(highlights, Has.Count.GreaterThanOrEqualTo(3));
        foreach (var item in highlights)
        {
            Assert.That(item.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailVi, Is.Not.Null.And.Not.Empty);
        }
    }

    [Test]
    public void StatusStripSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "HostQuickStatusStrip.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("host-whats-new-dismiss-btn"));
        Assert.That(content, Does.Contain("host-whats-new-reopen-btn"));
    }
}
