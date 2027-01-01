// <copyright file="IndexPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Dashboard;

using System.Globalization;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the dashboard on the start page (<see cref="Index"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
public class IndexPageTests
{
    /// <summary>
    /// The statistics of the servers and of the database are shown.
    /// </summary>
    [Test]
    public void ShowsStatistics()
    {
        using var context = CreateContext(isAdministrator: false);

        var page = context.Render<Index>();

        page.WaitForAssertion(() =>
        {
            var values = page.FindAll(".statistic-value").Select(v => v.TextContent.Trim()).ToList();
            Assert.That(values[0], Is.EqualTo(15.ToString("N0")));
            Assert.That(values[1], Does.StartWith("2").And.EndWith("/ 3"));
            Assert.That(values[2], Is.EqualTo(1234.ToString("N0")));
            Assert.That(values[3], Is.EqualTo(56.ToString("N0")));
        });
    }

    /// <summary>
    /// The cards with system information and actions for administrators are not shown to other users.
    /// </summary>
    [Test]
    public void HidesAdministratorCardsForViewers()
    {
        using var context = CreateContext(isAdministrator: false);

        var page = context.Render<Index>();

        Assert.That(page.Markup, Does.Not.Contain(Resources.DashboardAdministratorsOnly));
    }

    /// <summary>
    /// The cards with system information and actions are shown to administrators.
    /// </summary>
    [Test]
    public void ShowsAdministratorCardsForAdministrators()
    {
        using var context = CreateContext(isAdministrator: true);

        var page = context.Render<Index>();

        page.WaitForAssertion(() =>
        {
            Assert.That(page.Markup, Does.Contain(Resources.DashboardUptime));
            Assert.That(page.Markup, Does.Contain(Resources.DashboardConfigurationUpdates));
        });
    }

    /// <summary>A failure in one statistics source does not hide the other source.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowsAvailableStatisticsWhenOtherSourceFails(bool accountFailure)
    {
        using var context = CreateContext(isAdministrator: false);
        var persistence = Mock.Get(context.Services.GetRequiredService<IPersistenceContextProvider>());
        if (accountFailure)
        {
            persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Throws(new InvalidOperationException("Unavailable accounts"));
        }
        else
        {
            persistence.Setup(p => p.CreateNewGuildContext()).Throws(new InvalidOperationException("Unavailable guilds"));
        }

        var page = context.Render<Index>();
        page.WaitForAssertion(() =>
        {
            var values = page.FindAll(".statistic-value").Select(v => v.TextContent.Trim()).ToList();
            Assert.That(values[accountFailure ? 3 : 2], Is.EqualTo((accountFailure ? 56 : 1234).ToString("N0", CultureInfo.CurrentCulture)));
            Assert.That(values[accountFailure ? 2 : 3], Is.EqualTo(Resources.DashboardNotAvailable));
        });
    }

    /// <summary>
    /// The live page starts with the numbers the first draw showed and doesn't load them again (owner, 23 Dec 2026: a
    /// season change flickered).
    /// </summary>
    [Test]
    public void TheLivePageStartsWithTheNumbersOfTheFirstDraw()
    {
        var store = new FirstDraw();
        string? key;
        using (var first = CreateContext(isAdministrator: false))
        {
            first.Services.AddSingleton(store);
            var state = first.AddBunitPersistentComponentState();
            var page = first.Render<Index>();
            page.WaitForState(() => page.FindAll(".statistic-value").Any(v => v.TextContent.Trim() == 56.ToString("N0")));
            state.TriggerOnPersisting();
            Assert.That(state.TryTake("first-draw-dashboard", out key), Is.True);
        }

        using var live = CreateContext(isAdministrator: false);
        live.Services.AddSingleton(store);
        live.AddBunitPersistentComponentState().Persist("first-draw-dashboard", key);
        var persistence = Mock.Get(live.Services.GetRequiredService<IPersistenceContextProvider>());
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Throws(new InvalidOperationException("Not asked again"));
        persistence.Setup(p => p.CreateNewGuildContext()).Throws(new InvalidOperationException("Not asked again"));
        var values = live.Render<Index>().FindAll(".statistic-value").Select(v => v.TextContent.Trim()).ToList();
        Assert.That(values[2], Is.EqualTo(1234.ToString("N0")));
        Assert.That(values[3], Is.EqualTo(56.ToString("N0")));
    }

    /// <summary>A count that failed in the first draw isn't handed over: the live page asks again.</summary>
    [Test]
    public void AFailedCountOfTheFirstDrawIsNotHandedOver()
    {
        using var context = CreateContext(isAdministrator: false);
        context.Services.AddSingleton(new FirstDraw());
        var state = context.AddBunitPersistentComponentState();
        Mock.Get(context.Services.GetRequiredService<IPersistenceContextProvider>())
            .Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Throws(new InvalidOperationException("Unavailable accounts"));
        var page = context.Render<Index>();
        page.WaitForState(() => page.FindAll(".statistic-value").Any(v => v.TextContent.Trim() == 56.ToString("N0")));
        state.TriggerOnPersisting();
        Assert.That(state.TryTake<string>("first-draw-dashboard", out _), Is.False);
    }

    /// <summary>
    /// A game server that changes its state tells the page on a thread with the program's language; the page keeps its own.
    /// </summary>
    [Test]
    public void KeepsItsLanguageWhenAServerChanges()
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var context = CreateContext(isAdministrator: false);
            var page = context.Render<Index>();
            page.WaitForState(() => page.FindAll(".statistic-value").Any(v => v.TextContent.Trim() == 56.ToString("N0")));
            Assert.That(page.Find("h1").TextContent, Is.EqualTo("Tổng quan"));
            var draws = page.RenderCount;

            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var server = context.Services.GetRequiredService<IServerProvider>().Servers.First();
            Mock.Get(server).Raise(s => s.PropertyChanged += null, new System.ComponentModel.PropertyChangedEventArgs(nameof(IManageableServer.ServerState)));

            page.WaitForState(() => page.RenderCount > draws);
            Assert.That(page.Find("h1").TextContent, Is.EqualTo("Tổng quan"));
            Assert.That(CultureInfo.CurrentUICulture.Name, Is.EqualTo("en"), "the thread of the event keeps its own language");
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }

    /// <summary>The chart of the online players is drawn again every five minutes from the background; it keeps the page's language.</summary>
    [Test]
    public void TheOnlinePlayersChartKeepsItsLanguage()
    {
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var context = CreateContext(isAdministrator: false);
            var chart = context.Render<HNMO.Web.AdminPanel.Components.Dashboard.OnlinePlayersChart>();
            var title = chart.Find("h2").TextContent;
            var draws = chart.RenderCount;

            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.That(title, Is.Not.EqualTo(Resources.DashboardOnlineHistory));
            context.Services.GetRequiredService<OnlinePlayerHistory>().TakeSample();

            chart.WaitForState(() => chart.RenderCount > draws);
            Assert.That(chart.Find("h2").TextContent, Is.EqualTo(title));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }

    /// <summary>The host section (the former Host page, i045) is on the Dashboard for administrators only.</summary>
    /// <param name="isAdministrator">Whether the person is an Administrator.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowsTheHostSectionToAdministratorsOnly(bool isAdministrator)
    {
        using var context = CreateContext(isAdministrator);
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>("<p id=\"host-overview-stub\"></p>");

        var page = context.Render<Index>();

        Assert.That(page.FindAll("#host-overview-stub"), Has.Count.EqualTo(isAdministrator ? 1 : 0));
    }

    /// <summary>The old Host page's address (/host) opens the Dashboard at its host section (i045).</summary>
    [Test]
    public void OldHostAddressOpensTheHostSection()
    {
        using var context = CreateContext(isAdministrator: true);
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>();
        var navigation = context.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navigation.NavigateTo("host");

        context.Render<Index>();

        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo("#host-overview"));
    }

    /// <summary>The finish-setup checklist links the branding step directly to <c>host-profile</c> (not legacy <c>game-name</c>).</summary>
    [Test]
    public void FinishSetupChecklistLinksToBrandPage()
    {
        using var context = CreateContext(isAdministrator: true);

        var page = context.Render<Index>();
        var checklistLinks = page.FindAll("#finish-setup-checklist a").Select(a => a.GetAttribute("href")).ToList();

        Assert.That(checklistLinks, Does.Contain("host-profile"));
        Assert.That(checklistLinks, Does.Not.Contain("game-name"));
    }

    /// <summary>Owner 23 Dec: once the wizard is finished, the checklist is folded to its title line with "Done"; a click opens it.</summary>
    /// <param name="isFinished">Whether the wizard is finished.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void FinishSetupChecklistIsFoldedOnceDone(bool isFinished)
    {
        var wizard = new Mock<ISetupWizardService>();
        wizard.Setup(w => w.LoadChecklist()).Returns(new SetupWizardChecklistState { WizardCompleted = isFinished });
        using var context = CreateContext(isAdministrator: true);
        context.Services.AddSingleton(wizard.Object);

        var checklist = context.Render<Index>().Find("#finish-setup-checklist");

        Assert.That(checklist.LocalName, Is.EqualTo("details"));
        Assert.That(checklist.HasAttribute("open"), Is.EqualTo(!isFinished));
        Assert.That(checklist.QuerySelectorAll("summary #finish-setup-done"), Has.Length.EqualTo(isFinished ? 1 : 0));
    }

    /// <summary>Hiding the finish-setup reminder persists across reload/restart and disappears once setup is done.</summary>
    [Test]
    public void FinishSetupChecklistHidePersistsAcrossReloadAndIsGoneWhenDone()
    {
        var state = new SetupWizardChecklistState();
        var wizard = new Mock<ISetupWizardService>();
        wizard.Setup(w => w.LoadChecklist()).Returns(() => state.Clone());
        wizard.Setup(w => w.SaveChecklist(It.IsAny<SetupWizardChecklistState>()))
            .Callback<SetupWizardChecklistState>(saved => state = saved.Clone());

        using (var context = CreateContext(isAdministrator: true))
        {
            context.Services.AddSingleton(wizard.Object);
            var page = context.Render<Index>();

            // 1. Shown initially.
            Assert.That(page.FindAll("#finish-setup-checklist"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#finish-setup-checklist-hidden"), Is.Empty);

            // 2. Hidden when Hide is clicked and persisted via SaveChecklist.
            page.Find("#finish-setup-hide-btn").Click();
            Assert.That(state.ChecklistHidden, Is.True);
            Assert.That(page.FindAll("#finish-setup-checklist"), Is.Empty);
            Assert.That(page.FindAll("#finish-setup-checklist-hidden"), Has.Count.EqualTo(1));
        }

        // 3. Remembered after reload/restart.
        using (var reloadedContext = CreateContext(isAdministrator: true))
        {
            reloadedContext.Services.AddSingleton(wizard.Object);
            var reloaded = reloadedContext.Render<Index>();
            Assert.That(reloaded.FindAll("#finish-setup-checklist"), Is.Empty);
            Assert.That(reloaded.FindAll("#finish-setup-checklist-hidden"), Has.Count.EqualTo(1));
        }

        // 4. Gone when done.
        state.WizardCompleted = true;
        using (var doneContext = CreateContext(isAdministrator: true))
        {
            doneContext.Services.AddSingleton(wizard.Object);
            var donePage = doneContext.Render<Index>();
            Assert.That(donePage.FindAll("#finish-setup-checklist"), Is.Empty);
            Assert.That(donePage.FindAll("#finish-setup-checklist-hidden"), Is.Empty);
        }
    }

    /// <summary>Non-administrators cannot see the finish-setup checklist or toggle checklist items.</summary>
    [Test]
    public async Task HidesFinishSetupChecklistForNonAdministratorsAndBlocksToggleAsync()
    {
        var wizard = new Mock<ISetupWizardService>();
        wizard.Setup(w => w.LoadChecklist()).Returns(new SetupWizardChecklistState());
        using var context = CreateContext(isAdministrator: false);
        context.Services.AddSingleton(wizard.Object);

        var page = context.Render<Index>();

        Assert.That(page.FindAll("#finish-setup-checklist"), Is.Empty);

        var toggle = typeof(Index).GetMethod("ToggleChecklistItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.That(toggle, Is.Not.Null);
        await ((Task)toggle!.Invoke(page.Instance, ["safety", true])!).ConfigureAwait(false);

        wizard.Verify(w => w.ToggleChecklistItem(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>The finish-setup checklist sits above the Host overview panel and separates the Hub link label from its status.</summary>
    [Test]
    public void FinishSetupChecklistAppearsAboveHostOverviewWithHubStatusSpacing()
    {
        using var context = CreateContext(isAdministrator: true);
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>("<p id=\"host-overview-stub\"></p>");

        var page = context.Render<Index>();
        var checklistIndex = page.Markup.IndexOf("id=\"finish-setup-checklist\"", StringComparison.Ordinal);
        var hostIndex = page.Markup.IndexOf("id=\"host-overview-stub\"", StringComparison.Ordinal);
        Assert.That(checklistIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(hostIndex, Is.GreaterThan(checklistIndex));
        Assert.That(page.Find("#checklist-hub-link").TextContent, Does.Contain("HNMO Hub (Google): Not linked"));
        Assert.That(page.Find("#checklist-hub-link").TextContent, Does.Not.Contain(":Not linked"));
    }

    /// <summary>The Hub donation strip (<c>i308</c>) renders on the dashboard start page for administrators only.</summary>
    /// <param name="isAdministrator">Whether the signed-in user is an administrator.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowsDonationStripToAdministratorsOnly(bool isAdministrator)
    {
        var savedHubEnv = Environment.GetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName);
        var savedStateFile = HNMO.GameLogic.DeveloperHub.StateFile;
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-index-donate-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            HNMO.GameLogic.DeveloperHub.ResetShopCache();
            HNMO.GameLogic.DeveloperHub.StateFile = System.IO.Path.Combine(tempDir, "developer-hub.json");
            Environment.SetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
            HNMO.GameLogic.DeveloperHub.ChangeState(s =>
            {
                s.PackagesFetchedUtc = DateTime.UtcNow;
                s.PackagesJson = """
                {
                  "packages": [],
                  "providers": {"stripe": true, "payos": true, "bank": true},
                  "donate": {
                    "enabled": true,
                    "methods": {"qr": true, "transfer": true, "other": true},
                    "amounts": [50000, 100000],
                    "stripTitle": {"en": "Support HNMO", "vi": "Ủng hộ HNMO"},
                    "stripMessage": {"en": "Help keep HNMO updated.", "vi": "Chung tay duy trì cập nhật HNMO."},
                    "buttonLabel": {"en": "Donate", "vi": "Ủng hộ"},
                    "thankYou": {"en": "Thank you for your support!", "vi": "Cảm ơn bạn đã ủng hộ!"}
                  }
                }
                """;
            });

            using var context = CreateContext(isAdministrator);
            var page = context.Render<Index>();

            if (isAdministrator)
            {
                page.WaitForAssertion(() =>
                {
                    Assert.That(page.FindAll("#dashboard-donation-strip"), Has.Count.EqualTo(1));
                    Assert.That(page.Find("#donate-strip-title").TextContent, Is.EqualTo("Support HNMO"));
                    Assert.That(page.Find("#donate-strip-open"), Is.Not.Null);
                });
            }
            else
            {
                Assert.That(page.FindAll("#dashboard-donation-strip"), Is.Empty);
            }
        }
        finally
        {
            HNMO.GameLogic.DeveloperHub.ResetShopCache();
            HNMO.GameLogic.DeveloperHub.StateFile = savedStateFile;
            Environment.SetEnvironmentVariable(HNMO.Interfaces.DeveloperHubAddress.EnvironmentVariableName, savedHubEnv);
            if (System.IO.Directory.Exists(tempDir))
            {
                try
                {
                    System.IO.Directory.Delete(tempDir, recursive: true);
                }
                catch (System.IO.IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static BunitContext CreateContext(bool isAdministrator)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var authorization = context.AddAuthorization();
        authorization.SetAuthorized("user");
        if (isAdministrator)
        {
            authorization.SetPolicies(AdminPolicies.Administrator);
        }

        var serverProvider = TestServers.CreateProvider(
            TestServers.Create(ServerType.GameServer, ServerState.Started, 10),
            TestServers.Create(ServerType.GameServer, ServerState.Stopped, 5),
            TestServers.Create(ServerType.ConnectServer, ServerState.Started, 30));

        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccountStatistics(1234, 5, 2, 2000));
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());

        var guildContext = new Mock<IGuildServerContext>();
        guildContext.Setup(c => c.GetGuildStatisticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new GuildStatistics(56, 3));
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        contextProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);

        context.Services.AddSingleton(serverProvider);
        context.Services.AddSingleton(new OnlinePlayerHistory(serverProvider, NullLogger<OnlinePlayerHistory>.Instance));
        context.Services.AddSingleton(configurations.Object);
        context.Services.AddSingleton(Mock.Of<ILoginServer>());
        context.Services.AddSingleton<IAdminReadModel, TestReadModel>();
        context.Services.AddAdminReadOperations();
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, plugInManager));
        context.Services.AddSingleton(new CastleSiegeManagementService(serverProvider));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        return context;
    }
}
