// <copyright file="CastleSiegeRewardConfigurationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Mcp;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies Castle Siege reward configuration on the administration panel:
/// default empty state in EN and VI, selecting a reward item by name and picture,
/// saving guild scores, and refusing when persistence fails to save.
/// </summary>
[TestFixture]
public sealed class CastleSiegeRewardConfigurationTests
{
    /// <summary>Default Castle Siege configuration has no rewards and the panel says so plainly in EN and VI.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task EmptyDefaultShowsPlainNoticeInBothLanguagesAsync(string culture)
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var ci = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = ci;
            CultureInfo.CurrentCulture = ci;

            using var context = new BunitContext();
            var (management, configuration, _, _, _) = await CreateHarnessAsync().ConfigureAwait(false);
            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);

            context.Services.AddLogging();
            context.Services.AddSingleton<NavigationHistory>();
            context.Services.AddSingleton(management);
            context.Services.AddSingleton(configSource.Object);
            context.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
            context.Services.AddSingleton<IModalService>(new TestModalService());
            context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());

            var component = context.Render<CastleSiegeManagement>();

            Assert.That(configuration.CastleSiegeConfiguration!.RewardItemDefinition, Is.Null);
            Assert.That(configuration.CastleSiegeConfiguration.GuildScoreCastleSiege, Is.EqualTo(0));
            Assert.That(configuration.CastleSiegeConfiguration.GuildScoreCastleSiegeMembers, Is.EqualTo(0));
            Assert.That(component.Find("#castle-siege-no-rewards").TextContent, Does.Contain(Resources.CastleSiegeNoRewardsConfigured));
            Assert.That(component.Find("#castle-siege-no-reward-item").TextContent, Does.Contain(Resources.CastleSiegeNoRewardItem));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>Selecting a reward item by name/picture and saving guild scores updates both persistence and runtime config, and clearing removes the item.</summary>
    [Test]
    public async Task SelectingItemByNameAndSavingUpdatesConfigurationAsync()
    {
        using var context = new BunitContext();
        var (management, configuration, persistence, _, _) = await CreateHarnessAsync().ConfigureAwait(false);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var toast = new Mock<IToastService>();

        context.Services.AddLogging();
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(management);
        context.Services.AddSingleton(configSource.Object);
        context.Services.AddSingleton<IToastService>(toast.Object);
        context.Services.AddSingleton<IModalService>(new TestModalService());
        context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());

        var component = context.Render<CastleSiegeManagement>();

        // Open item picker and choose Jewel of Soul (14:14) by name.
        component.Find("#castle-siege-add-reward-item").Click();
        component.Find("#castle-siege-reward-item button.lookup-number__value").Click();
        component.Find("input.lookup-number__search").Input("Jewel of Soul");
        var choice = component.FindAll("button.lookup-number__choice").First(b => b.TextContent.Contains("Jewel of Soul", StringComparison.Ordinal));
        choice.Click();

        component.Find("#castle-siege-winner-score").Change("15");
        component.Find("#castle-siege-alliance-score").Change("5");
        component.Find("#castle-siege-participant-min-seconds").Change("120");
        await component.Find("#castle-siege-save-rewards").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        toast.Verify(t => t.ShowSuccess(Resources.CastleSiegeRewardsUpdated, null), Times.Once);
        Assert.That(configuration.CastleSiegeConfiguration!.RewardItemDefinition, Is.Not.Null);
        Assert.That(configuration.CastleSiegeConfiguration.RewardItemDefinition!.Group, Is.EqualTo(14));
        Assert.That(configuration.CastleSiegeConfiguration.RewardItemDefinition.Number, Is.EqualTo(14));
        Assert.That(configuration.CastleSiegeConfiguration.GuildScoreCastleSiege, Is.EqualTo(15));
        Assert.That(configuration.CastleSiegeConfiguration.GuildScoreCastleSiegeMembers, Is.EqualTo(5));
        Assert.That(configuration.CastleSiegeConfiguration.ParticipantRewardMinSeconds, Is.EqualTo(120));
        Assert.That(component.FindAll("#castle-siege-no-rewards"), Is.Empty);

        using (var checkContext = persistence.CreateNewContext())
        {
            var persisted = (await checkContext.GetAsync<CastleSiegeConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(persisted.RewardItemDefinition?.Number, Is.EqualTo(14));
            Assert.That(persisted.GuildScoreCastleSiege, Is.EqualTo(15));
            Assert.That(persisted.GuildScoreCastleSiegeMembers, Is.EqualTo(5));
            Assert.That(persisted.ParticipantRewardMinSeconds, Is.EqualTo(120));
        }

        // Remove the item and save again.
        component.Find("#castle-siege-clear-reward-item").Click();
        await component.Find("#castle-siege-save-rewards").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(configuration.CastleSiegeConfiguration.RewardItemDefinition, Is.Null);
    }

    /// <summary>The Lord's Mix is on at first; switching it off is saved, counts at once in the running game, and a negative limit is refused.</summary>
    [Test]
    public async Task LordsMixIsSwitchedOffAsync()
    {
        using var context = new BunitContext();
        var (management, configuration, persistence, _, _) = await CreateHarnessAsync().ConfigureAwait(false);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var toast = new Mock<IToastService>();
        context.Services.AddLogging();
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(management);
        context.Services.AddSingleton(configSource.Object);
        context.Services.AddSingleton<IToastService>(toast.Object);
        context.Services.AddSingleton<IModalService>(new TestModalService());
        context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
        var component = context.Render<CastleSiegeManagement>();
        Assert.That(component.Find("#castle-siege-lords-mix-enabled").HasAttribute("checked"), Is.True);

        component.Find("#castle-siege-lords-mix-enabled").Change(false);
        component.Find("#castle-siege-lords-mix-limit").Change("2");
        component.Find("#castle-siege-lords-mix-period").Change("SiegeCycle");
        await component.Find("#castle-siege-save-lords-mix").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        toast.Verify(t => t.ShowSuccess(Resources.CastleSiegeLordsMixUpdated, null), Times.Once);
        using (var check = persistence.CreateNewContext())
        {
            var saved = (await check.GetAsync<CastleSiegeConfiguration>().ConfigureAwait(false)).Single();
            Assert.That((saved.LordsMixEnabled, saved.LordsMixLimit, saved.LordsMixLimitPeriod), Is.EqualTo((false, 2, LordsMixLimitPeriod.SiegeCycle)));
        }

        Assert.That(configuration.CastleSiegeConfiguration!.LordsMixEnabled, Is.False);
        component.Find("#castle-siege-lords-mix-limit").Change("-1");
        await component.Find("#castle-siege-save-lords-mix").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        toast.Verify(t => t.ShowError(Resources.CastleSiegeErrorLordsMixOutOfRange, null), Times.Once);
        Assert.That(configuration.CastleSiegeConfiguration.LordsMixLimit, Is.EqualTo(2));
    }

    /// <summary>The Arena has no switch for the Lord's Mix, but says why; the other seasons have the switch and no such text.</summary>
    /// <param name="season">The season of the panel.</param>
    /// <param name="culture">The language.</param>
    /// <param name="expected">A part of the reason; <c>null</c>, if the mix is available.</param>
    [TestCase(HnmoSeasonInstance.Arena, "en", "the Arena has no Castle Siege")]
    [TestCase(HnmoSeasonInstance.Arena, "vi", "Đấu trường không có Công Thành")]
    [TestCase(HnmoSeasonInstance.SeasonSix, "en", null)]
    [TestCase(HnmoSeasonInstance.SeasonNine, "en", null)]
    public async Task ArenaSaysWhyThereIsNoLordsMixAsync(string season, string culture, string? expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            using var context = new BunitContext();
            var (management, configuration, _, _, _) = await CreateHarnessAsync().ConfigureAwait(false);
            if (season == HnmoSeasonInstance.Arena)
            {
                // The Arena never runs a siege, so its game servers have no castle.
                var server = new Mock<IGameServer>();
                server.SetupGet(s => s.Id).Returns(4);
                var provider = new Mock<IServerProvider>();
                provider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { server.Object });
                management = new CastleSiegeManagementService(provider.Object);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
            context.Services.AddLogging();
            context.Services.AddSingleton(new AdminPanelSeason(season));
            context.Services.AddSingleton<NavigationHistory>();
            context.Services.AddSingleton(management);
            context.Services.AddSingleton(configSource.Object);
            context.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
            context.Services.AddSingleton<IModalService>(new TestModalService());
            context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());

            var component = context.Render<CastleSiegeManagement>();

            Assert.That(component.FindAll("#castle-siege-lords-mix-enabled"), Has.Count.EqualTo(expected is null ? 1 : 0));
            Assert.That(component.FindAll("#castle-siege-lords-mix-arena"), Has.Count.EqualTo(expected is null ? 0 : 1));
            if (expected is not null)
            {
                Assert.That(component.Find("#castle-siege-lords-mix-arena").TextContent, Does.Contain(expected));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>When SaveChangesAsync returns false, the panel reports an error and leaves the in-memory configuration unchanged.</summary>
    [Test]
    public async Task SaveFailureReportsErrorAndDoesNotMutateConfigurationAsync()
    {
        using var context = new BunitContext();
        var (management, configuration, _, rejectSave, _) = await CreateHarnessAsync().ConfigureAwait(false);
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var toast = new Mock<IToastService>();

        context.Services.AddLogging();
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(management);
        context.Services.AddSingleton(configSource.Object);
        context.Services.AddSingleton<IToastService>(toast.Object);
        context.Services.AddSingleton<IModalService>(new TestModalService());
        context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());

        var component = context.Render<CastleSiegeManagement>();

        rejectSave.Value = true;
        component.Find("#castle-siege-winner-score").Change("25");
        await component.Find("#castle-siege-save-rewards").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);

        toast.Verify(t => t.ShowError(Resources.CastleSiegeErrorSaveFailed, null), Times.Once);
        toast.Verify(t => t.ShowSuccess(It.IsAny<string>(), It.IsAny<string?>()), Times.Never);
        Assert.That(configuration.CastleSiegeConfiguration!.GuildScoreCastleSiege, Is.EqualTo(0));
    }

    private static async Task<(CastleSiegeManagementService Management, GameConfiguration Configuration, IPersistenceContextProvider Persistence, StrongBoxBool RejectSave, GameServerContext Game)> CreateHarnessAsync()
    {
        var rejectSave = new StrongBoxBool();
        var innerPersistence = new InMemoryPersistenceContextProvider();
        var persistenceMock = new Mock<IPersistenceContextProvider>();
        persistenceMock
            .Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration>()))
            .Returns((Type type, bool useTracking, GameConfiguration gameConfig) =>
            {
                var innerCtx = innerPersistence.CreateNewTypedContext(type, useTracking, gameConfig);
                if (type != typeof(CastleSiegeConfiguration))
                {
                    return innerCtx;
                }

                var ctxMock = new Mock<IContext>();
                ctxMock.Setup(c => c.GetByIdAsync<CastleSiegeConfiguration>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                    .Returns((Guid id, CancellationToken ct) => innerCtx.GetByIdAsync<CastleSiegeConfiguration>(id, ct));
                ctxMock.Setup(c => c.GetByIdAsync<ItemDefinition>(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                    .Returns((Guid id, CancellationToken ct) => innerCtx.GetByIdAsync<ItemDefinition>(id, ct));
                ctxMock.Setup(c => c.GetAsync<CastleSiegeConfiguration>(It.IsAny<CancellationToken>()))
                    .Returns((CancellationToken ct) => innerCtx.GetAsync<CastleSiegeConfiguration>(ct));
                ctxMock.Setup(c => c.GetAsync<ItemDefinition>(It.IsAny<CancellationToken>()))
                    .Returns((CancellationToken ct) => innerCtx.GetAsync<ItemDefinition>(ct));
                ctxMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
                    .Returns((CancellationToken ct) => rejectSave.Value ? ValueTask.FromResult(false) : innerCtx.SaveChangesAsync(ct));
                ctxMock.Setup(c => c.Dispose()).Callback(() => innerCtx.Dispose());
                return ctxMock.Object;
            });
        persistenceMock.Setup(p => p.CreateNewContext()).Returns(() => innerPersistence.CreateNewContext());
        persistenceMock.Setup(p => p.CreateNewContext(It.IsAny<GameConfiguration>())).Returns((GameConfiguration gc) => innerPersistence.CreateNewContext(gc));
        var persistence = persistenceMock.Object;

        GameConfiguration configuration;
        var calendarDay = DateTime.UtcNow.Date;
        using (var storage = innerPersistence.CreateNewContext())
        {
            configuration = storage.CreateNew<GameConfiguration>();
            var bless = storage.CreateNew<ItemDefinition>();
            bless.Group = 14;
            bless.Number = 13;
            bless.Name = "Jewel of Bless";
            configuration.Items.Add(bless);

            var soul = storage.CreateNew<ItemDefinition>();
            soul.Group = 14;
            soul.Number = 14;
            soul.Name = "Jewel of Soul";
            configuration.Items.Add(soul);

            var siege = storage.CreateNew<CastleSiegeConfiguration>();
            siege.Enabled = true;
            configuration.CastleSiegeConfiguration = siege;

            var registration = storage.CreateNew<CastleSiegeStateScheduleEntry>();
            registration.State = CastleSiegeState.RegisterGuild;
            registration.DayOfWeek = calendarDay.AddDays(-1).DayOfWeek;
            siege.StateSchedule.Add(registration);

            var end = storage.CreateNew<CastleSiegeStateScheduleEntry>();
            end.State = CastleSiegeState.End;
            end.DayOfWeek = calendarDay.AddDays(2).DayOfWeek;
            siege.StateSchedule.Add(end);

            await storage.SaveChangesAsync().ConfigureAwait(false);
        }

        var loggers = LoggerFactory.Create(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Warning));
        var plugin = new CastleSiegePlugIn { Configuration = new CastleSiegeServerConfiguration { GameServerId = 4 } };
        var plugins = new PlugInManager(null, loggers, null, null);
        plugins.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugin);
        var initializer = new MapInitializer(configuration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var game = new GameServerContext(
            new HNMO.Persistence.BasicModel.GameServerDefinition { ServerID = 4, GameConfiguration = configuration, ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration() },
            Mock.Of<IGuildServer>(), Mock.Of<IEventPublisher>(), Mock.Of<ILoginServer>(), Mock.Of<IFriendServer>(), persistence,
            initializer, loggers, plugins, NullDropGenerator.Instance, new ConfigurationChangeMediator()) { ServerTimeZone = TimeZoneInfo.Utc };
        game.StopPeriodicTasks();
        await plugin.ExecuteTaskAsync(game).ConfigureAwait(false);

        var server = new Mock<IGameServer>();
        server.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(game);
        server.SetupGet(s => s.Id).Returns(4);
        server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns(new List<IManageableServer> { server.Object });
        return (new CastleSiegeManagementService(provider.Object), configuration, innerPersistence, rejectSave, game);
    }

    private sealed class StrongBoxBool
    {
        public bool Value { get; set; }
    }
}
