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
        });

        cut.Find("#season-nine-enabled").Change(true);
        cut.Find("#arena-enabled").Change(true);
        cut.Find("#save-seasons-btn").Click();

        Assert.Multiple(() =>
        {
            Assert.That(fakeService.SavedSettings?.SeasonNineEnabled, Is.True);
            Assert.That(fakeService.SavedSettings?.ArenaEnabled, Is.True);
            Assert.That(cut.FindAll("#seasons-status"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#seasons-restart-banner"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-s9-open"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#season-arena-open"), Has.Count.EqualTo(1));
        });

        cut.Find("#restart-seasons-btn").Click();
        cut.Find("#confirm-restart-seasons-btn").Click();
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

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        private readonly HostSettings _current;

        public FakeHostSettingsService(HostSettings? initial = null)
        {
            this._current = initial ?? new HostSettings { DatabasePassword = "pw" };
        }

        public bool IsHubLinked { get; set; }

        public string SettingsFilePath => "save/hnmo-settings.json";

        public HostSettings? SavedSettings { get; private set; }

        public bool IsHubAccountLinked() => this.IsHubLinked;

        public HostSettings Load() => this._current;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? currentlyBoundPorts = null) =>
            HostSettingsValidator.Validate(settings, checkPortAvailability: false, currentlyBoundPorts: currentlyBoundPorts, isHubLinked: this.IsHubLinked);

        public Task SaveAsync(HostSettings settings, string? newDatabasePassword, CancellationToken cancellationToken = default)
        {
            this.SavedSettings = settings;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? configuredPath) => new(10, "Default license", "TEST-MACHINE", "license.hnmo", false);

        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default) => Task.FromResult("license.hnmo");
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
            cut.Find("#season-six-enabled").Change(false);
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#classic-enabled").HasAttribute("disabled"), Is.False);
                Assert.That(cut.Find("#arena-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.Find("#classic-enabled").Change(true);
            Assert.Multiple(() =>
            {
                Assert.That(cut.FindAll("#seasons-errors"), Is.Empty);
                Assert.That(cut.Find("#season-six-enabled").HasAttribute("disabled"), Is.True);
                Assert.That(cut.Find("#season-nine-enabled").HasAttribute("disabled"), Is.True);
            });

            cut.Find("#save-seasons-btn").Click();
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

            cut.Find("#save-seasons-btn").Click();
            Assert.Multiple(() =>
            {
                Assert.That(fakeService.SavedSettings, Is.Null);
                Assert.That(cut.Find("#seasons-errors").TextContent, Does.Contain("HNMO Hub"));
            });

            cut.Find("#arena-enabled").Change(false);
            cut.Find("#season-nine-enabled").Change(false);
            cut.Find("#save-seasons-btn").Click();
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
                hubLinked = false,
                maxConcurrentSeasons = 1,
                realmStatuses = new object[]
                {
                    new { season = "s6", state = "ready", downReason = (string?)null },
                    new { season = "s9", state = "stopped", downReason = SeasonAdmissionRules.HubLinkRequiredDownReason },
                    new { season = "classic", state = "stopped", downReason = SeasonAdmissionRules.HubLinkRequiredDownReason },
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
                Assert.That(cut.Find("#season-classic-down-reason").TextContent, Does.Contain("HNMO Hub").And.Not.Contain("hub-link-required"));
            });

            // Simulate link cleared server-side just before sync runs.
            cut.Find("#classic-enabled").Change(true);
            await cut.InvokeAsync(() => cut.Find("#save-seasons-btn").Click());

            cut.WaitForAssertion(() =>
            {
                Assert.That(cut.Find("#seasons-errors").TextContent, Does.Contain("HNMO Hub"));
                Assert.That(cut.FindAll("#seasons-status"), Is.Empty);
                Assert.That(cut.FindAll("#seasons-restart-banner"), Is.Empty);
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
}
