// <copyright file="SeasonsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// bUnit tests for <see cref="SeasonsPage"/> across all four UI languages and host-computer security checks.
/// </summary>
[TestFixture]
public class SeasonsPageTests
{
    /// <summary>
    /// Verifies Season 6.3, Season 9, and Arena appear on one page, toggles save cleanly,
    /// restart confirmation works, and forwarded website requests stay read-only.
    /// </summary>
    [Test]
    public void RendersAllWorldsSavesTogglesAndRespectsHostBoundary()
    {
        using var ctx = new BunitContext();
        var fakeService = new FakeHostSettingsService { IsHubLinked = true };
        var fakeRestart = new FakeRestartService();
        var coordinator = new HNMO.Web.AdminPanel.Services.PendingRestartCoordinator();
        ctx.Services.AddSingleton<HNMO.Web.AdminPanel.Services.IPendingRestartCoordinator>(coordinator);
        ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
        ctx.Services.AddSingleton<IServerRestartService>(fakeRestart);
        ctx.Services.AddSingleton<ISeasonAdmissionService>(new FakeLinkedAdmissionService());
        ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
        ctx.Services.AddSingleton<NavigationHistory>();

        var cut = ctx.Render<SeasonsPage>();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#season-card-s6"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-card-s9"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-card-arena"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-card-classic"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#season-s6-status").TextContent, Does.Contain("Primary"));
            Assert.That(cut.Find("#season-s9-status").TextContent, Does.Contain("Disabled"));
            Assert.That(cut.Find("#season-arena-status").TextContent, Does.Contain("Disabled"));
            Assert.That(cut.Find("#season-classic-status").TextContent, Does.Contain("Disabled"));
        });

        cut.ChangeWhenSteadyAsync("#season-nine-enabled", true).GetAwaiter().GetResult();
        cut.ChangeWhenSteadyAsync("#arena-enabled", true).GetAwaiter().GetResult();
        cut.ChangeWhenSteadyAsync("#classic-enabled", true).GetAwaiter().GetResult();
        cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();

        Assert.Multiple(() =>
        {
            Assert.That(fakeService.SavedSettings?.SeasonNineEnabled, Is.True);
            Assert.That(fakeService.SavedSettings?.ArenaEnabled, Is.True);
            Assert.That(fakeService.SavedSettings?.ClassicEnabled, Is.True);
            Assert.That(cut.FindAll("#seasons-status"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#seasons-restart-banner"), Is.Empty);
            Assert.That(coordinator.GetPendingDomains("default"), Does.Contain(HNMO.Web.AdminPanel.Services.RestartRequiredDomain.SeasonEnableDisable));
            Assert.That(cut.FindAll("#season-s9-open"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-arena-open"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-classic-open"), Has.Count.EqualTo(1));
        });

        cut.ClickWhenSteadyAsync("#restart-seasons-btn").GetAwaiter().GetResult();
        cut.ClickWhenSteadyAsync("#confirm-restart-seasons-btn").GetAwaiter().GetResult();
        Assert.That(fakeRestart.Requested, Is.True);

        // Forwarded website requests cannot save or trigger restart.
        using var forwardedCtx = new BunitContext();
        var forwardedSettings = new FakeHostSettingsService();
        forwardedCtx.Services.AddSingleton<IHostSettingsService>(forwardedSettings);
        forwardedCtx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
        forwardedCtx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: true));
        forwardedCtx.Services.AddSingleton<NavigationHistory>();

        var roCut = forwardedCtx.Render<SeasonsPage>();
        Assert.Multiple(() =>
        {
            Assert.That(roCut.FindAll("#seasons-host-only"), Has.Count.EqualTo(1));
            Assert.That(roCut.FindAll("#save-seasons-btn"), Is.Empty);
            Assert.That(roCut.FindAll("#restart-seasons-btn"), Is.Empty);
            Assert.That(roCut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
            Assert.That(roCut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
            Assert.That(roCut.Find("#classic-enabled").HasAttribute("disabled"), Is.True);
        });
    }

    /// <summary>
    /// Verifies that every visible string on <see cref="SeasonsPage"/> is localized in EN, VI, DE, and zh-CN.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="expectedHeading">Expected page heading in that culture.</param>
    /// <param name="expectedPrimary">Expected primary badge in that culture.</param>
    [TestCase("en", "Seasons & Worlds", "Primary")]
    [TestCase("vi", "Các Season & Thế giới", "Chính")]
    [TestCase("de", "Seasons & Welten", "Primär")]
    [TestCase("zh-CN", "赛季与大区设置", "主大区")]
    public void RendersLocalizedTextsInFourLanguages(string cultureName, string expectedHeading, string expectedPrimary)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("h1").TextContent, Is.EqualTo(expectedHeading));
                Assert.That(cut.Find("#season-s6-status").TextContent, Does.Contain(expectedPrimary));
                if (cultureName != "en")
                {
                    Assert.That(cut.Markup, Does.Not.Contain("Enable or disable Season 9 and the Arena"));
                    Assert.That(cut.Markup, Does.Not.Contain("Save season settings"));
                }
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static HttpContextAccessor HostRequest(bool forwarded)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Host = new HostString("localhost", 8095);
        if (forwarded)
        {
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
        }

        return new HttpContextAccessor { HttpContext = context };
    }

    /// <summary>
    /// Allows saving Season 9 solo (Season 6.3 off) and refuses invalid Arena/empty combinations with EN/VI errors in #seasons-errors.
    /// </summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void EnforcesSeasonSixToggleAndArenaDependencies(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService { IsHubLinked = true };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();

            // 1. Turning Arena ON with S6 is allowed when Hub-linked; turning S6 off leaves Arena alone and refuses save.
            cut.ChangeWhenSteadyAsync("#arena-enabled", true).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
            cut.ChangeWhenSteadyAsync("#season-six-enabled", false).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Has.Count.EqualTo(1));
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.That(fakeService.SavedSettings, Is.Null);

            // 2. Enabling S9 while Arena is on (S6 off) clears error; turning S9 off leaves Arena alone and refuses save.
            cut.ChangeWhenSteadyAsync("#season-nine-enabled", true).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
            cut.ChangeWhenSteadyAsync("#season-nine-enabled", false).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Has.Count.EqualTo(1));
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.That(fakeService.SavedSettings, Is.Null);

            // 3. Turning Arena off while both S6 & S9 are off fails; turning S9 back on (S9 solo) saves cleanly.
            cut.ChangeWhenSteadyAsync("#arena-enabled", false).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Has.Count.EqualTo(1));
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.That(fakeService.SavedSettings, Is.Null);

            cut.ChangeWhenSteadyAsync("#season-nine-enabled", true).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Not.Null);
                Assert.That(fakeService.SavedSettings!.SeasonSixEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.SeasonNineEnabled, Is.True);
                Assert.That(fakeService.SavedSettings!.ArenaEnabled, Is.False);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        private HostSettings _current;

        public FakeHostSettingsService(HostSettings? initial = null)
        {
            this._current = initial ?? new HostSettings { DatabasePassword = "pw" };
        }

        public bool IsHubLinked { get; set; }

        public string SettingsFilePath => "save/hnmo-settings.json";

        public HostSettings? SavedSettings { get; private set; }

        public bool IsHubAccountLinked() => this.IsHubLinked;

        public HostSettings Load()
        {
            var copy = this._current.CloneAdmissionSnapshot();
            copy.DatabasePassword = this._current.DatabasePassword;
            copy.WebPort = this._current.WebPort;
            copy.AdminPort = this._current.AdminPort;
            copy.ConnectServerPort = this._current.ConnectServerPort;
            copy.DatabasePort = this._current.DatabasePort;
            return copy;
        }

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) =>
            HostSettingsValidator.Validate(settings, checkPortAvailability: false, currentlyBoundPorts: currentlyBoundPorts, isHubLinked: this.IsHubLinked);

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            var saved = settings.CloneAdmissionSnapshot();
            saved.DatabasePassword = string.IsNullOrEmpty(newDatabasePassword) ? settings.DatabasePassword : newDatabasePassword;
            saved.WebPort = settings.WebPort;
            saved.AdminPort = settings.AdminPort;
            saved.ConnectServerPort = settings.ConnectServerPort;
            saved.DatabasePort = settings.DatabasePort;
            this.SavedSettings = saved;
            this._current = saved;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);

        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default) => Task.CompletedTask;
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

    private sealed class FakeLinkedAdmissionService : ISeasonAdmissionService
    {
        public HostHubLinkStatus GetLinkStatus() => new(true, "host@example.test", "hub-acc", ["google"], DateTimeOffset.UtcNow, "ok");

        public SeasonAdmissionDecision EvaluateSave(HostSettings proposed, HostSettings? current, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null)
            => new(true, "allowed", "OK", "OK", false, HnmoSeasonInstance.EnabledPlayableSeasons(proposed).Count, 4, this.GetLinkStatus());

        public SeasonAdmissionDecision EvaluateStart(HostSettings settings, string? targetSeason = null, IReadOnlySet<string>? runningRealms = null, HostHubLinkStatus? overrideLinkStatus = null)
            => new(true, "allowed", "OK", "OK", false, HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count, 4, this.GetLinkStatus());
    }

    /// <summary>
    /// Verifies that the Season 6.3 card identifies itself as Season 6.3 rather than "Classic realm" across supported cultures.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    [TestCase("de")]
    [TestCase("zh-CN")]
    public void SeasonSixCardIdentifiesAsSeasonSixAndNotClassicRealm(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            var cardText = cut.Find("#season-card-s6").TextContent;
            Assert.Multiple(() =>
            {
                Assert.That(cardText, Does.Contain("Season 6.3"));
                Assert.That(cardText, Does.Not.Contain("Classic realm"));
                Assert.That(cardText, Does.Not.Contain("classic"));
                Assert.That(cardText, Does.Not.Contain("cổ điển"));
                Assert.That(cardText, Does.Not.Contain("klassischen"));
                Assert.That(cardText, Does.Not.Contain("经典"));
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Allows saving Classic-only (S6 and S9 off) and refuses turning every realm off or enabling Arena alone in EN and VI.</summary>
    /// <param name="cultureName">Target UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void AllowsSavingClassicOnlyAndRefusesAllRealmsDisabledInEnAndVi(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService { IsHubLinked = true };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<ISeasonAdmissionService>(new FakeLinkedAdmissionService());
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            cut.ChangeWhenSteadyAsync("#classic-enabled", true).GetAwaiter().GetResult();
            cut.ChangeWhenSteadyAsync("#season-six-enabled", false).GetAwaiter().GetResult();

            Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Not.Null);
                Assert.That(fakeService.SavedSettings!.SeasonSixEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.SeasonNineEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.ClassicEnabled, Is.True);
            });

            // Now disabling Classic as well must fail validation and show error banner.
            cut.ChangeWhenSteadyAsync("#classic-enabled", false).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Has.Count.EqualTo(1));

            // i306 (#712): Enabling Arena with Classic-only (S6/S9 off) is allowed when Hub-linked.
            cut.ChangeWhenSteadyAsync("#classic-enabled", true).GetAwaiter().GetResult();
            cut.ChangeWhenSteadyAsync("#arena-enabled", true).GetAwaiter().GetResult();
            Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);

            // Disabling Classic so no other season remains must still refuse Arena alone.
            cut.ChangeWhenSteadyAsync("#classic-enabled", false).GetAwaiter().GetResult();
            var arenaErrors = cut.FindAll("#seasons-errors");
            Assert.That(arenaErrors, Has.Count.EqualTo(1));
            var expectedArenaMsg = cultureName == "vi"
                ? "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic."
                : "Arena needs one other season on: Season 6.3, Season 9 or Classic.";
            Assert.That(arenaErrors[0].TextContent, Does.Contain(expectedArenaMsg));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Verifies that unlinked hosts see the Hub-link banner + CTA, can run any 1 playable season at a time
    /// (S6.3, S9, or Classic), and cannot enable a 2nd season or Arena until Hub-linked.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void UnlinkedHostEnforcesSingleSeasonLimitAndAllowsSwitchingBetweenSingleSeasons(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService { IsHubLinked = false };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.FindAll("#seasons-hub-link"), Has.Count.EqualTo(1));
                Assert.That(cut.Find("#seasons-hub-link-cta").GetAttribute("href"), Is.EqualTo("login"));
                Assert.That(cut.Find("#season-six-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.True);
            });

            // Turning S6 off unlocks S9 and Classic while Arena remains disabled unlinked.
            cut.ChangeWhenSteadyAsync("#season-six-enabled", false).GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.ChangeWhenSteadyAsync("#classic-enabled", true).GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
                Assert.That(cut.Find("#season-six-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Not.Null);
                Assert.That(fakeService.SavedSettings!.SeasonSixEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.SeasonNineEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.ArenaEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.ClassicEnabled, Is.True);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// The launcher refuses the new seasons after the host saved another setting on another page: only the seasons go back.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RefusedSeasonsKeepWhatWasSavedMeanwhileAsync()
    {
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var portListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        portListener.Start();
        var port = ((System.Net.IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();
        using var listener = new System.Net.HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var service = new FakeHostSettingsService { IsHubLinked = true };
        var serveTask = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    var json = "{}";
                    if (context.Request.Url!.AbsolutePath.EndsWith("/seasons/sync", StringComparison.Ordinal))
                    {
                        var other = service.Load();
                        other.WebPort = 8124;
                        await service.SaveAsync(other, null).ConfigureAwait(false);
                        context.Response.StatusCode = 409;
                        json = """{"error":"Refused"}""";
                    }

                    var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                    context.Response.ContentType = "application/json";
                    await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    context.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        });

        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString(CultureInfo.InvariantCulture));
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(service);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<ISeasonAdmissionService>(new FakeLinkedAdmissionService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            await cut.ChangeWhenSteadyAsync("#season-nine-enabled", true).ConfigureAwait(false);
            await cut.ChangeWhenSteadyAsync("#arena-enabled", true).ConfigureAwait(false);
            await cut.ChangeWhenSteadyAsync("#classic-enabled", true).ConfigureAwait(false);
            await cut.ClickWhenSteadyAsync("#save-seasons-btn").ConfigureAwait(false);
            cut.WaitForState(() => cut.FindAll("#seasons-errors").Count > 0, TimeSpan.FromSeconds(10));
            cut.WaitForAssertion(
                () =>
                {
                    var saved = service.Load();
                    Assert.That((saved.SeasonSixEnabled, saved.SeasonNineEnabled, saved.ArenaEnabled, saved.ClassicEnabled), Is.EqualTo((true, false, false, false)));
                    Assert.That(saved.WebPort, Is.EqualTo(8124));
                },
                TimeSpan.FromSeconds(5));

            // The page's switches went back too. A second save of the page which is still open keeps the other change.
            listener.Stop();
            cut.WaitForState(() => !cut.Find("#season-nine-enabled").HasAttribute("checked"), TimeSpan.FromSeconds(10));
            await cut.ChangeWhenSteadyAsync("#classic-enabled", true).ConfigureAwait(false);
            await cut.ClickWhenSteadyAsync("#save-seasons-btn").ConfigureAwait(false);
            cut.WaitForAssertion(
                () =>
                {
                    var saved = service.Load();
                    Assert.That((saved.SeasonNineEnabled, saved.ClassicEnabled, saved.WebPort), Is.EqualTo((false, true, 8124)));
                },
                TimeSpan.FromSeconds(5));
        }
        finally
        {
            listener.Stop();
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            try { await serveTask.ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>Starting banner names Classic 0.97d rather than hardcoding Season 9 when restarting Classic.</summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="expectedRealmLabel">Expected localized realm label.</param>
    /// <returns>The test task.</returns>
    [TestCase("en", "Classic 0.97d")]
    [TestCase("vi", "Classic 0.97d")]
    public async Task SeasonStartingBannerShowsRestartedRealmNameInEnAndViAsync(string cultureName, string expectedRealmLabel)
    {
        var previous = CultureInfo.CurrentUICulture;
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        using var listener = new System.Net.HttpListener();
        var portListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        portListener.Start();
        var port = ((System.Net.IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var serveTask = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);
                    var json = """{"realmStatuses":[{"season":"s6","state":"ready","firstStartNote":false},{"season":"classic","state":"starting","elapsedSeconds":4,"firstStartNote":true,"closedPortsEn":"Port 44706 is closed","closedPortsVi":"Cổng 44706 đang đóng"}]}""";
                    var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    context.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        });

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString(CultureInfo.InvariantCulture));
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService());
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            cut.WaitForState(() => cut.FindAll("#seasons-starting-banner").Count > 0, TimeSpan.FromSeconds(5));
            var banner = cut.Find("#seasons-starting-banner");
            Assert.That(banner.TextContent, Does.Contain(expectedRealmLabel));
            Assert.That(banner.TextContent, Does.Not.Contain("Season 9"));
            Assert.That(cut.Find("#season-classic-closed-ports").TextContent, Is.EqualTo(cultureName == "vi" ? "Cổng 44706 đang đóng" : "Port 44706 is closed"));
            Assert.That(cut.FindAll("#season-s6-closed-ports"), Is.Empty);
        }
        finally
        {
            listener.Stop();
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            CultureInfo.CurrentUICulture = previous;
            try { await serveTask.ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>The page says before saving which running seasons restart, only for a change which does that.</summary>
    /// <param name="cultureName">Target UI culture.</param>
    /// <param name="limit">The database's limit as the launcher sends it.</param>
    /// <param name="arenaPlayers">The players online in the Arena; -1 when it doesn't answer.</param>
    /// <param name="expected">The warning, or <c>null</c> for none.</param>
    /// <returns>The test task.</returns>
    [TestCase("en", "null", -1, "Saving this also restarts: Season 6.3, Season 9, Arena. Players there are saved and disconnected until their season runs again.")]
    [TestCase("vi", "null", -1, "Lưu thay đổi này cũng khởi động lại: Season 6.3, Season 9, Đấu trường (Arena). Người chơi ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.")]
    [TestCase("en", "300", 2, "Saving this also restarts: Season 9, Arena. 7 player(s) online there are saved and disconnected until their season runs again.")]
    [TestCase("vi", "300", 2, "Lưu thay đổi này cũng khởi động lại: Season 9, Đấu trường (Arena). 7 người chơi đang online ở đó được lưu và ngắt kết nối cho đến khi season của họ chạy lại.")]
    [TestCase("en", "350", 2, null)]
    public async Task SaysWhichSeasonsRestartBeforeSavingAsync(string cultureName, string limit, int arenaPlayers, string? expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var prevData = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE");
        using var listener = new System.Net.HttpListener();
        var portListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        portListener.Start();
        var port = ((System.Net.IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var serveTask = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var context = await listener.GetContextAsync().ConfigureAwait(false);

                    // Like the launcher: it asks the seasons for their players only on request.
                    var asked = context.Request.Url!.Query.Contains("players=1", StringComparison.Ordinal);
                    var nine = asked ? "\"onlineCount\":5,\"onlineKnown\":true" : "\"onlineCount\":0,\"onlineKnown\":false";
                    var arena = asked && arenaPlayers >= 0 ? $"\"onlineCount\":{arenaPlayers},\"onlineKnown\":true" : "\"onlineCount\":0,\"onlineKnown\":false";
                    var json = $$"""{"hubLinked":true,"databaseMaxConnections":{{limit}},"realmStatuses":[{"season":"s6","state":"ready","startedForPrograms":3},{"season":"s9","state":"ready","startedForPrograms":3,{{nine}}},{"season":"arena","state":"ready","startedForPrograms":3,"closedPortsEn":"Port 44606 is closed",{{arena}}},{"season":"classic","state":"off","startedForPrograms":0}]}""";
                    var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    context.Response.Close();
                }
                catch
                {
                    break;
                }
            }
        });

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString(CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", "1");
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService(new HostSettings { DatabasePassword = "pw", SeasonSixEnabled = true, SeasonNineEnabled = true, ArenaEnabled = true }) { IsHubLinked = true });
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<ISeasonAdmissionService>(new FakeLinkedAdmissionService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();

            // The launcher's answer has arrived once the closed port is shown.
            cut.WaitForState(() => cut.FindAll("#season-arena-closed-ports").Count > 0, TimeSpan.FromSeconds(5));
            Assert.That(cut.FindAll("#seasons-restarts-others"), Is.Empty, "nothing changed");
            // The page may still be drawing the launcher's answer; a change is queued behind it, so it has to be awaited.
            await cut.ChangeWhenSteadyAsync("#classic-enabled", true).ConfigureAwait(false);
            Assert.That(cut.FindAll("#seasons-restarts-others").Select(e => e.TextContent.Trim()), Is.EqualTo(expected is null ? [] : new[] { expected }));
            await cut.ChangeWhenSteadyAsync("#classic-enabled", false).ConfigureAwait(false);
            Assert.That(cut.FindAll("#seasons-restarts-others"), Is.Empty, "taken back");
            await cut.ChangeWhenSteadyAsync("#arena-enabled", false).ConfigureAwait(false);
            Assert.That(cut.FindAll("#seasons-restarts-others"), Is.Empty, "three to two restarts none");
        }
        finally
        {
            listener.Stop();
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", prevData);
            CultureInfo.CurrentUICulture = previous;
            try { await serveTask.ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>
    /// Verifies that an unlinked downgrade preserves multi-season config intact on load,
    /// allows turning off extra seasons down to 1, and rejects saving multi-season while unlinked.
    /// </summary>
    /// <param name="cultureName">Target UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void UnlinkedDowngradePreservesConfigAllowingTurnOffAndRejectingMultiSeasonSave(string cultureName)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
            using var ctx = new BunitContext();
            var initial = new HostSettings
            {
                DatabasePassword = "pw",
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
            };
            var fakeService = new FakeHostSettingsService(initial) { IsHubLinked = false };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(initial.SeasonSixEnabled && initial.SeasonNineEnabled && initial.ArenaEnabled, Is.True);
                Assert.That(cut.Find("#season-six-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Null);
                Assert.That(cut.Find("#seasons-errors").TextContent, Does.Contain("HNMO Hub"));
            });

            cut.ChangeWhenSteadyAsync("#arena-enabled", false).GetAwaiter().GetResult();
            cut.ChangeWhenSteadyAsync("#season-nine-enabled", false).GetAwaiter().GetResult();
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Not.Null);
                Assert.That(fakeService.SavedSettings!.SeasonSixEnabled, Is.True);
                Assert.That(fakeService.SavedSettings!.SeasonNineEnabled, Is.False);
                Assert.That(fakeService.SavedSettings!.ArenaEnabled, Is.False);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// After HNMO gave up moving the Season 6.3 data, the page says why; "Try again" asks first and then lets the launcher
    /// restart HNMO. While the data is moved it shows how much is done.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task TheDataMoveIsShownAndCanBeTriedAgainAsync()
    {
        var previous = CultureInfo.CurrentUICulture;
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var prevToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        var state = "failed";
        var asked = 0;
        Microsoft.AspNetCore.Builder.WebApplication? app = null;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls(
                new UriBuilder(Uri.UriSchemeHttp, System.Net.IPAddress.Loopback.ToString(), 0).Uri.ToString().TrimEnd('/'));
            app = builder.Build();
            app.MapGet("/api/control/status", () => Results.Ok(new
            {
                hubLinked = true,
                worldDataMove = new { state, percent = 42, allGamesClosed = true, canTryAgain = state == "failed", textEn = "Why it is so.", textVi = "Lý do như sau." },
                realmStatuses = Array.Empty<object>(),
            }));
            app.MapPost("/api/control/world-data-move/try-again", (HttpContext context) =>
            {
                asked += context.Request.Headers["X-HNMO-Host-Token"] == "move-test-token" ? 1 : 100;
                state = "moving";
                return Results.Accepted(value: new { ok = true, state = "accepted", operationId = "1" });
            });
            await app.StartAsync();
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, new Uri(app.Urls.Single()).Port.ToString(CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "move-test-token");

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IHostSettingsService>(new FakeHostSettingsService { IsHubLinked = true });
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            cut.WaitForState(() => cut.FindAll("#seasons-data-move").Count == 1);
            Assert.That(cut.Find("#seasons-data-move").TextContent, Does.Contain("Lý do như sau.").And.Not.Contain("42%"));
            cut.Find("#seasons-data-move-again").Click();
            Assert.That(asked, Is.Zero, "asks before the restart");
            await cut.InvokeAsync(() => cut.Find("#seasons-data-move-confirm").Click());
            cut.WaitForState(() => cut.FindAll("#seasons-status").Count == 1);
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(cut.Find("#seasons-status").TextContent, Does.Contain("đang khởi động lại"));

            var running = ctx.Render<SeasonsPage>();
            running.WaitForState(() => running.FindAll("#seasons-data-move .progress-bar").Count == 1);
            Assert.That(running.Find("#seasons-data-move .progress-bar").TextContent, Is.EqualTo("42%"));
            Assert.That(running.FindAll("#seasons-data-move-again"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, prevToken);
            if (app is not null)
            {
                await app.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Verifies that a failing <c>/api/control/seasons/sync</c> (409) shows the error and suppresses
    /// the misleading Saved banner, while translating <c>hub-link-required</c> down reasons cleanly.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FailedLauncherSyncDoesNotShowSavedMessageAndTranslatesDownReasonAsync()
    {
        var previous = CultureInfo.CurrentUICulture;
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var prevToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Microsoft.AspNetCore.Builder.WebApplication? app = null;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls(
                new UriBuilder(Uri.UriSchemeHttp, System.Net.IPAddress.Loopback.ToString(), 0).Uri.ToString().TrimEnd('/'));
            app = builder.Build();
            app.MapGet("/api/control/status", () => Results.Ok(new
            {
                hubLinked = true,
                maxConcurrentSeasons = 4,
                realmStatuses = new object[]
                {
                    new { season = "s6", state = "ready", downReason = (string?)null },
                    new { season = "s9", state = "stopped", downReason = SeasonAdmissionRules.HubLinkRequiredDownReason },
                    new { season = "arena", state = "stopped", downReason = "arena-requires-running-realms" },
                    new { season = "classic", state = "stopped", downReason = "missing-data" },
                },
            }));
            app.MapPost("/api/control/seasons/sync", () => Results.Json(
                new
                {
                    ok = false,
                    messageEn = SeasonAdmissionRules.HubLinkRequiredMessageEn,
                    messageVi = SeasonAdmissionRules.HubLinkRequiredMessageVi,
                    messageKey = SeasonAdmissionRules.HubLinkRequiredErrorKey,
                },
                statusCode: StatusCodes.Status409Conflict));
            await app.StartAsync();

            var baseUri = new Uri(app.Urls.Single());
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, baseUri.Port.ToString(CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "sync-test-token");

            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService { IsHubLinked = true };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            cut.WaitForAssertion(() =>
            {
                Assert.That(cut.Find("#season-s9-down-reason").TextContent, Does.Contain("HNMO Hub").And.Not.Contain("hub-link-required"));
                Assert.That(cut.Find("#season-arena-down-reason").TextContent, Does.Contain("one other season").And.Not.Contain("arena-requires-running-realms"));
                Assert.That(cut.Find("#season-classic-down-reason").TextContent, Does.Contain("Data/packs/s9").And.Not.Contain("missing-data"));
            });

            // Simulate link cleared server-side just before sync runs.
            await cut.ChangeWhenSteadyAsync("#classic-enabled", true).ConfigureAwait(false);
            await cut.ClickWhenSteadyAsync("#save-seasons-btn").ConfigureAwait(false);

            cut.WaitForAssertion(() =>
            {
                Assert.That(cut.Find("#seasons-errors").TextContent, Does.Contain("HNMO Hub"));
                Assert.That(cut.FindAll("#seasons-status"), Is.Empty);
                Assert.That(cut.FindAll("#seasons-restart-banner"), Is.Empty);
                Assert.That(fakeService.SavedSettings?.ClassicEnabled, Is.False);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, prevToken);
            if (app is not null)
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }

            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Verifies Minor 7: a sealed grandfathered unlinked host (<c>s6+s9</c>) can re-enable a temporarily disabled
    /// grandfathered season (<c>s9</c>), while non-grandfathered switches (<c>arena</c>, <c>classic</c>) remain disabled.
    /// </summary>
    [Test]
    public void GrandfatheredHostCanReEnableSealedSeasonsWhileNonSealedRemainDisabled()
    {
        var previous = CultureInfo.CurrentUICulture;
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hnmo-web-gf-" + System.Guid.NewGuid().ToString("N"));
        var sealDir = System.IO.Path.Combine(tempDir, "seal");
        System.IO.Directory.CreateDirectory(tempDir);
        var prevSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevMachine = GrandfatherSealStore.MachineEntropyOverrideForTests;
        var prevProbe = GrandfatherSealStore.Pre108RealmsProbeOverrideForTests;
        try
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
            GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-WEB-SEASONS-MACHINE";
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => ["s6", "s9"];
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var settingsPath = System.IO.Path.Combine(tempDir, HostSettingsStore.FileName);
            System.IO.File.WriteAllText(settingsPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var sealedInitial = HostSettingsStore.TryLoad(settingsPath)!;
            sealedInitial.SeasonNineEnabled = false;
            sealedInitial.DatabasePassword = "pw";

            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService(sealedInitial)
            {
                IsHubLinked = false,
            };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.ChangeWhenSteadyAsync("#season-nine-enabled", true).GetAwaiter().GetResult();
            cut.ClickWhenSteadyAsync("#save-seasons-btn").GetAwaiter().GetResult();

            Assert.Multiple(() =>
            {
                Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
                Assert.That(fakeService.SavedSettings?.SeasonNineEnabled, Is.True);
                Assert.That(cut.FindAll("#seasons-status"), Has.Count.EqualTo(1));
            });
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevSealDir;
            GrandfatherSealStore.MachineEntropyOverrideForTests = prevMachine;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = prevProbe;
            CultureInfo.CurrentUICulture = previous;
            try { System.IO.Directory.Delete(tempDir, true); } catch (System.IO.IOException) { }
        }
    }

    /// <summary>HVR visibility: hidden season shows "Đang ẩn với người chơi" / "Hidden from players" and "Hiện lại" / "Show again" on SeasonsPage.</summary>
    [Test]
    public void HiddenSeason_ShowsNoticeAndShowAgainButton_AndUnhidesSeason()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var initial = new HostSettings
            {
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
            };
            initial.SetSeasonVisible("s9", false);

            using var ctx = new BunitContext();
            var fakeService = new FakeHostSettingsService(initial) { IsHubLinked = true };
            ctx.Services.AddSingleton<IHostSettingsService>(fakeService);
            ctx.Services.AddSingleton<IServerRestartService>(new FakeRestartService());
            ctx.Services.AddSingleton<ISeasonAdmissionService>(new FakeLinkedAdmissionService());
            ctx.Services.AddSingleton<IHttpContextAccessor>(HostRequest(forwarded: false));
            ctx.Services.AddSingleton<NavigationHistory>();

            var cut = ctx.Render<SeasonsPage>();
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-s9-hidden").TextContent, Does.Contain("Đang ẩn với người chơi"));
                Assert.That(cut.Find("#season-show-s9").TextContent.Trim(), Is.EqualTo("Hiện lại"));
                Assert.That(cut.FindAll("#season-s6-hidden"), Is.Empty);
            });

            cut.ClickWhenSteadyAsync("#season-show-s9").GetAwaiter().GetResult();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings?.IsSeasonVisible("s9"), Is.True);
                Assert.That(cut.FindAll("#season-s9-hidden"), Is.Empty);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
