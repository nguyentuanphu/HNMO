// <copyright file="UxGuide35UpdateChannelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-35: Verifies Release-Channel (Stable vs Canary) &amp; Update Safety Banner Card EN/VI parity, routes, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide35UpdateChannelTests
{
    [Test]
    public void ChannelGuideItems_CoverStableDefaultCanaryAndRollback_WithValidRoutes()
    {
        var items = UpdateChannelGuideCard.ChannelGuideItems;
        Assert.That(items, Has.Count.EqualTo(3));

        foreach (var item in items)
        {
            Assert.That(item.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.DetailVi, Is.Not.Null.And.Not.Empty);
            Assert.That(item.ActionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(item.ActionVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(item.TargetRoute), Is.Not.Null, $"Route '{item.TargetRoute}' must exist.");
        }

        Assert.That(items.First().Id, Is.EqualTo("stable-default"));
        Assert.That(items.Any(i => i.DetailEn.Contains("Canary") && i.DetailVi.Contains("Canary")), Is.True);
        Assert.That(items.Any(i => i.DetailEn.Contains("roll back", System.StringComparison.OrdinalIgnoreCase) && i.DetailVi.Contains("hoàn tác")), Is.True);
    }

    [Test]
    public void UpdateChannelGuideSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "UpdateChannelGuideCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(content, Does.Contain("update-channel-guide-card"));
    }
}
