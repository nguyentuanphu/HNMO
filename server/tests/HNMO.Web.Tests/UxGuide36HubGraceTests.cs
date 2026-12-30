// <copyright file="UxGuide36HubGraceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-36: Verifies Hub Connection &amp; 72h Offline-Grace Status Card states, EN/VI parity, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide36HubGraceTests
{
    [Test]
    public void EvaluateState_AndGraceTiers_CoverOnline72hGraceAndFreeFallback_InEnAndVi()
    {
        Assert.That(HubConnectionGraceCard.EvaluateState(null).Id, Is.EqualTo("online"));
        Assert.That(HubConnectionGraceCard.EvaluateState(0).Id, Is.EqualTo("online"));
        Assert.That(HubConnectionGraceCard.EvaluateState(12).Id, Is.EqualTo("grace-72h"));
        Assert.That(HubConnectionGraceCard.EvaluateState(72).Id, Is.EqualTo("grace-72h"));
        Assert.That(HubConnectionGraceCard.EvaluateState(72.5).Id, Is.EqualTo("fallback-over-72h"));

        var tiers = HubConnectionGraceCard.GraceTiers;
        Assert.That(tiers, Has.Count.EqualTo(3));
        foreach (var tier in tiers)
        {
            Assert.That(tier.LabelEn, Is.Not.Null.And.Not.Empty);
            Assert.That(tier.LabelVi, Is.Not.Null.And.Not.Empty);
            Assert.That(tier.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(tier.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(tier.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(tier.DetailVi, Is.Not.Null.And.Not.Empty);
        }

        Assert.That(tiers.Any(t => t.DetailEn.Contains("without deleting any player data") && t.DetailVi.Contains("KHÔNG xóa bất kỳ dữ liệu")), Is.True);
    }

    [Test]
    public void HubGraceSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "HubConnectionGraceCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(content, Does.Contain("hub-connection-grace-card"));
    }
}
