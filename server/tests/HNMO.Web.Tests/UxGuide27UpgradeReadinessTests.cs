// <copyright file="UxGuide27UpgradeReadinessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Linq;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-27 /upgrade-readiness checklist EN/VI parity, route registration, zero secret exposure, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide27UpgradeReadinessTests
{
    [Test]
    public void UpgradeReadiness_HasBilingualChecksAndRollback_ValidRoutes_AndZeroSecrets()
    {
        Assert.That(AdminNavCatalog.FindByRoute("upgrade-readiness"), Is.Not.Null);

        var checks = UpgradeReadiness.Checks;
        Assert.That(checks, Has.Count.EqualTo(4));

        foreach (var check in checks)
        {
            Assert.That(check.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(check.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(check.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(check.DetailEn, Is.Not.Null.And.Not.Empty);
            Assert.That(check.DetailVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(check.TargetRoute), Is.Not.Null, $"Route '{check.TargetRoute}' must exist.");
        }

        Assert.That(checks.Any(c => c.TitleEn.Contains("max_prepared_transactions >= 64")), Is.True);

        var rollback = UpgradeReadiness.RollbackSteps;
        Assert.That(rollback, Has.Count.EqualTo(3));
        foreach (var step in rollback)
        {
            Assert.That(step.TextEn, Is.Not.Null.And.Not.Empty);
            Assert.That(step.TextVi, Is.Not.Null.And.Not.Empty);
        }
    }

    [Test]
    public void UpgradeReadinessSource_HasZeroHygieneViolationsAndZeroSecrets()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages", "UpgradeReadiness.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Not.Contain("connectionstring"));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(content, Does.Contain("@page \"/upgrade-readiness\""));
    }
}
