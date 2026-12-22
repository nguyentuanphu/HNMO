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
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Index = HNMO.Web.AdminPanel.Pages.Index;

/// <summary>
/// Targeted bUnit and service tests for the post-login <see cref="FinishSetup"/> wizard
/// (<c>/finish-setup</c>), bilingual EN/VI localization, Hub-link &amp; 4-season rules,
/// adapter seams, and Dashboard <see cref="Index"/> checklist synchronization.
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
    /// explicit <c>title</c> attributes on every button, and zero forbidden licence words.
    /// </summary>
    [Test]
    public void BilingualLocalizationPageHelpAndButtonTitleGuardsPassOnAllSteps()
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
            Assert.That(cut.FindAll("#wizard-stepper button"), Has.Count.EqualTo(3));
            Assert.That(cut.Markup, Does.Contain("role=\"note\"").Or.Contain("page-help").Or.Contain("PageHelp").Or.Contain("data-bs-toggle"));

            for (var step = 1; step <= 3; step++)
            {
                cut.Find($"#wizard-step-tab-{step}").Click();
                cut.WaitForElement($"#wizard-step-{step}");

                if (step == 2 && cut.FindAll("#wizard-player-google-enable-btn").Count > 0)
                {
                    Assert.That(cut.Find("#wizard-step-2-title").TextContent, Does.Contain(cultureName == "vi-VN" ? "Ai có thể chơi" : "Who can play"));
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
        Assert.That(wizardNav.DescriptionEn, Does.Contain("3-step"));
        Assert.That(wizardNav.DescriptionVi, Does.Contain("3 bước"));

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
    /// Verifies Step 1 brand validation, saving to <see cref="GameNamePlugIn"/>, linking to <c>host-profile</c>
    /// (not broken <c>game-name</c>), advancing to Step 2, and updating checklist <c>GameName</c>.
    /// </summary>
    [Test]
    public void Step1BrandValidatesSavesLinksToHostProfileAndSyncsChecklist()
    {
        var host = this.CreateHarness();
        using var context = this.CreateWizardContext(host);
        var cut = context.Render<FinishSetup>();

        var brandLink = cut.Find("#wizard-brand-link");
        Assert.That(brandLink.GetAttribute("href"), Is.EqualTo("host-profile"));

        // Optional email starts OFF and collapsed by default.
        Assert.That(cut.FindAll("#wizard-email-body"), Is.Empty);

        // Single public address field replaces separate WebPort / GameAddress inputs.
        Assert.That(cut.Find("#wizard-public-address"), Is.Not.Null);
        Assert.That(cut.FindAll("#wizard-web-port"), Is.Empty);
        Assert.That(cut.FindAll("#wizard-game-address"), Is.Empty);

        // Invalid '<' rejected and checklist stays false.
        cut.Find("#wizard-brand-name").Input("Bad<Name>");
        cut.Find("#wizard-save-step-1").Click();
        cut.WaitForElement("#wizard-errors");
        Assert.That(host.WizardService.LoadChecklist().GameName, Is.False);

        // Valid name and description save and advance to Step 2.
        cut.Find("#wizard-brand-name").Input("Phoenix MU");
        cut.Find("#wizard-brand-description").Input("Classic & modern community server.");
        cut.Find("#wizard-next-1").Click();
        cut.WaitForElement("#wizard-step-2");

        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.GameName, Is.True);
        Assert.That(checklist.WebAddress, Is.True);
        Assert.That(checklist.Email, Is.False);
        Assert.That(checklist.CurrentStep, Is.EqualTo(2));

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
    /// Verifies Step 1 delegates loading and saving when a unified <c>u4</c>
    /// <see cref="ISetupWizardBrandAdapter"/> is registered in DI.
    /// </summary>
    [Test]
    public void Step1BrandAdapterSeamDelegatesLoadAndSaveToUnifiedHostBrandAdapter()
    {
        var adapter = new FakeBrandAdapter();
        var host = this.CreateHarness(brandAdapter: adapter);
        using var context = this.CreateWizardContext(host);

        var cut = context.Render<FinishSetup>();
        Assert.That(cut.Find("#wizard-brand-name").GetAttribute("value"), Is.EqualTo("Initial Adapter Brand"));

        cut.Find("#wizard-brand-name").Input("Unified Host Brand");
        cut.Find("#wizard-brand-description").Input("Shared logo and theme.");
        cut.Find("#wizard-save-step-1").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(adapter.SaveCalls, Is.EqualTo(1));
        Assert.That(adapter.SavedDraft?.Name, Is.EqualTo("Unified Host Brand"));
        Assert.That(host.WizardService.LoadChecklist().GameName, Is.True);
    }

    /// <summary>
    /// Verifies Step 1 single public address Check button, SSRF rejection of private/metadata IPs,
    /// collapsed-by-default Email with Gmail/Outlook/Other picker, password clearing after save,
    /// SMTP test feedback, and host-computer guard.
    /// </summary>
    [Test]
    public async Task Step1AddressCheckEmailPresetsAndHostComputerGuardWorkAsync()
    {
        var prober = new FakeReachabilityProber();
        var host = this.CreateHarness(reachabilityProber: prober);
        using var context = this.CreateWizardContext(host);
        var cut = context.Render<FinishSetup>();

        cut.Find("#wizard-brand-name").Input("Phoenix MU");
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
        cut.Find("#wizard-save-step-1").Click();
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
        cut.Find("#wizard-save-step-1").Click();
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
        cut.Find("#wizard-save-step-1").Click();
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
        var remoteCut = remoteContext.Render<FinishSetup>();

        Assert.That(remoteCut.Find("#wizard-network-host-only").TextContent, Does.Contain("host computer"));
        Assert.That(remoteCut.Find("#wizard-public-address").HasAttribute("disabled"), Is.True);
        remoteCut.Find("#wizard-brand-name").Input("Remote MU");
        remoteCut.Find("#wizard-smtp-enabled").Change(true);
        remoteCut.WaitForElement("#wizard-email-body");
        remoteCut.Find("#wizard-smtp-provider").Change(SetupWizardSmtpProviders.Other);
        remoteCut.WaitForElement("#wizard-smtp-host");
        remoteCut.Find("#wizard-smtp-host").Change("mail.remote.invalid");
        remoteCut.Find("#wizard-smtp-from").Change("admin@remote.invalid");
        remoteCut.Find("#wizard-save-step-1").Click();
        remoteCut.WaitForElement("#wizard-status");

        Assert.That(remoteHost.HostSettingsService.SaveCount, Is.EqualTo(0));
        Assert.That(remoteHost.MailStore.Read().Host, Is.EqualTo("mail.remote.invalid"));
    }

    /// <summary>
    /// Verifies Free unlinked hosts are capped at 1 active season, linking via the PKCE Hub seam
    /// unlocks all 4 seasons including Classic 0.97d, unlinking clears the badge, and remote callers are blocked.
    /// </summary>
    [Test]
    public void Step3EnforcesFreeSeasonLimitLinksHubUnlocksAllFourSeasonsAndSupportsUnlink()
    {
        var hubAdapter = new FakeHubLinkAdapter();
        var host = this.CreateHarness(hubAdapter: hubAdapter);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var cut = context.Render<FinishSetup>();

        Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Not linked"));
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("1 / 1"));

        // Selecting Classic 0.97d alongside Season 6.3 before Hub linking triggers limit explanation.
        cut.Find("#wizard-season-classic").Change(true);
        cut.Find("#wizard-save-step-2").Click();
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

        Assert.That(cut.Find("#wizard-hub-email").TextContent, Is.EqualTo("h***@example.invalid"));
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("2 / 4"));

        // Enable Season 9 and Arena alongside Season 6.3 and Classic 0.97d -> all 4 save cleanly.
        cut.Find("#wizard-season-s9").Change(true);
        cut.Find("#wizard-season-arena").Change(true);
        Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("4 / 4"));

        cut.Find("#wizard-next-2").Click();
        cut.WaitForElement("#wizard-step-3");

        Assert.That(host.HostSettingsService.SavedSettings, Is.Not.Null);
        Assert.That(host.HostSettingsService.SavedSettings!.SeasonNineEnabled, Is.True);
        Assert.That(host.HostSettingsService.SavedSettings.ArenaEnabled, Is.True);
        var checklist = host.WizardService.LoadChecklist();
        Assert.That(checklist.Seasons, Is.True);
        Assert.That(checklist.ClassicSelected, Is.True);
        Assert.That(checklist.CurrentStep, Is.EqualTo(3));

        // Return to Step 2 and unlink Hub account.
        cut.Find("#wizard-step-tab-2").Click();
        cut.WaitForElement("#wizard-hub-unlink");
        cut.Find("#wizard-hub-unlink").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Not linked")));

        // Remote caller sees host-computer restriction and cannot mutate active seasons.
        var remoteHost = this.CreateHarness(isHostComputer: false, hubAdapter: hubAdapter);
        using var remoteContext = this.CreateWizardContext(remoteHost);
        remoteContext.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var remoteCut = remoteContext.Render<FinishSetup>();
        Assert.That(remoteCut.FindAll("#wizard-hub-link-start"), Is.Empty);
        Assert.That(remoteCut.Find("#wizard-hub-host-only").TextContent, Does.Contain("host computer"));
    }

    /// <summary>
    /// Verifies paid plans never bypass Hub linking for multi-season admission and that
    /// Arena is allowed with one other season (Season 6.3, Season 9 or Classic 0.97d) when Hub-linked (i301).
    /// </summary>
    [Test]
    public void Step3PaidPlanNeverBypassesHubLinkAndAllowsArenaWithClassicOrS6AndS9()
    {
        Assert.That(typeof(SetupWizardSeasonsDraft).GetProperty("HasPaidPlan"), Is.Null);

        // Even with a valid paid license, unlinked hosts remain limited to 1 season and still see the warning.
        var unlinkedPaidHost = this.CreateHarness(paidLicense: true);
        using (var context = this.CreateWizardContext(unlinkedPaidHost))
        {
            context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
            var cut = context.Render<FinishSetup>();

            Assert.That(cut.Find("#wizard-seasons-limit-warning"), Is.Not.Null);
            Assert.That(cut.Find("#wizard-seasons-count").TextContent, Does.Contain("1 / 1"));

            cut.Find("#wizard-season-classic").Change(true);
            cut.Find("#wizard-save-step-2").Click();
            cut.WaitForElement("#wizard-errors");
            Assert.That(unlinkedPaidHost.WizardService.LoadChecklist().Seasons, Is.False);
        }

        // Hub-linked host cannot enable Arena alone (no other season on), and CAN enable Arena with any 1 other season (i324).
        var linkedHost = this.CreateHarness(hubLinked: true);
        using (var context = this.CreateWizardContext(linkedHost))
        {
            context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
            var cut = context.Render<FinishSetup>();

            // S6.3 alone satisfies Arena's dependency rule.
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);

            // Arena alone fails with updated single-season wording.
            cut.Find("#wizard-season-s6").Change(false);
            cut.Find("#wizard-season-arena").Change(true);
            Assert.That(cut.Find("#wizard-arena-requires-both").TextContent, Does.Contain("one other season").And.Contain("Season 6.3").And.Contain("Season 9").And.Contain("Classic 0.97d"));
            cut.Find("#wizard-save-step-2").Click();
            cut.WaitForElement("#wizard-errors");
            Assert.That(cut.Find("#wizard-errors").TextContent, Does.Contain("one other season").And.Contain("Season 6.3").And.Contain("Season 9").And.Contain("Classic"));
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.False);

            // S6.3 + Arena saves cleanly.
            cut.Find("#wizard-season-s6").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-2").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.True);

            // Classic + Arena saves cleanly.
            cut.Find("#wizard-season-s6").Change(false);
            cut.Find("#wizard-season-classic").Change(true);
            Assert.That(cut.FindAll("#wizard-arena-requires-both"), Is.Empty);
            cut.Find("#wizard-save-step-2").Click();
            cut.WaitForElement("#wizard-status");
            Assert.That(linkedHost.WizardService.LoadChecklist().Seasons, Is.True);
        }

        // S9 + Arena fails when Data_S9 is missing.
        var prevS9Data = Environment.GetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", "0");
            var s9MissingHost = this.CreateHarness(hubLinked: true);
            using var s9MissingCtx = this.CreateWizardContext(s9MissingHost);
            s9MissingCtx.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
            var s9Cut = s9MissingCtx.Render<FinishSetup>();
            s9Cut.Find("#wizard-season-s6").Change(false);
            s9Cut.Find("#wizard-season-arena").Change(true);
            Assert.That(s9Cut.Find("#wizard-arena-requires-both"), Is.Not.Null);
            var draftErrors = s9MissingHost.WizardService.SaveStep3SeasonsAsync(
                new SetupWizardSeasonsDraft
                {
                    SeasonSixEnabled = false,
                    SeasonNineEnabled = true,
                    ArenaEnabled = true,
                    ClassicEnabled = false,
                    SeasonNineDataAvailable = false,
                    HubLinked = true,
                },
                new SetupWizardHubLinkStatus(true, "h***@example.invalid", "acct-1", ["google"], DateTimeOffset.UtcNow, "linked", true),
                isHostComputer: true,
                isVi: false).GetAwaiter().GetResult();
            Assert.That(draftErrors, Is.Not.Empty);
            Assert.That(string.Join(" ", draftErrors), Does.Contain("Data_S9"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_S9_DATA_AVAILABLE", prevS9Data);
        }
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

        // Link via HubLinkAdapter -> all 4 seasons admitted & saved.
        var start = await wizard.StartHubLinkAsync().ConfigureAwait(false);
        Assert.That(start.Started, Is.True);
        var poll = await wizard.PollHubLinkAsync("s1").ConfigureAwait(false);
        Assert.That(poll.Status, Is.EqualTo("linked"));

        snapshot.Seasons.SeasonSixEnabled = true;
        snapshot.Seasons.SeasonNineEnabled = true;
        snapshot.Seasons.ArenaEnabled = true;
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
    /// Verifies A4: first-run auto-sign-in redirects to <c>/finish-setup</c>, password login keeps <c>returnUrl</c>
    /// optional (never hard-coded to <c>finish-setup</c>), and Dashboard <c>Index</c> links to <c>host-profile</c>.
    /// </summary>
    [Test]
    public void AutoSignInRedirectsToFinishSetupAndDashboardLinksToHostProfile()
    {
        var host = this.CreateHarness();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/finish-setup"));

        host.WizardService.DismissWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));

        host.WizardService.ResumeWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/finish-setup"));

        host.WizardService.CompleteWizard();
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(host.WizardService), Is.EqualTo("/"));
        Assert.That(HostSetupEndpoints.GetRedirectAfterAutoSignIn(null), Is.EqualTo("/finish-setup"));

        // Verify Login.razor.cs never forces navigation to finish-setup after admin login.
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
    /// Verifies Step 3 delegates load and save to <see cref="ISetupWizardSeasonsAdapter"/>
    /// when Classic 0.97d host support enables independent Season 6.3 toggling.
    /// </summary>
    [Test]
    public void Step3SeasonsAdapterSeamSupportsStandaloneClassicSelection()
    {
        var seasonsAdapter = new FakeSeasonsAdapter();
        var host = this.CreateHarness(seasonsAdapter: seasonsAdapter);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var cut = context.Render<FinishSetup>();

        var s6Input = cut.Find("#wizard-season-s6");
        Assert.That(s6Input.HasAttribute("disabled"), Is.False);

        s6Input.Change(false);
        cut.Find("#wizard-season-classic").Change(true);
        cut.Find("#wizard-save-step-2").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(seasonsAdapter.LastSavedDraft, Is.Not.Null);
        Assert.That(seasonsAdapter.LastSavedDraft!.SeasonSixEnabled, Is.False);
        Assert.That(seasonsAdapter.LastSavedDraft.ClassicEnabled, Is.True);
        Assert.That(host.WizardService.LoadChecklist().ClassicSelected, Is.True);
    }

    /// <summary>
    /// Verifies Step 3 "Who can play" optional player Google Sign-Up defaults to Skip,
    /// explains Hub/player isolation, never falls back to Hub's OAuth client, and rejects secrets.
    /// </summary>
    [Test]
    public void Step3PlayerGoogleDefaultsToSkippedAndNeverFallsBackToHubClient()
    {
        var hubAdapter = new FakeHubLinkAdapter(linkedInitially: true);
        var host = this.CreateHarness(hubAdapter: hubAdapter);
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
        var cut = context.Render<FinishSetup>();

        // Hub account is linked above, yet player Google sign-up MUST default to Skipped and stay isolated.
        Assert.That(cut.Find("#wizard-hub-status").TextContent, Is.EqualTo("Linked"));
        Assert.That(cut.Find("#wizard-player-google-badge").TextContent, Does.Contain("Skipped"));
        Assert.That(cut.Find("#wizard-player-google-skipped-panel"), Is.Not.Null);
        Assert.That(cut.FindAll("#wizard-player-google-config"), Is.Empty);
        Assert.That(cut.Find("#wizard-player-google-isolation-note").TextContent, Does.Contain("NEVER offered or used as a fallback"));

        // Advancing Step 2 while Player Google is skipped saves Seasons cleanly without requiring a Client ID.
        cut.Find("#wizard-save-step-2").Click();
        cut.WaitForElement("#wizard-status");
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleSkipped, Is.True);
        Assert.That(host.WizardService.LoadChecklist().PlayerGoogleConfigured, Is.False);

        // Expand optional Google sign-up card: verify EN & VI copy, blank failure (no Hub fallback!), and secret rejection.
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
    public void Step3PlayerGoogleComputesDynamicOAuthUrlsTestsAndSavesWebsiteConfig()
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
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=2");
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
    /// Verifies Step 3 Bank Top-Ups validation, live VietQR SVG preview rendering,
    /// VIP toggle saving, and <c>Checklist.Payments</c> synchronization.
    /// </summary>
    [Test]
    public void Step3PaymentsGeneratesVietQrPreviewAndSavesBankAndVipSettings()
    {
        var host = this.CreateHarness();
        using var context = this.CreateWizardContext(host);
        context.Services.GetRequiredService<NavigationManager>().NavigateTo("finish-setup?step=3");
        var cut = context.Render<FinishSetup>();

        // Enabling bank top-ups with empty account number fails validation.
        cut.Find("#wizard-bank-active").Change(true);
        cut.Find("#wizard-save-step-3").Click();
        cut.WaitForElement("#wizard-errors");
        Assert.That(host.WizardService.LoadChecklist().Payments, Is.False);

        // Selecting bank BIN + account generates live SVG preview and saves BankTopUp + VIP.
        cut.Find("#wizard-bank-bin").Change(VietnameseBanks.All[0].Bin);
        cut.Find("#wizard-bank-number").Change("1903555666777");
        cut.Find("#wizard-bank-holder").Change("NGUYEN VAN A");
        cut.Find("#wizard-bank-prefix").Change("PHX");
        cut.Find("#wizard-vip-enabled").Change(true);

        cut.WaitForAssertion(() => Assert.That(cut.Find("#wizard-bank-qr-preview").InnerHtml, Does.Contain("<svg")));

        cut.Find("#wizard-save-step-3").Click();
        cut.WaitForElement("#wizard-status");

        Assert.That(host.WizardService.LoadChecklist().Payments, Is.True);

        var (bankExists, bankActive, bankSaved) = PlugInSettings.ReadStoredAsync<BankTopUpConfiguration>(
            host.Persistence,
            typeof(BankTopUpPlugIn),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(bankExists, Is.True);
        Assert.That(bankActive, Is.True);
        Assert.That(bankSaved?.Accounts[0].Number, Is.EqualTo("1903555666777"));
        Assert.That(bankSaved?.TransferPrefix, Is.EqualTo("PHX"));

        var (vipExists, vipActive, vipSaved) = PlugInSettings.ReadStoredAsync<VipConfiguration>(
            host.Persistence,
            typeof(VipPlugIn),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(vipExists, Is.True);
        Assert.That(vipActive, Is.True);
        Assert.That(vipSaved?.Enabled, Is.True);
    }

    /// <summary>
    /// Verifies skipping sets dismissed state while preserving current step for Dashboard resume,
    /// and completing Step 3 marks all 5 checklist items finished and syncs with Dashboard <see cref="Index"/>.
    /// </summary>
    [Test]
    public void Step3SkipResumeAndCompleteSyncWithDashboardChecklist()
    {
        var host = this.CreateHarness();

        // Dashboard starts prompting the wizard cleanly without forced redirect.
        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Launch setup wizard"));
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("0 / 5"));
            Assert.That(dash.Find("#finish-setup-wizard-cta").TextContent, Does.Contain("3-step"));
        }

        // Open wizard, navigate to Step 2, click Skip -> dismissed with CurrentStep = 2, Dashboard shows Resume setup.
        using (var wizCtx = this.CreateWizardContext(host))
        {
            var nav = wizCtx.Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo("finish-setup?step=2");
            var wiz = wizCtx.Render<FinishSetup>();
            wiz.Find("#wizard-skip-btn").Click();

            Assert.That(nav.ToBaseRelativePath(nav.Uri), Is.EqualTo(string.Empty));
        }

        var pausedState = host.WizardService.LoadChecklist();
        Assert.That(pausedState.WizardDismissed, Is.True);
        Assert.That(pausedState.WizardCompleted, Is.False);
        Assert.That(pausedState.CurrentStep, Is.EqualTo(2));

        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Resume setup"));
        }

        // Re-open wizard without step query -> resumes on persisted Step 2, jump to Step 3, click Complete.
        using (var wizCtx = this.CreateWizardContext(host))
        {
            var wiz = wizCtx.Render<FinishSetup>();
            Assert.That(wiz.Find("#wizard-step-2"), Is.Not.Null);

            wiz.Find("#wizard-step-tab-3").Click();
            wiz.WaitForElement("#wizard-step-3");
            wiz.Find("#wizard-complete-btn").Click();
        }

        var completed = host.WizardService.LoadChecklist();
        Assert.That(completed.WizardCompleted, Is.True);
        Assert.That(completed.WizardDismissed, Is.False);
        Assert.That(completed.CompletedCount, Is.EqualTo(5));

        using (var dashCtx = this.CreateDashboardContext(host))
        {
            var dash = dashCtx.Render<Index>();
            Assert.That(dash.Find("#finish-setup-checklist").TextContent, Does.Contain("5 / 5"));
            Assert.That(dash.Find("#finish-setup-launch").TextContent, Does.Contain("Review setup"));
        }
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

        public Task<string> SaveLicenseFileAsync(string? configuredPath, byte[] content, CancellationToken cancellationToken = default)
            => Task.FromResult(configuredPath ?? "server-plan.dat");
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

        public Task<SetupWizardHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(this.CurrentStatus());

        public Task<SetupWizardHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new SetupWizardHubLinkStartResult(
                Started: true,
                SessionId: "sess-123",
                StartUrl: $"{Uri.UriSchemeHttps}://hub.example.invalid/link/sess-123",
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
