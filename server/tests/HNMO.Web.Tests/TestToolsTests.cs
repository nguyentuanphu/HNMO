// <copyright file="TestToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The test tools (#506 Phase 2, i048): the simulated bank top-ups, test coin packages and Stripe test cards are
/// shown only in the test mode, under a clearly marked "Test tools" heading; the developer pages that the mock had under
/// Advanced stay in System, Administrator only, under their own sub-heading (no Advanced group).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TestToolsTests
{
    private CultureInfo _previousCulture = null!;
    private bool _previousTestTools;
    private DirectoryInfo _directory = null!;

    /// <summary>English, no test mode, an empty state folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        AdminPanelEnvironment.AreTestToolsAvailable = false;
        this._directory = Directory.CreateTempSubdirectory();
    }

    /// <summary>Restores the culture and the test mode.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        this._directory.Delete(recursive: true);
    }

    /// <summary>The Stripe page is in the menu only in the test mode; its address keeps working.</summary>
    [Test]
    public void StripeIsInTheMenuOnlyInTestMode()
    {
        var admin = new HashSet<string> { AdminPolicies.Administrator, AdminPolicies.CashShop, AdminPolicies.Operator };
        var stripe = AdminNavCatalog.FindByRoute("stripe")!;
        Assert.That(AdminNavAccess.IsVisible(stripe, admin, false, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix), Is.False);
        Assert.That(AdminNavAccess.CanOpenUrl("stripe", admin), Is.True, "the old address still opens");

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        Assert.That(AdminNavAccess.IsVisible(stripe, admin, false, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix), Is.True);
    }

    /// <summary>On a normal host, Top-up milestones and the Stripe page show no test panel.</summary>
    [Test]
    public void NormalHostSeesNoTestPanels()
    {
        using var context = this.CreateContext(demo: false);
        var panel = context.Render<TestTopUpSettingsPanel>();
        Assert.That(panel.Markup.Trim(), Is.Empty);

        var stripe = context.Render<StripeSettings>();
        Assert.That(stripe.FindAll("#stripe-settings, #test-stripe-on"), Is.Empty);
        Assert.That(stripe.Find("#stripe-test-only").TextContent, Does.Contain("Stripe test cards only"));
    }

    /// <summary>In the test mode, the panels are there, folded under "Test tools".</summary>
    /// <param name="culture">The language.</param>
    /// <param name="heading">The heading of the test tools.</param>
    [TestCase("en", "Test tools (test mode only)")]
    [TestCase("vi", "Công cụ thử nghiệm (chỉ ở chế độ thử)")]
    public void TestModeShowsTheTestTools(string culture, string heading)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = this.CreateContext(demo: true);
        var panel = context.Render<TestTopUpSettingsPanel>();
        Assert.That(panel.Find("#test-tools > summary").TextContent, Is.EqualTo(heading));
        Assert.That(panel.FindAll("#test-tools #test-topup-settings #test-bank-on"), Has.Count.EqualTo(1));

        var stripe = context.Render<StripeSettings>();
        Assert.That(stripe.Find("#stripe-settings > summary").TextContent, Is.EqualTo(heading));
        Assert.That(stripe.FindComponents<TestStripeSettingsPanel>(), Has.Count.EqualTo(1));
        Assert.That(stripe.FindAll("#stripe-test-only"), Is.Empty);
    }

    /// <summary>
    /// The developer pages stay in System under "Developer tools", every one for Administrators only, and there is no
    /// Advanced group.
    /// </summary>
    [Test]
    public void DeveloperPagesAreAdministratorOnlyInSystem()
    {
        Assert.That(AdminNavCatalog.Groups.Select(g => g.Id), Does.Not.Contain("advanced"));
        var system = AdminNavCatalog.Groups.Single(g => g.Id == "system").Entries.ToList();
        var start = system.FindIndex(e => e.SectionEn == "Developer tools");
        Assert.That(start, Is.GreaterThan(0));
        Assert.That(system[start].SectionVi, Is.EqualTo("Công cụ nhà phát triển"));
        var developer = system.Skip(start).Select(e => e.Route).ToList();
        Assert.That(developer, Is.EqualTo(new[] { "setup", "logging-configuration", "network-analyzer", "config-captions", "create-game-server", "create-connect-server" }));
        foreach (var route in developer)
        {
            Assert.That(AdminNavAccess.PolicyFor(route), Is.EqualTo(AdminPolicies.Administrator), route);
        }
    }

    private BunitContext CreateContext(bool demo)
    {
        var context = new BunitContext();
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        var state = HnmoStateStore.Open(Path.Combine(this._directory.FullName, HnmoStateStore.StateFileName))!;
        context.Services.AddSingleton(new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = demo }));
        return context;
    }
}
