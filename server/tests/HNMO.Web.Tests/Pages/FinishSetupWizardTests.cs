// <copyright file="FinishSetupWizardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Dashboard;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Dashboard;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Index = HNMO.Web.AdminPanel.Pages.Index;

/// <summary>
/// Targeted bUnit and service tests for the 5-step <see cref="FinishSetup"/> wizard
/// (<c>/finish-setup</c>), bilingual EN/VI localization, Hub-link &amp; 4-season rules,
/// adapter seams, auto-open + skip, and Dashboard <see cref="Index"/> checklist synchronization.
/// </summary>
[TestFixture]
public sealed class FinishSetupWizardTests : IDisposable
{
    private DirectoryInfo _tempDir = null!;
    private CultureInfo? _originalUiCulture;
    private CultureInfo? _originalCulture;

    /// <summary>Initializes an isolated temp folder and captures the test runner cultures.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Directory.CreateTempSubdirectory("hnmo-finish-setup-tests-");
        this._originalUiCulture = CultureInfo.CurrentUICulture;
        this._originalCulture = CultureInfo.CurrentCulture;
        SetCultures("en-US");
    }

    /// <summary>Restores the original cultures and removes the temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._originalUiCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._originalUiCulture;
        }

        if (this._originalCulture is not null)
        {
            CultureInfo.CurrentCulture = this._originalCulture;
        }

        if (this._tempDir.Exists)
        {
            this._tempDir.Delete(recursive: true);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (this._tempDir.Exists)
        {
            this._tempDir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies EN and VI localization across all 5 steps, presence of <c>PageHelp</c>,
    /// explicit <c>title</c> attributes on every button, zero Payments/VietQR/VIP fields,
    /// and zero forbidden licence words.
    /// </summary>
    [Test]
    public void BilingualLocalizationPageHelpAndButtonTitleGuardsPassOnAllFiveSteps()
    {
        var host = this.CreateHarness(hubLinked: true);

        foreach (var (cultureName, expectedHeadingFragment) in new[]
        {
            ("en-US", "Finish setup"),
            ("vi-VN", "Hoàn tất thiết lập"),
        })
        {
            SetCultures(cultureName);
            using var context = this.CreateWizardContext(host);
            context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?full=1");
            var cut = context.Render<FinishSetup>();

            Assert.That(cut.Find("h1").TextContent, Does.Contain(expectedHeadingFragment));
            Assert.That(cut.FindAll("#wizard-stepper button"), Has.Count.EqualTo(5));
            Assert.That(cut.Markup, Does.Contain("role=\"note\"").Or.Contain("page-help").Or.Contain("PageHelp").Or.Contain("data-bs-toggle"));

            for (var step = 1; step <= 5; step++)
            {
                cut.Find($"#wizard-step-tab-{step}").Click();
                cut.WaitForElement($"#wizard-step-{step}");

                if (step == 3 && cut.FindAll("#wizard-smtp-enabled").Count > 0)
                {
                    Assert.That(cut.FindAll("#wizard-email-body"), Is.Empty);
                }

                if (step == 4 && cut.FindAll("#wizard-player-google-enable-btn").Count > 0)
                {
                    Assert.That(cut.Find("#wizard-step-4-title").TextContent, Does.Contain(cultureName == "vi-VN" ? "Google" : "Google"));
                    cut.Find("#wizard-player-google-enable-btn").Click();
                    cut.WaitForElement("#wizard-player-google-config");
                }

                var buttons = cut.FindAll("button");
                Assert.That(buttons.Count, Is.GreaterThan(0));
                foreach (var btn in buttons)
                {
                    var title = btn.GetAttribute("title");
                    Assert.That(string.IsNullOrWhiteSpace(title), Is.False, $"Step {step} button '{btn.Id}' in {cultureName} must define a title.");
                }

                Assert.That(cut.Markup, Does.Not.Contain("licence").IgnoreCase);
                Assert.That(cut.Markup, Does.Not.Contain("license").IgnoreCase);
                Assert.That(cut.Markup, Does.Not.Contain("giấy phép").IgnoreCase);
                Assert.That(cut.Markup, Does.Not.Contain("VietQR").IgnoreCase);
                Assert.That(cut.Markup, Does.Not.Contain("bank-topups").IgnoreCase);
                Assert.That(cut.Markup, Does.Not.Contain("wizard-vip").IgnoreCase);
            }
        }
    }

    /// <summary>
    /// Verifies nav catalog placement, nav hints length (&lt;= 30 chars), Shared scope,
    /// administrator policy, and that first-run <c>/setup</c> stays separate from <c>/finish-setup</c>.
    /// </summary>
    [Test]
    public void NavCatalogHintsScopeAndAuthorizePolicyMatchRequirements()
    {
        var dashboardGroup = AdminNavCatalog.Groups.First(g => g.Id == "start-here");
        var wizardNav = dashboardGroup.Entries.FirstOrDefault(i => i.Route == "finish-setup");
        Assert.That(wizardNav, Is.Not.Null);
        Assert.That(wizardNav!.Scope, Is.EqualTo(AdminNavScope.Shared));
        Assert.That(wizardNav.DescriptionEn, Does.Contain("5-step"));
        Assert.That(wizardNav.DescriptionVi, Does.Contain("5 bước"));

        Assert.That(AdminNavHints.All.TryGetValue("finish-setup", out var hint), Is.True);
        Assert.That(hint.En.Length, Is.InRange(1, 30));
        Assert.That(hint.Vi.Length, Is.InRange(1, 30));

        var authAttrs = typeof(FinishSetup).GetCustomAttributes<AuthorizeAttribute>(inherit: true);
        Assert.That(authAttrs.Any(a => a.Policy == AdminPolicies.Administrator), Is.True);

        var wizardRoute = typeof(FinishSetup).GetCustomAttribute<RouteAttribute>();
        var firstRunRoute = typeof(Setup).GetCustomAttribute<RouteAttribute>();
        Assert.That(wizardRoute?.Template, Is.EqualTo("/finish-setup"));
        Assert.That(firstRunRoute?.Template, Is.EqualTo("/setup"));
    }

    /// <summary>
    /// Renders all 5 wizard steps in both Hub-linked and unlinked states and verifies that
    /// <c>#wizard-final-launchpad</c> appears 0 times on Steps 1-4, exactly once on Step 5,
    /// no <c>id</c> appears twice on any rendered step, and the Share Online button targets <c>domain-https</c>.
    /// </summary>
    [Test]
    public void WizardFinalLaunchpadRendersOnceOnlyOnStep5WithUniqueIdsAndDomainHttpsRoute()
    {
        foreach (var hubLinked in new[] { false, true })
        {
            var host = this.CreateHarness(hubLinked: hubLinked);
            using var context = this.CreateWizardContext(host);
            context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?full=1");
            var cut = context.Render<FinishSetup>();

            for (var step = 1; step <= 5; step++)
            {
                cut.Find($"#wizard-step-tab-{step}").Click();
                cut.WaitForElement($"#wizard-step-{step}");

                var launchpadCount = cut.FindAll("#wizard-final-launchpad").Count;
                Assert.That(
                    launchpadCount,
                    Is.EqualTo(step == 5 ? 1 : 0),
                    $"Step {step} (hubLinked={hubLinked}) must render #wizard-final-launchpad {(step == 5 ? 1 : 0)} time(s).");

                var duplicateIds = cut.FindAll("[id]")
                    .Select(el => el.GetAttribute("id"))
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .GroupBy(id => id!, StringComparer.Ordinal)
                    .Where(g => g.Count() > 1)
                    .Select(g => $"{g.Key} ({g.Count()})")
                    .ToList();

                Assert.That(
                    duplicateIds,
                    Is.Empty,
                    $"Step {step} (hubLinked={hubLinked}) has duplicate DOM id(s): {string.Join(", ", duplicateIds)}.");

                if (step == 5)
                {
                    Assert.That(cut.Find("#wizard-launchpad-play-web").GetAttribute("href"), Is.EqualTo("http://localhost:8080/"), "the button opens the game on the web port, not the admin panel it sits in");
                    Assert.That(cut.Find("#wizard-launchpad-tunnel-btn").GetAttribute("href"), Is.EqualTo("domain-https"));
                    Assert.That(cut.Find("#wizard-launchpad-desktop-client").GetAttribute("href"), Is.EqualTo("download"));
                }
            }
        }
    }

    /// <summary>
    /// Verifies Step 1 Free unlinked hosts are capped at 1 active season, linking via the PKCE Hub seam
    /// unlocks all 4 seasons including Classic 0.97d, unlinking clears the badge, and remote callers are blocked.
    /// </summary>
    [Test]
    public void Step1EnforcesFreeSeasonLimitLinksHubUnlocksAllFourSeasonsAndSupportsUnlink()
    {
        var hubAdapter = new FakeHubLinkAdapter();
        var host = this.CreateHarness(hubAdapter: hubAdapter);
        using var context = this.CreateWizardContext(host);
        var cut = context.Render<FinishSetup>();

        cut.WaitForElement("#wizard-step-1");
        Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Not linked"));
        Assert.That(cut.FindAll("#wizard-hub-tier-info"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#wizard-hub-tier-linked"), Is.Empty);
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("1 / 1"));

        // Selecting Classic 0.97d alongside Season 6.3 before Hub linking triggers limit explanation.
        cut.Find("#wizard-season-classic").Change(true);
        cut.Find("#wizard-save-step-1").Click();
        cut.WaitForElement("#wizard-errors");
        Assert.That(cut.Find("#wizard-errors").TextContent, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredMessageEn));
        Assert.That(host.WizardService.LoadChecklist().Seasons, Is.False);

        // Start PKCE Hub link, verify sign-in link appears, poll completes link & unlocks all 4 seasons.
        cut.Find("#wizard-hub-link-start").Click();
        cut.WaitForElement("#wizard-hub-open-url");
        Assert.That(cut.Find("#wizard-hub-open-url").GetAttribute("href"), Does.Contain("hub.example.invalid"));

        hubAdapter.CompleteOnNextPoll = true;
        cut.Find("#wizard-hub-link-poll").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Linked")));
        Assert.That(cut.FindAll("#wizard-hub-tier-info"), Is.Empty, "a linked host is not told to link");
        Assert.That(cut.Find("#wizard-hub-tier-linked").TextContent, Does.Contain("Season 6.3, Season 9, Arena, and Classic 0.97d"));

        Assert.That(cut.Find("#wizard-hub-email").TextContent, Is.EqualTo("h***@example.invalid"));
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("2 / 4"));

        // Enable Season 9 and Arena alongside Season 6.3 and Classic 0.97d -> all 4 save cleanly and advance to Step 2.
        cut.Find("#wizard-season-s9").Change(true);
        cut.Find("#wizard-season-arena").Change(true);
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("4 / 4"));

        cut.Find("#wizard-next-1").Click();
        cut.WaitForElement("#wizard-step-2");

        Assert.That(host.HostSettingsService.SavedSettings, Is.Not.Null);
        Assert.That(host.HostSettingsService.SavedSettings!.SeasonNineEnabled, Is.True);
        Assert.That(host.HostSettingsService.SavedSettings.ArenaEnabled, Is.True);
        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.Seasons, Is.True);
        Assert.That(checklist.ClassicSelected, Is.True);
        Assert.That(checklist.CurrentStep, Is.EqualTo(2));

        // Return to Step 1 and unlink Hub account.
        cut.Find("#wizard-step-tab-1").Click();
        cut.WaitForElement("#wizard-hub-unlink");
        cut.Find("#wizard-hub-unlink").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Not linked")));
        Assert.That(cut.FindAll("#wizard-hub-tier-info"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#wizard-hub-tier-linked"), Is.Empty);

        // Remote caller sees host-computer restriction, cannot mutate active seasons, and remote Save refreshes Hub status.
        var remoteHost = this.CreateHarness(isHostComputer: false, hubAdapter: hubAdapter);
        using var remoteContext = this.CreateWizardContext(remoteHost);
        var remoteCut = remoteContext.Render<FinishSetup>();
        Assert.That(remoteCut.FindAll("#wizard-hub-link-start"), Is.Empty);
        Assert.That(remoteCut.Find("#wizard-hub-host-only").TextContent, Does.Contain("host computer"));
        var statusCallsBeforeRemoteSave = hubAdapter.GetStatusCalls;
        remoteCut.Find("#wizard-save-step-1").Click();
        remoteCut.WaitForAssertion(() =>
        {
            Assert.That(hubAdapter.GetStatusCalls, Is.GreaterThan(statusCallsBeforeRemoteSave));
            Assert.That(remoteCut.Find("#wizard-status").TextContent, Is.EqualTo("Hub link status refreshed."));
        });
    }

    /// <summary>
    /// Verifies non-HTTP(S) Hub sign-in URLs (such as <c>javascript:</c>) are rejected before rendering
    /// <c>#wizard-hub-open-url</c> and <see cref="HostHubLinkService"/> never forwards raw exception text to callers.
    /// </summary>
    [Test]
    [NonParallelizable]
    public async Task Step1RejectsUnsafeHubStartUrlAndHubServiceHidesRawExceptionMessageAsync()
    {
        var unsafeAdapter = new FakeHubLinkAdapter
        {
            NextStartUrl = "javascript:alert(1)",
        };
        var host = this.CreateHarness(hubAdapter: unsafeAdapter);
        using (var context = this.CreateWizardContext(host))
        {
            var cut = context.Render<FinishSetup>();
            cut.Find("#wizard-hub-link-start").Click();
            cut.WaitForElement("#wizard-hub-message");
            Assert.That(cut.FindAll("#wizard-hub-open-url"), Is.Empty);
            Assert.That(cut.Find("#wizard-hub-message").TextContent, Does.Contain("Could not start Hub account linking."));
        }

        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var prevToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "1");
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "test-token");
            var service = new HostHubLinkService();
            var start = await service.StartLinkAsync().ConfigureAwait(false);
            Assert.That(start.Ok, Is.False);
            Assert.That(start.Error, Is.EqualTo("Could not reach HNMO Hub sign-in service. Please try again."));

            var poll = await service.PollLinkAsync("sess-1").ConfigureAwait(false);
            Assert.That(poll.Status, Is.EqualTo("error"));
            Assert.That(poll.Error, Is.EqualTo("Could not check HNMO Hub sign-in status. Please try again."));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", prevToken);
        }
    }

    /// <summary>
    /// Verifies the setup wizard and <see cref="SetupWizardHubLinkAdapter"/> stop polling and display a plain
    /// EN/VI sentence when Bridge returns <c>403 refused</c>.
    /// </summary>
    [TestCase("en", "refused")]
    [TestCase("vi", "bị từ chối")]
    [NonParallelizable]
    public async Task Step1StopsPollingAndShowsPlainSentenceOnHubRefusedAsync(string culture, string expectedSnippet)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            var pollCalls = 0;
            var hubMock = new Mock<IHostHubLinkService>();
            hubMock.Setup(h => h.GetOfflineStatus()).Returns(new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
            hubMock.Setup(h => h.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
            hubMock.Setup(h => h.StartLinkAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new HostHubLinkStartResult(true, "sess-refused", $"{Uri.UriSchemeHttps}://hub.example.invalid/auth", 1, null));
            hubMock.Setup(h => h.PollLinkAsync("sess-refused", It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    pollCalls++;
                    return new HostHubLinkPollResult("refused", 1, null, "Hub link request was refused.");
                });

            var host = this.CreateHarness(hubAdapter: new SetupWizardHubLinkAdapter(hubMock.Object));
            using var context = this.CreateWizardContext(host);
            var cut = context.Render<FinishSetup>();

            cut.Find("#wizard-hub-link-start").Click();
            cut.WaitForAssertion(() =>
            {
                Assert.That(cut.Find("#wizard-hub-message").TextContent, Does.Contain(expectedSnippet));
            });

            await Task.Delay(200).ConfigureAwait(false);
            Assert.That(pollCalls, Is.EqualTo(1), "Polling must stop immediately once refused");
            Assert.That(cut.FindAll("#wizard-hub-open-url"), Is.Empty);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Each step shows its number once, beside its name.</summary>
    /// <param name="culture">The language of the panel.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void StepsShowTheirNumberOnce(string culture)
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            using var context = this.CreateWizardContext(this.CreateHarness());
            context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?full=1");
            var cut = context.Render<FinishSetup>();
            for (var step = 1; step <= 5; step++)
            {
                var tab = cut.Find($"#wizard-step-tab-{step}");
                Assert.That(tab.TextContent.Count(char.IsDigit), Is.EqualTo(1), tab.TextContent);
                Assert.That(tab.GetAttribute("title"), Does.StartWith($"{step}. "));
            }

            Assert.That(HNMO.Web.AdminPanel.Properties.Resources.SharedSettingsButtonHint, Does.StartWith(culture == "vi" ? "Tất cả season:" : "All seasons:"), "there are four seasons, not two");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Verifies paid plans never bypass Hub linking for multi-season admission and that the wizard's
    /// Arena dependency rule matches <see cref="SeasonAdmissionService"/> (any one other season on:
    /// <c>Season 6.3</c>, <c>Season 9</c>, or <c>Classic</c>), showing the inline warning only while Arena is checked alone.
    /// </summary>
    [Test]
    public void Step1PaidPlanNeverBypassesHubLinkAndMatchesArenaDependencyRule()
    {
        Assert.That(typeof(SetupWizardSeasonsDraft).GetProperty("HasPaidPlan"), Is.Null);

        // Even with a valid paid license, unlinked hosts remain limited to 1 season and still see the warning.
        var unlinkedPaidHost = this.CreateHarness(paidLicense: true);
        using (var context = this.CreateWizardContext(unlinkedPaidHost))
        {
            var cut = context.Render<FinishSetup>();

            Assert.That(cut.Find("#wizard-seasons-limit-warning").TextContent, Does.Contain("Sign in with Google above (free)").And.Not.Contain("paid"), "a new host has no plan yet, so the limit is explained without one");
            Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("1 / 1"));

            cut.Find("#wizard-season-classic").Change(true);
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-errors");
            Assert.That(unlinkedPaidHost.WizardService.LoadChecklist().Seasons, Is.False);
        }

        // Hub-linked host: warning only appears when Arena is checked without Classic or (S6.3 + S9).
        var linkedHost = this.CreateHarness(hubLinked: true);
        using (var context = this.CreateWizardContext(linkedHost))
        {
            var cut = context.Render<FinishSetup>();

            // All off (Arena off) -> warning stays hidden.
            cut.Find("#wizard-season-s6").Change(false);
            cut.Find("#wizard-season-s9").Change(false);
            cut.Find("#wizard-season-classic").Change(false);
            cut.Find("#wizard-season-arena").Change(false);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);

            // Arena alone -> inline warning shown and save refused.
            cut.Find("#wizard-season-arena").Change(true);
            Assert.That(cut.Find("#wizard-arena-requires-both").TextContent, Does.Contain("one other season").And.Contain("Season 6.3").And.Contain("Season 9").And.Contain("Classic 0.97d"));
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-errors");
            Assert.That(cut.Find("#wizard-errors").TextContent, Does.Contain("one other season").And.Contain("Season 6.3").And.Contain("Season 9").And.Contain("Classic"));
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.False);

            // Arena + Season 6.3 only -> allowed (matches SeasonAdmissionService).
            cut.Find("#wizard-season-s6").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.SeasonSixEnabled, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.ArenaEnabled, Is.True);

            // Arena + Season 9 only -> allowed (matches SeasonAdmissionService).
            cut.Find("#wizard-season-s6").Change(false);
            cut.Find("#wizard-season-s9").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.SeasonNineEnabled, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.ArenaEnabled, Is.True);

            // Arena + Season 6.3 + Season 9 -> allowed.
            cut.Find("#wizard-season-s6").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.SeasonSixEnabled, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.SeasonNineEnabled, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.ArenaEnabled, Is.True);

            // Arena + Classic -> allowed.
            cut.Find("#wizard-season-s6").Change(false);
            cut.Find("#wizard-season-s9").Change(false);
            cut.Find("#wizard-season-classic").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-1").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.ClassicEnabled, Is.True);
            Assert.That(linkedHost.HostSettingsService.SavedSettings?.ArenaEnabled, Is.True);
        }
    }

    /// <summary>
    /// Verifies Step 1 delegates load and save to <see cref="ISetupWizardSeasonsAdapter"/>
    /// when Classic 0.97d host support enables independent Season 6.3 toggling.
    /// </summary>
    [Test]
    public void Step1SeasonsAdapterSeamSupportsStandaloneClassicSelection()
    {
        var seasonsAdapter = new FakeSeasonsAdapter();
        var host = this.CreateHarness(seasonsAdapter: seasonsAdapter);
        using var context = this.CreateWizardContext(host);
        var cut = context.Render<FinishSetup>();

        var s6Input = cut.Find("#wizard-season-s6");
        Assert.That(s6Input.HasAttribute("disabled"), Is.False);

        s6Input.Change(false);
        cut.Find("#wizard-season-classic").Change(true);
        cut.Find("#wizard-save-step-1").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(seasonsAdapter.LastSavedDraft, Is.Not.Null);
        Assert.That(seasonsAdapter.LastSavedDraft!.SeasonSixEnabled, Is.False);
        Assert.That(seasonsAdapter.LastSavedDraft.ClassicEnabled, Is.True);
        Assert.That(host.WizardService.LoadChecklist().ClassicSelected, Is.True);
    }

    /// <summary>
    /// Verifies Step 1 <c>"Save &amp; Continue"</c> succeeds when an unbundled Linux package configures
    /// <c>"PostgresPath": "/usr/lib/postgresql/16/bin"</c>, and directs the host to <c>/host-settings</c>
    /// in EN and VI when an invalid hidden path blocks Step 1.
    /// </summary>
    [Test]
    public async Task Step1SaveAndContinueAllowsUnbundledSystemPostgresPathAndGuidesOnInvalidPathAsync()
    {
        var serverDir = Path.Combine(this._tempDir.FullName, "unbundled", "server");
        var webDir = Path.Combine(this._tempDir.FullName, "unbundled", "web");
        Directory.CreateDirectory(serverDir);
        Directory.CreateDirectory(webDir);
        await File.WriteAllTextAsync(
            Path.Combine(webDir, "appsettings.json"),
            """
            {
              "Launcher": {
                "PostgresPath": "/usr/lib/postgresql/16/bin"
              }
            }
            """).ConfigureAwait(false);

        var realSettings = new HostSettingsService(serverDir);
        Assert.That(realSettings.Load().PostgresPath, Is.EqualTo("/usr/lib/postgresql/16/bin"));

        var linkStatus = new HostHubLinkStatus(false, null, null, [], null, "unlinked");
        var admissionService = new SeasonAdmissionService(this._tempDir.FullName, linkStatusReader: () => linkStatus);
        var seasonsAdapter = new SetupWizardSeasonsAdapter(realSettings, admissionService);

        var host = this.CreateHarness(hubLinked: false, seasonsAdapter: seasonsAdapter);
        using var context = this.CreateWizardContext(host);
        var cut = context.Render<FinishSetup>();

        Assert.That(cut.FindAll("#wizard-seasons-link"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-step1-host-settings-link"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-website-plugin-link"), Is.Empty);
        cut.Find("#wizard-open-full-btn").Click();
        Assert.That(cut.Find("#wizard-step1-host-settings-link").GetAttribute("href"), Is.EqualTo("host-settings"));

        cut.Find("#wizard-next-1").Click();
        cut.WaitForElement("#wizard-step-2");

        Assert.That(cut.FindAll("#wizard-errors"), Is.Empty);
        Assert.That(host.WizardService.LoadChecklist().Seasons, Is.True);
        Assert.That(HostSettingsStore.TryLoad(realSettings.SettingsFilePath)?.PostgresPath, Is.EqualTo("/usr/lib/postgresql/16/bin"));

        // Negative control: an arbitrary unsafe PostgresPath (/usr/bin) still blocks Step 1 with EN/VI /host-settings guidance.
        var badSettings = realSettings.Load();
        badSettings.PostgresPath = "/usr/bin";
        await realSettings.SaveAsync(badSettings, null).ConfigureAwait(false);

        foreach (var (culture, expectedPathToken, expectedGuidance) in new[]
        {
            ("en-US", nameof(HostSettings.PostgresPath), "Server settings (/host-settings)"),
            ("vi-VN", "Thư mục PostgreSQL (PostgresPath)", "Cài đặt server (/host-settings)"),
        })
        {
            SetCultures(culture);
            using var blockedCtx = this.CreateWizardContext(host);
            blockedCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=1");
            var blockedCut = blockedCtx.Render<FinishSetup>();
            blockedCut.Find("#wizard-next-1").Click();
            blockedCut.WaitForElement("#wizard-errors");

            var errorsText = blockedCut.Find("#wizard-errors").TextContent;
            Assert.That(errorsText, Does.Contain(expectedPathToken));
            Assert.That(errorsText, Does.Contain(expectedGuidance));
            Assert.That(blockedCut.Find("#wizard-step-1"), Is.Not.Null);
        }
    }

    /// <summary>
    /// Verifies Step 2 brand validation, saving to <see cref="GameNamePlugIn"/>, linking to <c>host-profile</c>
    /// (not broken <c>game-name</c>), advancing to Step 3, and updating checklist <c>GameName</c>.
    /// </summary>
    [Test]
    public void Step2BrandValidatesSavesLinksToHostProfileAndSyncsChecklist()
    {
        var host = this.CreateHarness();
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var cut = context.Render<FinishSetup>();

        var brandLink = cut.Find("#wizard-brand-link");
        Assert.That(brandLink.GetAttribute("href"), Is.EqualTo("host-profile"));

        // Invalid '<' rejected and checklist stays false.
        cut.Find("#wizard-brand-name").Input("Bad<Name>");
        cut.Find("#wizard-save-step-2").Click();
        cut.WaitForElement("#wizard-errors");
        Assert.That(host.WizardService.LoadChecklist().GameName, Is.False);

        // Valid name and description save and advance to Step 3 (Safety & Done in 3-step first setup).
        cut.Find("#wizard-brand-name").Input("Phoenix MU");
        cut.Find("#wizard-brand-description").Input("Classic & modern community server.");
        cut.Find("#wizard-next-2").Click();
        cut.WaitForElement("#wizard-step-5");

        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.GameName, Is.True);
        Assert.That(checklist.CurrentStep, Is.EqualTo(5));

        var (exists, active, saved) = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(
            host.Persistence,
            typeof(GameNamePlugIn),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(exists, Is.True);
        Assert.That(active, Is.True);
        Assert.That(saved?.Name, Is.EqualTo("Phoenix MU"));
        Assert.That(saved?.ShortDescription, Is.EqualTo("Classic & modern community server."));
    }

    /// <summary>
    /// Verifies Step 2 delegates loading and saving when a unified <c>u4</c>
    /// <see cref="ISetupWizardBrandAdapter"/> is registered in DI.
    /// </summary>
    [Test]
    public void Step2BrandAdapterSeamDelegatesLoadAndSaveToUnifiedHostBrandAdapter()
    {
        var adapter = new FakeBrandAdapter();
        var host = this.CreateHarness(brandAdapter: adapter);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");

        var cut = context.Render<FinishSetup>();
        Assert.That(cut.Find("#wizard-brand-name").GetAttribute("value"), Is.EqualTo("Initial Adapter Brand"));

        cut.Find("#wizard-brand-name").Input("Unified Host Brand");
        cut.Find("#wizard-brand-description").Input("Shared logo and theme.");
        cut.Find("#wizard-save-step-2").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(adapter.SaveCalls, Is.EqualTo(1));
        Assert.That(adapter.SavedDraft?.Name, Is.EqualTo("Unified Host Brand"));
        Assert.That(host.WizardService.LoadChecklist().GameName, Is.True);
    }

    /// <summary>
    /// Verifies Finish Setup Step 2 gates <c>OwnBrand</c> when the host is unlinked (without Google),
    /// matching <c>/brand</c> in both English and Vietnamese, never falsely showing <c>"Brand settings saved."</c>,
    /// and unlocks cleanly once linked.
    /// </summary>
    [Test]
    [NonParallelizable]
    public async Task Step2GatesWhiteLabelBrandingWhenOwnBrandLockedWithoutGoogleAsync()
    {
        var cases = new[]
        {
            ("en-US", false, "Sign in with Google to use custom branding. Until linked, the server keeps the default HNMO name and look.", "Brand settings saved."),
            ("vi-VN", true, "Đăng nhập Google để dùng chức năng thương hiệu riêng. Khi chưa liên kết, server vẫn giữ tên và giao diện HNMO.", "Đã lưu cài đặt thương hiệu."),
        };

        try
        {
            foreach (var (culture, isVi, expectedNotice, savedToastText) in cases)
            {
                SetCultures(culture);
                HostFeatureSource.Use(now => new HostFeatureRules(isLinked: false, noticeEndsUtc: null, now));

                var adapter = new FakeBrandAdapter();
                var host = this.CreateHarness(hubLinked: false, brandAdapter: adapter);
                using var lockedContext = this.CreateWizardContext(host);
                lockedContext.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");

                var cut = lockedContext.Render<FinishSetup>();
                var lockAlert = cut.Find("#wizard-brand-feature-disabled");
                Assert.That(lockAlert.TextContent, Does.Contain(expectedNotice));
                Assert.That(cut.Find("#wizard-brand-host-profile-link").GetAttribute("href"), Is.EqualTo("host-profile"));
                Assert.That(cut.Find("#wizard-brand-google-step1").GetAttribute("title"), Is.Not.Null.And.Not.Empty);

                // White-label extras (description, /brand link) are hidden while locked,
                // but Server Name, Save, Save & Continue, Back & Skip remain available even without Google.
                Assert.That(cut.Find("#wizard-brand-name"), Is.Not.Null);
                Assert.That(cut.FindAll("#wizard-brand-description"), Is.Empty);
                Assert.That(cut.FindAll("#wizard-brand-page-link"), Is.Empty);
                Assert.That(cut.Find("#wizard-save-step-2"), Is.Not.Null);
                Assert.That(cut.Find("#wizard-next-2"), Is.Not.Null);
                Assert.That(cut.Find("#wizard-prev-2"), Is.Not.Null);
                Assert.That(cut.Find("#wizard-skip-step-2"), Is.Not.Null);

                // Saving own server name works without Google/Hub link.
                cut.Find("#wizard-brand-name").Input("Offline Realm");
                cut.Find("#wizard-save-step-2").Click();
                cut.WaitForElement("#wizard-status");
                Assert.That(cut.Find("#wizard-status").TextContent, Does.Contain(savedToastText));
                Assert.That(adapter.SaveCalls, Is.EqualTo(1));
                Assert.That(host.WizardService.LoadChecklist().GameName, Is.True);

                // Clicking Link Google on Step 1 switches cleanly to Step 1.
                cut.Find("#wizard-brand-google-step1").Click();
                cut.WaitForElement("#wizard-step-1");

                // Service and both brand adapters allow saving a custom server name even without Google.
                var wizardErrors = await host.WizardService.SaveStep1BrandAsync(
                    new SetupWizardBrandDraft { Name = "Offline MU" },
                    isVi).ConfigureAwait(false);
                Assert.That(wizardErrors, Is.Empty);

                var concreteBrandAdapter = new SetupWizardBrandAdapter(host.Persistence, host.Configurations);
                Assert.That(
                    await concreteBrandAdapter.SaveAsync(new SetupWizardBrandDraft { Name = "Offline MU" }, isVi).ConfigureAwait(false),
                    Is.Empty);

                var unifiedServices = new ServiceCollection()
                    .AddSingleton<IHostSettingsService>(host.HostSettingsService)
                    .AddSingleton<IPersistenceContextProvider>(host.Persistence)
                    .AddSingleton(new HostBrandState())
                    .BuildServiceProvider();
                var unifiedBrandAdapter = new BrandSetupWizardAdapter(unifiedServices);
                Assert.That(
                    await unifiedBrandAdapter.SaveAsync(new SetupWizardBrandDraft { Name = "Offline MU" }, isVi).ConfigureAwait(false),
                    Is.Empty);

                // Once Google/Hub is linked, full white-label description & /brand link also unlock.
                HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, now));
                using var unlockedContext = this.CreateWizardContext(host);
                unlockedContext.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
                var unlockedCut = unlockedContext.Render<FinishSetup>();

                Assert.That(unlockedCut.FindAll("#wizard-brand-feature-disabled"), Is.Empty);
                Assert.That(unlockedCut.Find("#wizard-brand-page-link").GetAttribute("href"), Is.EqualTo("brand"));
                unlockedCut.Find("#wizard-brand-name").Input("Unlocked MU");
                unlockedCut.Find("#wizard-brand-description").Input("Shared white-label brand.");
                unlockedCut.Find("#wizard-save-step-2").Click();
                unlockedCut.WaitForElement("#wizard-status");

                Assert.That(unlockedCut.Find("#wizard-status").TextContent, Does.Contain(savedToastText));
                Assert.That(host.WizardService.LoadChecklist().GameName, Is.True);
            }
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>
    /// Verifies Step 2 reports the same EN/VI lock messages as <c>/brand</c> when white-label branding
    /// is paused by the host, disabled for the linked host by Hub rules, or disabled for safety.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void Step2ShowsConsistentLockReasonsForHostPausedAndSafetyDisabledStates()
    {
        var host = this.CreateHarness();
        try
        {
            foreach (var (culture, pausedText, hostDisabledText, safetyText) in new[]
            {
                ("en-US", "Paused by you (Server settings).", "This function is off for your server. HNMO has switched it off. What you set here before is kept.", "Turned off by HNMO for safety."),
                ("vi-VN", "Bạn đã tạm dừng (Cài đặt server).", "Chức năng này đang tắt cho server của bạn. HNMO đã tắt chức năng này. Những gì bạn đã cài ở đây vẫn được giữ nguyên.", "Đã tạm tắt bởi HNMO vì lý do an toàn."),
            })
            {
                SetCultures(culture);

                var pausedGate = new HubFeatureGate(
                    _ => new EffectiveFeaturePolicyState(
                        HNMO.Security.Core.FeaturePolicyStatus.Valid,
                        true,
                        false,
                        [],
                        [],
                        [],
                        0,
                        null,
                        null,
                        string.Empty),
                    () => null,
                    () => [HostBrandResolver.WhiteLabelFeatureId],
                    subscribeToDeveloperHub: false);

                using var pausedCtx = this.CreateWizardContext(host);
                pausedCtx.Services.AddSingleton<IHubFeatureGate>(pausedGate);
                pausedCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
                var pausedCut = pausedCtx.Render<FinishSetup>();
                var pausedAlert = pausedCut.Find("#wizard-brand-feature-disabled");
                Assert.That(pausedAlert.TextContent, Does.Contain(pausedText));
                Assert.That(pausedAlert.QuerySelector("a[href='host-settings#settings-paused-features']"), Is.Not.Null);

                var safetyGate = new HubFeatureGate(
                    _ => new EffectiveFeaturePolicyState(
                        HNMO.Security.Core.FeaturePolicyStatus.Valid,
                        true,
                        false,
                        [HostBrandResolver.WhiteLabelFeatureId],
                        [],
                        [],
                        1,
                        DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow.AddDays(7),
                        string.Empty),
                    () => null,
                    () => [],
                    subscribeToDeveloperHub: false);

                using var safetyCtx = this.CreateWizardContext(host);
                safetyCtx.Services.AddSingleton<IHubFeatureGate>(safetyGate);
                safetyCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
                var safetyCut = safetyCtx.Render<FinishSetup>();
                var safetyAlert = safetyCut.Find("#wizard-brand-feature-disabled");
                Assert.That(safetyAlert.TextContent, Does.Contain(safetyText));
                Assert.That(safetyAlert.TextContent, Does.Not.Contain(pausedText));

                HostFeatureSource.Use(now => new HostFeatureRules(
                    isLinked: true,
                    noticeEndsUtc: null,
                    now,
                    hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.OwnBrand] = false })));
                using var hostDisabledCtx = this.CreateWizardContext(host);
                hostDisabledCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
                var hostDisabledCut = hostDisabledCtx.Render<FinishSetup>();
                Assert.That(hostDisabledCut.Find("#wizard-brand-feature-disabled").TextContent, Does.Contain(hostDisabledText));
                HostFeatureSource.Use(null);
            }
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
    }

    /// <summary>
    /// Verifies Step 3 single public address Check button, SSRF rejection of private/metadata IPs,
    /// collapsed-by-default Email with Gmail/Outlook/Other picker, password clearing after save,
    /// SMTP test feedback, and host-computer guard.
    /// </summary>
    [Test]
    public async Task Step3AddressCheckEmailPresetsAndHostComputerGuardWorkAsync()
    {
        var prober = new FakeReachabilityProber();
        var host = this.CreateHarness(reachabilityProber: prober);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=3");
        var cut = context.Render<FinishSetup>();

        // Optional email starts OFF and collapsed by default.
        Assert.That(cut.FindAll("#wizard-email-body"), Is.Empty);
        Assert.That(cut.Find("#wizard-public-address"), Is.Not.Null);

        cut.Find("#wizard-public-address").Change("play.phoenix.invalid");

        // Check button probes website + enabled season ports.
        cut.Find("#wizard-address-check-btn").Click();
        cut.WaitForElement("#wizard-address-check-status");
        Assert.That(prober.LastAddress, Is.EqualTo("play.phoenix.invalid"));
        Assert.That(cut.Find("#wizard-check-website").TextContent, Does.Contain("Reachable"));
        Assert.That(cut.Find("#wizard-check-port-s6").TextContent, Does.Contain("Open"));

        // Default prober strictly blocks metadata / private IPs (SSRF guard).
        var unprobedHost = this.CreateHarness();
        var blocked = await unprobedHost.WizardService.CheckAddressReachabilityAsync(
            new SetupWizardNetworkAndMailDraft { PublicAddress = "169.254.169.254", WebPort = 8080 },
            new SetupWizardSeasonsDraft { SeasonSixEnabled = true },
            isVi: false).ConfigureAwait(false);
        Assert.That(blocked.Blocked, Is.True);
        Assert.That(blocked.WebsiteReachable, Is.False);

        // Email starts collapsed; toggling it on expands Gmail preset (no host/port/user inputs).
        Assert.That(cut.FindAll("#wizard-email-body"), Is.Empty);
        cut.Find("#wizard-smtp-enabled").Change(true);
        cut.WaitForElement("#wizard-email-body");
        Assert.That(cut.FindAll("#wizard-smtp-host"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-smtp-port"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-smtp-user"), Is.Empty);

        // Save Gmail preset -> auto-fills smtp.gmail.com:587 and clears password after save.
        cut.Find("#wizard-smtp-from").Change("host@gmail.com");
        cut.Find("#wizard-smtp-password").Change("app-pass-1234");
        cut.Find("#wizard-save-step-3").Click();
        cut.WaitForElement("#wizard-status");

        var gmailSaved = host.MailStore.Read();
        Assert.That(gmailSaved.Enabled, Is.True);
        Assert.That(gmailSaved.Host, Is.EqualTo("smtp.gmail.com"));
        Assert.That(gmailSaved.Port, Is.EqualTo(587));
        Assert.That(gmailSaved.UserName, Is.EqualTo("host@gmail.com"));
        Assert.That(gmailSaved.HasPassword, Is.True);
        Assert.That(cut.Find("#wizard-smtp-password").GetAttribute("value"), Is.Null.Or.Empty);

        // Switch to Outlook preset -> auto-fills smtp.office365.com:587.
        cut.Find("#wizard-smtp-provider").Change(SetupWizardSmtpProviders.Outlook);
        cut.Find("#wizard-smtp-from").Change("host@outlook.com");
        cut.Find("#wizard-save-step-3").Click();
        cut.WaitForElement("#wizard-status");
        Assert.That(host.MailStore.Read().Host, Is.EqualTo("smtp.office365.com"));

        // Switch to Other -> expands full SMTP fields and preserves host/port/user/password.
        cut.Find("#wizard-smtp-provider").Change(SetupWizardSmtpProviders.Other);
        cut.WaitForElement("#wizard-smtp-host");
        cut.Find("#wizard-smtp-host").Change("smtp.phoenix.invalid");
        cut.Find("#wizard-smtp-port").Change("2525");
        cut.Find("#wizard-smtp-from").Change("noreply@phoenix.invalid");
        cut.Find("#wizard-smtp-user").Change("mailer");
        cut.Find("#wizard-smtp-password").Change("s3cr3t-pass");
        cut.Find("#wizard-save-step-3").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(host.HostSettingsService.SavedSettings, Is.Not.Null);
        Assert.That(host.HostSettingsService.SavedSettings!.PublicAddress, Is.EqualTo("play.phoenix.invalid"));

        var mail = host.MailStore.Read();
        Assert.That(mail.Enabled, Is.True);
        Assert.That(mail.Host, Is.EqualTo("smtp.phoenix.invalid"));
        Assert.That(mail.Port, Is.EqualTo(2525));
        Assert.That(mail.HasPassword, Is.True);
        Assert.That(cut.Find("#wizard-smtp-password").GetAttribute("value"), Is.Null.Or.Empty);

        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.WebAddress, Is.True);
        Assert.That(checklist.Email, Is.True);

        // SMTP test send succeeds then reports failure when SmtpException occurs.
        cut.Find("#wizard-smtp-test-email").Change("admin@phoenix.invalid");
        cut.Find("#wizard-smtp-test-btn").Click();
        cut.WaitForElement("#wizard-smtp-test-status");
        Assert.That(host.MailSender.LastRecipient, Is.EqualTo("admin@phoenix.invalid"));
        Assert.That(cut.Find("#wizard-smtp-test-status").ClassList, Does.Contain("text-success"));

        host.MailSender.ShouldThrow = true;
        cut.Find("#wizard-smtp-test-btn").Click();
        cut.WaitForElement("#wizard-smtp-test-status");
        Assert.That(cut.Find("#wizard-smtp-test-status").ClassList, Does.Contain("text-danger"));

        // Remote browser (!IsHostComputer) cannot edit public address, yet SMTP remains editable.
        var remoteHost = this.CreateHarness(isHostComputer: false);
        using var remoteContext = this.CreateWizardContext(remoteHost);
        remoteContext.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=3");
        var remoteCut = remoteContext.Render<FinishSetup>();

        Assert.That(remoteCut.Find("#wizard-network-host-only").TextContent, Does.Contain("host computer"));
        Assert.That(remoteCut.Find("#wizard-public-address").HasAttribute("disabled"), Is.True);
        remoteCut.Find("#wizard-smtp-enabled").Change(true);
        remoteCut.WaitForElement("#wizard-email-body");
        remoteCut.Find("#wizard-smtp-provider").Change(SetupWizardSmtpProviders.Other);
        remoteCut.WaitForElement("#wizard-smtp-host");
        remoteCut.Find("#wizard-smtp-host").Change("mail.remote.invalid");
        remoteCut.Find("#wizard-smtp-from").Change("admin@remote.invalid");
        remoteCut.Find("#wizard-save-step-3").Click();
        remoteCut.WaitForElement("#wizard-status");

        Assert.That(remoteHost.HostSettingsService.SaveCount, Is.EqualTo(0));
        Assert.That(remoteHost.MailStore.Read().Host, Is.EqualTo("mail.remote.invalid"));
    }

    /// <summary>
    /// Verifies Step 4 optional player Google Sign-In defaults to Skip,
    /// explains Hub/player isolation, never falls back to Hub's OAuth client, and rejects secrets.
    /// </summary>
    [Test]
    public void Step4PlayerGoogleDefaultsToSkippedAndNeverFallsBackToHubClient()
    {
        var hubAdapter = new FakeHubLinkAdapter(linkedInitially: true);
        var host = this.CreateHarness(hubAdapter: hubAdapter);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=4");
        var cut = context.Render<FinishSetup>();

        // Hub account is linked on Step 1, yet player Google sign-in MUST default to Skipped and stay isolated.
        Assert.That(cut.Find("#wizard-player-google-badge").TextContent, Does.Contain("Skipped"));
        Assert.That(cut.Find("#wizard-player-google-skipped-panel"), Is.Not.Null);
        Assert.That(cut.FindAll("#wizard-player-google-config"), Is.Empty);
        Assert.That(cut.Find("#wizard-player-google-isolation-note").TextContent, Does.Contain("NEVER offered or used as a fallback"));

        // Saving Step 4 while Player Google is skipped succeeds cleanly without requiring a Client ID.
        cut.Find("#wizard-next-4").Click();
        cut.WaitForElement("#wizard-step-5");
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleSkipped, Is.True);
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleConfigured, Is.False);
        Assert.That(host.WizardService.LoadChecklist().CurrentStep, Is.EqualTo(5));

        // Return to Step 4, expand optional Google sign-in card: verify blank failure (no Hub fallback!) and secret rejection.
        cut.Find("#wizard-step-tab-4").Click();
        cut.WaitForElement("#wizard-player-google-enable-btn");
        cut.Find("#wizard-player-google-enable-btn").Click();
        cut.WaitForElement("#wizard-player-google-config");
        Assert.That(cut.FindAll("#wizard-player-google-instructions li"), Has.Count.EqualTo(4));

        cut.Find("#wizard-player-google-test-btn").Click();
        cut.WaitForElement("#wizard-player-google-test-status");
        Assert.That(cut.Find("#wizard-player-google-test-status").ClassList, Does.Contain("text-danger"));
        Assert.That(cut.Find("#wizard-player-google-test-status").TextContent, Does.Contain("never shared with players"));

        cut.Find("#wizard-player-google-client-id").Input("GOCSPX-accidental-client-secret");
        cut.Find("#wizard-player-google-save-btn").Click();
        cut.WaitForElement("#wizard-errors");
        Assert.That(cut.Find("#wizard-errors").TextContent, Does.Contain("GOCSPX-"));
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleConfigured, Is.False);
    }

    /// <summary>
    /// Verifies dynamic computation of Authorised JavaScript origins and Redirect URIs
    /// from the server's public web address, copy feedback, test sign-in, WebsiteConfiguration persistence,
    /// preservation of existing Website settings, and re-skipping cleanup.
    /// </summary>
    [Test]
    public void Step4PlayerGoogleComputesDynamicOAuthUrlsTestsAndSavesWebsiteConfig()
    {
        var host = this.CreateHarness(playerGoogleTester: new FakePlayerGoogleTester());
        var settings = host.HostSettingsService.Load();
        settings.PublicAddress = "play.phoenix.invalid";
        settings.WebPort = 8443;

        // Seed existing WebsiteConfiguration to verify AdminPath/Theme are preserved.
        using (var ctx = host.Persistence.CreateNewContext())
        {
            var cfg = ctx.GetByIdAsync<GameConfiguration>(
                host.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
            var plugin = ctx.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(WebsitePlugIn).GUID;
            plugin.IsActive = true;
            plugin.SetConfiguration(new WebsiteConfiguration { AdminPath = "custom-admin-99", Theme = WebsiteTheme.Azure }, null);
            cfg.PlugInConfigurations.Add(plugin);
            ctx.SaveChangesAsync().GetAwaiter().GetResult();
        }

        // Direct unit check on localhost vs public domain endpoints.
        var localEndpoints = host.WizardService.ComputePlayerGoogleOAuthEndpoints("localhost", 8080);
        Assert.That(localEndpoints.AuthorizedJavaScriptOrigins, Is.EqualTo(new[] { $"{Uri.UriSchemeHttp}://localhost:8080" }));
        Assert.That(localEndpoints.AuthorizedRedirectUris, Has.Member($"{Uri.UriSchemeHttp}://localhost:8080/portal/google"));
        Assert.That(localEndpoints.AuthorizedRedirectUris, Has.Member($"{Uri.UriSchemeHttp}://localhost:8080/portal/google-ticket"));

        var publicEndpoints = host.WizardService.ComputePlayerGoogleOAuthEndpoints("play.phoenix.invalid", 8443);
        Assert.That(publicEndpoints.AuthorizedJavaScriptOrigins, Has.Member($"{Uri.UriSchemeHttps}://play.phoenix.invalid"));
        Assert.That(publicEndpoints.AuthorizedJavaScriptOrigins, Has.Member($"{Uri.UriSchemeHttp}://play.phoenix.invalid:8443"));
        Assert.That(publicEndpoints.AuthorizedRedirectUris, Has.Member($"{Uri.UriSchemeHttps}://play.phoenix.invalid/portal/google"));
        Assert.That(publicEndpoints.AuthorizedRedirectUris, Has.Member($"{Uri.UriSchemeHttps}://play.phoenix.invalid/portal/google-ticket"));
        Assert.That(publicEndpoints.AuthorizedRedirectUris, Has.Member($"{Uri.UriSchemeHttps}://play.phoenix.invalid/account.html"));

        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=4");
        var cut = context.Render<FinishSetup>();

        cut.Find("#wizard-player-google-enable-btn").Click();
        cut.WaitForElement("#wizard-player-google-config");

        Assert.That(cut.Find("#wizard-player-google-origin-0").GetAttribute("value"), Is.EqualTo($"{Uri.UriSchemeHttps}://play.phoenix.invalid"));
        Assert.That(cut.Find("#wizard-player-google-redirect-1").GetAttribute("value"), Is.EqualTo($"{Uri.UriSchemeHttps}://play.phoenix.invalid/portal/google"));

        // Copy button triggers clipboard write & displays confirmation without crashing.
        cut.Find("#wizard-player-google-copy-origin-0").Click();
        cut.WaitForElement("#wizard-player-google-copied");
        Assert.That(cut.Find("#wizard-player-google-copied").TextContent, Does.Contain("play.phoenix.invalid"));

        // Enter valid Client ID, click Test sign-in, then save and verify WebsiteConfiguration & preservation.
        const string clientId = "9876543210-phoenixplayer.apps.googleusercontent.com";
        cut.Find("#wizard-player-google-client-id").Input(clientId);
        cut.Find("#wizard-player-google-test-btn").Click();
        cut.WaitForElement("#wizard-player-google-test-status");
        Assert.That(cut.Find("#wizard-player-google-test-status").ClassList, Does.Contain("text-success"));

        cut.Find("#wizard-player-google-save-btn").Click();
        cut.WaitForElement("#wizard-status");

        var (_, active, websiteConfig) = PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(
            host.Persistence,
            typeof(WebsitePlugIn),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(active, Is.True);
        Assert.That(websiteConfig?.GoogleClientId, Is.EqualTo(clientId));
        Assert.That(websiteConfig?.AdminPath, Is.EqualTo("custom-admin-99"));
        Assert.That(websiteConfig?.Theme, Is.EqualTo(WebsiteTheme.Azure));
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleConfigured, Is.True);
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleSkipped, Is.False);

        // Skipping clears GoogleClientId cleanly back to empty and restores skipped default panel.
        cut.Find("#wizard-player-google-skip-btn").Click();
        cut.WaitForElement("#wizard-player-google-skipped-panel");
        var (_, _, clearedConfig) = PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(
            host.Persistence,
            typeof(WebsitePlugIn),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(clearedConfig?.GoogleClientId, Is.EqualTo(string.Empty));
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleSkipped, Is.True);
    }

    /// <summary>
    /// Verifies Step 5 renders Safety &amp; Backup readiness, has zero Payments/VietQR/VIP fields,
    /// and that <see cref="SetupWizardChecklistState"/> backward-compatibly handles saved JSON with <c>Payments</c>
    /// without gating wizard completion.
    /// </summary>
    [Test]
    public void Step5SafetyRendersSummaryAndLegacyPaymentsJsonBackwardCompatsWithoutGating()
    {
        var host = this.CreateHarness();

        // Backward-compat: saved checklist JSON containing legacy Payments field loads cleanly without gating completion.
        var legacyRow = new HnmoFeatureRow(
            SetupWizardService.ChecklistFeature,
            SetupWizardService.ChecklistScope,
            """{"GameName":true,"WebAddress":true,"Seasons":true,"Payments":true,"Email":false,"CurrentStep":5}""",
            DateTime.UtcNow,
            null);
        host.ChecklistBackend.UpsertBatch([legacyRow], []);
        var loadedLegacy = host.WizardService.LoadChecklist();
        Assert.That(loadedLegacy.Payments, Is.True);
        Assert.That(loadedLegacy.CurrentStep, Is.EqualTo(5));
        Assert.That(loadedLegacy.CompletedCount, Is.EqualTo(3));

        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?full=1&step=5");
        var cut = context.Render<FinishSetup>();

        cut.WaitForElement("#wizard-step-5");
        Assert.That(cut.Find("#wizard-safety-section"), Is.Not.Null);
        Assert.That(cut.Find("#wizard-safety-backup-link").GetAttribute("href"), Is.EqualTo("server-control"));
        Assert.That(cut.Find("#wizard-safety-2fa-link").GetAttribute("href"), Is.EqualTo("account/security"));
        Assert.That(cut.FindAll("#wizard-summary-list li"), Has.Count.EqualTo(4));
        Assert.That(cut.Markup, Does.Not.Contain("VietQR").IgnoreCase);
        Assert.That(cut.Markup, Does.Not.Contain("VIP").IgnoreCase);
        Assert.That(cut.Markup, Does.Not.Contain("bank-topups").IgnoreCase);

        cut.Find("#wizard-save-step-5").Click();
        cut.WaitForElement("#wizard-status");
        Assert.That(host.WizardService.LoadChecklist().Safety, Is.True);
    }

    /// <summary>
    /// Verifies concrete <see cref="SetupWizardBrandAdapter"/>, <see cref="SetupWizardHubLinkAdapter"/>,
    /// and <see cref="SetupWizardSeasonsAdapter"/> integration with <see cref="ISeasonAdmissionService"/>,
    /// <see cref="IHostHubLinkService"/>, and <see cref="AdminHostBranding"/>, plus DI container registration.
    /// </summary>
    [Test]
    public async Task ConcreteAdaptersWireSeasonAdmissionHubLinkBrandAndDiRegistrationsAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration ownerConfig;
        using (var init = persistence.CreateNewContext())
        {
            ownerConfig = init.CreateNew<GameConfiguration>();
            await init.SaveChangesAsync().ConfigureAwait(false);
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ownerConfig);
        dataSource.Setup(c => c.InvalidateAsync()).Returns(ValueTask.CompletedTask);

        var currentLink = new HostHubLinkStatus(false, null, null, [], null, "unlinked");
        var hubMock = new Mock<IHostHubLinkService>();
        hubMock.Setup(h => h.GetOfflineStatus()).Returns(() => currentLink);
        hubMock.Setup(h => h.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentLink);
        hubMock.Setup(h => h.StartLinkAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HostHubLinkStartResult(true, "s1", $"{Uri.UriSchemeHttps}://hub.example.invalid/s1", 5, null));
        hubMock.Setup(h => h.PollLinkAsync("s1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                currentLink = new HostHubLinkStatus(true, "host@example.invalid", "acc-1", ["google"], DateTimeOffset.UtcNow, "linked");
                return new HostHubLinkPollResult("linked", 5, currentLink, null);
            });
        hubMock.Setup(h => h.UnlinkAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                currentLink = new HostHubLinkStatus(false, null, null, [], null, "unlinked");
                return new HostHubLinkUnlinkResult(true, null);
            });

        var settingsService = new FakeHostSettingsService();
        var admissionService = new SeasonAdmissionService(this._tempDir.FullName, linkStatusReader: () => currentLink);
        var brandAdapter = new SetupWizardBrandAdapter(persistence, dataSource.Object);
        var hubAdapter = new SetupWizardHubLinkAdapter(hubMock.Object);
        var seasonsAdapter = new SetupWizardSeasonsAdapter(settingsService, admissionService);

        var sp = new ServiceCollection()
            .AddSingleton<ISetupWizardBrandAdapter>(brandAdapter)
            .AddSingleton<ISetupWizardHubLinkAdapter>(hubAdapter)
            .AddSingleton<ISetupWizardSeasonsAdapter>(seasonsAdapter)
            .BuildServiceProvider();
        var wizard = new SetupWizardService(sp, NullLogger<SetupWizardService>.Instance, new InMemoryHnmoPlayerStateRowBackend());

        // Brand adapter saves cleanly.
        var brandErrors = await wizard.SaveStep1BrandAsync(new SetupWizardBrandDraft { Name = "AdapterMU", ShortDescription = "Test" }, isVi: false).ConfigureAwait(false);
        Assert.That(brandErrors, Is.Empty);

        // Unlinked Classic-only (with S6.3 background disabled) succeeds via SeasonAdmissionService.
        var snapshot = await wizard.LoadAsync(isHostComputer: true).ConfigureAwait(false);
        snapshot.Seasons.SeasonSixEnabled = false;
        snapshot.Seasons.ClassicEnabled = true;
        var classicOnlyErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, snapshot.HubLink, true, false).ConfigureAwait(false);
        Assert.That(classicOnlyErrors, Is.Empty);
        Assert.That(settingsService.Load().SeasonSixEnabled, Is.False);
        Assert.That(settingsService.Load().ClassicEnabled, Is.True);

        // Unlinked 2-season request rejected by real SeasonAdmissionService.
        snapshot.Seasons.SeasonSixEnabled = true;
        var blockedErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, snapshot.HubLink, true, false).ConfigureAwait(false);
        Assert.That(blockedErrors, Is.Not.Empty);

        // Link via HubLinkAdapter -> verify Arena dependency matrix through real SetupWizardSeasonsAdapter + SeasonAdmissionService.
        var start = await wizard.StartHubLinkAsync().ConfigureAwait(false);
        Assert.That(start.Started, Is.True);
        var poll = await wizard.PollHubLinkAsync("s1").ConfigureAwait(false);
        Assert.That(poll.Status, Is.EqualTo("linked"));

        snapshot.Seasons.SeasonSixEnabled = false;
        snapshot.Seasons.SeasonNineEnabled = false;
        snapshot.Seasons.ArenaEnabled = true;
        snapshot.Seasons.ClassicEnabled = false;
        var arenaAloneErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(arenaAloneErrors, Is.Not.Empty);
        Assert.That(arenaAloneErrors[0], Does.Contain("one other season"));
        Assert.That(settingsService.Load().ArenaEnabled, Is.False);

        snapshot.Seasons.SeasonSixEnabled = true;
        snapshot.Seasons.SeasonNineEnabled = false;
        snapshot.Seasons.ArenaEnabled = true;
        snapshot.Seasons.ClassicEnabled = false;
        var arenaS6OnlyErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(arenaS6OnlyErrors, Is.Empty);
        Assert.That(settingsService.Load().ArenaEnabled, Is.True);

        snapshot.Seasons.SeasonSixEnabled = false;
        snapshot.Seasons.SeasonNineEnabled = true;
        snapshot.Seasons.ArenaEnabled = true;
        snapshot.Seasons.ClassicEnabled = false;
        var arenaS9OnlyErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(arenaS9OnlyErrors, Is.Empty);
        Assert.That(settingsService.Load().ArenaEnabled, Is.True);

        snapshot.Seasons.SeasonSixEnabled = false;
        snapshot.Seasons.SeasonNineEnabled = false;
        snapshot.Seasons.ArenaEnabled = true;
        snapshot.Seasons.ClassicEnabled = true;
        var arenaClassicErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(arenaClassicErrors, Is.Empty);
        Assert.That(settingsService.Load().ArenaEnabled, Is.True);
        Assert.That(settingsService.Load().ClassicEnabled, Is.True);

        snapshot.Seasons.SeasonSixEnabled = true;
        snapshot.Seasons.SeasonNineEnabled = true;
        snapshot.Seasons.ArenaEnabled = true;
        snapshot.Seasons.ClassicEnabled = false;
        var arenaS6S9Errors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(arenaS6S9Errors, Is.Empty);
        Assert.That(settingsService.Load().SeasonSixEnabled, Is.True);
        Assert.That(settingsService.Load().SeasonNineEnabled, Is.True);
        Assert.That(settingsService.Load().ArenaEnabled, Is.True);

        snapshot.Seasons.ClassicEnabled = true;
        var fourErrors = await wizard.SaveStep3SeasonsAsync(snapshot.Seasons, poll.LinkStatus!, true, false).ConfigureAwait(false);
        Assert.That(fourErrors, Is.Empty);
        Assert.That(settingsService.Load().ArenaEnabled, Is.True);
        Assert.That(settingsService.Load().ClassicEnabled, Is.True);

        // Grandfathered multi-season host (backed by pre-1.0.8 DB probe in OS-protected store) stays allowed and re-saveable while unlinked.
        currentLink = new HostHubLinkStatus(false, null, null, [], null, "unlinked");
        var grandfatheredPath = Path.Combine(this._tempDir.FullName, HostSettingsStore.FileName);
        var sealDir = Path.Combine(this._tempDir.FullName, "seal");
        var prevSealDir = GrandfatherSealStore.StoreDirectoryOverrideForTests;
        var prevMachine = GrandfatherSealStore.MachineEntropyOverrideForTests;
        var prevProbe = GrandfatherSealStore.Pre108RealmsProbeOverrideForTests;
        try
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = sealDir;
            GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-WIZARD-MACHINE";
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = _ => ["s6", "s9"];
            File.WriteAllText(grandfatheredPath, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var grandfatheredSettings = HostSettingsStore.TryLoad(grandfatheredPath)!;
            Assert.That(grandfatheredSettings.VerifiedGrandfatheredSeasons, Is.EquivalentTo(new[] { "s6", "s9" }));
            settingsService.ReplaceCurrent(grandfatheredSettings);
            var grandfatheredSnap = await wizard.LoadAsync(isHostComputer: true).ConfigureAwait(false);
            var grandfatheredErrors = await wizard.SaveStep3SeasonsAsync(grandfatheredSnap.Seasons, grandfatheredSnap.HubLink, true, false).ConfigureAwait(false);
            Assert.That(grandfatheredErrors, Is.Empty);
        }
        finally
        {
            GrandfatherSealStore.StoreDirectoryOverrideForTests = prevSealDir;
            GrandfatherSealStore.MachineEntropyOverrideForTests = prevMachine;
            GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = prevProbe;
        }

        // Verify DI registrations on Startup register all 3 adapters + ISetupWizardService.
        var startupServices = new ServiceCollection();
        new Startup(new ConfigurationBuilder().Build()).ConfigureServices(startupServices);
        Assert.That(startupServices.Any(d => d.ServiceType == typeof(ISetupWizardService) && d.ImplementationType == typeof(SetupWizardService)), Is.True);
        Assert.That(startupServices.Any(d => d.ServiceType == typeof(ISetupWizardBrandAdapter) && d.ImplementationType == typeof(BrandSetupWizardAdapter)), Is.True);
        Assert.That(startupServices.Any(d => d.ServiceType == typeof(ISetupWizardHubLinkAdapter) && d.ImplementationType == typeof(SetupWizardHubLinkAdapter)), Is.True);
        Assert.That(startupServices.Any(d => d.ServiceType == typeof(ISetupWizardSeasonsAdapter) && d.ImplementationType == typeof(SetupWizardSeasonsAdapter)), Is.True);
    }

    /// <summary>
    /// Verifies post-auto-signin redirects to <c>/finish-setup</c> only while first-run auto-open is pending,
    /// leaves <c>Login.razor.cs</c> without a forced wizard redirect (Dashboard hands off the pending flag instead),
    /// and confirms Dashboard <c>Index</c> links to <c>host-profile</c>.
    /// </summary>
    [Test]
    public void AutoSignInOnlyRedirectsToWizardWhenFirstRunPendingAndDashboardLinksToHostProfile()
    {
        var host = this.CreateHarness();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

        host.WizardService.MarkFirstRunAutoOpenPending();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/finish-setup"));

        host.WizardService.DismissWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

        host.WizardService.ResumeWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

        host.WizardService.CompleteWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(null), Is.EqualTo("/"));

        // Verify Login.razor.cs does not force navigation to finish-setup after admin login (Index consumes the pending flag).
        var dir = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory);
        string? loginPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages", "Login.razor.cs");
            if (File.Exists(candidate))
            {
                loginPath = candidate;
                break;
            }

            dir = dir.Parent;
        }

        Assert.That(loginPath, Is.Not.Null, "Could not locate Login.razor.cs.");
        var loginSource = File.ReadAllText(loginPath!);
        Assert.That(loginSource, Does.Not.Contain("NavigateTo(\"finish-setup\""));

        using var dashCtx = this.CreateDashboardContext(host);
        var dash = dashCtx.Render<Index>();
        Assert.That(dash.Markup, Does.Not.Contain("href=\"game-name\""));
        Assert.That(dash.Find("#finish-setup-checklist").InnerHtml, Does.Contain("href=\"host-profile\""));
    }

    /// <summary>
    /// Walks the real first-account flow (<see cref="HostSetupEndpoints.HandleFirstAccountAsync"/> POST ->
    /// <see cref="HostSetupEndpoints.GetRedirectAfterAutoSignIn"/> -> <see cref="FinishSetup"/> -> Skip ->
    /// Dashboard <see cref="Index"/>), verifying the wizard auto-opens once, Skip keeps the user on <c>/</c>
    /// with <c>#finish-setup-checklist</c> visible without re-opening, a rejected second POST does not re-arm
    /// auto-open, and the Dashboard hand-off path works if <c>auto-signin</c> was not used.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    [NonParallelizable]
    public async Task FirstAccountEndpointAutoOpensWizardOnceThenSkipStaysOnDashboardAsync()
    {
        var previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        var previousHubState = HNMO.GameLogic.DeveloperHub.StateFile;
        var settingsPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var settingsExisted = File.Exists(settingsPath);
        var previousSettingsBytes = settingsExisted ? File.ReadAllBytes(settingsPath) : null;
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
        HNMO.GameLogic.DeveloperHub.StateFile = Path.Combine(this._tempDir.FullName, "developer-hub.json");
        HNMO.GameLogic.DeveloperHub.ResetMemoryState();

        try
        {
            var host = this.CreateHarness();
            using var firstAccountServices = CreateFirstAccountServices(host.WizardService);
            var firstAccountService = firstAccountServices.GetRequiredService<FirstHostAccountService>();

            Assert.That(host.WizardService.LoadChecklist().PendingFirstRunAutoOpen, Is.False);
            Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

            var httpContext = CreateLoopbackJsonContext(firstAccountServices);
            var result = await HostSetupEndpoints.HandleFirstAccountAsync(
                httpContext,
                new HostSetupEndpoints.FirstAccountRequest(
                    "owner",
                    "owner@example.com",
                    "very-strong-host-pass",
                    "very-strong-host-pass",
                    DisclaimerAccepted: true,
                    DisclaimerVersion: HNMO.Interfaces.HostAgreement.Version,
                    Language: "en"),
                firstAccountService).ConfigureAwait(false);
            await result.ExecuteAsync(httpContext).ConfigureAwait(false);

            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            httpContext.Response.Body.Position = 0;
            using (var doc = await JsonDocument.ParseAsync(httpContext.Response.Body).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("Done"));
                Assert.That(doc.RootElement.GetProperty("signInToken").GetString(), Is.Not.Empty);
            }

            Assert.That(host.WizardService.LoadChecklist().PendingFirstRunAutoOpen, Is.True);
            Assert.That(host.WizardService.LoadChecklist().ShouldAutoOpenOnFirstRun, Is.True);
            Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/finish-setup"));

            // Opening /finish-setup consumes the one-time auto-open marker; Skip returns to Dashboard / and persists dismissal.
            using (var wizCtx = this.CreateWizardContext(host))
            {
                var nav = wizCtx.Services.GetRequiredService<NavigationManager>();
                nav.NavigateTo("finish-setup");
                var wiz = wizCtx.Render<FinishSetup>();
                Assert.That(host.WizardService.LoadChecklist().PendingFirstRunAutoOpen, Is.False);

                wiz.Find("#wizard-skip-btn").Click();
                Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
            }

            // Dashboard stays on / with #finish-setup-checklist resume card and never re-auto-opens.
            for (var visit = 0; visit < 2; visit++)
            {
                using var dashCtx = this.CreateDashboardContext(host);
                var nav = dashCtx.Services.GetRequiredService<NavigationManager>();
                var dash = dashCtx.Render<Index>();
                Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
                Assert.That(dash.Find("#finish-setup-checklist"), Is.Not.Null);
                Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Resume setup"));
            }

            Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

            // A rejected second first-account POST must not re-arm auto-open.
            var rejectedContext = CreateLoopbackJsonContext(firstAccountServices);
            var rejectedResult = await HostSetupEndpoints.HandleFirstAccountAsync(
                rejectedContext,
                new HostSetupEndpoints.FirstAccountRequest(
                    "second",
                    "second@example.com",
                    "another-strong-host-pass",
                    "another-strong-host-pass",
                    DisclaimerAccepted: true,
                    DisclaimerVersion: HNMO.Interfaces.HostAgreement.Version,
                    Language: "en"),
                firstAccountService).ConfigureAwait(false);
            await rejectedResult.ExecuteAsync(rejectedContext).ConfigureAwait(false);
            Assert.That(rejectedContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(host.WizardService.LoadChecklist().PendingFirstRunAutoOpen, Is.False);

            // Manual /login fallback: when auto-signin was skipped, Dashboard Index consumes the pending flag and opens /finish-setup once.
            var fallbackHost = this.CreateHarness();
            using var fallbackServices = CreateFirstAccountServices(fallbackHost.WizardService);
            var fallbackFirstAccount = fallbackServices.GetRequiredService<FirstHostAccountService>();
            var fallbackHttp = CreateLoopbackJsonContext(fallbackServices);
            var fallbackResult = await HostSetupEndpoints.HandleFirstAccountAsync(
                fallbackHttp,
                new HostSetupEndpoints.FirstAccountRequest(
                    "owner",
                    "owner@example.com",
                    "very-strong-host-pass",
                    "very-strong-host-pass",
                    DisclaimerAccepted: true,
                    DisclaimerVersion: HNMO.Interfaces.HostAgreement.Version,
                    Language: "en"),
                fallbackFirstAccount).ConfigureAwait(false);
            await fallbackResult.ExecuteAsync(fallbackHttp).ConfigureAwait(false);
            Assert.That(fallbackHttp.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            using (var dashCtx = this.CreateDashboardContext(fallbackHost))
            {
                var nav = dashCtx.Services.GetRequiredService<NavigationManager>();
                dashCtx.Render<Index>();
                Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo("finish-setup"));
            }

            Assert.That(fallbackHost.WizardService.LoadChecklist().PendingFirstRunAutoOpen, Is.False);
            using (var dashCtx = this.CreateDashboardContext(fallbackHost))
            {
                var nav = dashCtx.Services.GetRequiredService<NavigationManager>();
                dashCtx.Render<Index>();
                Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, previousToken);
            HNMO.GameLogic.DeveloperHub.StateFile = previousHubState;
            HNMO.GameLogic.DeveloperHub.ResetMemoryState();
            if (settingsExisted && previousSettingsBytes is not null)
            {
                File.WriteAllBytes(settingsPath, previousSettingsBytes);
            }
            else if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }
        }
    }

    /// <summary>
    /// Verifies first-run auto-open redirects from Dashboard <see cref="Index"/> straight to <c>/finish-setup</c>,
    /// clicking Skip returns to Dashboard <c>/</c> while keeping <c>#finish-setup-checklist</c> visible,
    /// resuming restores the persisted step, and completing Step 5 marks all 5 checklist items finished.
    /// </summary>
    [Test]
    public void AutoOpenSkipResumeAndCompleteSyncWithDashboardChecklist()
    {
        var host = this.CreateHarness();

        // Standard Dashboard render without pending first-run marker keeps #finish-setup-checklist visible with 3-step CTA.
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Launch setup wizard"));
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("0 / 3"));
            Assert.That(dash.Find("#finish-setup-wizard-cta").TextContent, Does.Contain("3-step"));
        }

        // First-run post-account-creation marker auto-opens /finish-setup straight away for administrators.
        host.WizardService.MarkFirstRunAutoOpenPending();
        using (var autoCtx = this.CreateDashboardContext(host))
        {
            var nav = autoCtx.Services.GetRequiredService<NavigationManager>();
            autoCtx.Render<Index>();
            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo("finish-setup"));
        }

        // Navigating to /finish-setup, advancing to Step 3, and clicking Skip returns to Dashboard / and keeps #finish-setup-checklist visible.
        using (var wizCtx = this.CreateWizardContext(host))
        {
            var nav = wizCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("finish-setup?step=3");
            var wiz = wizCtx.Render<FinishSetup>();
            wiz.Find("#wizard-skip-btn").Click();

            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
        }

        var pausedState = host.WizardService.LoadChecklist();
        Assert.That(pausedState.WizardDismissed, Is.True);
        Assert.That(pausedState.WizardCompleted, Is.False);
        Assert.That(pausedState.PendingFirstRunAutoOpen, Is.False);
        Assert.That(pausedState.CurrentStep, Is.EqualTo(3));

        // Returning to Dashboard / after Skip stays on / and keeps #finish-setup-checklist with Resume setup.
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var nav = dashCtx.Services.GetRequiredService<NavigationManager>();
            var dash = dashCtx.Render<Index>();
            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
            Assert.That(dash.Find("#finish-setup-checklist"), Is.Not.Null);
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Resume setup"));
        }

        // Re-open wizard in full mode without step query -> resumes on persisted Step 3, jump to Step 5, click Complete.
        // Pre-seed a saved custom server name (without marking GameName checklist item) so Step 5 completion is allowed while CompletedCount stays 0.
        using (var ctx = host.Persistence.CreateNewContext())
        {
            var gameConfig = ctx.GetByIdAsync<GameConfiguration>(
                host.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
            var plugin = ctx.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.SetConfiguration(new GameNameConfiguration { Name = "Atlans Classic" }, null);
            gameConfig.PlugInConfigurations.Add(plugin);
            ctx.SaveChangesAsync().GetAwaiter().GetResult();
        }

        using (var wizCtx = this.CreateWizardContext(host))
        {
            var nav = wizCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("finish-setup?full=1");
            var wiz = wizCtx.Render<FinishSetup>();
            Assert.That(wiz.Find("#wizard-step-3"), Is.Not.Null);

            wiz.Find("#wizard-step-tab-5").Click();
            wiz.WaitForElement("#wizard-step-5");
            wiz.Find("#wizard-complete-btn").Click();
        }

        var completed = host.WizardService.LoadChecklist();
        Assert.That(completed.WizardCompleted, Is.True);
        Assert.That(completed.WizardDismissed, Is.False);
        Assert.That(completed.Safety, Is.False);
        Assert.That(completed.CompletedCount, Is.EqualTo(0));

        // Even passing syncAllCompletedSteps: true must not force-check skipped items.
        var stillUnchecked = host.WizardService.CompleteWizard(syncAllCompletedSteps: true);
        Assert.That(stillUnchecked.Safety, Is.False);
        Assert.That(stillUnchecked.CompletedCount, Is.EqualTo(0));

        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-done").TextContent, Is.EqualTo("Done"));
            Assert.That(dash.Find("#finish-setup-later").TextContent, Does.Contain("only for online"));
            Assert.That(dash.Find("#chk-safety").HasAttribute("checked"), Is.False);
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Open all settings"));
        }
    }

    /// <summary>
    /// Verifies pre-configured brand name and non-local public address count toward the <c>X / 5</c>
    /// checklist on both Step 5 and the Dashboard card without falsely marking safety or Hub link complete,
    /// and verifies the Step 4 tab label stays compact (<c>4. Google</c>) in EN and VI.
    /// </summary>
    [TestCase("en")]
    [TestCase("vi")]
    public void PreconfiguredBrandAndAddressCountTowardChecklistAndStep4TabStaysShort(string culture)
    {
        SetCultures(culture);
        var host = this.CreateHarness();
        host.HostSettingsService.Load().PublicAddress = "play.phoenix.invalid";

        using (var ctx = host.Persistence.CreateNewContext())
        {
            var gameConfig = ctx.GetByIdAsync<GameConfiguration>(
                host.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
            var plugin = ctx.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.SetConfiguration(new GameNameConfiguration { Name = "Phoenix MU" }, null);
            gameConfig.PlugInConfigurations.Add(plugin);
            ctx.SaveChangesAsync().GetAwaiter().GetResult();
        }

        using (var wizCtx = this.CreateWizardContext(host))
        {
            wizCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?full=1&step=5");
            var wiz = wizCtx.Render<FinishSetup>();
            Assert.That(wiz.Find("#wizard-step-tab-4 .wizard-step-label").TextContent, Is.EqualTo("Google"));
            Assert.That(wiz.Find("#wizard-step-tab-4").TextContent, Does.Not.Contain("Player Google").And.Not.Contain("người chơi"));
            Assert.That(wiz.Find("#wizard-summary-checklist").TextContent, Does.Contain("2 / 5"));

            // Saving Step 5 Safety must preserve pre-configured hints (2 / 5 -> 3 / 5, not 1 / 5).
            wiz.Find("#wizard-save-step-5").Click();
            Assert.That(wiz.Find("#wizard-summary-checklist").TextContent, Does.Contain("3 / 5"));
        }

        // Reset Safety for the Dashboard assertions below.
        host.WizardService.SaveStep5Safety(reviewed: false);

        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            var checklist = dash.Find("#finish-setup-checklist");
            Assert.That(checklist.TextContent, Does.Contain("1 / 3"));
            Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.True);
            Assert.That(dash.Find("#chk-web-address").HasAttribute("checked"), Is.True);
            Assert.That(dash.Find("#chk-web-address-online-only").TextContent, Does.Contain(culture == "vi" ? "Chỉ cần khi mở online" : "Only for online"));
            Assert.That(dash.Find("#chk-seasons").HasAttribute("checked"), Is.False);
            Assert.That(dash.Find("#chk-email").HasAttribute("checked"), Is.False);
            Assert.That(dash.Find("#chk-safety").HasAttribute("checked"), Is.False);

            var expectedHubText = culture == "vi"
                ? "Tài khoản HNMO Hub (Google): Chưa liên kết"
                : "HNMO Hub (Google): Not linked";
            Assert.That(dash.Find("#checklist-hub-link").TextContent, Does.Contain(expectedHubText));
        }

        // Underlying persisted checklist row stays unmutated on read (aside from explicit Safety reset above).
        var persisted = host.WizardService.LoadChecklist();
        Assert.That(persisted.CompletedCount, Is.EqualTo(0));
        Assert.That(persisted.Safety, Is.False);
    }

    /// <summary>
    /// Verifies Dashboard checklist toggles preserve pre-configured hints immediately, allow persistently
    /// unchecking hinted items across reloads, exclude unspecified/loopback IPv6 forms from address hinting,
    /// and strip URL fragments when checking <c>?welcome=1</c>.
    /// </summary>
    [Test]
    public void DashboardChecklistTogglePreservesHintsPersistsUncheckAndHandlesEdgeCases()
    {
        foreach (var localAddr in new[] { string.Empty, "localhost", "127.0.0.1", "0.0.0.0", "::", "[::]", "::1", "[::1]", "0:0:0:0:0:0:0:0", "0:0:0:0:0:0:0:1", "::ffff:127.0.0.1" })
        {
            var probeState = new SetupWizardChecklistState();
            SetupWizardService.ApplyConfiguredChecklistHints(
                probeState,
                new SetupWizardBrandDraft(),
                new SetupWizardNetworkAndMailDraft { PublicAddress = localAddr });
            Assert.That(probeState.WebAddress, Is.False, $"Address '{localAddr}' should not count as configured public address.");
        }

        var host = this.CreateHarness();
        host.HostSettingsService.Load().PublicAddress = "play.phoenix.invalid";
        using (var ctx = host.Persistence.CreateNewContext())
        {
            var gameConfig = ctx.GetByIdAsync<GameConfiguration>(
                host.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
            var plugin = ctx.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.SetConfiguration(new GameNameConfiguration { Name = "Phoenix MU" }, null);
            gameConfig.PlugInConfigurations.Add(plugin);
            ctx.SaveChangesAsync().GetAwaiter().GetResult();
        }

        // Toggle #chk-safety ON -> core first-setup items stay checked (1 / 3 -> 2 / 3).
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("1 / 3"));

            dash.Find("#chk-safety").Change(true);
            dash.WaitForAssertion(() =>
            {
                Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("2 / 3"));
                Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.True);
                Assert.That(dash.Find("#chk-web-address").HasAttribute("checked"), Is.True);
                Assert.That(dash.Find("#chk-safety").HasAttribute("checked"), Is.True);
            });

            // Explicitly uncheck hinted #chk-game-name -> drops to 1 / 3 immediately.
            dash.Find("#chk-game-name").Change(false);
            dash.WaitForAssertion(() =>
            {
                Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("1 / 3"));
                Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.False);
            });
        }

        // Reloading Dashboard preserves the uncheck of hinted #chk-game-name.
        using (var reloadCtx = this.CreateDashboardContext(host))
        {
            var reloaded = reloadCtx.Render<Index>();
            Assert.That(reloaded.Find("#finish-setup-checklist").TextContent, Does.Contain("1 / 3"));
            Assert.That(reloaded.Find("#chk-game-name").HasAttribute("checked"), Is.False);
            Assert.That(reloaded.Find("#chk-web-address").HasAttribute("checked"), Is.True);
            Assert.That(reloaded.Find("#chk-safety").HasAttribute("checked"), Is.True);

            // Re-checking removes the dismissal and stays checked on reload.
            reloaded.Find("#chk-game-name").Change(true);
            reloaded.WaitForAssertion(() => Assert.That(reloaded.Find("#finish-setup-checklist").TextContent, Does.Contain("2 / 3")));
        }

        Assert.That(host.WizardService.LoadChecklist().DismissedHints, Does.Not.Contain("gameName"));

        // Verify ?welcome=1#fragment triggers auto-open while #welcome=1 fragment-only does not.
        var freshHost = this.CreateHarness();
        using (var fragOnlyCtx = this.CreateDashboardContext(freshHost))
        {
            var nav = fragOnlyCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("?foo=bar#welcome=1");
            fragOnlyCtx.Render<Index>();
            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.Not.EqualTo("finish-setup"));
        }

        using (var queryWithFragCtx = this.CreateDashboardContext(freshHost))
        {
            var nav = queryWithFragCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("?welcome=1#top");
            queryWithFragCtx.Render<Index>();
            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo("finish-setup"));
        }
    }

    /// <summary>
    /// Verifies first setup shows 3 steps (Seasons &amp; Hub, Brand, Safety &amp; Done), blocks skipping Step 2
    /// until a custom server name is saved, completes without Address/Email or Google, and reopens as all 5 steps.
    /// </summary>
    [TestCase("en-US")]
    [TestCase("vi-VN")]
    public void FirstSetupShowsThreeStepsCompletesWithoutOnlineStepsAndReopensAsFiveSteps(string cultureName)
    {
        SetCultures(cultureName);
        var host = this.CreateHarness();

        using (var wizCtx = this.CreateWizardContext(host))
        {
            var wiz = wizCtx.Render<FinishSetup>();

            // First setup renders 3 tabs only (no Address/Email or Google tabs).
            Assert.That(wiz.FindAll("#wizard-stepper button"), Has.Count.EqualTo(3));
            Assert.That(wiz.FindAll("#wizard-step-tab-4"), Is.Empty);
            Assert.That(wiz.FindAll("#wizard-step-tab-5"), Is.Empty);
            Assert.That(wiz.Find("#wizard-step-1-title").TextContent, Does.Contain("1").And.Contain("3"));

            // Move to Step 2 (Brand).
            wiz.Find("#wizard-step-tab-2").Click();
            wiz.WaitForElement("#wizard-step-2");
            Assert.That(wiz.Find("#wizard-step-2-title").TextContent, Does.Contain("2").And.Contain("3"));

            // Cannot skip Step 2 while no custom server name is saved.
            wiz.Find("#wizard-skip-step-2").Click();
            wiz.WaitForElement("#wizard-errors");
            Assert.That(wiz.FindAll("#wizard-step-2"), Has.Count.EqualTo(1));
            Assert.That(wiz.FindAll("#wizard-step-5"), Is.Empty);

            // Save a custom server name and advance directly to Step 3 (Safety & Done).
            wiz.Find("#wizard-brand-name").Input("Lorencia Realm");
            wiz.Find("#wizard-next-2").Click();
            wiz.WaitForElement("#wizard-step-5");
            Assert.That(wiz.Find("#wizard-step-5-title").TextContent, Does.Contain("3").And.Contain("3"));
            Assert.That(wiz.FindAll("#wizard-summary-list li"), Has.Count.EqualTo(2));
            Assert.That(wiz.Find("#wizard-online-only-note"), Is.Not.Null);
            Assert.That(wiz.Find("#wizard-online-address-btn"), Is.Not.Null);
            Assert.That(wiz.Find("#wizard-online-google-btn"), Is.Not.Null);
            Assert.That(wiz.Find("#wizard-launchpad-tunnel-btn").GetAttribute("href"), Is.EqualTo("domain-https"));

            // Complete setup without touching Address/Email or Player Google.
            wiz.Find("#wizard-complete-btn").Click();
        }

        var completed = host.WizardService.LoadChecklist();
        Assert.That(completed.WizardCompleted, Is.True);
        Assert.That(completed.ShouldAutoOpenOnFirstRun, Is.False);
        Assert.That(completed.ShouldPromptWizard, Is.False);

        // Reopening /finish-setup after completion shows all 5 steps with the saved server name filled in.
        using (var reopenCtx = this.CreateWizardContext(host))
        {
            var reopen = reopenCtx.Render<FinishSetup>();
            Assert.That(reopen.FindAll("#wizard-stepper button"), Has.Count.EqualTo(5));
            reopen.Find("#wizard-step-tab-2").Click();
            reopen.WaitForElement("#wizard-step-2");
            Assert.That(reopen.Find("#wizard-brand-name").GetAttribute("value"), Is.EqualTo("Lorencia Realm"));
        }
    }

    /// <summary>
    /// Verifies Step 2 keeps a host's already-entered custom name filled in, clears default names
    /// (<c>HenryN Mu Online</c> and <c>HNMO</c>) to empty, and allows skipping Step 2 once a custom name is saved.
    /// </summary>
    [Test]
    public void Step2PreFillsCustomServerNameAndClearsDefaultNames()
    {
        foreach (var defaultCandidate in new[] { HostBrandSettings.DefaultName, "HNMO" })
        {
            var host = this.CreateHarness();
            using (var ctx = host.Persistence.CreateNewContext())
            {
                var gameConfig = ctx.GetByIdAsync<GameConfiguration>(
                    host.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
                var plugin = ctx.CreateNew<PlugInConfiguration>();
                plugin.TypeId = typeof(GameNamePlugIn).GUID;
                plugin.IsActive = true;
                plugin.SetConfiguration(new GameNameConfiguration { Name = defaultCandidate }, null);
                gameConfig.PlugInConfigurations.Add(plugin);
                ctx.SaveChangesAsync().GetAwaiter().GetResult();
            }

            using var wizCtx = this.CreateWizardContext(host);
            wizCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
            var wiz = wizCtx.Render<FinishSetup>();
            Assert.That(wiz.Find("#wizard-brand-name").GetAttribute("value") ?? string.Empty, Is.Empty);
        }

        var customHost = this.CreateHarness();
        using (var ctx = customHost.Persistence.CreateNewContext())
        {
            var gameConfig = ctx.GetByIdAsync<GameConfiguration>(
                customHost.Configurations.GetOwnerAsync().AsTask().GetAwaiter().GetResult().GetId()).GetAwaiter().GetResult()!;
            var plugin = ctx.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.SetConfiguration(new GameNameConfiguration { Name = "Atlans Classic" }, null);
            gameConfig.PlugInConfigurations.Add(plugin);
            ctx.SaveChangesAsync().GetAwaiter().GetResult();
        }

        using (var wizCtx = this.CreateWizardContext(customHost))
        {
            wizCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
            var wiz = wizCtx.Render<FinishSetup>();
            Assert.That(wiz.Find("#wizard-brand-name").GetAttribute("value"), Is.EqualTo("Atlans Classic"));

            // With an already-saved custom name, wizard-skip-step-2 is allowed to advance to Step 3 (Safety & Done).
            wiz.Find("#wizard-skip-step-2").Click();
            wiz.WaitForElement("#wizard-step-5");
        }
    }

    /// <summary>
    /// Verifies a 1.0.9 completed checklist stays complete and never auto-opens setup again,
    /// and that an old host still using the default name sees a non-blocking Dashboard prompt with the input field.
    /// </summary>
    [Test]
    public void Legacy109CompletedChecklistStaysCompleteAndDefaultNameShowsNonBlockingDashboardPrompt()
    {
        var host = this.CreateHarness();
        var legacy109Row = new HnmoFeatureRow(
            SetupWizardService.ChecklistFeature,
            SetupWizardService.ChecklistScope,
            """{"GameName":false,"WebAddress":true,"Seasons":true,"Payments":false,"Email":false,"Safety":true,"WizardCompleted":true,"CurrentStep":5}""",
            DateTime.UtcNow,
            null);
        host.ChecklistBackend.UpsertBatch([legacy109Row], []);

        var loaded = host.WizardService.LoadChecklist();
        Assert.That(loaded.WizardCompleted, Is.True);
        Assert.That(loaded.ShouldPromptWizard, Is.False);
        Assert.That(loaded.ShouldAutoOpenOnFirstRun, Is.False);

        using var dashCtx = this.CreateDashboardContext(host);
        dashCtx.Services.AddSingleton<IHostSettingsService>(host.HostSettingsService);
        var nav = dashCtx.Services.GetRequiredService<NavigationManager>();
        var dash = dashCtx.Render<Index>();

        // Stays on Dashboard (never auto-opens /finish-setup) and shows non-blocking server name prompt.
        Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
        Assert.That(dash.Find("#finish-setup-done"), Is.Not.Null);
        Assert.That(dash.Find("#dashboard-default-server-name-prompt"), Is.Not.Null);

        // Rejects default "HNMO", accepts custom name, and hides the prompt.
        dash.Find("#dashboard-server-name-input").Input("HNMO");
        dash.Find("#dashboard-server-name-save").Click();
        dash.WaitForElement("#dashboard-server-name-error");

        dash.Find("#dashboard-server-name-input").Input("Noria Forever");
        dash.Find("#dashboard-server-name-save").Click();
        dash.WaitForAssertion(() => Assert.That(dash.FindAll("#dashboard-default-server-name-prompt"), Is.Empty));
    }

    /// <summary>Verifies that finishing the setup wizard is refused when the default server name has not been changed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public void FinishSetup_RefusesCompletion_WhenDefaultServerNameIsUnchanged()
    {
        var host = this.CreateHarness();
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=5");
        var cut = context.Render<FinishSetup>();
        cut.WaitForElement("#wizard-complete-btn");

        cut.Find("#wizard-complete-btn").Click();

        cut.WaitForElement("#wizard-errors");
        Assert.That(cut.Find("#wizard-errors").TextContent, Does.Contain("HenryN Mu Online"));
        Assert.That(host.WizardService.LoadChecklist().WizardCompleted, Is.False);

        // Button inside #wizard-errors returns the host directly to Step 2 (Brand).
        cut.Find("#wizard-errors-back-to-step-2").Click();
        cut.WaitForElement("#wizard-brand-name");

        // Skipping the entire setup still remains possible with the default name.
        cut.Find("#wizard-skip-btn").Click();
        Assert.That(host.WizardService.LoadChecklist().WizardDismissed, Is.True);
    }

    /// <summary>Verifies Step 2 shows the chosen preset and default season descriptions in EN and VI.</summary>
    [Test]
    public void Step2ShowsSelectedPresetDescriptionsInEnAndVi()
    {
        var host = this.CreateHarness();
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var cut = context.Render<FinishSetup>();

        // In 3-step mode, only difficulty is shown on Step 2; shop & default season are in full mode only.
        Assert.That(cut.FindAll("#wizard-difficulty-preset"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#wizard-shop-preset"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-default-season"), Is.Empty);

        var diff = ConfigHelperPresetService.ProgressionPresets[0];
        cut.Find("#wizard-difficulty-preset").Change(diff.Id);
        Assert.That(cut.Find("#wizard-difficulty-description").TextContent, Is.EqualTo(diff.DescriptionEn));

        // Full 5-step mode shows all three dropdowns and their descriptions.
        cut.Find("#wizard-open-full-btn").Click();
        var shop = ConfigHelperPresetService.ShopVipPresets[0];
        cut.Find("#wizard-shop-preset").Change(shop.Id);
        cut.Find("#wizard-default-season").Change("s9");
        Assert.That(cut.Find("#wizard-shop-description").TextContent, Is.EqualTo(shop.DescriptionEn));
        Assert.That(cut.Find("#wizard-default-season-description").TextContent, Does.Contain("Season 9"));
    }

    /// <summary>
    /// Proves that <see cref="SetupWizardService.ApplyInitialChoicesAsync"/> writes difficulty and shop presets
    /// only through the current season's <see cref="IPersistenceContextProvider"/>, leaving other running seasons untouched.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ApplyInitialChoicesWritesDifficultyAndShopOnlyToCurrentSeasonsPersistenceAsync()
    {
        var seasonA = this.CreateHarness();
        var seasonB = this.CreateHarness();
        foreach (var harness in new[] { seasonA, seasonB })
        {
            using var setup = harness.Persistence.CreateNewContext();
            var cfg = await setup.GetByIdAsync<GameConfiguration>(
                (await harness.Configurations.GetOwnerAsync().ConfigureAwait(false)).GetId()).ConfigureAwait(false);
            cfg!.ExperienceRate = 1.0f;
            foreach (var (typeId, json) in new[]
            {
                (typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID, JsonSerializer.Serialize(new HNMO.GameLogic.PlugIns.GameplayRules.RateTuningConfiguration())),
                (typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID, JsonSerializer.Serialize(new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration())),
            })
            {
                var p = setup.CreateNew<PlugInConfiguration>();
                p.TypeId = typeId;
                p.IsActive = true;
                p.CustomConfiguration = json;
                cfg!.PlugInConfigurations.Add(p);
            }

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var contextA = this.CreateWizardContext(seasonA);
        var wizardA = contextA.Services.GetRequiredService<ISetupWizardService>();

        var prog = ConfigHelperPresetService.ProgressionPresets[^1];
        var errors = await wizardA.ApplyInitialChoicesAsync(prog.Id, string.Empty, string.Empty, isVi: false).ConfigureAwait(false);
        Assert.That(errors, Is.Empty);

        using var checkA = seasonA.Persistence.CreateNewContext();
        using var checkB = seasonB.Persistence.CreateNewContext();
        var aConfig = (await checkA.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var bConfig = (await checkB.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        Assert.That(aConfig.ExperienceRate, Is.Not.EqualTo(1.0f));
        Assert.That(bConfig.ExperienceRate, Is.EqualTo(1.0f));
    }

    /// <summary>Proves difficulty is applied to multiple seasons (including a later start), bots/templates do not block it, real players/host changes skip it, and the last step shows the skipped notice.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ApplyInitialChoicesSkipsSeasonsWithPlayersOrHostChangesAndAppliesOnceAsync()
    {
        var prog = ConfigHelperPresetService.ProgressionPresets[^1];

        static async Task SeedPluginsAsync(TestHarness harness)
        {
            using var s = harness.Persistence.CreateNewContext();
            var c = await s.GetByIdAsync<GameConfiguration>(
                (await harness.Configurations.GetOwnerAsync().ConfigureAwait(false)).GetId()).ConfigureAwait(false);
            foreach (var (typeId, json) in new[]
            {
                (typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID, JsonSerializer.Serialize(new HNMO.GameLogic.PlugIns.GameplayRules.RateTuningConfiguration())),
                (typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID, JsonSerializer.Serialize(new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration())),
            })
            {
                var p = s.CreateNew<PlugInConfiguration>();
                p.TypeId = typeId;
                p.IsActive = true;
                p.CustomConfiguration = json;
                c!.PlugInConfigurations.Add(p);
            }

            await s.SaveChangesAsync().ConfigureAwait(false);
        }

        // 1. Only bots and templates -> difficulty IS applied.
        var onlyBots = this.CreateHarness();
        await SeedPluginsAsync(onlyBots).ConfigureAwait(false);
        using (var setup = onlyBots.Persistence.CreateNewContext())
        {
            var cfg = await setup.GetByIdAsync<GameConfiguration>(
                (await onlyBots.Configurations.GetOwnerAsync().ConfigureAwait(false)).GetId()).ConfigureAwait(false);
            cfg!.ExperienceRate = 1.0f;
            var botAcc = setup.CreateNew<HNMO.DataModel.Entities.Account>();
            botAcc.LoginName = "bot1";
            botAcc.IsBot = true;
            var botChar = setup.CreateNew<HNMO.DataModel.Entities.Character>();
            botChar.Name = "BotOne";
            botAcc.Characters.Add(botChar);

            var tmplAcc = setup.CreateNew<HNMO.DataModel.Entities.Account>();
            tmplAcc.LoginName = "tmpl1";
            tmplAcc.IsTemplate = true;
            var tmplChar = setup.CreateNew<HNMO.DataModel.Entities.Character>();
            tmplChar.Name = "TemplateOne";
            tmplAcc.Characters.Add(tmplChar);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = this.CreateWizardContext(onlyBots))
        {
            var wizard = ctx.Services.GetRequiredService<ISetupWizardService>();
            var errors = await wizard.ApplyInitialChoicesAsync(prog.Id, string.Empty, string.Empty, isVi: false).ConfigureAwait(false);
            Assert.That(errors, Is.Empty);
        }

        using (var check = onlyBots.Persistence.CreateNewContext())
        {
            var cfg = (await check.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(cfg.ExperienceRate, Is.Not.EqualTo(1.0f));
        }

        // 2. Second season starting later picks up PendingDifficultyPresetId and keeps both marks in shared checklist.
        var sharedPath = Path.Combine(this._tempDir.FullName, "shared-multi-season-checklist.json");
        var seasonOne = this.CreateHarness();
        var seasonTwo = this.CreateHarness();
        await SeedPluginsAsync(seasonOne).ConfigureAwait(false);
        await SeedPluginsAsync(seasonTwo).ConfigureAwait(false);
        var checklistOne = new SetupWizardService(
            this.CreateWizardContext(seasonOne).Services,
            checklistBackendOverride: seasonOne.ChecklistBackend,
            sharedChecklistPath: sharedPath);
        await checklistOne.ApplyInitialChoicesAsync(prog.Id, string.Empty, string.Empty, isVi: false).ConfigureAwait(false);

        // Simulate second season starting later (mark a distinct season key in shared checklist, then apply pending).
        var sharedState = checklistOne.LoadChecklist();
        sharedState.DifficultyAppliedSeasons.Remove("s9");
        sharedState.DifficultyAppliedSeasons.Add("s6");
        checklistOne.SaveChecklist(sharedState);

        var prevSeason = Environment.GetEnvironmentVariable("HNMO_SEASON");
        try
        {
            var checklistTwo = new SetupWizardService(
                this.CreateWizardContext(seasonTwo).Services,
                checklistBackendOverride: seasonTwo.ChecklistBackend,
                sharedChecklistPath: sharedPath);
            // Since current process is s6 unless overridden, remove current season to simulate second season startup.
            var st = checklistTwo.LoadChecklist();
            st.DifficultyAppliedSeasons.Remove(HnmoSeasonInstance.Current);
            checklistTwo.SaveChecklist(st);

            var pendingErrors = await checklistTwo.ApplyPendingDifficultyForCurrentSeasonAsync().ConfigureAwait(false);
            Assert.That(pendingErrors, Is.Empty);
            using var checkTwo = seasonTwo.Persistence.CreateNewContext();
            var cfgTwo = (await checkTwo.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(cfgTwo.ExperienceRate, Is.Not.EqualTo(1.0f));
            Assert.That(checklistTwo.LoadChecklist().DifficultyAppliedSeasons, Does.Contain("s6"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_SEASON", prevSeason);
        }

        // 3. One real character -> left untouched AND skipped notice shows on the last step.
        var withPlayers = this.CreateHarness();
        using (var setup = withPlayers.Persistence.CreateNewContext())
        {
            var cfg = await setup.GetByIdAsync<GameConfiguration>(
                (await withPlayers.Configurations.GetOwnerAsync().ConfigureAwait(false)).GetId()).ConfigureAwait(false);
            cfg!.ExperienceRate = 1.0f;
            var realAcc = setup.CreateNew<HNMO.DataModel.Entities.Account>();
            realAcc.LoginName = "player1";
            realAcc.IsBot = false;
            realAcc.IsTemplate = false;
            var ch = setup.CreateNew<HNMO.DataModel.Entities.Character>();
            ch.Name = "PlayerOne";
            realAcc.Characters.Add(ch);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = this.CreateWizardContext(withPlayers))
        {
            var wizard = ctx.Services.GetRequiredService<ISetupWizardService>();
            var errors = await wizard.ApplyInitialChoicesAsync(prog.Id, string.Empty, string.Empty, isVi: false).ConfigureAwait(false);
            Assert.That(errors, Is.Empty);
            Assert.That(wizard.LoadChecklist().DifficultySkippedReasons, Is.Not.Empty);

            ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=5");
            var cut = ctx.Render<FinishSetup>();
            cut.WaitForElement("#wizard-difficulty-skipped-note");
            Assert.That(cut.Find("#wizard-difficulty-skipped-note").TextContent, Does.Contain("has players"));
        }

        using (var check = withPlayers.Persistence.CreateNewContext())
        {
            var cfg = (await check.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(cfg.ExperienceRate, Is.EqualTo(1.0f));
        }

        // 4. Host-changed season (ExperienceRate != 1.0f) -> left untouched.
        var hostChanged = this.CreateHarness();
        using (var setup = hostChanged.Persistence.CreateNewContext())
        {
            var cfg = await setup.GetByIdAsync<GameConfiguration>(
                (await hostChanged.Configurations.GetOwnerAsync().ConfigureAwait(false)).GetId()).ConfigureAwait(false);
            cfg!.ExperienceRate = 7.5f;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = this.CreateWizardContext(hostChanged))
        {
            var wizard = ctx.Services.GetRequiredService<ISetupWizardService>();
            var errors = await wizard.ApplyInitialChoicesAsync(prog.Id, string.Empty, string.Empty, isVi: false).ConfigureAwait(false);
            Assert.That(errors, Is.Empty);
        }

        using (var check = hostChanged.Persistence.CreateNewContext())
        {
            var cfg = (await check.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(cfg.ExperienceRate, Is.EqualTo(7.5f));
        }
    }

    private static ServiceProvider CreateFirstAccountServices(ISetupWizardService wizardService)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IAdminUserRepository, InMemoryAdminUserRepository>();
        services.AddSingleton<IApiKeyRepository, InMemoryApiKeyRepository>();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AdminPanelAuthOptions()));
        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddSingleton<AdminUserAvailabilityService>();
        services.AddSingleton<AdminPanelSetupMode>();
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(provider => provider.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>(options =>
            {
                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
            })
            .AddDefaultTokenProviders();
        services.AddSingleton(provider => new FirstHostAccountService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IAdminUserRepository>(),
            provider.GetRequiredService<AdminUserAvailabilityService>(),
            provider.GetRequiredService<AdminPanelSetupMode>(),
            provider.GetRequiredService<ILogger<FirstHostAccountService>>(),
            apiKeys: provider.GetRequiredService<IApiKeyRepository>()));
        services.AddSingleton(wizardService);
        return services.BuildServiceProvider();
    }

    private static DefaultHttpContext CreateLoopbackJsonContext(IServiceProvider services)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = services,
        };
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Host = new HostString("127.0.0.1:8095");
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static void SetCultures(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private TestHarness CreateHarness(
        bool isHostComputer = true,
        bool hubLinked = false,
        bool paidLicense = false,
        ISetupWizardBrandAdapter? brandAdapter = null,
        ISetupWizardHubLinkAdapter? hubAdapter = null,
        ISetupWizardSeasonsAdapter? seasonsAdapter = null,
        ISetupWizardPlayerGoogleTester? playerGoogleTester = null,
        ISetupWizardReachabilityProber? reachabilityProber = null)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration ownerConfig;
        using (var init = persistence.CreateNewContext())
        {
            ownerConfig = init.CreateNew<GameConfiguration>();
            init.SaveChangesAsync().GetAwaiter().GetResult();
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(ownerConfig);
        dataSource.Setup(c => c.InvalidateAsync()).Returns(ValueTask.CompletedTask);

        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var pluginOps = new PluginWriteOperations(
            persistence,
            dataSource.Object,
            plugInManager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        var mailState = new HnmoStateStore(Path.Combine(this._tempDir.FullName, $"state-{Guid.NewGuid():N}.json"));
        var mailStore = new WebsiteMailSettingsStore(mailState, DataProtectionProvider.Create(this._tempDir));
        var mailSender = new FakeConfirmationMail();
        var hostSettings = new FakeHostSettingsService(paidLicense);
        var checklistBackend = new InMemoryHnmoPlayerStateRowBackend();

        var resolvedHubAdapter = hubAdapter ?? (hubLinked ? new FakeHubLinkAdapter(linkedInitially: true) : null);

        var builder = new ServiceCollection();
        builder.AddSingleton<IPersistenceContextProvider>(persistence);
        builder.AddSingleton(dataSource.Object);
        builder.AddSingleton(pluginOps);
        builder.AddSingleton(mailStore);
        builder.AddSingleton<IWebsiteConfirmationMail>(mailSender);
        builder.AddSingleton<IHostSettingsService>(hostSettings);
        if (brandAdapter is not null)
        {
            builder.AddSingleton(brandAdapter);
        }

        if (resolvedHubAdapter is not null)
        {
            builder.AddSingleton(resolvedHubAdapter);
        }

        if (seasonsAdapter is not null)
        {
            builder.AddSingleton(seasonsAdapter);
        }

        if (playerGoogleTester is not null)
        {
            builder.AddSingleton(playerGoogleTester);
        }

        if (reachabilityProber is not null)
        {
            builder.AddSingleton(reachabilityProber);
        }

        var innerProvider = builder.BuildServiceProvider();
        var wizardService = new SetupWizardService(innerProvider, NullLogger<SetupWizardService>.Instance, checklistBackend);

        return new TestHarness(
            persistence,
            dataSource.Object,
            pluginOps,
            mailStore,
            mailSender,
            hostSettings,
            checklistBackend,
            wizardService,
            brandAdapter,
            resolvedHubAdapter,
            seasonsAdapter,
            playerGoogleTester,
            isHostComputer);
    }

    private BunitContext CreateWizardContext(TestHarness harness)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddAdministratorAuthorization();

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = harness.IsHostComputer
            ? IPAddress.Loopback
            : IPAddress.Parse("203.0.113.42");
        httpContext.Request.Host = harness.IsHostComputer
            ? new HostString("localhost", 1234)
            : new HostString("play.phoenix.invalid", 8080);
        var httpAccessor = new Mock<IHttpContextAccessor>();
        httpAccessor.Setup(a => a.HttpContext).Returns(httpContext);

        context.Services.AddSingleton<IHttpContextAccessor>(httpAccessor.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(harness.Persistence);
        context.Services.AddSingleton(harness.Configurations);
        context.Services.AddSingleton(harness.PluginOps);
        context.Services.AddSingleton(harness.MailStore);
        context.Services.AddSingleton<IWebsiteConfirmationMail>(harness.MailSender);
        context.Services.AddSingleton<IHostSettingsService>(harness.HostSettingsService);
        context.Services.AddSingleton<ISetupWizardService>(harness.WizardService);
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        if (harness.BrandAdapter is not null)
        {
            context.Services.AddSingleton(harness.BrandAdapter);
        }

        if (harness.HubAdapter is not null)
        {
            context.Services.AddSingleton(harness.HubAdapter);
        }

        if (harness.SeasonsAdapter is not null)
        {
            context.Services.AddSingleton(harness.SeasonsAdapter);
        }

        if (harness.PlayerGoogleTester is not null)
        {
            context.Services.AddSingleton(harness.PlayerGoogleTester);
        }

        return context;
    }

    private BunitContext CreateDashboardContext(TestHarness harness)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddAdministratorAuthorization();
        context.ComponentFactories.AddStub<HostOverviewPanel>();

        var serverProvider = TestServers.CreateProvider(
            TestServers.Create(ServerType.GameServer, ServerState.Started, 10),
            TestServers.Create(ServerType.ConnectServer, ServerState.Started, 20));

        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccountStatistics(10, 2, 1, 100));

        var guildContext = new Mock<IGuildServerContext>();
        guildContext.Setup(c => c.GetGuildStatisticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new GuildStatistics(2, 1));

        var dbProvider = new Mock<IMigratableDatabaseContextProvider>();
        dbProvider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        dbProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        dbProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var plugInManager = new PlugInManager([], NullLoggerFactory.Instance, null, null);

        context.Services.AddSingleton(serverProvider);
        context.Services.AddSingleton(new OnlinePlayerHistory(serverProvider, NullLogger<OnlinePlayerHistory>.Instance));
        context.Services.AddSingleton(harness.Configurations);
        context.Services.AddSingleton(Mock.Of<ILoginServer>());
        context.Services.AddSingleton<IAdminReadModel, TestReadModel>();
        context.Services.AddAdminReadOperations();
        context.Services.AddSingleton(dbProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(dbProvider.Object);
        context.Services.AddSingleton(new DataUpdateService(dbProvider.Object, plugInManager));
        context.Services.AddSingleton(new CastleSiegeManagementService(serverProvider));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton<ISetupWizardService>(harness.WizardService);
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        return context;
    }

    private sealed record TestHarness(
        InMemoryPersistenceContextProvider Persistence,
        IDataSource<GameConfiguration> Configurations,
        PluginWriteOperations PluginOps,
        WebsiteMailSettingsStore MailStore,
        FakeConfirmationMail MailSender,
        FakeHostSettingsService HostSettingsService,
        InMemoryHnmoPlayerStateRowBackend ChecklistBackend,
        SetupWizardService WizardService,
        ISetupWizardBrandAdapter? BrandAdapter,
        ISetupWizardHubLinkAdapter? HubAdapter,
        ISetupWizardSeasonsAdapter? SeasonsAdapter,
        ISetupWizardPlayerGoogleTester? PlayerGoogleTester,
        bool IsHostComputer);

    private sealed class FakeHostSettingsService : IHostSettingsService
    {
        private readonly bool _paidLicense;
        private HostSettings _current = new()
        {
            PublicAddress = "localhost",
            WebPort = 8080,
            AdminPort = 1234,
            ConnectServerPort = 44405,
            DatabasePort = 5432,
        };

        public FakeHostSettingsService(bool paidLicense = false)
        {
            this._paidLicense = paidLicense;
        }

        public int SaveCount { get; private set; }

        public HostSettings? SavedSettings { get; private set; }

        public string SettingsFilePath => "host-settings.json";

        public HostSettings Load() => this._current;

        public void ReplaceCurrent(HostSettings settings) => this._current = settings;

        public IReadOnlyList<string> Validate(HostSettings settings, IReadOnlySet<int>? initialPorts = null) => [];

        public Task SaveAsync(HostSettings settings, string? newAdminPassword = null, CancellationToken cancellationToken = default)
        {
            this._current = settings;
            this.SavedSettings = settings;
            this.SaveCount++;
            return Task.CompletedTask;
        }

        public LicenseStatusInfo GetLicenseStatus(string? path = null) => this._paidLicense
            ? new(500, "Paid plan", "TEST-MACHINE", "server-plan.hnmo", true, IsValid: true, Licensee: "PaidHost")
            : new(10, "Free", "TEST-MACHINE", "server-plan.hnmo", false);

        public LicenseStatusInfo CheckLicense(byte[] bytes) => this.GetLicenseStatus();

        public LicenseStatusInfo ApplyLicense(string? path) => this.GetLicenseStatus(path);

        public Task SaveLicenseAsync(byte[] content, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeConfirmationMail : IWebsiteConfirmationMail
    {
        public bool ShouldThrow { get; set; }

        public string? LastRecipient { get; private set; }

        public Task SendAsync(string address, string code, string language, CancellationToken cancellationToken)
        {
            if (this.ShouldThrow)
            {
                throw new SmtpException("Simulated SMTP relay refusal.");
            }

            this.LastRecipient = address;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeBrandAdapter : ISetupWizardBrandAdapter
    {
        public int SaveCalls { get; private set; }

        public SetupWizardBrandDraft? SavedDraft { get; private set; }

        public Task<SetupWizardBrandDraft> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SetupWizardBrandDraft
            {
                Name = "Initial Adapter Brand",
                ShortDescription = "Initial",
                HasUnifiedBrandAdapter = true,
            });

        public Task<IReadOnlyList<string>> SaveAsync(SetupWizardBrandDraft draft, bool isVi, CancellationToken cancellationToken = default)
        {
            this.SaveCalls++;
            this.SavedDraft = draft;
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private sealed class FakeHubLinkAdapter : ISetupWizardHubLinkAdapter
    {
        private bool _linked;

        public FakeHubLinkAdapter(bool linkedInitially = false)
        {
            this._linked = linkedInitially;
        }

        public bool CompleteOnNextPoll { get; set; }

        public int GetStatusCalls { get; private set; }

        public string? NextStartUrl { get; set; }

        public Task<SetupWizardHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            this.GetStatusCalls++;
            return Task.FromResult(this.CurrentStatus());
        }

        public Task<SetupWizardHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SetupWizardHubLinkStartResult(
                Started: true,
                SessionId: "sess-123",
                StartUrl: this.NextStartUrl ?? $"{Uri.UriSchemeHttps}://hub.example.invalid/link/sess-123",
                RetryAfterSeconds: 10));

        public Task<SetupWizardHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            if (this.CompleteOnNextPoll)
            {
                this._linked = true;
                return Task.FromResult(new SetupWizardHubLinkPollResult("linked", 0, this.CurrentStatus()));
            }

            return Task.FromResult(new SetupWizardHubLinkPollResult("pending", 10));
        }

        public Task<SetupWizardHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default)
        {
            this._linked = false;
            return Task.FromResult(new SetupWizardHubLinkUnlinkResult(true));
        }

        private SetupWizardHubLinkStatus CurrentStatus() => this._linked
            ? new SetupWizardHubLinkStatus(true, "h***@example.invalid", "acct-1", ["google"], DateTimeOffset.UtcNow, "linked", true)
            : new SetupWizardHubLinkStatus(false, null, null, [], null, "unlinked", true);
    }

    private sealed class FakeSeasonsAdapter : ISetupWizardSeasonsAdapter
    {
        public SetupWizardSeasonsDraft? LastSavedDraft { get; private set; }

        public Task<SetupWizardSeasonsDraft> LoadAsync(
            SetupWizardChecklistState checklist,
            SetupWizardHubLinkStatus hubLink,
            bool isHostComputer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SetupWizardSeasonsDraft
            {
                IsHostComputer = isHostComputer,
                HubLinked = hubLink.IsLinked,
                SupportsSeasonSixToggle = true,
                SeasonSixEnabled = true,
                ClassicEnabled = checklist.ClassicSelected,
            });

        public Task<IReadOnlyList<string>> SaveAsync(
            SetupWizardSeasonsDraft draft,
            SetupWizardChecklistState checklist,
            bool isVi,
            CancellationToken cancellationToken = default)
        {
            this.LastSavedDraft = draft;
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private sealed class FakePlayerGoogleTester : ISetupWizardPlayerGoogleTester
    {
        public Task<SetupWizardPlayerGoogleTestResult> TestAsync(
            SetupWizardPlayerGoogleDraft draft,
            SetupWizardNetworkAndMailDraft network,
            bool isVi,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SetupWizardPlayerGoogleTestResult(
                true,
                $"Tested own Client ID {draft.ClientId} cleanly without Hub.",
                $"Đã kiểm tra Client ID riêng {draft.ClientId} mà không dùng Hub."));
    }

    private sealed class FakeReachabilityProber : ISetupWizardReachabilityProber
    {
        public string? LastAddress { get; private set; }

        public Task<SetupWizardAddressCheckResult> CheckAsync(
            string publicAddress,
            int webPort,
            IReadOnlyList<(string SeasonKey, string Label, int Port)> seasonPorts,
            bool isVi,
            CancellationToken cancellationToken = default)
        {
            this.LastAddress = publicAddress;
            var results = seasonPorts
                .Select(p => new SetupWizardPortCheckResult(p.SeasonKey, p.Label, p.Port, true, $"Port {p.Port} is open.", $"Cổng {p.Port} đang mở."))
                .ToList();
            return Task.FromResult(new SetupWizardAddressCheckResult(
                publicAddress,
                WebsiteReachable: true,
                WebsitePort: webPort,
                Blocked: false,
                SummaryEn: $"Website (:{webPort}) and {results.Count} season port(s) reachable.",
                SummaryVi: $"Website (:{webPort}) và {results.Count} cổng season kết nối tốt.",
                SeasonPorts: results));
        }
    }
}
