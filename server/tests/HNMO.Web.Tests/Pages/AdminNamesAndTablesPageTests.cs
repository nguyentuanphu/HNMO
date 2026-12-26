// <copyright file="AdminNamesAndTablesPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>bUnit page tests for the five admin pages fixed in fix/109-admin-names-and-tables.</summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminNamesAndTablesPageTests
{
    /// <summary>Verifies <see cref="CastleSiegeManagement"/> shows monster name and picture instead of raw monster number.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CastleSiegePageShowsMonsterNameAndPictureInsteadOfRawNumberAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration cfg;
        using (var ctx = persistence.CreateNewContext())
        {
            cfg = ctx.CreateNew<GameConfiguration>();
            var map = ctx.CreateNew<GameMapDefinition>();
            map.Number = 30;
            map.Name = "Valley of Loren";
            map.TerrainData = new byte[256 * 256];
            cfg.Maps.Add(map);

            var gateMonster = ctx.CreateNew<MonsterDefinition>();
            gateMonster.Number = 277;
            gateMonster.Designation = "Castle Gate";
            cfg.Monsters.Add(gateMonster);

            var statueMonster = ctx.CreateNew<MonsterDefinition>();
            statueMonster.Number = 283;
            statueMonster.Designation = "Guardian Statue";
            cfg.Monsters.Add(statueMonster);

            var siege = ctx.CreateNew<CastleSiegeConfiguration>();
            siege.Enabled = true;
            siege.CastleSiegeMapDefinition = map;
            var npcCfg = ctx.CreateNew<CastleSiegeNpcDefinition>();
            npcCfg.MonsterDefinition = gateMonster;
            npcCfg.InstanceId = 1;
            npcCfg.IsPersistedToDatabase = false;
            siege.NpcDefinitions.Add(npcCfg);
            var calendarDay = DateTime.UtcNow.Date;
            var reg = ctx.CreateNew<CastleSiegeStateScheduleEntry>();
            reg.State = CastleSiegeState.RegisterGuild;
            reg.DayOfWeek = calendarDay.AddDays(-1).DayOfWeek;
            siege.StateSchedule.Add(reg);
            var end = ctx.CreateNew<CastleSiegeStateScheduleEntry>();
            end.State = CastleSiegeState.End;
            end.DayOfWeek = calendarDay.AddDays(2).DayOfWeek;
            siege.StateSchedule.Add(end);
            cfg.CastleSiegeConfiguration = siege;
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        using var loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
        var plugin = new CastleSiegePlugIn { Configuration = new CastleSiegeServerConfiguration { GameServerId = 4 } };
        var plugins = new PlugInManager(null, loggers, null, null);
        plugins.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugin);
        var initializer = new MapInitializer(cfg, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        await using var game = new GameServerContext(
            new HNMO.Persistence.BasicModel.GameServerDefinition { ServerID = 4, GameConfiguration = cfg, ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration() },
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            persistence,
            initializer,
            loggers,
            plugins,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator()) { ServerTimeZone = TimeZoneInfo.Utc };
        game.StopPeriodicTasks();
        await plugin.ExecuteTaskAsync(game).ConfigureAwait(false);

        var server = new Mock<IGameServer>();
        server.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(game);
        server.SetupGet(s => s.Id).Returns(4);
        server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        var provider = new Mock<IServerProvider>();
        provider.SetupGet(p => p.Servers).Returns([server.Object]);

        var cfgSource = new Mock<IDataSource<GameConfiguration>>();
        cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);

        await using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ui.Services.AddLogging();
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton(new CastleSiegeManagementService(provider.Object));
        ui.Services.AddSingleton<IDataSource<GameConfiguration>>(cfgSource.Object);
        ui.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        ui.Services.AddSingleton<IModalService>(Mock.Of<IModalService>());
        ui.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());

        var cut = ui.Render<CastleSiegeManagement>();
        var html = cut.Markup;
        Assert.That(html, Does.Contain("Castle Gate").Or.Contain("Guardian Statue"));
        Assert.That(html, Does.Not.Contain("<td>277</td>"));
        Assert.That(html, Does.Not.Contain("<td>283</td>"));
    }

    /// <summary>Verifies <see cref="CharacterTools"/> shows map names without (#number) codes.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CharacterToolsPageShowsMapNamesWithoutNumericPrefixCodesAsync()
    {
        var prev = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            using var ctx = provider.CreateNewContext();
            var cfg = ctx.CreateNew<GameConfiguration>();
            cfg.MaximumLevel = 400;
            var map = ctx.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            map.IsActive = true;
            cfg.Maps.Add(map);
            var cc = ctx.CreateNew<CharacterClass>();
            cc.Number = 0;
            cc.Name = "Dark Wizard";
            cfg.CharacterClasses.Add(cc);
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            using var pctx = provider.CreateNewPlayerContext(cfg);
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "ann";
            var ch = pctx.CreateNew<Character>();
            ch.Name = "AnnWiz";
            ch.CurrentMap = map;
            ch.CharacterClass = cc;
            ch.Inventory = pctx.CreateNew<ItemStorage>();
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.Level, 50f));
            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);

            var cfgSource = new Mock<IDataSource<GameConfiguration>>();
            cfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
            var login = new Mock<ILoginServer>();
            login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            var servers = new Mock<IServerProvider>();
            servers.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

            await using var ui = new BunitContext();
            ui.AddAdministratorAuthorization();
            ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ui.Services.AddSingleton(new CharacterToolsOperations(provider, cfgSource.Object, login.Object, servers.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false }));

            var cut = ui.Render<CharacterTools>();
            cut.Find("#charToolsLookupName").Change("AnnWiz");
            cut.FindAll("button").First(b => b.TextContent.Contains("Load character", StringComparison.Ordinal)).Click();
            cut.WaitForState(() => cut.Markup.Contains("AnnWiz", StringComparison.Ordinal) && cut.Markup.Contains("Lorencia", StringComparison.Ordinal), TimeSpan.FromSeconds(3));

            var html = cut.Markup;
            Assert.That(html, Does.Contain("Lorencia"));
            Assert.That(html, Does.Not.Contain("(#0"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prev;
        }
    }

    /// <summary>Verifies <see cref="Plugins"/> renders 3 columns with name and description before small type name.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task PluginsPageShowsNameAndDescriptionBeforeSmallTypeNameAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration cfg;
        using (var ctx = provider.CreateNewContext())
        {
            cfg = ctx.CreateNew<GameConfiguration>();
            var plugInCfg = ctx.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(CustomRanksPlugIn).GUID;
            plugInCfg.IsActive = true;
            cfg.PlugInConfigurations.Add(plugInCfg);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new CustomRanksPlugIn());
        var ops = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        await using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ui.Services.AddLogging();
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton<IModalService>(Mock.Of<IModalService>());
        ui.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        var controller = new PlugInController(source.Object, Mock.Of<IModalService>(), provider, ops, Mock.Of<IToastService>());
        ui.Services.AddSingleton(controller);
        ui.Services.AddSingleton<IDataService<PlugInConfigurationViewItem>>(controller);

        var cut = ui.Render<Plugins>();
        var headers = cut.FindAll("thead tr:first-child th").Select(th => th.TextContent).ToList();
        Assert.That(headers.Count, Is.EqualTo(3));
        Assert.That(cut.Markup, Does.Contain("HNMO Custom Ranks"));
        Assert.That(cut.Markup, Does.Not.Contain("CustomRanksPlugIn"));
        Assert.That(cut.Markup, Does.Not.Contain($"title=\"{typeof(CustomRanksPlugIn).GUID}\""));
    }

    /// <summary>Verifies <see cref="ChatCommands"/> renders parameters in stacked cards instead of an inner table.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ChatCommandsPageRendersParametersWithoutInnerTableAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration cfg;
        using (var ctx = provider.CreateNewContext())
        {
            cfg = ctx.CreateNew<GameConfiguration>();
            var plugInCfg = ctx.CreateNew<PlugInConfiguration>();
            plugInCfg.TypeId = typeof(AddStatChatCommandPlugIn).GUID;
            plugInCfg.IsActive = true;
            cfg.PlugInConfigurations.Add(plugInCfg);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(cfg);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(new AddStatChatCommandPlugIn());
        var ops = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        await using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ui.Services.AddLogging();
        ui.Services.AddSingleton<NavigationHistory>();
        ui.Services.AddSingleton<IToastService>(Mock.Of<IToastService>());
        ui.Services.AddSingleton<AdminPolicyGuard>();
        var plugInController = new PlugInController(source.Object, Mock.Of<IModalService>(), provider, ops, Mock.Of<IToastService>());
        var controller = new ChatCommandController(source.Object, plugInController);
        ui.Services.AddSingleton(controller);
        ui.Services.AddSingleton<IDataService<ChatCommandViewItem>>(controller);

        var cut = ui.Render<ChatCommands>();
        Assert.That(cut.FindAll("details"), Is.Not.Empty);
        Assert.That(cut.FindAll("details table"), Is.Empty);
        var badges = cut.FindAll("details .badge").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(badges, Is.Not.Empty);
        Assert.That(badges.All(b => b is "Required" or "Optional"), Is.True);
    }

    /// <summary>Verifies <see cref="CustomRanks"/> renders tiers without a horizontal-scroll table and shows title in header.</summary>
    [Test]
    public void CustomRanksPageRendersTiersWithoutHorizontalScrollTable()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, CustomRanksPlugIn, CustomRankConfiguration>(file => new() { FileName = file });
        var cut = page.Render<CustomRanks>("#crChat");
        Assert.That(cut.FindAll(".table-responsive"), Is.Empty);
        Assert.That(cut.FindAll("table"), Is.Empty);
        var headers = cut.FindAll(".border.rounded.p-3 span.fw-semibold").Select(s => s.TextContent.Trim()).ToList();
        Assert.That(headers, Is.Not.Empty);
        Assert.That(headers[0], Is.Not.EqualTo("rookie"));
    }
}
