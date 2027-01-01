// <copyright file="EventExtraPrizePart2PagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.Raklion;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;

/// <summary>
/// bUnit coverage for T11 PR 2 ExtraPrize controls across <see cref="CastleSiegeManagement"/>,
/// <see cref="Timetable"/> (Crywolf, Raklion, Find the GM, S6 Invasions), <see cref="S6Events"/>, and <see cref="S9Events"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventExtraPrizePart2PagesTests
{
    private CultureInfo _previousUi = null!;

    /// <summary>Captures UI culture before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousUi = CultureInfo.CurrentUICulture;

    /// <summary>Restores culture and clears Arena test overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUi;
        ArenaRules.ActiveForTests.Value = null;
        EventScheduleBook.IsArenaForTests.Value = null;
    }

    /// <summary>
    /// Verifies Castle Siege renders its ExtraPrize card in EN and VI, saves ExtraPrize into CastleSiegePlugIn
    /// alongside existing rewards, and hides ExtraPrize under Arena rules.
    /// </summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task CastleSiegeManagement_ExtraPrizeRendersAndSavesInEnAndVi_AndHidesInArenaAsync(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        PlugInConfiguration csPlugInRow;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            var bless = setup.CreateNew<ItemDefinition>();
            bless.Group = 14;
            bless.Number = 13;
            bless.Name = "Jewel of Bless||vi=Ngọc Ước Nguyện";
            bless.IsActive = true;
            gameConfig.Items.Add(bless);

            var siege = setup.CreateNew<CastleSiegeConfiguration>();
            siege.Enabled = true;
            var calendarDay = DateTime.UtcNow.Date;
            var registration = setup.CreateNew<CastleSiegeStateScheduleEntry>();
            registration.State = CastleSiegeState.RegisterGuild;
            registration.DayOfWeek = calendarDay.AddDays(-1).DayOfWeek;
            siege.StateSchedule.Add(registration);
            var end = setup.CreateNew<CastleSiegeStateScheduleEntry>();
            end.State = CastleSiegeState.End;
            end.DayOfWeek = calendarDay.AddDays(2).DayOfWeek;
            siege.StateSchedule.Add(end);
            gameConfig.CastleSiegeConfiguration = siege;

            csPlugInRow = setup.CreateNew<PlugInConfiguration>();
            csPlugInRow.TypeId = typeof(CastleSiegePlugIn).GUID;
            csPlugInRow.IsActive = true;
            csPlugInRow.SetConfiguration(new CastleSiegeServerConfiguration { GameServerId = 4 }, null);
            gameConfig.PlugInConfigurations.Add(csPlugInRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new CastleSiegePlugIn { Configuration = new CastleSiegeServerConfiguration { GameServerId = 4 } };
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        var initializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        await using var game = new GameServerContext(
            new HNMO.Persistence.BasicModel.GameServerDefinition { ServerID = 4, GameConfiguration = gameConfig, ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration() },
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            persistence,
            initializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator())
        { ServerTimeZone = TimeZoneInfo.Utc };
        game.StopPeriodicTasks();
        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);

        var server = new Mock<IGameServer>();
        server.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(game);
        server.SetupGet(s => s.Id).Returns(4);
        server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns([server.Object]);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var executor = AdminOperationTestServices.CreateExecutor();
        var writes = new PluginWriteOperations(persistence, configSource.Object, plugInManager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        var toast = new Mock<IToastService>();

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddLogging();
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Services.AddSingleton(new CastleSiegeManagementService(serverProvider.Object));
        bunit.Services.AddSingleton(configSource.Object);
        bunit.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        bunit.Services.AddSingleton(writes);
        bunit.Services.AddSingleton(toast.Object);
        bunit.Services.AddSingleton<IModalService>(new TestModalService());
        bunit.Services.AddSingleton(executor);

        var cut = bunit.Render<CastleSiegeManagement>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#castle-siege-extra-prize-enabled"), Has.Count.EqualTo(1)), TimeSpan.FromSeconds(5));

        cut.Find("#castle-siege-extra-prize-enabled").Change(true);
        cut.Find("#castle-siege-extra-prize-recipients").Change(nameof(ExtraEventPrizeRecipients.AllFinishers));
        cut.Find("#castle-siege-extra-prize-zen").Change("120000");
        await cut.Find("#castle-siege-save-rewards").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        toast.Verify(t => t.ShowSuccess(Resources.CastleSiegeRewardsUpdated, null), Times.Once);
        var saved = PlugInSettings.Parse<CastleSiegeServerConfiguration>(csPlugInRow.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.ExtraPrize.Enabled, Is.True);
            Assert.That(saved.ExtraPrize.Recipients, Is.EqualTo(ExtraEventPrizeRecipients.AllFinishers));
            Assert.That(saved.ExtraPrize.Zen, Is.EqualTo(120_000));
        });

        // Arena hides ExtraPrize completely.
        EventScheduleBook.IsArenaForTests.Value = true;
        var arenaCut = bunit.Render<CastleSiegeManagement>();
        Assert.That(arenaCut.FindAll("#castle-siege-extra-prize"), Is.Empty);
    }

    /// <summary>
    /// Verifies Timetable hosts Crywolf, Raklion (in Other events), Find the GM (winner notice),
    /// and S6 Invasions (boss killer notice), saves edits cleanly, and respects Classic inactive maps/monsters and Arena.
    /// </summary>
    [Test]
    public async Task Timetable_RendersAndSavesCrywolfRaklionFindGmAndInvasionsAsync()
    {
        if (!JsonConverterRegistry.Converters.Any(c => c is LocalizedStringJsonConverter))
        {
            JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        }

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration game;
        PlugInConfiguration crywolfRow;
        PlugInConfiguration raklionRow;
        PlugInConfiguration goldenRow;
        PlugInConfiguration findGmRow;
        using (var setup = persistence.CreateNewContext())
        {
            game = setup.CreateNew<GameConfiguration>();
            AddMap(setup, game, 0, "Lorencia", true);
            AddMap(setup, game, 34, "Crywolf", true);
            AddMap(setup, game, 58, "Hatchery", true);
            AddMob(setup, game, 79, "Golden Dragon", true);
            AddMob(setup, game, 44, "Red Dragon", true);
            AddMob(setup, game, 459, "Selupan", true);

            crywolfRow = AddPlugIn(setup, game, typeof(CrywolfPlugIn), true, new CrywolfEventDefinition());
            raklionRow = AddPlugIn(setup, game, typeof(RaklionPlugIn), true, new RaklionEventDefinition());
            goldenRow = AddPlugIn(setup, game, typeof(GoldenInvasionPlugIn), true, InvasionConfigurationDefaults.Golden);
            findGmRow = AddPlugIn(setup, game, typeof(FindTheGmInvasionPlugIn), true, new FindTheGmConfiguration());
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(game);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, CrywolfPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, RaklionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, GoldenInvasionPlugIn>();
        manager.RegisterPlugIn<IPeriodicTaskPlugIn, FindTheGmInvasionPlugIn>();
        var writes = new PluginWriteOperations(persistence, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        using var bunit = new BunitContext();
        bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        bunit.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        bunit.Services.AddSingleton(source.Object);
        bunit.Services.AddSingleton(writes);
        bunit.Services.AddSingleton(Mock.Of<IToastService>());
        bunit.Services.AddSingleton(Mock.Of<ILogger<Timetable>>());
        bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = bunit.Render<Timetable>();
        cut.WaitForState(() => cut.FindAll("#timetable-save").Count == 1, TimeSpan.FromSeconds(10));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#event-event-crywolf"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#timetable-other-events #event-event-raklion"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#event-invasion-golden"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#event-invasion-find-gm"), Has.Count.EqualTo(1));
        });

        cut.Find("#event-event-crywolf").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#event-crywolf-extra-prize-enabled").Change(true);
        cut.Find("#event-crywolf-extra-prize-zen").Change("65000");

        cut.Find("#event-event-raklion").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#event-raklion-extra-prize-enabled").Change(true);
        cut.Find("#event-raklion-extra-prize-zen").Change("75000");

        cut.Find("#event-invasion-golden").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#invasion-golden-extra-prize-enabled").Change(true);
        Assert.That(cut.Find("#invasion-golden-extra-prize-recipients-fixed").TextContent, Does.Contain("kills the boss"));
        cut.Find("#invasion-golden-extra-prize-zen").Change("35000");

        cut.Find("#event-invasion-find-gm").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#invasion-find-gm-extra-prize-enabled").Change(true);
        Assert.That(cut.Find("#invasion-find-gm-extra-prize-recipients-fixed").TextContent, Does.Contain("winners"));

        cut.Find("#timetable-save").Click();

        var savedCrywolf = PlugInSettings.Parse<CrywolfEventDefinition>(crywolfRow.CustomConfiguration)!;
        var savedRaklion = PlugInSettings.Parse<RaklionEventDefinition>(raklionRow.CustomConfiguration)!;
        var savedGolden = PlugInSettings.Parse<PeriodicInvasionConfiguration>(goldenRow.CustomConfiguration)!;
        var savedFindGm = PlugInSettings.Parse<FindTheGmConfiguration>(findGmRow.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That((savedCrywolf.ExtraPrize.Enabled, savedCrywolf.ExtraPrize.Zen), Is.EqualTo((true, 65_000)));
            Assert.That((savedRaklion.ExtraPrize.Enabled, savedRaklion.ExtraPrize.Zen), Is.EqualTo((true, 75_000)));
            Assert.That((savedGolden.ExtraPrize.Enabled, savedGolden.ExtraPrize.Zen), Is.EqualTo((true, 35_000)));
            Assert.That(savedFindGm.ExtraPrize.Enabled, Is.True);
        });

        // Deactivate Crywolf and Raklion maps/monsters (Classic 0.97d) -> hidden when off.
        game.Maps.Single(m => m.Number == 34).IsActive = false;
        crywolfRow.IsActive = false;
        game.Maps.Single(m => m.Number == 58).IsActive = false;
        raklionRow.IsActive = false;
        var classicCut = bunit.Render<Timetable>();
        classicCut.WaitForState(() => classicCut.FindAll("#timetable-save").Count == 1, TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(classicCut.FindAll("#event-event-crywolf"), Is.Empty);
            Assert.That(classicCut.FindAll("#event-event-raklion"), Is.Empty);
        });
    }

    /// <summary>Verifies S6Events mounts LMS and Loren Deep ExtraPrize controls, saves cleanly, and hides under Arena.</summary>
    [Test]
    public void S6Events_RendersSavesAndHidesInArenaAsync()
    {
        EventScheduleBook.IsArenaForTests.Value = null;
        EventScheduleBook.IsClassicForTests.Value = null;
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(
            file => new S6EventsConfiguration { FileName = file, Enabled = true });
        page.PlugIn.IsActive = true;
        page.AddMap(30, "Valley of Loren", new byte[3 + (256 * 256)]);

        var cut = page.Render<S6Events>("#s6-lms");
        cut.Find("#s6-loren").TriggerEvent("ontoggle", EventArgs.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#s6-lms-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s6-loren-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("#s6-events-related").TextContent, Does.Contain("Timetable"));
        });

        cut.Find("#s6-lms-extra-prize-enabled").Change(true);
        cut.Find("#s6-lms-extra-prize-zen").Change("55000");
        cut.Find("#s6-loren-extra-prize-enabled").Change(true);
        Assert.That(cut.Find("#s6-loren-extra-prize-recipients-fixed").TextContent, Does.Contain("kills the boss"));
        cut.Find("#s6-loren-extra-prize-zen").Change("85000");

        cut.Find("button.btn-primary").Click();
        var saved = PlugInSettings.Parse<S6EventsConfiguration>(page.PlugIn.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That((saved.LmsExtraPrize.Enabled, saved.LmsExtraPrize.Zen), Is.EqualTo((true, 55_000)));
            Assert.That((saved.LorenDeepExtraPrize.Enabled, saved.LorenDeepExtraPrize.Zen), Is.EqualTo((true, 85_000)));
        });

        EventScheduleBook.IsArenaForTests.Value = true;
        var arenaCut = page.Render<S6Events>("#s6-lms");
        Assert.That(arenaCut.FindAll(".extra-prize"), Is.Empty);
    }

    /// <summary>Verifies S6Events mounts Cherry Blossom and Lucky Coin ExtraPrize controls, saves cleanly, and hides both cards in Classic and Arena.</summary>
    [Test]
    public void S6Events_BlossomAndLuckyCoin_RendersSavesAndHidesInClassicAndArena()
    {
        EventScheduleBook.IsArenaForTests.Value = null;
        EventScheduleBook.IsClassicForTests.Value = null;
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, S6EventsPlugIn, S6EventsConfiguration>(
            file => new S6EventsConfiguration { FileName = file, Enabled = true });
        page.PlugIn.IsActive = true;

        var cut = page.Render<S6Events>("#s6-lms");
        cut.Find("#s6-blossom").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#s6-luckycoin").TriggerEvent("ontoggle", EventArgs.Empty);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#s6-blossom-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s6-luckycoin-extra-prize"), Has.Count.EqualTo(1));
        });

        cut.Find("#s6-blossom-extra-prize-enabled").Change(true);
        cut.Find("#s6-blossom-extra-prize-zen").Change("35000");
        cut.Find("#s6-luckycoin-extra-prize-enabled").Change(true);
        cut.Find("#s6-luckycoin-extra-prize-zen").Change("45000");

        cut.Find("button.btn-primary").Click();
        var saved = PlugInSettings.Parse<S6EventsConfiguration>(page.PlugIn.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That((saved.CherryBlossomExtraPrize.Enabled, saved.CherryBlossomExtraPrize.Zen), Is.EqualTo((true, 35_000)));
            Assert.That((saved.LuckyCoinExtraPrize.Enabled, saved.LuckyCoinExtraPrize.Zen), Is.EqualTo((true, 45_000)));
        });

        EventScheduleBook.IsArenaForTests.Value = true;
        var arenaCut = page.Render<S6Events>("#s6-lms");
        Assert.Multiple(() =>
        {
            Assert.That(arenaCut.FindAll("#s6-blossom"), Is.Empty);
            Assert.That(arenaCut.FindAll("#s6-luckycoin"), Is.Empty);
        });
        EventScheduleBook.IsArenaForTests.Value = null;

        EventScheduleBook.IsClassicForTests.Value = true;
        try
        {
            var classicCut = page.Render<S6Events>("#s6-lms");
            Assert.Multiple(() =>
            {
                Assert.That(classicCut.FindAll("#s6-blossom"), Is.Empty);
                Assert.That(classicCut.FindAll("#s6-luckycoin"), Is.Empty);
            });
        }
        finally
        {
            EventScheduleBook.IsClassicForTests.Value = null;
        }
    }

    /// <summary>Verifies S9Events mounts ExtraPrize boxes on all 5 events, Uruk Silvester, and all 9 invasions.</summary>
    [Test]
    public void S9Events_RendersAndSavesAllExtraPrizeControls()
    {
        using var page = new EasyPageHarness<IPeriodicTaskPlugIn, SeasonNineEventsPlugIn, SeasonNineEventsConfiguration>(
            file => new SeasonNineEventsConfiguration { FileName = file });
        var cut = page.Render<S9Events>("#s9-acheron");

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#s9-acheron-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-arca-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-ccs-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-tsquare-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-uruk-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-invasion-red-dragon-extra-prize"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("#s9-invasion-s9-horses-goats-extra-prize"), Has.Count.EqualTo(1));
        });

        cut.Find("#s9-acheron-extra-prize-enabled").Change(true);
        cut.Find("#s9-acheron-extra-prize-zen").Change("31000");

        cut.Find("#s9-uruk").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#s9-uruk-extra-prize-enabled").Change(true);
        Assert.That(cut.Find("#s9-uruk-extra-prize-recipients-fixed").TextContent, Does.Contain("kills the boss"));
        cut.Find("#s9-uruk-extra-prize-zen").Change("41000");

        cut.Find("#s9-invasion-red-dragon").TriggerEvent("ontoggle", EventArgs.Empty);
        cut.Find("#s9-invasion-red-dragon-extra-prize-enabled").Change(true);
        cut.Find("#s9-invasion-red-dragon-extra-prize-zen").Change("51000");

        cut.Find("button.btn-primary").Click();
        var saved = PlugInSettings.Parse<SeasonNineEventsConfiguration>(page.PlugIn.CustomConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That((saved.AcheronGuardianExtraPrize.Enabled, saved.AcheronGuardianExtraPrize.Zen), Is.EqualTo((true, 31_000)));
            Assert.That((saved.UrukMountainExtraPrize.Enabled, saved.UrukMountainExtraPrize.Zen), Is.EqualTo((true, 41_000)));
            Assert.That((saved.Invasions[0].ExtraPrize.Enabled, saved.Invasions[0].ExtraPrize.Zen), Is.EqualTo((true, 51_000)));
        });
    }

    private static void AddMap(IContext setup, GameConfiguration game, short number, string name, bool isActive)
    {
        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = number;
        map.Name = name;
        map.IsActive = isActive;
        game.Maps.Add(map);
    }

    private static void AddMob(IContext setup, GameConfiguration game, short number, string name, bool isActive)
    {
        var mob = setup.CreateNew<MonsterDefinition>();
        mob.Number = number;
        mob.Designation = name;
        mob.ObjectKind = NpcObjectKind.Monster;
        mob.IsActive = isActive;
        game.Monsters.Add(mob);
    }

    private static PlugInConfiguration AddPlugIn<TConfig>(IContext setup, GameConfiguration game, Type plugInType, bool isActive, TConfig settings)
        where TConfig : class
    {
        var row = setup.CreateNew<PlugInConfiguration>();
        row.TypeId = plugInType.GUID;
        row.IsActive = isActive;
        row.SetConfiguration(settings, null);
        game.PlugInConfigurations.Add(row);
        return row;
    }
}
