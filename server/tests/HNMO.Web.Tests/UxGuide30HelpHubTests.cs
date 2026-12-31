// <copyright file="UxGuide30HelpHubTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// Verifies UX-GUIDE-30 /help-hub unified knowledge center EN/VI parity, valid links, search filtering, and hygiene.
/// </summary>
[TestFixture]
public class UxGuide30HelpHubTests
{
    [Test]
    public void HelpHubModules_HaveBilingualParity_ValidRoutes_AndWorkingSearch()
    {
        Assert.That(AdminNavCatalog.FindByRoute("help-hub"), Is.Not.Null);

        var modules = HelpHub.Modules;
        Assert.That(modules, Has.Count.EqualTo(7));

        foreach (var mod in modules)
        {
            Assert.That(mod.Id, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.TitleEn, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.TitleVi, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.DescriptionEn, Is.Not.Null.And.Not.Empty);
            Assert.That(mod.DescriptionVi, Is.Not.Null.And.Not.Empty);
            Assert.That(AdminNavCatalog.FindByRoute(mod.TargetRoute), Is.Not.Null, $"Route '{mod.TargetRoute}' must exist.");
        }

        var stripeHits = HelpHub.SearchModules("stripe");
        Assert.That(stripeHits, Has.Count.EqualTo(1));
        Assert.That(stripeHits[0].TargetRoute, Is.EqualTo("stripe"));

        var hvrHits = HelpHub.SearchModules("i514");
        Assert.That(hvrHits, Has.Count.EqualTo(1));
        Assert.That(hvrHits[0].TargetRoute, Is.EqualTo("management-devices"));
    }

    [Test]
    public void HelpHubSource_HasZeroHygieneViolations()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var razorPath = Path.Combine(repoRoot, "server", "src", "Web", "AdminPanel", "Pages", "HelpHub.razor");
        Assert.That(File.Exists(razorPath), Is.True, $"Expected {razorPath} to exist.");

        var content = File.ReadAllText(razorPath);
        Assert.That(content, Does.Not.Contain(("github" + ".com")));
        Assert.That(content, Does.Not.Contain(("C" + ":\\" + "Use" + "rs")));
        Assert.That(content, Does.Not.Contain(("D" + ":\\" + "Mu" + "Online")));
        Assert.That(content, Does.Contain("<InfoTip"));
        Assert.That(content, Does.Contain("@page \"/help-hub\""));
    }
}
