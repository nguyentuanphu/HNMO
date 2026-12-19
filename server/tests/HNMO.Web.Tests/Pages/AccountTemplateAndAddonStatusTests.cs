// <copyright file="AccountTemplateAndAddonStatusTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using Bunit;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Failing-first and regression tests verifying <see cref="Account.IsTemplate"/> is hidden from
/// generic AdminPanel forms while 10-player commercial add-on licences remain recognized as Paid.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountTemplateAndAddonStatusTests
{
    private string? _oldHub;
    private string? _oldState;
    private CultureInfo _oldCulture = null!;
    private DirectoryInfo _dir = null!;

    /// <summary>Prepares isolated developer-hub state and English culture for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._oldState = DeveloperHub.StateFile;
        this._oldCulture = CultureInfo.CurrentUICulture;
        this._dir = Directory.CreateTempSubdirectory();
        DeveloperHub.ResetShopCache();
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores global Hub, culture, and temp state.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._oldHub);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.ResetShopCache();
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._dir.Delete(recursive: true);
    }

    /// <summary>
    /// Ensures <see cref="Account.IsTemplate"/> carries <see cref="BrowsableAttribute"/>(<c>false</c>)
    /// and <see cref="HiddenAtCreationAttribute"/> so generic AdminPanel editors do not render or toggle it.
    /// </summary>
    [Test]
    public void AccountIsTemplateIsHiddenFromGenericAdminForms()
    {
        var prop = typeof(Account).GetProperty(nameof(Account.IsTemplate), BindingFlags.Public | BindingFlags.Instance);
        Assert.That(prop, Is.Not.Null);
        Assert.That(prop!.GetCustomAttribute<BrowsableAttribute>()?.Browsable, Is.False);
        Assert.That(prop!.GetCustomAttribute<HiddenAtCreationAttribute>(), Is.Not.Null);

        using var ctx = new BunitContext();
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton<IChangeNotificationService>(new Mock<IChangeNotificationService>().Object);
        ctx.Services.AddSingleton(Mock.Of<IModalService>());

        var account = new Account { LoginName = "player1", IsTemplate = false };
        var cut = ctx.Render<AutoForm<Account>>(p => p.Add(f => f.Model, account));
        Assert.That(cut.Markup, Does.Not.Contain("IsTemplate").IgnoreCase);
        Assert.That(cut.Markup, Does.Not.Contain("Template account").IgnoreCase);

        // Programmatic seeding still assigns IsTemplate normally.
        account.IsTemplate = true;
        Assert.That(account.IsTemplate, Is.True);
    }

    /// <summary>
    /// Verifies that a valid <c>featureAddonOnly</c> 10-player add-on status renders as Paid with add-ons
    /// listed on the Server plan page, zero broken-plan problems on Host Overview, and no forbidden wording.
    /// </summary>
    [Test]
    public void FeatureAddonOnly10PlayerLicenseShowsPaidPlanAndNoHostProblem()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var addonStatus = new LicenseStatusInfo(
            MaximumPlayers: 10,
            Message: "Licensed to Minh: up to 10 players at once.",
            MachineId: "1234567890abcdef",
            ResolvedPath: "license.hnmo",
            Exists: true,
            IsValid: true,
            Licensee: "Minh",
            Expires: null,
            Seasons: ["s6", "s9"],
            Folders: 1,
            Features: ["payments-vip:vip"],
            FeatureAddonOnly: true);

        var settingsMock = new Mock<IHostSettingsService>();
        settingsMock.Setup(s => s.Load()).Returns(new HostSettings());
        settingsMock.Setup(s => s.GetLicenseStatus(It.IsAny<string?>())).Returns(addonStatus);

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddToasts();
        ctx.Services.AddSingleton(settingsMock.Object);
        ctx.AddAdministratorAuthorization();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var page = ctx.Render<Licence>();
        Assert.That(page.Find("#server-plan-name").TextContent, Is.EqualTo("Current plan: Paid"));
        Assert.That(page.Find("#server-plan-limits").TextContent, Does.Contain("Minh").And.Contain("Up to 10 players at once"));
        Assert.That(page.Find("#server-plan-addons").TextContent, Does.Contain("Commercial add-ons: active").And.Contain("payments-vip:vip"));
        Assert.That(page.FindAll("#server-plan-problem"), Is.Empty);
        var fullText = string.Concat(page.Nodes.Select(n => n.TextContent));
        Assert.That(fullText, Does.Not.Contain("icence").IgnoreCase.And.Not.Contain("icense").IgnoreCase.And.Not.Contain("expired").IgnoreCase);

        var overview = new HostOverview(
            DatabaseUp: true,
            ConnectServerUp: true,
            Seasons: [new HostSeasonState(HnmoSeasonInstance.SeasonSix, true, true)],
            PlayersOnline: 5,
            Uptime: TimeSpan.FromMinutes(10),
            Addresses: HostAddresses.From(new HostSettings(), null),
            Licence: addonStatus,
            FolderSeat: FolderSeatStatus.Off,
            Version: "1.0.8",
            LastBackup: null,
            Problems: []);
        Assert.That(HostOverviewService.Problems(overview, []), Is.Empty);
    }
}
