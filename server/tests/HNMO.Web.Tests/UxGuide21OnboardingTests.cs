// <copyright file="UxGuide21OnboardingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-21 first-run host onboarding checklist milestones, EN/VI parity, route validity, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide21OnboardingTests
{
    [Test]
    public void OnboardingMilestones_HaveFiveOrderedSteps_WithBilingualCopyAndValidRoutes()
    {
        var milestones = HostOnboardingChecklist.Milestones;
        Assert.That(milestones, Has.Count.EqualTo(5));

        for (var i = 0; i < milestones.Count; i++)
        {
            var m = milestones[i];
            Assert.That(m.StepNumber, Is.EqualTo(i + 1), $"Milestone {m.Id} should be step {i + 1}.");
            Assert.That(m.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(m.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(m.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(m.SummaryEn, Is.Not.Null.And.Not.Empty);
            Assert.That(m.SummaryVi, Is.Not.Null.And.Not.Empty);

            var navEntry = AdminNavCatalog.FindByRoute(m.Route);
            Assert.That(navEntry, Is.Not.Null, $"Milestone {m.Id} route '{m.Route}' must exist in AdminNavCatalog.");
        }

        Assert.That(milestones.Select(m => m.Route), Does.Contain("online-guide"));
    }

    [Test]
    public void OnboardingChecklistSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Components", "Dashboard", "HostOnboardingChecklist.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("host-onboarding-dismiss-btn"));
        Assert.That(content, Does.Contain("host-onboarding-reopen-btn"));
    }
}
