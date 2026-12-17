// <copyright file="BotFairnessAndAntiLeakWebTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Web API and service tests for Track 3 bot guards (<see cref="CashShopCoinService"/>, <see cref="BankTopUpService"/>,
/// and <see cref="ServerController"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotFairnessAndAntiLeakWebTests
{
    /// <summary>
    /// Verifies <see cref="CashShopCoinService"/> and <see cref="BankTopUpService"/> refuse to summarize or
    /// credit bot accounts.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CoinAndBankTopUpServices_RejectBotAccountsAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var ctx = persistence.CreateNewPlayerContext(new GameConfiguration()))
        {
            var botAccount = ctx.CreateNew<Account>();
            botAccount.LoginName = "bot_100";
            botAccount.IsBot = true;

            var humanAccount = ctx.CreateNew<Account>();
            humanAccount.LoginName = "human100";
            humanAccount.IsBot = false;

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var gameConfigSource = new Mock<IDataSource<GameConfiguration>>();
        gameConfigSource
            .Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GameConfiguration());

        var coinService = new CashShopCoinService(persistence, gameConfigSource.Object);

        Assert.That(await coinService.GetSummaryAsync("bot_100").ConfigureAwait(false), Is.Null);
        var (grantStatus, _) = await coinService.GrantAsync("bot_100", CashShopCoinType.WCoinC, 500, "test", "ref-bot-1", "admin").ConfigureAwait(false);
        Assert.That(grantStatus, Is.EqualTo(CashShopCoinGrantStatus.AccountNotFound));
        var (setStatus, _) = await coinService.SetBalanceAsync("bot_100", CashShopCoinType.WCoinC, 500, "test", "admin").ConfigureAwait(false);
        Assert.That(setStatus, Is.EqualTo(CashShopCoinGrantStatus.AccountNotFound));

        var bankService = new BankTopUpService(
            coinService,
            NullLogger<BankTopUpService>.Instance);
        var bankCfg = new BankTopUpConfiguration
        {
            TransferPrefix = "HNMO",
            MinimumVnd = 10_000,
            VndPerCoin = 100,
            Accounts = [new BankTopUpAccount { Bin = "970415", Number = "123456" }],
        };

        var (pendingResult, _) = await bankService.CreatePendingAsync("bot_100", 50_000, "970415", "123456", bankCfg, "ticket1").ConfigureAwait(false);
        Assert.That(pendingResult, Is.EqualTo(BankTopUpCreateResult.AccountNotFound));

        var topUpResult = await bankService.CreditAsync(
            new BankTransfer("casso", "t1", "ft-bot-1", 50_000, "HNMO bot_100"),
            bankCfg).ConfigureAwait(false);
        Assert.That(topUpResult, Is.EqualTo(BankTopUpResult.AccountNotFound));

        // Human account still succeeds normally.
        var (humanGrantStatus, _) = await coinService.GrantAsync("human100", CashShopCoinType.WCoinC, 500, "test", "ref-human-1", "admin").ConfigureAwait(false);
        Assert.That(humanGrantStatus, Is.EqualTo(CashShopCoinGrantStatus.Created));
    }

    /// <summary>
    /// Verifies <c>GET /api/status</c> excludes bots from <c>playersList</c> when <see cref="BotConfiguration.HideBotsFromPublicListings"/>
    /// is true and respects <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/> for <c>players</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ServerControllerStatus_HidesBotsFromPlayersListAndHonorsLoadIndicatorFlagAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Persistence.BasicModel.GameConfiguration();
        var mapDef = new Persistence.BasicModel.GameMapDefinition
        {
            Number = 0,
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        gameConfig.Maps.Add(mapDef);
        var charClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true, HomeMap = mapDef };
        var gameServerDef = new GameServerDefinition
        {
            ServerID = 1,
            Description = "GS1",
            GameConfiguration = gameConfig,
            ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 10,
                Maps = { mapDef },
            },
        };

        var botConfig = new BotConfiguration
        {
            HideBotsFromPublicListings = true,
            IncludeBotsInLoadIndicators = false,
        };
        var plugInManager = new PlugInManager(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(botConfig),
                },
            ],
            NullLoggerFactory.Instance,
            null,
            null);
        var gameServer = new GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            Mock.Of<IConfigurationChangeMediator>());
        var activeBotConfig = BotFeaturePlugIn.GetConfiguration(gameServer.Context)!;

        var human = new TestWebPlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "human1", IsBot = false },
        };
        var humanChar = new Persistence.BasicModel.Character
        {
            Name = "RealPlayer",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        };
        await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await human.SetSelectedCharacterAsync(humanChar).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(human).ConfigureAwait(false);

        var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "bot_1", IsBot = true },
        };
        var botChar = new Persistence.BasicModel.Character
        {
            Name = "BotPlayer",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        };
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await bot.SetSelectedCharacterAsync(botChar).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(bot).ConfigureAwait(false);

        var controller = new ServerController(
            new Dictionary<int, IGameServer> { [1] = gameServer },
            null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var websiteController = new WebsiteController(
            new Dictionary<int, IGameServer> { [1] = gameServer })
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var res1 = (OkObjectResult)await controller.ServerStateAsync().ConfigureAwait(false);
        using (var doc1 = JsonDocument.Parse((string)res1.Value!))
        {
            Assert.That(doc1.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(1));
            var list = doc1.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(list, Is.EqualTo(new[] { "RealPlayer" }));
        }

        var webRes1 = (OkObjectResult)websiteController.Get();
        using (var webDoc1 = JsonDocument.Parse(JsonSerializer.Serialize(webRes1.Value!)))
        {
            Assert.That(webDoc1.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
        }

        activeBotConfig.HideBotsFromPublicListings = false;
        activeBotConfig.IncludeBotsInLoadIndicators = true;
        var res2 = (OkObjectResult)await controller.ServerStateAsync().ConfigureAwait(false);
        using (var doc2 = JsonDocument.Parse((string)res2.Value!))
        {
            Assert.That(doc2.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(2));
            var list = doc2.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(list, Is.EquivalentTo(new[] { "RealPlayer", "BotPlayer" }));
        }

        var webRes2 = (OkObjectResult)websiteController.Get();
        using (var webDoc2 = JsonDocument.Parse(JsonSerializer.Serialize(webRes2.Value!)))
        {
            Assert.That(webDoc2.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(2));
        }
    }

    /// <summary>
    /// Should-Fix #2: Verifies public <see cref="WebsiteTrackerController"/> endpoints filter bot activity rows
    /// (live events, item history, and PvP feed) while <see cref="ActivityLogPlugIn"/> still retains bot records
    /// for admin auditing.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WebsiteTrackerController_FiltersBotActivitiesWhileAdminActivityLogKeepsThemAsync()
    {
        var actLogFile = Path.Combine(Path.GetTempPath(), $"actlog-tracker-{Guid.NewGuid():N}.jsonl");
        ActivityLogStore.ResetForTests();
        try
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new Persistence.BasicModel.GameConfiguration();
            var mapDef = new Persistence.BasicModel.GameMapDefinition
            {
                Number = 0,
                Name = "Lorencia",
                TerrainData = new byte[ushort.MaxValue + 3],
            };
            gameConfig.Maps.Add(mapDef);
            var charClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true, HomeMap = mapDef };

            using (var accountCtx = persistence.CreateNewPlayerContext(gameConfig))
            {
                var botAccount = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                botAccount.LoginName = "bot_tracker";
                botAccount.IsBot = true;

                var humanAccount = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                humanAccount.LoginName = "human_tracker";
                humanAccount.IsBot = false;

                await accountCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var pluginCtx = persistence.CreateNewTypedContext(typeof(Persistence.BasicModel.PlugInConfiguration), true))
            {
                var websiteCfg = pluginCtx.CreateNew<Persistence.BasicModel.PlugInConfiguration>();
                websiteCfg.TypeId = typeof(WebsitePlugIn).GUID;
                websiteCfg.IsActive = true;
                websiteCfg.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration
                {
                    TrackerEnabled = true,
                    TrackerShowCharacterNames = true,
                });
                await pluginCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var gameServerDef = new GameServerDefinition
            {
                ServerID = 1,
                Description = "GS1",
                GameConfiguration = gameConfig,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
                {
                    MaximumPlayers = 10,
                    Maps = { mapDef },
                },
            };
            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration
                    {
                        TypeId = typeof(BotFeaturePlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()),
                    },
                    new PlugInConfiguration
                    {
                        TypeId = typeof(ActivityLogPlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { Enabled = true, FileName = actLogFile }),
                    },
                ],
                NullLoggerFactory.Instance,
                null,
                null);
            var gameServer = new GameServer(
                gameServerDef,
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                Mock.Of<ILoginServer>(),
                persistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                plugInManager,
                Mock.Of<IConfigurationChangeMediator>());

            var human = new TestWebPlayer(gameServer.Context)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "human_tracker", IsBot = false },
            };
            var humanChar = new Persistence.BasicModel.Character
            {
                Name = "RealWeb",
                CharacterClass = charClass,
                CurrentMap = mapDef,
                Inventory = new Persistence.BasicModel.ItemStorage(),
            };
            await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await human.SetSelectedCharacterAsync(humanChar).ConfigureAwait(false);

            var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "bot_tracker", IsBot = true },
            };
            var botChar = new Persistence.BasicModel.Character
            {
                Name = "BotWeb",
                CharacterClass = charClass,
                CurrentMap = mapDef,
                Inventory = new Persistence.BasicModel.ItemStorage(),
            };
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await bot.SetSelectedCharacterAsync(botChar).ConfigureAwait(false);

            var jewelDef = new Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" };
            var sharedSerial = Guid.NewGuid();
            var botItem = new Persistence.BasicModel.Item { Definition = jewelDef, Serial = sharedSerial };
            var humanItem = new Persistence.BasicModel.Item { Definition = jewelDef, Serial = sharedSerial };

            var actLog = ActivityLogPlugIn.Get(gameServer.Context)!;
            actLog.RecordLoot(bot, botItem, "Lorencia");
            actLog.RecordLoot(human, humanItem, "Lorencia");
            actLog.RecordPvpKill(bot, human);

            // Also append a legacy row without IsBot metadata to ensure tracker checks account records too.
            var legacyBotSerial = Guid.NewGuid();
            ActivityLogStore.Open(actLogFile).Append(new ActivityLogEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Kind = ActivityKind.Loot,
                Account = "bot_tracker",
                Character = "BotWeb",
                ItemSummary = "Jewel of Bless",
                ItemSerials = legacyBotSerial.ToString("N"),
            });

            var adminRows = ActivityLogStore.Open(actLogFile).Query(new ActivityLogQuery { Account = "bot_tracker" });

            using var cache = new MemoryCache(new MemoryCacheOptions());
            var controller = new WebsiteTrackerController(
                persistence,
                new Dictionary<int, IGameServer> { [1] = gameServer },
                cache,
                TimeProvider.System)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var trackerRes = (OkObjectResult)await controller.GetAsync().ConfigureAwait(false);
            var itemRes = (OkObjectResult)await controller.GetItemAsync(sharedSerial).ConfigureAwait(false);
            var legacyItemRes = (OkObjectResult)await controller.GetItemAsync(legacyBotSerial).ConfigureAwait(false);
            var pvpRes = (OkObjectResult)await controller.GetPvpAsync().ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(adminRows.Count(r => r.Kind == ActivityKind.Loot), Is.GreaterThanOrEqualTo(2));
                Assert.That(adminRows.Any(r => r.Kind == ActivityKind.PvpKill), Is.True);

                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(trackerRes.Value!)))
                {
                    var characters = doc.RootElement.GetProperty("events").EnumerateArray()
                        .Select(e => e.GetProperty("character").GetString())
                        .ToArray();
                    Assert.That(characters, Is.EqualTo(new[] { "RealWeb" }));
                }

                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(itemRes.Value!)))
                {
                    var characters = doc.RootElement.GetProperty("events").EnumerateArray()
                        .Select(e => e.GetProperty("character").GetString())
                        .ToArray();
                    Assert.That(characters, Is.EqualTo(new[] { "RealWeb" }));
                }

                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(legacyItemRes.Value!)))
                {
                    Assert.That(doc.RootElement.GetProperty("events").GetArrayLength(), Is.EqualTo(0));
                }

                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(pvpRes.Value!)))
                {
                    var totalPvp = doc.RootElement.GetProperty("groups").EnumerateArray()
                        .Sum(g => g.GetProperty("events").GetArrayLength());
                    Assert.That(totalPvp, Is.EqualTo(0));
                }
            });
        }
        finally
        {
            ActivityLogStore.ResetForTests();
            if (File.Exists(actLogFile))
            {
                File.Delete(actLogFile);
            }
        }
    }

    /// <summary>
    /// Should-Fix #3: Under default <see cref="BotConfiguration"/> (<c>HideBotsFromPublicListings = true</c>,
    /// <c>IncludeBotsInLoadIndicators = true</c>), <c>/api/status</c> and public website endpoints must reconcile
    /// player totals with the visible public player lists while keeping <see cref="IGameServer.CurrentConnections"/>
    /// accurate for admin monitoring.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task StatusAndWebsiteTotals_MatchVisiblePlayersUnderDefaultConfigWhileAdminCountStaysAccurateAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Persistence.BasicModel.GameConfiguration();
        var mapDef = new Persistence.BasicModel.GameMapDefinition
        {
            Number = 0,
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        gameConfig.Maps.Add(mapDef);
        var charClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true, HomeMap = mapDef };
        var gameServerDef = new GameServerDefinition
        {
            ServerID = 1,
            Description = "GS1",
            GameConfiguration = gameConfig,
            ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 10,
                Maps = { mapDef },
            },
        };

        // Use default BotConfiguration (HideBotsFromPublicListings = true, IncludeBotsInLoadIndicators = true).
        var botConfig = new BotConfiguration();
        var plugInManager = new PlugInManager(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(botConfig),
                },
            ],
            NullLoggerFactory.Instance,
            null,
            null);
        var gameServer = new GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            Mock.Of<IConfigurationChangeMediator>());
        var activeBotConfig = BotFeaturePlugIn.GetConfiguration(gameServer.Context)!;

        var human = new TestWebPlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "human_def", IsBot = false },
        };
        var humanChar = new Persistence.BasicModel.Character
        {
            Name = "VisibleHero",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        };
        await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await human.SetSelectedCharacterAsync(humanChar).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(human).ConfigureAwait(false);

        var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "bot_def", IsBot = true },
        };
        var botChar = new Persistence.BasicModel.Character
        {
            Name = "HiddenBot",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        };
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await bot.SetSelectedCharacterAsync(botChar).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(bot).ConfigureAwait(false);

        var serverController = new ServerController(
            new Dictionary<int, IGameServer> { [1] = gameServer },
            null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var worldRegistry = new WorldRegistryService();
        var websiteController = new WebsiteController(
            new Dictionary<int, IGameServer> { [1] = gameServer },
            worldRegistry)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // 1. Default config (HideBotsFromPublicListings = true, IncludeBotsInLoadIndicators = true):
        // Public totals must match visible players (1), while admin CurrentConnections still tracks 2.
        Assert.That(gameServer.CurrentConnections, Is.EqualTo(2));

        var statusRes = (OkObjectResult)await serverController.ServerStateAsync().ConfigureAwait(false);
        using (var statusDoc = JsonDocument.Parse((string)statusRes.Value!))
        {
            var playersList = statusDoc.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(playersList, Is.EqualTo(new[] { "VisibleHero" }));
            Assert.That(statusDoc.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(playersList.Length));
        }

        var webRes = (OkObjectResult)websiteController.Get();
        using (var webDoc = JsonDocument.Parse(JsonSerializer.Serialize(webRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(webDoc.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
            Assert.That(webDoc.RootElement.GetProperty("worlds")[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
        }

        var worldsRes = (OkObjectResult)websiteController.GetWorlds();
        using (var worldsDoc = JsonDocument.Parse(JsonSerializer.Serialize(worldsRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(worldsDoc.RootElement.GetProperty("worlds")[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
        }

        var launcherRes = (OkObjectResult)await websiteController.GetLauncherInfoAsync().ConfigureAwait(false);
        using (var launcherDoc = JsonDocument.Parse(JsonSerializer.Serialize(launcherRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(launcherDoc.RootElement.GetProperty("playersOnline").GetInt32(), Is.EqualTo(1));
        }

        // 2. When IncludeBotsInLoadIndicators = false, load-indicator CurrentConnections follows the toggle (1)
        // while admin LoggedInPlayerCount keeps accurate total (2) = 1 human + 1 bot.
        activeBotConfig.IncludeBotsInLoadIndicators = false;
        Assert.Multiple(() =>
        {
            Assert.That(gameServer.CurrentConnections, Is.EqualTo(1));
            Assert.That(gameServer.Context.LoggedInPlayerCount, Is.EqualTo(2));
            Assert.That(gameServer.Context.HumanLoggedInPlayerCount, Is.EqualTo(1));
            Assert.That(gameServer.Context.BotLoggedInPlayerCount, Is.EqualTo(1));
        });
    }

    /// <summary>
    /// G1 + G2: Verifies public tracker filters bots inside the store query before taking newest rows
    /// (so bot-heavy servers still return human events) and caches lightweight bot keys without loading
    /// full <see cref="Account"/> graphs per anonymous request.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WebsiteTrackerController_FiltersBotsInQueryAndCachesBotKeysWithoutLoadingAccountGraphsAsync()
    {
        var actLogFile = Path.Combine(Path.GetTempPath(), $"actlog-flood-{Guid.NewGuid():N}.jsonl");
        ActivityLogStore.ResetForTests();
        try
        {
            var innerPersistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new Persistence.BasicModel.GameConfiguration();

            using (var accountCtx = innerPersistence.CreateNewPlayerContext(gameConfig))
            {
                var botAccount = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                botAccount.LoginName = "bot_heavy";
                botAccount.IsBot = true;
                var botChar = accountCtx.CreateNew<Persistence.BasicModel.Character>();
                botChar.Name = "BotFlood";
                botAccount.Characters.Add(botChar);

                var humanAccount = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                humanAccount.LoginName = "human_real";
                humanAccount.IsBot = false;
                var humanChar = accountCtx.CreateNew<Persistence.BasicModel.Character>();
                humanChar.Name = "RealHero";
                humanAccount.Characters.Add(humanChar);

                var otherAccount = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                otherAccount.LoginName = "human_other";
                otherAccount.IsBot = false;
                var otherChar = accountCtx.CreateNew<Persistence.BasicModel.Character>();
                otherChar.Name = "OtherHero";
                otherAccount.Characters.Add(otherChar);

                await accountCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            using (var pluginCtx = innerPersistence.CreateNewTypedContext(typeof(Persistence.BasicModel.PlugInConfiguration), true))
            {
                var websiteCfg = pluginCtx.CreateNew<Persistence.BasicModel.PlugInConfiguration>();
                websiteCfg.TypeId = typeof(WebsitePlugIn).GUID;
                websiteCfg.IsActive = true;
                websiteCfg.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration
                {
                    TrackerEnabled = true,
                    TrackerShowCharacterNames = true,
                });
                await pluginCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var mapDef = new Persistence.BasicModel.GameMapDefinition
            {
                Number = 0,
                Name = "Lorencia",
                TerrainData = new byte[ushort.MaxValue + 3],
            };
            gameConfig.Maps.Add(mapDef);
            var gameServerDef = new GameServerDefinition
            {
                ServerID = 1,
                Description = "GS1",
                GameConfiguration = gameConfig,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
                {
                    MaximumPlayers = 10,
                    Maps = { mapDef },
                },
            };
            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration
                    {
                        TypeId = typeof(BotFeaturePlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()),
                    },
                    new PlugInConfiguration
                    {
                        TypeId = typeof(ActivityLogPlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { Enabled = true, FileName = actLogFile }),
                    },
                ],
                NullLoggerFactory.Instance,
                null,
                null);
            var gameServer = new GameServer(
                gameServerDef,
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                Mock.Of<ILoginServer>(),
                innerPersistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                plugInManager,
                Mock.Of<IConfigurationChangeMediator>());

            var sharedSerial = Guid.NewGuid();
            var sharedToken = sharedSerial.ToString("N");
            var store = ActivityLogStore.Open(actLogFile);
            var oldUtc = DateTime.UtcNow.AddMinutes(-10);

            store.Append(new ActivityLogEntry
            {
                TimestampUtc = oldUtc,
                Kind = ActivityKind.Loot,
                Account = "human_real",
                Character = "RealHero",
                ItemSummary = "Jewel of Bless",
                ItemSerials = sharedToken,
                IsBot = false,
            });
            store.Append(new ActivityLogEntry
            {
                TimestampUtc = oldUtc.AddSeconds(1),
                Kind = ActivityKind.PvpKill,
                Account = "human_real",
                Character = "RealHero",
                PartnerAccount = "human_other",
                PartnerCharacter = "OtherHero",
                PvpMode = ActivityPvpMode.Field,
                IsBot = false,
            });

            // Flood the newest 120 rows with bot activity (exceeding the 100-row query window).
            var floodStart = DateTime.UtcNow.AddMinutes(-3);
            for (var i = 1; i <= 120; i++)
            {
                var isLegacyUnmarked = i == 120;
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = floodStart.AddMilliseconds(i * 10),
                    Kind = ActivityKind.Loot,
                    Account = "bot_heavy",
                    Character = "BotFlood",
                    ItemSummary = "Jewel of Bless",
                    ItemSerials = sharedToken,
                    IsBot = !isLegacyUnmarked,
                });
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = floodStart.AddMilliseconds((i * 10) + 5),
                    Kind = ActivityKind.PvpKill,
                    Account = "bot_heavy",
                    Character = "BotFlood",
                    PartnerAccount = "human_real",
                    PartnerCharacter = "RealHero",
                    PvpMode = ActivityPvpMode.Field,
                    IsBot = !isLegacyUnmarked,
                });
            }

            var spyState = new PersistenceSpyCounters();
            var spyPersistence = PersistenceSpyProxy.WrapProvider(innerPersistence, spyState);
            using var cache = new MemoryCache(new MemoryCacheOptions());
            var controller = new WebsiteTrackerController(
                spyPersistence,
                new Dictionary<int, IGameServer> { [1] = gameServer },
                cache,
                TimeProvider.System)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            // Repeat anonymous calls to ensure bot keys are cached and full Account graphs are never loaded.
            var trackerRes1 = (OkObjectResult)await controller.GetAsync().ConfigureAwait(false);
            var trackerRes2 = (OkObjectResult)await controller.GetAsync().ConfigureAwait(false);
            var itemRes1 = (OkObjectResult)await controller.GetItemAsync(sharedSerial).ConfigureAwait(false);
            var itemRes2 = (OkObjectResult)await controller.GetItemAsync(sharedSerial).ConfigureAwait(false);
            var pvpRes1 = (OkObjectResult)await controller.GetPvpAsync().ConfigureAwait(false);
            var pvpRes2 = (OkObjectResult)await controller.GetPvpAsync().ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                foreach (var res in new[] { trackerRes1, trackerRes2 })
                {
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(res.Value!));
                    var characters = doc.RootElement.GetProperty("events").EnumerateArray()
                        .Select(e => e.GetProperty("character").GetString())
                        .ToArray();
                    Assert.That(characters, Is.EqualTo(new[] { "RealHero" }));
                }

                foreach (var res in new[] { itemRes1, itemRes2 })
                {
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(res.Value!));
                    var characters = doc.RootElement.GetProperty("events").EnumerateArray()
                        .Select(e => e.GetProperty("character").GetString())
                        .ToArray();
                    Assert.That(characters, Is.EqualTo(new[] { "RealHero" }));
                }

                foreach (var res in new[] { pvpRes1, pvpRes2 })
                {
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(res.Value!));
                    var fieldEvents = doc.RootElement.GetProperty("groups").EnumerateArray()
                        .First(g => g.GetProperty("mode").GetString() == "field")
                        .GetProperty("events").EnumerateArray()
                        .Select(e => (Winner: e.GetProperty("winner").GetString(), Defeated: e.GetProperty("defeated").GetString()))
                        .ToArray();
                    Assert.That(fieldEvents, Is.EqualTo(new[] { ("RealHero", "OtherHero") }));
                }

                Assert.That(spyState.AccountGraphLoads, Is.EqualTo(0), "Anonymous tracker endpoints must never load full Account graphs.");
                Assert.That(spyState.PlayerContextCreations, Is.LessThanOrEqualTo(1), "Bot-login lookup must be cached across anonymous requests.");
            });
        }
        finally
        {
            ActivityLogStore.ResetForTests();
            if (File.Exists(actLogFile))
            {
                File.Delete(actLogFile);
            }
        }
    }

    /// <summary>
    /// G3: Verifies <see cref="GameServer.CurrentConnections"/>, <see cref="GameServer.CreateServerInfo"/>, and
    /// <see cref="DefaultTcpGameServerListener"/>'s live ConnectServer push all follow
    /// <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/> consistently on toggle while keeping admin breakdown distinct.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task GameServerCurrentConnections_AndConnectServerLivePush_FollowIncludeBotsToggleConsistentlyAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Persistence.BasicModel.GameConfiguration();
        var mapDef = new Persistence.BasicModel.GameMapDefinition
        {
            Number = 0,
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        gameConfig.Maps.Add(mapDef);
        var charClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true, HomeMap = mapDef };
        var gameServerDef = new GameServerDefinition
        {
            ServerID = 7,
            Description = "GS7",
            GameConfiguration = gameConfig,
            ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 20,
                Maps = { mapDef },
            },
        };

        var plugInManager = new PlugInManager(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration
                    {
                        HideBotsFromPublicListings = true,
                        IncludeBotsInLoadIndicators = false,
                    }),
                },
            ],
            NullLoggerFactory.Instance,
            null,
            null);
        var gameServer = new GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            Mock.Of<IConfigurationChangeMediator>());
        var activeBotConfig = BotFeaturePlugIn.GetConfiguration(gameServer.Context)!;

        var human1 = new TestWebPlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "human_g3_1", IsBot = false },
        };
        await human1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await human1.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await human1.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await human1.SetSelectedCharacterAsync(new Persistence.BasicModel.Character
        {
            Name = "HumanG3",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        }).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(human1).ConfigureAwait(false);

        var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "bot_g3", IsBot = true },
        };
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await bot.SetSelectedCharacterAsync(new Persistence.BasicModel.Character
        {
            Name = "BotG3",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        }).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(bot).ConfigureAwait(false);

        var registeredConnections = new List<int>();
        var pushedConnections = new List<int>();
        var observer = new Mock<IGameServerStateObserver>();
        observer.Setup(o => o.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((info, _) => registeredConnections.Add(info.CurrentConnections));
        observer.Setup(o => o.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>()))
            .Callback<ushort, int>((_, count) => pushedConnections.Add(count));

        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = 0,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var listener = new DefaultTcpGameServerListener(
            endpoint,
            gameServer.CreateServerInfo(),
            gameServer.Context,
            observer.Object,
            resolver.Object,
            NullLoggerFactory.Instance,
            listenerPort: 0,
            idleTimeout: null);

        await listener.StartAsync().ConfigureAwait(false);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(gameServer.CurrentConnections, Is.EqualTo(1));
                Assert.That(gameServer.CreateServerInfo().CurrentConnections, Is.EqualTo(1));
                Assert.That(registeredConnections.Last(), Is.EqualTo(1));
                Assert.That(pushedConnections.Last(), Is.EqualTo(1));
                Assert.That(registeredConnections.Last(), Is.EqualTo(pushedConnections.Last()));
                Assert.That(gameServer.Context.LoggedInPlayerCount, Is.EqualTo(2));
                Assert.That(gameServer.Context.HumanLoggedInPlayerCount, Is.EqualTo(1));
                Assert.That(gameServer.Context.BotLoggedInPlayerCount, Is.EqualTo(1));
            });

            // Toggle IncludeBotsInLoadIndicators = true and trigger a player transition.
            activeBotConfig.IncludeBotsInLoadIndicators = true;
            var human2 = new TestWebPlayer(gameServer.Context)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "human_g3_2", IsBot = false },
            };
            await gameServer.Context.AddPlayerAsync(human2).ConfigureAwait(false);
            await human2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await human2.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(gameServer.CurrentConnections, Is.EqualTo(3));
                Assert.That(gameServer.CreateServerInfo().CurrentConnections, Is.EqualTo(3));
                Assert.That(pushedConnections.Last(), Is.EqualTo(3));
                Assert.That(gameServer.Context.PublicPlayerCount, Is.EqualTo(2));
            });

            // Toggle back off and verify live parity returns to humans-only load while total logged-in remains 2.
            activeBotConfig.IncludeBotsInLoadIndicators = false;
            await human2.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(gameServer.CurrentConnections, Is.EqualTo(1));
                Assert.That(gameServer.CreateServerInfo().CurrentConnections, Is.EqualTo(1));
                Assert.That(pushedConnections.Last(), Is.EqualTo(1));
                Assert.That(gameServer.Context.LoggedInPlayerCount, Is.EqualTo(2));
                Assert.That(gameServer.Context.PublicPlayerCount, Is.EqualTo(1));
            });
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class PersistenceSpyCounters
    {
        public int PlayerContextCreations;
        public int AccountGraphLoads;
    }

    private static class PersistenceSpyProxy
    {
        public static IPersistenceContextProvider WrapProvider(IPersistenceContextProvider inner, PersistenceSpyCounters counters)
        {
            var proxy = DispatchProxy.Create<IPersistenceContextProvider, ProviderProxy>();
            ((ProviderProxy)(object)proxy).Initialize(inner, counters);
            return proxy;
        }

        private class ProviderProxy : DispatchProxy
        {
            private IPersistenceContextProvider _inner = null!;
            private PersistenceSpyCounters _counters = null!;

            public void Initialize(IPersistenceContextProvider inner, PersistenceSpyCounters counters)
            {
                this._inner = inner;
                this._counters = counters;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                var result = targetMethod!.Invoke(this._inner, args);
                if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext ctx)
                {
                    Interlocked.Increment(ref this._counters.PlayerContextCreations);
                    var wrapped = DispatchProxy.Create<IPlayerContext, PlayerContextProxy>();
                    ((PlayerContextProxy)(object)wrapped).Initialize(ctx, this._counters);
                    return wrapped;
                }

                return result;
            }
        }

        private class PlayerContextProxy : DispatchProxy
        {
            private IPlayerContext _inner = null!;
            private PersistenceSpyCounters _counters = null!;

            public void Initialize(IPlayerContext inner, PersistenceSpyCounters counters)
            {
                this._inner = inner;
                this._counters = counters;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                if (targetMethod!.Name is nameof(IPlayerContext.GetAccountByLoginNameAsync)
                    or nameof(IPlayerContext.GetAccountByCharacterNameAsync))
                {
                    Interlocked.Increment(ref this._counters.AccountGraphLoads);
                }

                return targetMethod.Invoke(this._inner, args);
            }
        }
    }

    private sealed class TestWebPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() =>
            Mock.Of<ICustomPlugInContainer<IViewPlugIn>>();
    }
}
