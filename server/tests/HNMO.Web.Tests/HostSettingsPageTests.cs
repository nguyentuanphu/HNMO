// <copyright file="HostSettingsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// bUnit tests for <see cref="HostSettingsPage"/>.
/// </summary>
[TestFixture]
public class HostSettingsPageTests
{
    /// <summary>
    /// Verifies that the page renders settings, hides the database password, toggles help,
    /// validates and saves changes, and triggers a restart when confirmed.
    /// </summary>
    [Test]
    public void RendersSavesAndRestarts()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        var fakeRestart = new FakeRestartService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(fakeRestart);
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var cut = ctx.Render<HostSettingsPage>();

        // Password is never shown in full in the rendered markup
        Assert.That(cut.Markup, Does.Not.Contain("super-secret-db-pw"));
        Assert.That(cut.Find("#db-password-masked").GetAttribute("value"), Is.EqualTo("••••••••"));

        // The one help section (i051) holds the longer explanation
        Assert.That(cut.FindAll("#host-settings-help-btn"), Is.Empty);
        Assert.That(cut.Find("details.page-help").TextContent, Does.Contain(HNMO.Web.AdminPanel.Properties.Resources.HostSettingsHelpBody));

        // Update WebPort and save
        cut.Find("#web-port").Change("8088");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.WebPort, Is.EqualTo(8088));
        Assert.That(cut.FindAll("#host-settings-status"), Has.Count.EqualTo(1));

        // Restart HNMO requires confirmation then invokes IServerRestartService
        cut.Find("#restart-hnmo-btn").Click();
        cut.Find("#confirm-restart-hnmo-btn").Click();
        Assert.That(fakeRestart.Requested, Is.True);
    }

    /// <summary>Verifies the restart-needed bar only appears after saving a setting that actually requires a restart.</summary>
    [Test]
    public void RestartBannerOnlyAppearsWhenRestartRequiringSettingChanges()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
        ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var banner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
        var cut = ctx.Render<HostSettingsPage>();
        var note = HNMO.Web.AdminPanel.Properties.Resources.HostSettingsRestartNote;

        // 1. Not shown on initial load (and no duplicate inline alert on HostSettingsPage).
        Assert.That(banner.FindAll("#pending-restart-banner"), Is.Empty);
        Assert.That(cut.FindAll("div.alert.alert-warning").Any(a => a.TextContent.Contains(note, System.StringComparison.Ordinal)), Is.False);

        // 2. Saving without any restart-requiring change keeps it hidden.
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(banner.FindAll("#pending-restart-banner"), Is.Empty);
        Assert.That(cut.FindAll("div.alert.alert-warning").Any(a => a.TextContent.Contains(note, System.StringComparison.Ordinal)), Is.False);

        // 3. Changing WebPort and saving shows the single top PendingRestartBanner (no duplicate inline alert).
        cut.Find("#web-port").Change("8088");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(banner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
        Assert.That(coordinator.GetPendingDomains("default"), Does.Contain(HNMO.Web.AdminPanel.Services.RestartRequiredDomain.NetworkPortsOrDatabase));
        Assert.That(cut.FindAll("div.alert.alert-warning").Any(a => a.TextContent.Contains(note, System.StringComparison.Ordinal)), Is.False);

        // 4. Reloading the page keeps the PendingRestartBanner visible until the server restarts.
        var reloadedBanner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
        _ = ctx.Render<HostSettingsPage>();
        Assert.That(reloadedBanner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
    }

    /// <summary>Changing a startup-only setting before HostSettingsPage is first opened still shows the restart banner.</summary>
    [Test]
    public async Task RestartBannerShowsWhenStartupSettingChangedBeforePageFirstOpenedAsync()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-hs-baseline-{System.Guid.NewGuid():N}");
        // With a "save" folder beside the program folder nothing outside of tempDir is read or written.
        var programDir = System.IO.Path.Combine(tempDir, "server");
        System.IO.Directory.CreateDirectory(programDir);
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(tempDir, "save"));

        // Another test may have named a settings file; this one needs its own.
        var previousFile = System.Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        try
        {
            System.Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, null);
            var service = new HostSettingsService(programDir);
            var updated = service.Load();
            updated.WebPort = 18080;
            await service.SaveAsync(updated, null);

            using var ctx = new BunitContext();
            var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
            ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
            ctx.Services.AddSingleton<IHostSettingsService>(service);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var banner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
            _ = ctx.Render<HostSettingsPage>();
            Assert.That(banner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
            Assert.That(coordinator.GetPendingDomains("default"), Does.Contain(HNMO.Web.AdminPanel.Services.RestartRequiredDomain.NetworkPortsOrDatabase));
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, previousFile);
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Every public property of HostSettings must be classified as either startup-only or live-reloaded.</summary>
    [Test]
    public void EveryHostSettingsPropertyIsClassifiedForRestartBanner()
    {
        var allProps = typeof(HostSettings)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name)
            .ToArray();

        var overlap = HostSettingsRestartRules.StartupOnlyFields.Intersect(HostSettingsRestartRules.LiveFields).ToArray();
        var unclassified = allProps.Where(name => !HostSettingsRestartRules.StartupOnlyFields.Contains(name) && !HostSettingsRestartRules.LiveFields.Contains(name)).ToArray();

        Assert.That(overlap, Is.Empty, "Properties cannot be both startup-only and live.");
        Assert.That(unclassified, Is.Empty, "Every HostSettings property must be classified in HostSettingsRestartRules.");
    }

    /// <summary>Changing startup-only path settings shows the restart-needed banner.</summary>
    /// <param name="inputId">The input selector.</param>
    [TestCase("#data-path")]
    [TestCase("#vendor-path")]
    [TestCase("#web-root")]
    public void RestartBannerAppearsWhenStartupPathsChange(string inputId)
    {
        using var ctx = new BunitContext();
        var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
        ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var banner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
        var cut = ctx.Render<HostSettingsPage>();

        cut.Find(inputId).Change("custom-folder");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(banner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
    }

    /// <summary>Changing startup-only web URLs or launcher switch shows the restart-needed banner.</summary>
    /// <param name="changeLauncher">Whether to toggle launcher enabled instead of web URLs.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void RestartBannerAppearsWhenWebUrlsOrLauncherChange(bool changeLauncher)
    {
        using var ctx = new BunitContext();
        var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
        ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var banner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
        var cut = ctx.Render<HostSettingsPage>();

        if (changeLauncher)
        {
            cut.Find("#launcher-enabled").Change(true);
        }
        else
        {
            cut.Find("#web-urls").Change("http://0.0.0.0:18080");
        }

        cut.Find("#save-host-settings-btn").Click();
        Assert.That(banner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
    }

    /// <summary>Changing relay or connection idle timeout settings shows the restart-needed banner.</summary>
    /// <param name="inputId">The input selector.</param>
    /// <param name="value">The new value.</param>
    [TestCase("#relay-hosts", "127.0.0.1, localhost, 10.0.0.5")]
    [TestCase("#relay-loopback", false)]
    [TestCase("#relay-connect-timeout", "25")]
    [TestCase("#connection-idle-timeout", "180")]
    public void RestartBannerAppearsWhenRelayOrConnectionTimeoutsChange(string inputId, object value)
    {
        using var ctx = new BunitContext();
        var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
        ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var banner = ctx.Render<HNMO.Web.AdminPanel.Components.PendingRestartBanner>();
        var cut = ctx.Render<HostSettingsPage>();

        if (value is bool b)
        {
            cut.Find(inputId).Change(b);
        }
        else
        {
            cut.Find(inputId).Change(value.ToString()!);
        }

        cut.Find("#save-host-settings-btn").Click();
        Assert.That(banner.FindAll("#pending-restart-banner"), Has.Count.EqualTo(1));
    }

    /// <summary>The host is told when an own PostgreSQL can't prepare transactions, and only then.</summary>
    /// <param name="isOff">Whether it can't.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void PreparedTransactionsNoticeIsShown(bool isOff)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));
        DatabaseConnectionLimits.PreparedTransactionsAreOff = isOff;
        try
        {
            var notices = ctx.Render<HostSettingsPage>().FindAll("#db-prepared-transactions-off");
            Assert.That(notices, Has.Count.EqualTo(isOff ? 1 : 0));
            if (isOff)
            {
                Assert.That(notices[0].TextContent, Does.Contain("max_prepared_transactions = 64"));
            }
        }
        finally
        {
            DatabaseConnectionLimits.PreparedTransactionsAreOff = false;
        }
    }

    /// <summary>
    /// i393: the welcome coins have their own card. This page was open while the host changed them there: saving another
    /// setting here must not put the old amount back.
    /// </summary>
    [Test]
    public void SavingKeepsWelcomeCoinsSetElsewhere()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));
        var cut = ctx.Render<HostSettingsPage>();
        fakeService.Stored = new HostSettings { WelcomeCoins = 25, WelcomeCoinType = "GoblinPoints" };

        cut.Find("#web-port").Change("8088");
        cut.Find("#save-host-settings-btn").Click();

        Assert.That(fakeService.SavedSettings?.WebPort, Is.EqualTo(8088));
        Assert.That((fakeService.SavedSettings?.WelcomeCoins, fakeService.SavedSettings?.WelcomeCoinType), Is.EqualTo((25, "GoblinPoints")));
    }

    /// <summary>
    /// The game address and its refresh interval are shown and saved; a URL, a port, IPv6 or an interval out of range
    /// is refused before anything is saved. Empty stays the default (this computer).
    /// </summary>
    [Test]
    public void GameAddressIsShownValidatedAndSaved()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var cut = ctx.Render<HostSettingsPage>();
        Assert.That(cut.Find("#game-address").GetAttribute("value"), Is.Empty.Or.Null);
        Assert.That(cut.Find("#game-address-refresh").GetAttribute("value"), Is.EqualTo("300"));

        foreach (var bad in new[] { "http://play.example.com", "play.example.com:44405", "2001:db8::1", "public:1" })
        {
            cut.Find("#game-address").Change(bad);
            cut.Find("#save-host-settings-btn").Click();
            Assert.That(fakeService.SavedSettings, Is.Null, $"'{bad}' is refused");
            Assert.That(cut.Find("#host-settings-errors").TextContent, Does.Contain("Game address").Or.Contain("Địa chỉ game"), bad);
        }

        cut.Find("#game-address").Change(" play.example.com ");
        foreach (var bad in new[] { "29", "86401", "-1" })
        {
            cut.Find("#game-address-refresh").Change(bad);
            cut.Find("#save-host-settings-btn").Click();
            Assert.That(fakeService.SavedSettings, Is.Null, $"refresh {bad} is refused");
            Assert.That(cut.Find("#host-settings-errors").TextContent, Does.Contain("30 to 86400").Or.Contain("từ 30 đến 86400"), bad);
        }

        cut.Find("#game-address-refresh").Change("600");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.GameAddress, Is.EqualTo("play.example.com"), "saved trimmed");
        Assert.That(fakeService.SavedSettings?.GameAddressRefreshSeconds, Is.EqualTo(600));
        Assert.That(cut.FindAll("#host-settings-errors"), Is.Empty);

        cut.Find("#game-address").Change("public");
        cut.Find("#game-address-refresh").Change("0");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.GameAddress, Is.EqualTo("public"));
        Assert.That(fakeService.SavedSettings?.GameAddressRefreshSeconds, Is.Zero, "0 turns the refresh off");

        cut.Find("#game-address").Change("203.0.113.7");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.GameAddress, Is.EqualTo("203.0.113.7"));

        cut.Find("#game-address").Change(string.Empty);
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.GameAddress, Is.Empty, "empty: the local default");
    }

    /// <summary>
    /// Through the website's admin path (a forwarded request), the page shows no settings and saves nothing: only
    /// the host computer changes ports, folders and the database password (audit 2.5). The plan is on the
    /// Server plan page, so Host settings shows the link card instead.
    /// </summary>
    [Test]
    public void ThroughTheWebsiteNothingIsShownOrSaved()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: true));

        var cut = ctx.Render<HostSettingsPage>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#host-settings-host-only"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#host-settings-remote-readonly"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#remote-public-address").TextContent, Is.Not.Empty);
            Assert.That(cut.Find("#remote-game-address").TextContent, Is.Not.Empty);
            Assert.That(cut.Find("#remote-game-address-refresh").TextContent, Does.Contain("300"));
            Assert.That(cut.FindAll("#save-host-settings-btn"), Is.Empty);
            Assert.That(cut.FindAll("#web-port"), Is.Empty);
            Assert.That(cut.FindAll("#game-address"), Is.Empty);
            Assert.That(cut.FindAll("#db-password-new"), Is.Empty);
            Assert.That(cut.FindAll("#restart-hnmo-btn"), Is.Empty);
            Assert.That(cut.FindAll("#host-settings-license-link"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#host-settings-open-server-plan").GetAttribute("href"), Is.EqualTo("server-plan"));
            Assert.That(cut.FindAll("#settings-paused-features"), Is.Empty);
            Assert.That(fakeService.SavedSettings, Is.Null);
        });
    }

    /// <summary>
    /// Verifies that idle socket timeout defaults to 120 seconds with EN/VI labels and validates before saving.
    /// </summary>
    [Test]
    public void ConnectionIdleTimeoutDefaultsTo120WithEnglishAndVietnameseText()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var cut = ctx.Render<HostSettingsPage>();
        Assert.That(cut.Find("#connection-idle-timeout").GetAttribute("value"), Is.EqualTo("120"));

        var enCulture = System.Globalization.CultureInfo.GetCultureInfo("en");
        var viCulture = System.Globalization.CultureInfo.GetCultureInfo("vi");
        var rm = HNMO.Web.AdminPanel.Properties.Resources.ResourceManager;
        Assert.That(rm.GetString("HostSettingsConnectionIdleTimeout", enCulture), Does.Contain("Idle"));
        Assert.That(rm.GetString("HostSettingsConnectionIdleTimeoutHint", enCulture), Does.Contain("120"));
        Assert.That(rm.GetString("HostSettingsConnectionIdleTimeout", viCulture), Does.Contain("im lặng"));
        Assert.That(rm.GetString("HostSettingsConnectionIdleTimeoutHint", viCulture), Does.Contain("120"));

        cut.Find("#connection-idle-timeout").Change("4");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings, Is.Null);
        Assert.That(cut.Find("#host-settings-errors").TextContent, Does.Contain("ConnectionIdleTimeoutSeconds"));

        cut.Find("#connection-idle-timeout").Change("180");
        cut.Find("#save-host-settings-btn").Click();
        Assert.That(fakeService.SavedSettings?.ConnectionIdleTimeoutSeconds, Is.EqualTo(180));
    }

    /// <summary>
    /// 1.0.6: every label and hint of the host settings comes from the resources, so the page is fully Vietnamese in
    /// Vietnamese (and English in English), the validation errors included; the setting names stay as they are.
    /// </summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void LabelsHintsAndErrorsFollowTheLanguage(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService();
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var cut = ctx.Render<HostSettingsPage>();
            string Label(string inputId) => cut.Find($"#{inputId}").ParentElement!.QuerySelector("label")!.TextContent.Trim();
            string Hint(string inputId) => cut.Find($"#{inputId}").ParentElement!.QuerySelector("label")!.GetAttribute("title")!;
            var vi = culture == "vi";

            Assert.That(Label("web-port"), Is.EqualTo(vi ? "Cổng web" : "Web port"));
            Assert.That(Hint("web-port"), Is.EqualTo(vi ? "Cổng HTTP của cầu nối web game (mặc định 8080)" : "HTTP port for the web game bridge (default 8080)"));
            Assert.That(Label("db-port"), Is.EqualTo(vi ? "Cổng cơ sở dữ liệu" : "Database port"));
            Assert.That(Label("public-address"), Is.EqualTo(vi ? "Địa chỉ công khai" : "Public address"));
            Assert.That(Label("relay-loopback"), Is.EqualTo(vi ? "Cho phép relay tới loopback" : "Relay allow loopback"));
            Assert.That(Label("db-password-new"), Is.EqualTo(vi ? "Mật khẩu cơ sở dữ liệu mới" : "New database password"));
            Assert.That(cut.Find("#season-nine-enabled").ParentElement!.QuerySelector("label")!.GetAttribute("title"), Does.Contain(vi ? "Trình khởi chạy cũng bật" : "The launcher also starts"));

            // The save folder label and its hint are localized.
            var savePath = cut.FindAll("label").Single(l => l.TextContent.Trim() == (vi ? "Thư mục lưu dữ liệu" : "Save folder"));
            Assert.That(savePath.GetAttribute("title"), Is.EqualTo(vi ? "Thư mục save chứa hnmo-settings.json và cơ sở dữ liệu" : "Save directory containing hnmo-settings.json and database"));

            // No English label is left in Vietnamese.
            if (vi)
            {
                var labels = cut.FindAll("label").Select(l => l.TextContent.Trim()).ToList();
                Assert.That(labels, Has.None.Matches<string>(l => l is "Web port" or "Admin port" or "Database host" or "Launcher enabled" or "Relay timeout (s)"));
            }

            cut.Find("#restart-hnmo-btn").Click();
            Assert.That(cut.FindAll("button").Select(b => b.TextContent.Trim()), Does.Contain(vi ? "Hủy" : "Cancel"));

            cut.Find("#web-port").Change("0");
            cut.Find("#save-host-settings-btn").Click();
            Assert.That(fakeService.SavedSettings, Is.Null);
            Assert.That(cut.Find("#host-settings-errors").TextContent, Does.Contain(vi ? "Cổng web (WebPort) phải từ 1 đến 65535." : "WebPort must be between 1 and 65535."));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Verifies <see cref="HostSettings.PostgresPath"/> is trimmed before validation and persistence so
    /// leading/trailing whitespace around a valid Linux PostgreSQL bin directory is not stored in settings.
    /// </summary>
    [Test]
    public void PostgresPathIsTrimmedBeforeValidationAndSave()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService();
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var cut = ctx.Render<HostSettingsPage>();
        cut.Find("#host-settings-postgres-path").Change(" /usr/lib/postgresql/16/bin ");
        cut.Find("#save-host-settings-btn").Click();

        Assert.That(cut.FindAll("#host-settings-errors"), Is.Empty);
        Assert.That(cut.FindAll("#host-settings-status"), Has.Count.EqualTo(1));
        Assert.That(fakeService.SavedSettings?.PostgresPath, Is.EqualTo("/usr/lib/postgresql/16/bin"));

        // Negative control: untrimmed invalid directory still fails after trimming and is never saved.
        using var badCtx = new BunitContext();
        var badService = new FakeHostSettingsService();
        badCtx.Services.AddSingleton<IHostSettingsService>(badService);
        badCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        badCtx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

        var badCut = badCtx.Render<HostSettingsPage>();
        badCut.Find("#host-settings-postgres-path").Change(" /usr/bin ");
        badCut.Find("#save-host-settings-btn").Click();

        Assert.That(badCut.Find("#host-settings-errors").TextContent, Does.Contain(nameof(HostSettings.PostgresPath)));
        Assert.That(badService.SavedSettings, Is.Null);
    }

    /// <summary>The host computer's own request, or the same one forwarded by the website's admin path.</summary>
    private static Microsoft.AspNetCore.Http.HttpContextAccessor HostRequest(bool forwarded)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
        if (forwarded)
        {
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        }

        return new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = context };
    }

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        public FakeHostSettingsService(HostSettings? initial = null)
        {
            this.Stored = initial ?? new HostSettings { DatabasePassword = "super-secret-db-pw" };
        }

        public bool IsHubLinked { get; set; }

        public string SettingsFilePath => "save/hnmo-settings.json";

        public HostSettings? SavedSettings { get; private set; }

        public bool IsHubAccountLinked() => this.IsHubLinked;

        public HostSettings Stored { get; set; }

        public HostSettings Load() => this.Stored;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) =>
            HostSettingsValidator.Validate(settings, checkPortAvailability: false, currentlyBoundPorts: currentlyBoundPorts, isHubLinked: this.IsHubLinked);

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.SavedSettings = settings;
            return Task.CompletedTask;
        }

        public byte[]? SavedLicense { get; private set; }

        public bool Applied { get; private set; }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => this.Applied
            ? new(50, "Licensed.", "TEST-MACHINE", "license.hnmo", true, true, "Friends server")
            : new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);

        public LicenseStatusInfo CheckLicense(byte[] content) => System.Text.Encoding.UTF8.GetString(content) == "GOOD"
            ? new(50, "Licensed.", "TEST-MACHINE", string.Empty, true, true, "Friends server")
            : new(10, "The license file is broken.", "TEST-MACHINE", string.Empty, true);

        public LicenseStatusInfo ApplyLicense(string? configuredPath)
        {
            this.Applied = true;
            return this.GetLicenseStatus(configuredPath);
        }

        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default)
        {
            this.SavedLicense = content;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRestartService : IServerRestartService
    {
        public bool IsSupported => true;

        public bool Requested { get; private set; }

        public Task RequestRestartAsync(CancellationToken cancellationToken = default)
        {
            this.Requested = true;
            return Task.CompletedTask;
        }
    }

    /// <summary>Q5: Saving a changed TimeZoneId displays a localized restart-required notice on Host Settings in both EN and VI.</summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void SavingTimeZoneShowsRestartNoticeInEnglishAndVietnamese(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService();
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var cut = ctx.Render<HostSettingsPage>();
            cut.Find("#host-settings-timezone").Change("Asia/Ho_Chi_Minh");
            cut.Find("#save-host-settings-btn").Click();

            Assert.That(fakeService.SavedSettings?.TimeZoneId, Is.EqualTo("Asia/Ho_Chi_Minh"));
            var notice = cut.Find("#host-settings-timezone-restart-notice").TextContent;
            if (culture == "vi")
            {
                Assert.That(notice, Does.Contain("khởi động lại"));
            }
            else
            {
                Assert.That(notice, Does.Contain("Restart"));
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>i251 A5: Changing GameAddress or GameAddressRefreshSeconds shows a localized restart notice naming S6.3, S9, and Arena.</summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void SavingChangedGameAddressShowsLocalizedRestartNotice(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService();
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var cut = ctx.Render<HostSettingsPage>();
            cut.Find("#game-address").Change("public");
            cut.Find("#save-host-settings-btn").Click();

            Assert.That(fakeService.SavedSettings?.GameAddress, Is.EqualTo("public"));
            var notice = cut.Find("#host-settings-game-address-restart-notice").TextContent;
            Assert.That(notice, Does.Contain("Season 6.3").And.Contain("Season 9").And.Contain("Arena"));
            if (culture == "vi")
            {
                Assert.That(notice, Does.Contain("khởi động lại"));
            }
            else
            {
                Assert.That(notice, Does.Contain("Restart"));
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Unlinked hosts see the Hub-link limit notice on Host Settings, have secondary season switches disabled
    /// (Season 9, Arena, Classic when Season 6.3 is active), and cannot save multi-season configs until unlinking extras or linking Hub.
    /// </summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void UnlinkedHostDisablesSecondSeasonAndBlocksMultiSeasonSave(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService { IsHubLinked = false };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var cut = ctx.Render<HostSettingsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.FindAll("#host-settings-hub-season-limit"), Has.Count.EqualTo(1));
                Assert.That(cut.Find("#host-settings-hub-link-cta").GetAttribute("href"), Is.EqualTo("login"));
                Assert.That(cut.Find("#season-six-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.True);
            });

            using var downgradeCtx = new BunitContext();
            var downgradeSettings = new HostSettings
            {
                DatabasePassword = "super-secret-db-pw",
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
            };
            var downgradeService = new FakeHostSettingsService(downgradeSettings) { IsHubLinked = false };
            downgradeCtx.Services.AddSingleton<IHostSettingsService>(downgradeService);
            downgradeCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            downgradeCtx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var downgradeCut = downgradeCtx.Render<HostSettingsPage>();
            Assert.That(downgradeCut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
            downgradeCut.Find("#save-host-settings-btn").Click();
            Assert.Multiple(() =>
            {
                Assert.That(downgradeService.SavedSettings, Is.Null);
                Assert.That(downgradeCut.Find("#host-settings-errors").TextContent, Does.Contain("HNMO Hub"));
            });

            downgradeCut.Find("#season-nine-enabled").Change(false);
            downgradeCut.Find("#save-host-settings-btn").Click();
            Assert.That(downgradeService.SavedSettings?.SeasonNineEnabled, Is.False);

            using var linkedCtx = new BunitContext();
            var linkedService = new FakeHostSettingsService { IsHubLinked = true };
            linkedCtx.Services.AddSingleton<IHostSettingsService>(linkedService);
            linkedCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            linkedCtx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var linkedCut = linkedCtx.Render<HostSettingsPage>();
            Assert.That(linkedCut.FindAll("#host-settings-hub-season-limit"), Is.Empty);
            linkedCut.Find("#season-nine-enabled").Change(true);
            linkedCut.Find("#arena-enabled").Change(true);
            linkedCut.Find("#classic-enabled").Change(true);
            linkedCut.Find("#save-host-settings-btn").Click();
            Assert.Multiple(() =>
            {
                Assert.That(linkedService.SavedSettings?.ArenaEnabled, Is.True);
                Assert.That(linkedService.SavedSettings?.ClassicEnabled, Is.True);
            });
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Verifies HostSettingsPage disables enabling S9 and blocks saving S9+Arena when Data_S9 is absent.</summary>
    [Test]
    public void HostSettingsBlocksSavingSeasonNineWhenDataPackMissing()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        var prevS9Data = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE");
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", "0");

            // Turning S9 on is disabled when Data_S9 is missing.
            using var offCtx = new BunitContext();
            var offService = new FakeHostSettingsService(new HostSettings { DatabasePassword = "pw", SeasonSixEnabled = true }) { IsHubLinked = true };
            offCtx.Services.AddSingleton<IHostSettingsService>(offService);
            offCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            offCtx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));
            var offCut = offCtx.Render<HostSettingsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(offCut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(offCut.Find("#host-settings-s9-missing-data").TextContent, Does.Contain("Data/packs/s9"));
            });

            // Existing S9 + Arena config without Data_S9 cannot be saved while S9 remains enabled, and can be unchecked.
            using var onCtx = new BunitContext();
            var onService = new FakeHostSettingsService(new HostSettings
            {
                DatabasePassword = "pw",
                SeasonSixEnabled = false,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
            }) { IsHubLinked = true };
            onCtx.Services.AddSingleton<IHostSettingsService>(onService);
            onCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            onCtx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));
            var onCut = onCtx.Render<HostSettingsPage>();
            Assert.That(onCut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
            onCut.Find("#save-host-settings-btn").Click();
            Assert.Multiple(() =>
            {
                Assert.That(onService.SavedSettings, Is.Null);
                Assert.That(onCut.Find("#host-settings-errors").TextContent, Does.Contain("Data/packs/s9"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", prevS9Data);
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Host admins can pause features and undo/clear them cleanly from <c>#settings-paused-features</c>
    /// with plain EN/VI wording and zero Hub jargon.
    /// </summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void HostCanSaveAndClearPausedFeaturesWithoutHubJargon(string culture)
    {
        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        var previousPath = HostSettingsPage.FeatureGateStatePathForTests;
        var tempDir = System.IO.Directory.CreateTempSubdirectory("hnmo-host-pauses-");
        var stateFile = System.IO.Path.Combine(tempDir.FullName, HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);
        HostSettingsPage.FeatureGateStatePathForTests = () => stateFile;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        var vi = culture == "vi";
        try
        {
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService();
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            var cut = ctx.Render<HostSettingsPage>();
            var sectionText = cut.Find("#settings-paused-features").TextContent;
            Assert.That(sectionText, Does.Contain(vi ? "Tính năng đang tạm dừng" : "Paused features"));
            Assert.That(sectionText, Does.Not.Contain("enforceFeatureGates").IgnoreCase
                .And.Not.Contain("globalDisable").IgnoreCase
                .And.Not.Contain("Hub").IgnoreCase
                .And.Not.Contain("policy").IgnoreCase
                .And.Not.Contain("override").IgnoreCase
                .And.Not.Contain("Local Pause Only").IgnoreCase);
            Assert.That(cut.Find("#settings-paused-features-current").TextContent, Does.Contain(vi ? "Không có" : "None"));
            Assert.That(cut.Find("#settings-paused-features-clear").HasAttribute("disabled"), Is.True);

            cut.Find("#settings-paused-features-input").Change("payments-vip, scale-bots");
            cut.Find("#settings-paused-features-save").Click();
            Assert.That(cut.Find("#settings-paused-features-current").TextContent, Does.Contain("payments-vip").And.Contain("scale-bots"));
            Assert.That(cut.Find("#settings-paused-features-status").TextContent, Does.Contain(vi ? "Đã lưu danh sách tính năng tạm dừng." : "Paused features saved."));
            Assert.That(System.IO.File.ReadAllText(stateFile), Does.Contain("payments-vip").And.Contain("scale-bots"));

            // Reloading the page reflects the saved pauses.
            var reloaded = ctx.Render<HostSettingsPage>();
            Assert.That(reloaded.Find("#settings-paused-features-current").TextContent, Does.Contain("payments-vip").And.Contain("scale-bots"));
            Assert.That(reloaded.Find("#settings-paused-features-clear").HasAttribute("disabled"), Is.False);

            // Clearing undoes all pauses cleanly.
            reloaded.Find("#settings-paused-features-clear").Click();
            Assert.That(reloaded.Find("#settings-paused-features-current").TextContent, Does.Contain(vi ? "Không có" : "None"));
            Assert.That(reloaded.Find("#settings-paused-features-status").TextContent, Does.Contain(vi ? "Đã bật lại mọi tính năng." : "All features enabled."));
            Assert.That(System.IO.File.ReadAllText(stateFile), Does.Not.Contain("payments-vip").And.Not.Contain("scale-bots"));
        }
        finally
        {
            HostSettingsPage.FeatureGateStatePathForTests = previousPath;
            System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
            try
            {
                tempDir.Delete(recursive: true);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// B104: the database card hides <c>#db-env-override-note</c> when no env var overrides the saved values,
    /// and shows it with the active override(s) in English and Vietnamese when <c>DB_HOST</c>, <c>DB_ADMIN_USER</c>,
    /// or <c>DB_ADMIN_PW</c> actually overrides the saved settings.
    /// </summary>
    /// <param name="culture">The admin UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void HostSettingsDatabaseEnvOverrideNoticeIsShown(string culture)
    {
        var previousCulture = System.Globalization.CultureInfo.CurrentUICulture;
        var prevHost = Environment.GetEnvironmentVariable("DB_HOST");
        var prevUser = Environment.GetEnvironmentVariable("DB_ADMIN_USER");
        var prevPw = Environment.GetEnvironmentVariable("DB_ADMIN_PW");
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            Environment.SetEnvironmentVariable("DB_HOST", null);
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", null);
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", null);

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(HostRequest(forwarded: false));

            // Hidden when unset.
            Assert.That(ctx.Render<HostSettingsPage>().FindAll("#db-env-override-note"), Is.Empty);

            // Still hidden when set to the same values already saved.
            Environment.SetEnvironmentVariable("DB_HOST", "localhost");
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", "postgres");
            Assert.That(ctx.Render<HostSettingsPage>().FindAll("#db-env-override-note"), Is.Empty);

            // Shown with DB_HOST only: no DB_ADMIN_PW restart guidance yet.
            Environment.SetEnvironmentVariable("DB_HOST", "db.internal");
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", "hnmo_admin");
            var hostOnlyNote = ctx.Render<HostSettingsPage>().Find("#db-env-override-note").TextContent;
            Assert.That(hostOnlyNote, Does.Contain("DB_HOST = db.internal").And.Contain("DB_ADMIN_USER = hnmo_admin").And.Not.Contain("DB_ADMIN_PW"));

            // Shown with the active override(s) when DB_ADMIN_PW also differs (never prints the raw password, and states restart guidance).
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", "super-secret-override");

            var note = ctx.Render<HostSettingsPage>().Find("#db-env-override-note").TextContent;
            Assert.That(note, Does.Contain("DB_HOST = db.internal").And.Contain("DB_ADMIN_USER = hnmo_admin").And.Contain("DB_ADMIN_PW"));
            Assert.That(note, Does.Not.Contain("super-secret-override"));
            Assert.That(note, culture == "vi"
                ? Does.Contain("bên ngoài trang này").And.Contain("khởi động lại HNMO")
                : Does.Contain("outside this page").And.Contain("restart HNMO"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DB_HOST", prevHost);
            Environment.SetEnvironmentVariable("DB_ADMIN_USER", prevUser);
            Environment.SetEnvironmentVariable("DB_ADMIN_PW", prevPw);
            System.Globalization.CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
