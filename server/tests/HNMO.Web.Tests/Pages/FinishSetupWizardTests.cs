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
        var dashboardGroup = AdminNavCatalog.Groups.First(g => g.Id == "dashboard");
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

        // Valid name and description save and advance to Step 3.
        cut.Find("#wizard-brand-name").Input("Phoenix MU");
        cut.Find("#wizard-brand-description").Input("Classic & modern community server.");
        cut.Find("#wizard-next-2").Click();
        cut.WaitForElement("#wizard-step-3");

        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.GameName, Is.True);
        Assert.That(checklist.CurrentStep, Is.EqualTo(3));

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

        // Standard Dashboard render without pending first-run marker keeps #finish-setup-checklist visible with 5-step CTA.
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Launch setup wizard"));
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("0 / 5"));
            Assert.That(dash.Find("#finish-setup-wizard-cta").TextContent, Does.Contain("5-step"));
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

        // Re-open wizard without step query -> resumes on persisted Step 3, jump to Step 5, click Complete.
        using (var wizCtx = this.CreateWizardContext(host))
        {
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
            Assert.That(dash.Find("#finish-setup-later").TextContent, Does.Contain("optional"));
            Assert.That(dash.Find("#chk-safety").HasAttribute("checked"), Is.False);
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Review setup"));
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
            wizCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=5");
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
            Assert.That(checklist.TextContent, Does.Contain("2 / 5"));
            Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.True);
            Assert.That(dash.Find("#chk-web-address").HasAttribute("checked"), Is.True);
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

        // Toggle #chk-safety ON -> hinted items stay checked (2 / 5 -> 3 / 5).
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("2 / 5"));

            dash.Find("#chk-safety").Change(true);
            dash.WaitForAssertion(() =>
            {
                Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("3 / 5"));
                Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.True);
                Assert.That(dash.Find("#chk-web-address").HasAttribute("checked"), Is.True);
                Assert.That(dash.Find("#chk-safety").HasAttribute("checked"), Is.True);
            });

            // Explicitly uncheck hinted #chk-game-name -> drops to 2 / 5 immediately.
            dash.Find("#chk-game-name").Change(false);
            dash.WaitForAssertion(() =>
            {
                Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("2 / 5"));
                Assert.That(dash.Find("#chk-game-name").HasAttribute("checked"), Is.False);
            });
        }

        // Reloading Dashboard preserves the uncheck of hinted #chk-game-name.
        using (var reloadCtx = this.CreateDashboardContext(host))
        {
            var reloaded = reloadCtx.Render<Index>();
            Assert.That(reloaded.Find("#finish-setup-checklist").TextContent, Does.Contain("2 / 5"));
            Assert.That(reloaded.Find("#chk-game-name").HasAttribute("checked"), Is.False);
            Assert.That(reloaded.Find("#chk-web-address").HasAttribute("checked"), Is.True);
            Assert.That(reloaded.Find("#chk-safety").HasAttribute("checked"), Is.True);

            // Re-checking removes the dismissal and stays checked on reload.
            reloaded.Find("#chk-game-name").Change(true);
            reloaded.WaitForAssertion(() => Assert.That(reloaded.Find("#finish-setup-checklist").TextContent, Does.Contain("3 / 5")));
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
                SummaryVi: $"Website (:{webPort}) và {results.Count} cổng mùa giải kết nối tốt.",
                SeasonPorts: results));
        }
    }
}
