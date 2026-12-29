// <copyright file="UxGuide37HostMigrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-37: Verifies Host-Machine Migration (Home PC &lt;-&gt; VPS) guide card EN/VI parity, valid routes, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide37HostMigrationTests
{
    [Test]
    public void MigrationSteps_HaveFiveOrderedSteps_WithBilingualParityAndValidRoutes()
    {
        var steps = HostMigrationGuideCard.Steps;
        Assert.That(steps, Has.Count.EqualTo(5));

        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            Assert.That(s.Order, Is.EqualTo(i + 1));
            Assert.That(s.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(s.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(s.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.DetailVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(s.TargetRoute), Is.Not.Null, $"Route '{s.TargetRoute}' must exist.");
        }
    }

    [Test]
    public void HostMigrationSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "HostMigrationGuideCard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(content, Does.Contain("host-migration-guide-card"));
    }
}
