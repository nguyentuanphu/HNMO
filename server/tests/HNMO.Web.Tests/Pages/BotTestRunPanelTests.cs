// <copyright file="BotTestRunPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Threading;
using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Builder;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The quick test run on the page of the bots: nobody sees it without the permission, and a run started there writes its
/// report.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BotTestRunPanelTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>English texts.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

        // The computer of the tests is busy; that must not end a run here.
        BotTestRun.EndsOnLoad = false;
    }

    /// <summary>The culture and the limits as before.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        BotTestRun.EndsOnLoad = true;
    }

    /// <summary>A host without the permission sees nothing, and the operation refuses as well.</summary>
    [Test]
    public async Task WithoutThePermissionThereIsNothingAsync()
    {
        await using var service = new BotTestRunService(Mock.Of<IDataSource<GameConfiguration>>(MockBehavior.Strict), static () => false);
        await using var context = CreateContext(service);
        Assert.That(context.Render<BotTestRunPanel>().Markup.Trim(), Is.Empty);
        Assert.That(await service.TryStartAsync(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1).ConfigureAwait(false), Is.False);
        Assert.That(service.Current, Is.Null);
    }

    /// <summary>The host starts a run, a second one is refused meanwhile, and after the stop the report stays.</summary>
    [Test]
    public async Task AHostStartsAndStopsARunAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var data = provider.CreateNewContext();
        var configuration = (await data.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var isGranted = true;
        await using var service = new BotTestRunService(source.Object, () => isGranted);
        await using var context = CreateContext(service);
        var panel = context.Render<BotTestRunPanel>();
        panel.WaitForElement("#bot-test-class option");
        Assert.That(panel.FindAll("#bot-test-class option"), Has.Count.EqualTo(7));
        Assert.That(panel.FindAll("#bot-test-class option, #bot-test-map option").Select(option => option.TextContent), Has.None.Contains("||"), "names without the marks of their translations");
        panel.Find("#bot-test-class").Change("4");
        panel.Find("#bot-test-speed").Change("3");
        panel.Find("#bot-test-minutes").Change("7");
        panel.Find("#bot-test-start").Click();
        panel.WaitForState(() => panel.FindAll("#bot-test-table tbody tr").Count > 0, TimeSpan.FromSeconds(60));
        Assert.That(service.Current?.Settings.ClassNumber, Is.EqualTo(4));
        Assert.That(service.Current?.IsRunning, Is.True, () => $"{service.Current?.End}: {string.Join(" | ", service.Current?.Problems.Select(problem => problem.Text) ?? [])}");
        Assert.That(await service.TryStartAsync(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1).ConfigureAwait(false), Is.False, "one run at a time");
        var second = context.Render<BotTestRunPanel>();
        second.WaitForElement("#bot-test-class option");
        var shown = new[] { "class", "speed", "minutes" }.Select(box => second.Find($"#bot-test-{box}").GetAttribute("value"));
        Assert.That(shown, Is.EqualTo(new[] { "4", "3", "7" }), "a page opened meanwhile shows the settings of the run");
        panel.Find("#bot-test-stop").Click();
        panel.WaitForState(() => panel.Markup.Contains("Stopped early", StringComparison.Ordinal), TimeSpan.FromSeconds(20));
        Assert.That(service.Current?.IsRunning, Is.False);
        Assert.That(service.Current?.Latest, Is.Not.Null, "the report stays");

        isGranted = false;
        Assert.That(await service.TryStartAsync(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1).ConfigureAwait(false), Is.False, "switched off in the hub");
    }

    /// <summary>The panel of the real server has the service; without it, the panel stays hidden for everybody.</summary>
    [Test]
    [NonParallelizable]
    public void TheRealAdminPanelHasTheService()
    {
        var areTestToolsAvailable = AdminPanelEnvironment.AreTestToolsAvailable;
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.AddAdminPanel();
            Assert.That(builder.Services.Count(service => service.ServiceType == typeof(BotTestRunService)), Is.EqualTo(1));
        }
        finally
        {
            AdminPanelEnvironment.AreTestToolsAvailable = areTestToolsAvailable;
        }
    }

    private static BunitContext CreateContext(BotTestRunService service)
    {
        var context = new BunitContext();
        context.Services.AddSingleton(service);
        context.Services.AddLogging();
        return context;
    }
}
