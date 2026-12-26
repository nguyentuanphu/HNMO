// <copyright file="BotTestRunPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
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
        Assert.That(context.Render<BotTestBigRunPanel>().Markup.Trim(), Is.Empty);
        Assert.That(context.Render<BotTestPairsPanel>().Markup.Trim(), Is.Empty);
        Assert.That(context.Render<BotTestEventsPanel>().Markup.Trim(), Is.Empty);
        Assert.That(context.Render<BotTestLevelsPanel>().Markup.Trim(), Is.Empty);
        Assert.That(service.TryPlan(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1, DateTime.UtcNow), Is.False);
        Assert.That(await service.TryStartAsync(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1).ConfigureAwait(false), Is.False);
        Assert.That(service.Current, Is.Null);
    }

    /// <summary>The host starts a run, a second one is refused meanwhile, and after the stop the report stays.</summary>
    [Test]
    public async Task AHostStartsAndStopsARunAsync()
    {
        var isGranted = true;
        await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), () => isGranted, static () => new MemoryStream());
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
        Assert.That(service.Current?.Settings.ClassNumbers, Is.EqualTo(new byte[] { 4 }));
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

    /// <summary>Two classes fight each other as often as the host wants, the table shows it, and the other panels leave it alone.</summary>
    [Test]
    public async Task TwoClassesFightEachOtherAsync()
    {
        await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), static () => true, static () => new MemoryStream());
        await using var context = CreateContext(service);
        var panel = context.Render<BotTestPairsPanel>();
        panel.WaitForElement("#bot-pairs-class-4");
        foreach (var box in panel.FindAll("input[id^=bot-pairs-class-]").Select(box => box.Id!).Where(id => id is not "bot-pairs-class-4").ToList())
        {
            panel.Find("#" + box).Change(false);
        }

        Assert.That(panel.Find("#bot-pairs-start").HasAttribute("disabled"), Is.True, "one class alone can't fight");
        panel.Find("#bot-pairs-class-0").Change(true);
        panel.Find("#bot-pairs-level").Change("150");
        panel.Find("#bot-pairs-fights").Change("2");
        panel.Find("#bot-pairs-count").Change("2");
        panel.Find("#bot-pairs-start").Click();
        panel.WaitForState(() => panel.FindAll("#bot-pairs-table tbody tr").Count == 1, TimeSpan.FromSeconds(60));
        Assert.That(service.Current!.Settings, Has.Property(nameof(BotTestSettings.IsBigRun)).False.And.Property(nameof(BotTestSettings.FightsPerPair)).EqualTo(2));
        Assert.That(service.Current.Speed, Is.EqualTo(1));
        var others = new[] { context.Render<BotTestRunPanel>().Markup, context.Render<BotTestBigRunPanel>().Markup };
        Assert.That(others, Has.None.Contains("bot-test-table").And.None.Contains("bot-big-title"));

        panel.WaitForState(() => panel.FindAll("#bot-pairs-end").Count == 1, TimeSpan.FromMinutes(5));
        Assert.That(service.Current.End, Is.EqualTo(BotTestEnd.Done));
        Assert.That(panel.Find("#bot-pairs-title").TextContent, Does.Contain("2 of 2 fights"));
        Assert.That(panel.FindAll("#bot-pairs-classes tbody tr"), Has.Count.EqualTo(2));
        Assert.That(service.Current.Problems.Where(problem => problem.IsError).Select(problem => problem.Text), Is.Empty);
    }

    /// <summary>The bots enter the chosen event, the table shows it, a stop leaves the report, and a level without a part is said so.</summary>
    [Test]
    public async Task BotsPlayTheChosenEventAsync()
    {
        await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), static () => true, static () => new MemoryStream());
        await using var context = CreateContext(service);
        var panel = context.Render<BotTestEventsPanel>();
        panel.WaitForElement("#bot-events-class-4");
        panel.Find("#bot-events-type-BloodCastle").Change(false);
        panel.Find("#bot-events-type-ChaosCastle").Change(false);
        panel.Find("#bot-events-type-DevilSquare").Change(false);
        Assert.That(panel.Find("#bot-events-start").HasAttribute("disabled"), Is.True, "nothing to play");
        panel.Find("#bot-events-type-DevilSquare").Change(true);
        panel.Find("#bot-events-level").Change("220");
        panel.Find("#bot-events-start").Click();
        panel.WaitForState(() => panel.FindAll("#bot-events-table tbody tr").Any(row => row.TextContent.Contains("Running", StringComparison.Ordinal)), TimeSpan.FromMinutes(2));
        Assert.That(service.Current!.Speed, Is.EqualTo(1));
        Assert.That(service.Current.Events, Has.Count.EqualTo(1).And.All.Property(nameof(BotTestEventReport.Guests)).GreaterThan(1));
        var others = new[] { context.Render<BotTestRunPanel>().Markup, context.Render<BotTestBigRunPanel>().Markup, context.Render<BotTestPairsPanel>().Markup };
        Assert.That(others, Has.None.Contains("bot-test-table").And.None.Contains("bot-big-title").And.None.Contains("bot-pairs-title"));

        panel.Find("#bot-events-stop").Click();
        panel.WaitForState(() => panel.FindAll("#bot-events-end").Count == 1, TimeSpan.FromSeconds(30));
        Assert.That(panel.FindAll("#bot-events-table tbody tr"), Has.Count.EqualTo(1), "the report stays");

        panel.Find("#bot-events-level").Change("1");
        panel.Find("#bot-events-start").Click();
        panel.WaitForState(() => panel.Markup.Contains("no part for this level", StringComparison.Ordinal), TimeSpan.FromSeconds(60));
    }

    /// <summary>A bot plays until it has the chosen level, the run ends by itself, and the table shows the time; the other panels leave it alone.</summary>
    [Test]
    public async Task ABotLevelsUpToTheGoalAsync()
    {
        await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), static () => true, static () => new MemoryStream());
        await using var context = CreateContext(service);
        var panel = context.Render<BotTestLevelsPanel>();
        panel.WaitForElement("#bot-levels-class-4");
        foreach (var box in panel.FindAll("input[id^=bot-levels-class-]").Select(box => box.Id!).Where(id => id is not "bot-levels-class-4").ToList())
        {
            panel.Find("#" + box).Change(false);
        }

        panel.Find("#bot-levels-level").Input("30");
        panel.Find("#bot-levels-target").Input("30");
        Assert.That(panel.Find("#bot-levels-start").HasAttribute("disabled"), Is.True, "nothing to reach");
        panel.Find("#bot-levels-target").Input("31");
        panel.Find("#bot-levels-count").Input("1");
        panel.Find("#bot-levels-speed").Input("10");
        panel.Find("#bot-levels-minutes").Input("5");
        panel.Find("#bot-levels-start").Click();
        panel.WaitForState(() => panel.FindAll("#bot-levels-table tbody tr").Count == 1, TimeSpan.FromSeconds(60));
        var others = new[] { context.Render<BotTestRunPanel>().Markup, context.Render<BotTestBigRunPanel>().Markup, context.Render<BotTestEventsPanel>().Markup };
        Assert.That(others, Has.None.Contains("bot-test-table").And.None.Contains("bot-big-title").And.None.Contains("bot-events-title"));

        panel.WaitForState(() => panel.FindAll("#bot-levels-end").Count == 1, TimeSpan.FromMinutes(5));
        Assert.That(service.Current!.End, Is.EqualTo(BotTestEnd.Done));
        var step = service.Current.Levels.Single().Steps.Single();
        Assert.That((step.Level, step.Reached), Is.EqualTo((31, 1)));
        Assert.That(panel.Find("#bot-levels-table tbody tr").TextContent, Does.Contain(" min"));
    }

    /// <summary>
    /// The big run waits while another season has the turn, starts by itself after it, shows its bots and its parts, and gives
    /// the turn on when it ended.
    /// </summary>
    [Test]
    public async Task ABigRunWaitsForItsTurnAsync()
    {
        BotTestRunService.WaitInterval = TimeSpan.FromMilliseconds(100);
        var lockFile = Path.Combine(Path.GetTempPath(), $"turn-{Guid.NewGuid():N}.lock");
        try
        {
            var otherSeason = BotTestTurn.TryTake(lockFile);
            Assert.That(otherSeason, Is.Not.Null);
            await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), static () => true, () => BotTestTurn.TryTake(lockFile));
            await using var context = CreateContext(service);
            var panel = context.Render<BotTestBigRunPanel>();
            panel.WaitForElement("#bot-big-class-4");
            foreach (var box in panel.FindAll("input[id^=bot-big-class-]").Select(box => box.Id!).Where(id => id is not ("bot-big-class-0" or "bot-big-class-4")).ToList())
            {
                panel.Find("#" + box).Change(false);
            }

            panel.Find("#bot-big-part-Events").Change(false);
            panel.Find("#bot-big-count").Change("2");
            panel.Find("#bot-big-start").Click();
            panel.WaitForState(() => panel.Markup.Contains("as soon as the other test run", StringComparison.Ordinal), TimeSpan.FromSeconds(20));
            Assert.That(service.Current, Is.Null, "the other season still has the turn");
            Assert.That(service.TryPlan(new BotTestSettings(0, 1, null, TimeSpan.FromMinutes(1)), 1, DateTime.UtcNow), Is.False, "one plan at a time");

            otherSeason!.Dispose();
            panel.WaitForState(() => panel.FindAll("#bot-big-bots tbody tr").Count == 4, TimeSpan.FromSeconds(60));
            Assert.That(service.Current!.Settings.ClassNumbers, Is.EqualTo(new byte[] { 0, 4 }));
            Assert.That(panel.FindAll("#bot-big-parts tbody tr"), Has.Count.EqualTo(7), "everything but the events");
            Assert.That(panel.FindAll(".bot-big__bot"), Is.Not.Empty);
            Assert.That(BotTestTurn.TryTake(lockFile), Is.Null, "nobody else may start now");

            panel.Find("#bot-big-stop").Click();
            panel.WaitForState(() => panel.Markup.Contains("Stopped early", StringComparison.Ordinal), TimeSpan.FromSeconds(20));
            Assert.That(panel.FindAll("#bot-big-bots tbody tr"), Has.Count.EqualTo(4), "the report stays");
            IDisposable? next = null;
            for (var i = 0; i < 50 && next is null; i++)
            {
                await Task.Delay(100).ConfigureAwait(false);
                next = BotTestTurn.TryTake(lockFile);
            }

            Assert.That(next, Is.Not.Null, "the next season may start");
            next!.Dispose();
        }
        finally
        {
            BotTestRunService.WaitInterval = TimeSpan.FromSeconds(2);
            File.Delete(lockFile);
        }
    }

    /// <summary>A run for later waits for its time, can be taken back, and a time which is over is refused.</summary>
    [Test]
    public async Task ABigRunForLaterCanBeTakenBackAsync()
    {
        await using var service = new BotTestRunService(await CreateSourceAsync().ConfigureAwait(false), static () => true, static () => null);
        await using var context = CreateContext(service);
        var panel = context.Render<BotTestBigRunPanel>();
        panel.WaitForElement("#bot-big-time").Change("2020-01-01T10:00:00");
        panel.Find("#bot-big-start").Click();
        Assert.That(panel.Find("#bot-big-message").TextContent, Does.Contain("is over already"));
        Assert.That(service.Plan, Is.Null);

        panel.Find("#bot-big-time").Change(DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
        panel.Find("#bot-big-start").Click();
        Assert.That(service.Plan?.StartsAtUtc, Is.GreaterThan(DateTime.UtcNow.AddDays(1)));
        Assert.That(panel.Find("#bot-big-plan").TextContent, Does.Contain("It starts at"));
        panel.Find("#bot-big-stop").Click();
        panel.WaitForState(() => service.Plan is { IsOver: true }, TimeSpan.FromSeconds(10));
        Assert.That(service.Current, Is.Null);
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

    private static async Task<IDataSource<GameConfiguration>> CreateSourceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var data = provider.CreateNewContext();
        var configuration = (await data.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        return source.Object;
    }

    private static BunitContext CreateContext(BotTestRunService service)
    {
        var context = new BunitContext();
        context.Services.AddSingleton(service);
        context.Services.AddLogging();
        return context;
    }
}
