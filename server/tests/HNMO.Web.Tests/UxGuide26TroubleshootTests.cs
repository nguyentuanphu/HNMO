// <copyright file="UxGuide26TroubleshootTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-26 interactive troubleshooting wizard EN/VI parity, valid routes, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide26TroubleshootTests
{
    [Test]
    public void TroubleshootingScenarios_CoverTop6Cases_WithBilingualParityAndValidRoutes()
    {
        var scenarios = TroubleshootingWizard.Scenarios;
        Assert.That(scenarios, Has.Count.EqualTo(6));

        foreach (var s in scenarios)
        {
            Assert.That(s.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(s.SymptomEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.SymptomVi, Is.Not.Null.And.Not.Empty);
            Assert.That(s.CauseEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.CauseVi, Is.Not.Null.And.Not.Empty);
            Assert.That(s.StepsEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.StepsVi, Is.Not.Null.And.Not.Empty);
            Assert.That(s.ActionLabelEn, Is.Not.Null.And.Not.Empty);
            Assert.That(s.ActionLabelVi, Is.Not.Null.And.Not.Empty);

            var nav = AdminNavCatalog.FindByRoute(s.TargetRoute);
            Assert.That(nav, Is.Not.Null, $"Scenario {s.Id} route '{s.TargetRoute}' must exist in AdminNavCatalog.");
        }

        Assert.That(scenarios.Select(s => s.Id), Is.EquivalentTo(new[]
        {
            "google-login-expired",
            "port-in-use",
            "friends-cant-connect",
            "pg16-pool-full",
            "reset-shop-plus-zero",
            "undo-bad-config",
        }));
    }

    [Test]
    public void TroubleshootingWizardSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "TroubleshootingWizard.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("troubleshooting-wizard"));
    }
}
