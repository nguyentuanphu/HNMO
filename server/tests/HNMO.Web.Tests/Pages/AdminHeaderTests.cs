// <copyright file="AdminHeaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// The admin header of #506 Phase 2 (i043/i044): season switcher instead of the season badge, EN/VI,
/// the host clock and the admin profile menu.
/// </summary>
[TestFixture]
public class AdminHeaderTests
{
    private CultureInfo? _previousCulture;

    /// <summary>Runs every test in English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture!;
    }

    /// <summary>
    /// The switcher shows the four realms (Season 6.3, Season 9, Arena, Classic 0.97d): this panel's filled in,
    /// a switched-on season as a link to its own panel (a full page load), a switched-off one greyed out with how to turn it on.
    /// </summary>
    [Test]
    public void SeasonSwitcherShowsEverySeasonAndMarksThisOne()
    {
        using var context = new BunitContext();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { AdminPort = 8095, SeasonNineEnabled = true, ArenaEnabled = false, ClassicEnabled = false });
        context.Services.AddSingleton(hostSettings.Object);

        var cut = context.Render<SeasonSwitcher>();

        var current = HnmoSeasonInstance.Current;
        Assert.That(cut.FindAll(".hn-season-switch__option"), Has.Count.EqualTo(4));
        Assert.That(cut.Find($"#season-switch-{current}").GetAttribute("aria-current"), Is.EqualTo("page"));
        Assert.That(cut.FindAll("[aria-current]"), Has.Count.EqualTo(1));

        if (current != HnmoSeasonInstance.SeasonNine)
        {
            var nine = cut.Find("#season-switch-s9");
            Assert.That(nine.GetAttribute("href"), Is.EqualTo("http://localhost:8096/"));
            Assert.That(nine.GetAttribute("target"), Is.EqualTo("_top"));
        }

        if (current != HnmoSeasonInstance.Arena)
        {
            var arena = cut.Find("#season-switch-arena");
            Assert.That(arena.TagName, Is.EqualTo("SPAN"));
            Assert.That(arena.GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(arena.GetAttribute("title"), Is.Not.Empty);
        }

        if (current != HnmoSeasonInstance.Classic)
        {
            var classic = cut.Find("#season-switch-classic");
            Assert.That(classic.TagName, Is.EqualTo("SPAN"));
            Assert.That(classic.GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(classic.GetAttribute("title"), Is.Not.Empty);
        }

        using var enabledContext = new BunitContext();
        var enabledSettings = new Mock<IHostSettingsService>();
        enabledSettings.Setup(s => s.Load()).Returns(new HostSettings { AdminPort = 8095, ClassicEnabled = true });
        enabledContext.Services.AddSingleton(enabledSettings.Object);
        var enabledCut = enabledContext.Render<SeasonSwitcher>();
        if (current != HnmoSeasonInstance.Classic)
        {
            var classicLink = enabledCut.Find("#season-switch-classic");
            Assert.That(classicLink.GetAttribute("href"), Is.EqualTo("http://localhost:8098/"));
            Assert.That(classicLink.GetAttribute("target"), Is.EqualTo("_top"));
        }
    }

    /// <summary>On the Shared Host's own panel, the switcher marks it, and Season 6.3 is one of the seasons, off here.</summary>
    [Test]
    public void SeasonSwitcherNamesTheSharedHost()
    {
        using var context = new BunitContext();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { AdminPort = 8095, StandaloneSharedHostMode = true, SeasonSixEnabled = false, SeasonNineEnabled = true });
        context.Services.AddSingleton(hostSettings.Object);
        var previousMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
            var cut = context.Render<SeasonSwitcher>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-switch-shared").TextContent, Is.EqualTo("Shared Host"));
                Assert.That(cut.Find("#season-switch-shared").GetAttribute("aria-current"), Is.EqualTo("page"));
                Assert.That(cut.Find("#season-switch-s6").ClassList, Does.Contain("is-off"));
                Assert.That(cut.Find("#season-switch-s9").GetAttribute("href"), Is.EqualTo("http://localhost:8096/"));
            });

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            Assert.That(context.Render<SeasonSwitcher>().Find("#season-switch-shared").TextContent, Is.EqualTo("Máy chủ dùng chung"));

            var chooser = context.Render<HNMO.Web.AdminPanel.Components.Dashboard.SeasonChooser>();
            Assert.That(chooser.FindAll("#season-button-shared"), Has.Count.EqualTo(1), "one button for the shared settings");
        }
        finally
        {
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, previousMode);
        }
    }

    /// <summary>When Classic 0.97d is enabled in HostSettings, SeasonSwitcher shows Classic 0.97d across AdminPanel pages.</summary>
    [Test]
    public void SeasonSwitcherIncludesClassicWhenEnabled()
    {
        using var context = new BunitContext();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { AdminPort = 8095, SeasonNineEnabled = true, ArenaEnabled = true, ClassicEnabled = true });
        context.Services.AddSingleton(hostSettings.Object);
        context.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));

        var cut = context.Render<SeasonSwitcher>();

        Assert.That(cut.FindAll(".hn-season-switch__option"), Has.Count.EqualTo(4));
        var classic = cut.Find("#season-switch-classic");
        Assert.That(classic.TextContent, Is.EqualTo("Classic 0.97d"));
        Assert.That(classic.GetAttribute("aria-current"), Is.EqualTo("page"));

        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var cutVi = context.Render<SeasonSwitcher>();
            Assert.That(cutVi.Find("#season-switch-classic").TextContent, Is.EqualTo("Cổ điển 0.97d"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    /// <summary>EN/VI: the one in use is pressed; the address goes through the shared culture controller and back.</summary>
    [Test]
    public void LanguageSwitchUsesTheCultureController()
    {
        using var context = new BunitContext();
        var cut = context.Render<LanguageSwitch>();

        Assert.That(cut.Find("#language-en").GetAttribute("aria-pressed"), Is.EqualTo("true"));
        Assert.That(cut.Find("#language-vi").GetAttribute("aria-pressed"), Is.EqualTo("false"));
        Assert.That(
            LanguageSwitch.CultureSetUrl("vi", "http://localhost/s9/accounts?page=2"),
            Is.EqualTo("Culture/Set?culture=vi&redirectUri=%2Fs9%2Faccounts%3Fpage%3D2"));

        cut.Find("#language-vi").Click();
        Assert.That(context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri, Does.Contain("Culture/Set?culture=vi"));
    }

    /// <summary>The clock shows the host time with its UTC offset.</summary>
    [Test]
    public void HostClockShowsTheHostTimezone()
    {
        Assert.That(HostClock.OffsetLabel(TimeSpan.FromHours(7)), Is.EqualTo("UTC+7"));
        Assert.That(HostClock.OffsetLabel(new TimeSpan(5, 30, 0)), Is.EqualTo("UTC+5:30"));
        Assert.That(HostClock.OffsetLabel(TimeSpan.FromHours(-3)), Is.EqualTo("UTC-3"));
        Assert.That(HostClock.OffsetLabel(TimeSpan.Zero), Is.EqualTo("UTC"));

        var time = new DateTimeOffset(2026, 12, 1, 14, 32, 0, TimeSpan.FromHours(7));
        Assert.That(HostClock.Format(time, CultureInfo.GetCultureInfo("en")), Is.EqualTo("Tue 1 Dec 14:32"));
        Assert.That(HostClock.Format(time, CultureInfo.GetCultureInfo("vi")), Does.EndWith("1/12 14:32"));

        using var context = new BunitContext();
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { TimeZoneId = "UTC" });
        context.Services.AddSingleton(hostSettings.Object);
        context.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        var cut = context.Render<HostClock>();
        Assert.That(cut.Find("#host-clock .hn-host-clock__zone").TextContent, Is.EqualTo("UTC"));
        Assert.That(cut.Find("#host-clock").GetAttribute("title"), Does.Contain("UTC"));
    }

    /// <summary>
    /// The profile menu lists the Host Profile pages under Identity &amp; Mail, License &amp; Plan, Money, Top-ups &amp; VIP,
    /// Host Control &amp; Infrastructure and Team, Access &amp; Support, leaves out pages the person can't open, and ends with sign out.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ProfileMenuListsTheProfilePagesTheUserMayOpenAsync()
    {
        var all = LoginDisplay.BuildSections(_ => true);
        Assert.That(
            all.Select(s => s.Name),
            Is.EqualTo(new[]
            {
                "Identity & Mail",
                "License & Plan",
                "Money, Top-ups & VIP",
                "Host Control & Infrastructure",
                "Team, Access & Support",
            }));

        var limited = LoginDisplay.BuildSections(e => AdminNavAccess.PolicyFor(e.Route) is null);
        Assert.That(limited.SelectMany(s => s.Entries).Select(e => e.Route), Does.Contain("account/security").And.Not.Contain("users"));

        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("host");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop, AdminPolicies.Viewer);
        context.Services.AddSingleton(new AdminAuthenticationStateProvider(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null!));

        var cut = context.Render<LoginDisplay>();
        Assert.That(cut.FindAll("#profile-menu-items"), Is.Empty);
        Assert.That(cut.Find("#profile-menu-button").TextContent, Does.Contain("host"));

        await cut.Find("#profile-menu-button").ClickAsync().ConfigureAwait(false);
        var menu = cut.Find("#profile-menu-items");
        Assert.That(menu.QuerySelectorAll("a[href='team']"), Has.Length.EqualTo(1));
        Assert.That(menu.QuerySelectorAll("a[href='account/security']"), Has.Length.EqualTo(1));
        Assert.That(menu.QuerySelectorAll("#profile-sign-out"), Has.Length.EqualTo(1));
    }
}
