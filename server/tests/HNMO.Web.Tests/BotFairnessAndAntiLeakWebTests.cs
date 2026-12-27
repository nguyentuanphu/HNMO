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
using Bunit;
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
using HNMO.Web.AdminPanel.Components;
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

        var (pendingResult, botPending) = await bankService.CreatePendingAsync("bot_100", 50_000, "970415", "123456", bankCfg, "0123456789abcdef0123456789abcdef").ConfigureAwait(false);
        Assert.That(pendingResult, Is.EqualTo(BankTopUpCreateResult.Created), "Public pending creation must remain non-enumerating.");
        Assert.That(await bankService.ConfirmPendingAsync(botPending!.Id, bankCfg, "admin").ConfigureAwait(false), Is.EqualTo(BankTopUpResult.AccountNotFound));

        var topUpResult = await bankService.CreditAsync(
            new BankTransfer("casso", "t1", "ft-bot-1", 50_000, "HNMO bot_100"),
            bankCfg).ConfigureAwait(false);
        Assert.That(topUpResult, Is.EqualTo(BankTopUpResult.AccountNotFound));

        // Human account still succeeds normally.
        var (humanGrantStatus, _) = await coinService.GrantAsync("human100", CashShopCoinType.WCoinC, 500, "test", "ref-human-1", "admin").ConfigureAwait(false);
        Assert.That(humanGrantStatus, Is.EqualTo(CashShopCoinGrantStatus.Created));
    }

    /// <summary>
    /// Verifies <c>GET /api/status</c> respects <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>
    /// for both <c>players</c> and <c>playersList</c> while Website always counts humans only.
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

        var webRes1 = (OkObjectResult)await websiteController.GetAsync().ConfigureAwait(false);
        using (var webDoc1 = JsonDocument.Parse(JsonSerializer.Serialize(webRes1.Value!)))
        {
            Assert.That(webDoc1.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
        }

        activeBotConfig.IncludeBotsInLoadIndicators = true;
        var res2 = (OkObjectResult)await controller.ServerStateAsync().ConfigureAwait(false);
        using (var doc2 = JsonDocument.Parse((string)res2.Value!))
        {
            Assert.That(doc2.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(2));
            var list = doc2.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(list, Is.EquivalentTo(new[] { "RealPlayer", "BotPlayer" }));
        }

        var webRes2 = (OkObjectResult)await websiteController.GetAsync().ConfigureAwait(false);
        using (var webDoc2 = JsonDocument.Parse(JsonSerializer.Serialize(webRes2.Value!)))
        {
            // Owner invariant: Website NEVER counts bots regardless of IncludeBotsInLoadIndicators.
            Assert.That(webDoc2.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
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
                // Gameplay bot entries (RecordLoot / RecordPvpKill) are no longer persisted; only the manually seeded legacy row remains.
                Assert.That(adminRows.Count(r => r.Kind == ActivityKind.Loot), Is.EqualTo(1));
                Assert.That(adminRows.Any(r => r.Kind == ActivityKind.PvpKill), Is.False);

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
    /// Should-Fix #3: Under default <see cref="BotConfiguration"/> (<c>IncludeBotsInLoadIndicators = false</c>),
    /// <c>/api/status</c> reconciles <c>players</c> with <c>playersList</c> following <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>,
    /// while Website endpoints always stay humans-only and <see cref="IGameServer.CurrentConnections"/> matches load indicators.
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

        // Use default BotConfiguration (IncludeBotsInLoadIndicators = false).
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

        // 1. Default config (IncludeBotsInLoadIndicators = false):
        // /api/status follows IncludeBotsInLoadIndicators (1, matching playersList), admin CurrentConnections tracks 1
        // while LoggedInPlayerCount keeps accurate total (2) = 1 human + 1 bot, and Website stays humans-only (1).
        Assert.Multiple(() =>
        {
            Assert.That(gameServer.CurrentConnections, Is.EqualTo(1));
            Assert.That(gameServer.Context.LoggedInPlayerCount, Is.EqualTo(2));
            Assert.That(gameServer.Context.HumanLoggedInPlayerCount, Is.EqualTo(1));
            Assert.That(gameServer.Context.BotLoggedInPlayerCount, Is.EqualTo(1));
        });

        var statusRes = (OkObjectResult)await serverController.ServerStateAsync().ConfigureAwait(false);
        using (var statusDoc = JsonDocument.Parse((string)statusRes.Value!))
        {
            var playersList = statusDoc.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(playersList, Is.EquivalentTo(new[] { "VisibleHero" }));
            Assert.That(statusDoc.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(playersList.Length));
        }

        var webRes = (OkObjectResult)await websiteController.GetAsync().ConfigureAwait(false);
        using (var webDoc = JsonDocument.Parse(JsonSerializer.Serialize(webRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(webDoc.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
            Assert.That(webDoc.RootElement.GetProperty("worlds")[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
        }

        var worldsRes = (OkObjectResult)await websiteController.GetWorldsAsync().ConfigureAwait(false);
        using (var worldsDoc = JsonDocument.Parse(JsonSerializer.Serialize(worldsRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(worldsDoc.RootElement.GetProperty("worlds")[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
        }

        var launcherRes = (OkObjectResult)await websiteController.GetLauncherInfoAsync().ConfigureAwait(false);
        using (var launcherDoc = JsonDocument.Parse(JsonSerializer.Serialize(launcherRes.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(launcherDoc.RootElement.GetProperty("playersOnline").GetInt32(), Is.EqualTo(1));
        }

        // 2. When IncludeBotsInLoadIndicators = true, load-indicator CurrentConnections and /api/status follow the toggle (2),
        // while Website endpoints remain humans-only (1).
        activeBotConfig.IncludeBotsInLoadIndicators = true;
        Assert.That(gameServer.CurrentConnections, Is.EqualTo(2));
        var statusOnRes = (OkObjectResult)await serverController.ServerStateAsync().ConfigureAwait(false);
        using (var statusOnDoc = JsonDocument.Parse((string)statusOnRes.Value!))
        {
            var playersListOn = statusOnDoc.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(playersListOn, Is.EquivalentTo(new[] { "VisibleHero", "HiddenBot" }));
            Assert.That(statusOnDoc.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(playersListOn.Length));
        }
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
        observer.Setup(o => o.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>(), It.IsAny<int>()))
            .Callback<ushort, int, int>((_, count, _) => pushedConnections.Add(count));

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
                Assert.That(gameServer.Context.HumanLoggedInPlayerCount, Is.EqualTo(2));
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
                Assert.That(gameServer.Context.HumanLoggedInPlayerCount, Is.EqualTo(1));
            });
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// Nit #1: Verifies item history and recent tracker SQL-style queries apply bot, public-kind, and non-blank
    /// account predicates BEFORE <c>LIMIT</c> so <c>N</c> real player rows + <c>M</c> newer bot/non-public/blank-account
    /// rows with <c>limit = K &lt;= N</c> still return a full page of <c>K</c> real player rows without falling back to <c>LoadAll</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ActivityLogStore_ItemHistoryAndRecentQueries_FilterBeforeLimit_ReturningFullPageAsync()
    {
        var actLogFile = Path.Combine(Path.GetTempPath(), $"actlog-sql-limit-{Guid.NewGuid():N}.jsonl");
        ActivityLogStore.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        try
        {
            var resolvedPath = HnmoStateStore.ResolveStateFilePath(actLogFile)!;
            var sqlBackend = new SqlSimulatingActivityBackend();
            HnmoPlayerStateRowStoreRegistry.RegisterBackend(resolvedPath, sqlBackend);

            var sharedSerial = Guid.NewGuid();
            var sharedToken = sharedSerial.ToString("N");
            var baseUtc = DateTime.UtcNow.AddMinutes(-30);
            var store = ActivityLogStore.Open(actLogFile);

            // Seed N = 6 older real-player public item history events + recent events.
            for (var i = 0; i < 6; i++)
            {
                var ts = baseUtc.AddSeconds(i * 10);
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = ts,
                    Kind = i % 2 == 0 ? ActivityKind.Loot : ActivityKind.Pickup,
                    Account = "human_page",
                    Character = $"RealHero{i}",
                    ItemSummary = "Jewel of Soul",
                    ItemSerials = sharedToken,
                    IsBot = false,
                });
            }

            // Flood M = 55 newer bot events (both IsBot = true and legacy IsBot = false) on the same serial (> TrackerQueryWindow = 48).
            for (var i = 0; i < 55; i++)
            {
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = baseUtc.AddMinutes(5).AddSeconds(i),
                    Kind = ActivityKind.Loot,
                    Account = "bot_page",
                    Character = "BotFlood",
                    ItemSummary = "Jewel of Soul",
                    ItemSerials = sharedToken,
                    IsBot = i < 50,
                });
            }

            // Flood 30 newer non-public (Administration) rows on the same serial.
            for (var i = 0; i < 30; i++)
            {
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = baseUtc.AddMinutes(10).AddSeconds(i),
                    Kind = ActivityKind.Administration,
                    Account = "gm_auditor",
                    Character = "GM",
                    ItemSummary = "Jewel of Soul",
                    ItemSerials = sharedToken,
                    IsBot = false,
                });
            }

            // Flood 30 newer blank-account Drop rows on the same serial.
            for (var i = 0; i < 30; i++)
            {
                store.Append(new ActivityLogEntry
                {
                    TimestampUtc = baseUtc.AddMinutes(15).AddSeconds(i),
                    Kind = ActivityKind.Drop,
                    Account = string.Empty,
                    Character = string.Empty,
                    ItemSummary = "Jewel of Soul",
                    ItemSerials = sharedToken,
                    IsBot = false,
                });
            }

            HashSet<string> botKeys = new(StringComparer.OrdinalIgnoreCase) { "bot_page", "BotFlood" };
            HashSet<ActivityKind> publicKinds =
            [
                ActivityKind.Trade,
                ActivityKind.Drop,
                ActivityKind.Pickup,
                ActivityKind.ChaosMix,
                ActivityKind.NpcBuy,
                ActivityKind.NpcSell,
                ActivityKind.PersonalStore,
                ActivityKind.ItemMarket,
                ActivityKind.Loot,
                ActivityKind.Upgrade,
                ActivityKind.Consume,
                ActivityKind.Grant,
            ];

            var from = baseUtc.AddHours(-1);
            const int pageSize = 4; // K = 4 <= N = 6

            sqlBackend.ResetCounters();
            var itemPage = store.QueryItemHistory(
                sharedSerial,
                from,
                pageSize,
                excludeBots: true,
                excludedAccounts: botKeys,
                allowedKinds: publicKinds,
                requireAccount: true);

            Assert.That(itemPage.Select(e => e.Character).ToArray(), Is.EqualTo(new[]
            {
                "RealHero5",
                "RealHero4",
                "RealHero3",
                "RealHero2",
            }), "Item history SQL WHERE must exclude bots, non-public kinds, and blank accounts BEFORE LIMIT.");

            var recentPage = store.QueryRecent(
                from,
                pageSize,
                excludeBots: true,
                excludedAccounts: botKeys,
                allowedKinds: publicKinds,
                requireAccount: true);

            Assert.That(recentPage.Select(e => e.Character).ToArray(), Is.EqualTo(new[]
            {
                "RealHero5",
                "RealHero4",
                "RealHero3",
                "RealHero2",
            }), "Recent activity SQL WHERE must also exclude blank accounts BEFORE LIMIT.");

            Assert.That(sqlBackend.LoadAllCalls, Is.EqualTo(0), "Filtered tracker queries must execute via indexed SQL page methods, never falling back to LoadAll.");
            Assert.That(sqlBackend.ItemPageCalls, Is.GreaterThanOrEqualTo(1));
            Assert.That(sqlBackend.RecentPageCalls, Is.GreaterThanOrEqualTo(1));

            // End-to-end WebsiteTrackerController item history check with the same pre-LIMIT SQL backend.
            var innerPersistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new Persistence.BasicModel.GameConfiguration();
            using (var accountCtx = innerPersistence.CreateNewPlayerContext(gameConfig))
            {
                var botAcc = accountCtx.CreateNew<Persistence.BasicModel.Account>();
                botAcc.LoginName = "bot_page";
                botAcc.IsBot = true;
                var botChar = accountCtx.CreateNew<Persistence.BasicModel.Character>();
                botChar.Name = "BotFlood";
                botAcc.Characters.Add(botChar);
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

            var mapDef = new Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", TerrainData = new byte[ushort.MaxValue + 3] };
            gameConfig.Maps.Add(mapDef);
            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()) },
                    new PlugInConfiguration { TypeId = typeof(ActivityLogPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { Enabled = true, FileName = actLogFile }) },
                ],
                NullLoggerFactory.Instance,
                null,
                null);
            var gameServer = new GameServer(
                new GameServerDefinition { ServerID = 1, Description = "GS1", GameConfiguration = gameConfig, ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 10, Maps = { mapDef } } },
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                Mock.Of<ILoginServer>(),
                innerPersistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                plugInManager,
                Mock.Of<IConfigurationChangeMediator>());

            using var cache = new MemoryCache(new MemoryCacheOptions());
            var controller = new WebsiteTrackerController(innerPersistence, new Dictionary<int, IGameServer> { [1] = gameServer }, cache, TimeProvider.System)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };

            var itemResult = (OkObjectResult)await controller.GetItemAsync(sharedSerial).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(itemResult.Value!));
            var chars = doc.RootElement.GetProperty("events").EnumerateArray()
                .Select(e => e.GetProperty("character").GetString())
                .ToArray();
            Assert.That(chars, Is.EqualTo(new[]
            {
                "RealHero5",
                "RealHero4",
                "RealHero3",
                "RealHero2",
                "RealHero1",
                "RealHero0",
            }));
        }
        finally
        {
            ActivityLogStore.ResetForTests();
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            if (File.Exists(actLogFile))
            {
                File.Delete(actLogFile);
            }
        }
    }

    /// <summary>
    /// G3 (Owner spec): Verifies both states of <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/> (default <c>false</c>
    /// and <c>true</c>) across in-game load, admin totals, Website, Hub/plan limit, and real-player server capacity.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task IncludeBotsInLoadIndicators_BothStates_CoverLoadAdminTotalsWebsiteHubAndCapacityAsync()
    {
        var previousStateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        LicensedPlayerLimit.ResetVerification();
        LicensedPlayerLimit.Reset();
        DeveloperHub.TakePeak(0);
        try
        {
            var persistence = new InMemoryPersistenceContextProvider();
            var gameConfig = new Persistence.BasicModel.GameConfiguration();
            var mapDef = new Persistence.BasicModel.GameMapDefinition { Number = 0, TerrainData = new byte[ushort.MaxValue + 3] };
            gameConfig.Maps.Add(mapDef);
            var charClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true, HomeMap = mapDef };
            var gameServerDef = new GameServerDefinition
            {
                ServerID = 1,
                Description = "GS-OwnerG3",
                GameConfiguration = gameConfig,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
                {
                    MaximumPlayers = 1,
                    Maps = { mapDef },
                },
            };

            // Default BotConfiguration must keep IncludeBotsInLoadIndicators = false.
            var defaultBotConfig = new BotConfiguration();
            Assert.That(defaultBotConfig.IncludeBotsInLoadIndicators, Is.False);

            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration
                    {
                        TypeId = typeof(BotFeaturePlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(defaultBotConfig),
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

            var pushedConnections = new List<int>();
            var observer = new Mock<IGameServerStateObserver>();
            observer.Setup(o => o.RegisterGameServer(It.IsAny<ServerInfo>(), It.IsAny<IPEndPoint>()))
                .Callback<ServerInfo, IPEndPoint>((info, _) => pushedConnections.Add(info.CurrentConnections));
            observer.Setup(o => o.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>()))
                .Callback<ushort, int>((_, count) => pushedConnections.Add(count));
            observer.Setup(o => o.CurrentConnectionsChanged(It.IsAny<ushort>(), It.IsAny<int>(), It.IsAny<int>()))
                .Callback<ushort, int, int>((_, count, _) => pushedConnections.Add(count));
            var resolver = new Mock<IIpAddressResolver>();
            resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
            var listener = new DefaultTcpGameServerListener(
                new Persistence.BasicModel.GameServerEndpoint
                {
                    NetworkPort = 0,
                    Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
                },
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
                // Log in 2 bots first while MaximumPlayers = 1 and LicensedPlayerLimit.Maximum = 1.
                LicensedPlayerLimit.Maximum = 1;
                var bot1 = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "bot_g3_a", IsBot = true },
                };
                await bot1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await bot1.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await gameServer.Context.AddPlayerAsync(bot1).ConfigureAwait(false);

                var bot2 = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "bot_g3_b", IsBot = true },
                };
                await bot2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await bot2.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await gameServer.Context.AddPlayerAsync(bot2).ConfigureAwait(false);

                // Plan limit and Hub must never count bots.
                Assert.That(LicensedPlayerLimit.TryAdmit(bot1, "bot_g3_a"), Is.True);
                Assert.That(LicensedPlayerLimit.TryAdmit(bot2, "bot_g3_b"), Is.True);
                Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(0));
                Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(0));
                Assert.That(DeveloperHub.TakePeak(0), Is.EqualTo(0));

                // Real-player capacity (MaximumPlayers = 1): bots push load to 2 >= 1, yet first real player still reserves a slot!
                var (reservation, _) = gameServer.Context.TryReserveLoginPlace(gameServer.MaximumConnections, null);
                Assert.That(reservation, Is.Not.Null, "Bots must never make the game server full for real players.");

                var human = new TestWebPlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "human_g3", IsBot = false },
                };
                Assert.That(LicensedPlayerLimit.TryAdmit(human, "human_g3"), Is.True);
                await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
                await human.SetSelectedCharacterAsync(new Persistence.BasicModel.Character
                {
                    Name = "RealOwnerG3",
                    CharacterClass = charClass,
                    CurrentMap = mapDef,
                    Inventory = new Persistence.BasicModel.ItemStorage(),
                }).ConfigureAwait(false);
                await gameServer.Context.AddPlayerAsync(human).ConfigureAwait(false);
                reservation!.Dispose();

                // After grace period expires, 2nd real player is refused by both server capacity (1) and plan limit (1),
                // while bots are NEVER counted in either and still never trigger grace or consume seats.
                DeveloperHub.ChangeState(s => s.GraceStartedUtc = DateTime.UtcNow.AddDays(-DeveloperHub.GraceDays).AddMinutes(-1));
                var (secondReservation, _) = gameServer.Context.TryReserveLoginPlace(gameServer.MaximumConnections, null);
                Assert.That(secondReservation, Is.Null);
                var secondHuman = new TestWebPlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "human_g3_overflow", IsBot = false },
                };
                Assert.That(LicensedPlayerLimit.TryAdmit(secondHuman, "human_g3_overflow"), Is.False);

                var serverMap = new Dictionary<int, IGameServer> { [1] = gameServer };
                var serverProviderMock = new Mock<IServerProvider>();
                serverProviderMock.SetupGet(p => p.Servers).Returns([gameServer]);
                var configSourceMock = new Mock<IDataSource<GameConfiguration>>();
                configSourceMock.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
                var readModelMock = new Mock<IAdminReadModel>();
                var readOperations = new ServerReadOperations(
                    serverProviderMock.Object,
                    Mock.Of<ILoginServer>(),
                    persistence,
                    configSourceMock.Object,
                    readModelMock.Object);
                var websiteController = new WebsiteController(serverMap, new WorldRegistryService())
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };

                using var bunit = new BunitContext();

                // 1. Switch ON (true, default): bots count in in-game load AND admin totals, while Website/Hub/Plan/Capacity NEVER count bots.
                activeBotConfig.IncludeBotsInLoadIndicators = true;
                var overviewOn = await readOperations.OverviewAsync(CancellationToken.None).ConfigureAwait(false);
                var serverRowOn = overviewOn["servers"]!.AsArray().Single()!.AsObject();
                var totalCounterOn = bunit.Render<TotalOnlineCounter>(p => p.Add(c => c.Servers, [gameServer]));

                Assert.Multiple(() =>
                {
                    Assert.That(gameServer.CurrentConnections, Is.EqualTo(3));
                    Assert.That(gameServer.CreateServerInfo().CurrentConnections, Is.EqualTo(3));
                    Assert.That(pushedConnections.Last(), Is.EqualTo(3));

                    Assert.That(serverRowOn["currentConnections"]!.GetValue<int>(), Is.EqualTo(3));
                    Assert.That(serverRowOn["loggedInConnections"]!.GetValue<int>(), Is.EqualTo(3));
                    Assert.That(serverRowOn["humanConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOn["botConnections"]!.GetValue<int>(), Is.EqualTo(2));
                    Assert.That(ServerStatistics.GetOnlinePlayerCount([gameServer]), Is.EqualTo(3));
                    Assert.That(totalCounterOn.Markup, Does.Contain(": 3"));

                    Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(1));
                    Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(1));
                    Assert.That(DeveloperHub.TakePeak(0), Is.EqualTo(1));
                });

                foreach (var res in new[] { await websiteController.GetAsync().ConfigureAwait(false), await websiteController.GetWorldsAsync().ConfigureAwait(false), await websiteController.GetLauncherInfoAsync().ConfigureAwait(false) })
                {
                    var ok = (OkObjectResult)res;
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value!, JsonSerializerOptions.Web));
                    if (doc.RootElement.TryGetProperty("playersOnline", out var onlineEl))
                    {
                        Assert.That(onlineEl.GetInt32(), Is.EqualTo(1));
                    }

                    if (doc.RootElement.TryGetProperty("worlds", out var worldsEl))
                    {
                        Assert.That(worldsEl[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
                    }

                    if (doc.RootElement.TryGetProperty("servers", out var serversEl))
                    {
                        Assert.That(serversEl[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
                    }
                }

                // 2. Switch OFF (false): bots are NOT counted anywhere (0 in in-game load and 0 in admin totals).
                activeBotConfig.IncludeBotsInLoadIndicators = false;
                var helperTrigger = new TestWebPlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "trigger_g3", IsBot = false },
                };
                await helperTrigger.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await gameServer.Context.AddPlayerAsync(helperTrigger).ConfigureAwait(false);
                await helperTrigger.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await helperTrigger.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);

                var overviewOff = await readOperations.OverviewAsync(CancellationToken.None).ConfigureAwait(false);
                var serverRowOff = overviewOff["servers"]!.AsArray().Single()!.AsObject();
                var totalCounterOff = bunit.Render<TotalOnlineCounter>(p => p.Add(c => c.Servers, [gameServer]));

                var bot3 = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "bot_g3_c", IsBot = true },
                };
                Assert.That(LicensedPlayerLimit.TryAdmit(bot3, "bot_g3_c"), Is.True);

                Assert.Multiple(() =>
                {
                    Assert.That(gameServer.CurrentConnections, Is.EqualTo(1));
                    Assert.That(gameServer.CreateServerInfo().CurrentConnections, Is.EqualTo(1));
                    Assert.That(pushedConnections.Last(), Is.EqualTo(1));

                    Assert.That(serverRowOff["currentConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["loggedInConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["humanConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["botConnections"]!.GetValue<int>(), Is.EqualTo(0));
                    Assert.That(ServerStatistics.GetOnlinePlayerCount([gameServer]), Is.EqualTo(1));
                    Assert.That(totalCounterOff.Markup, Does.Contain(": 1"));

                    Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(1));
                    Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(1));
                    Assert.That(DeveloperHub.TakePeak(LicensedPlayerLimit.TotalCount), Is.EqualTo(1));
                });

                foreach (var res in new[] { await websiteController.GetAsync().ConfigureAwait(false), await websiteController.GetWorldsAsync().ConfigureAwait(false), await websiteController.GetLauncherInfoAsync().ConfigureAwait(false) })
                {
                    var ok = (OkObjectResult)res;
                    using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value!, JsonSerializerOptions.Web));
                    if (doc.RootElement.TryGetProperty("playersOnline", out var onlineEl))
                    {
                        Assert.That(onlineEl.GetInt32(), Is.EqualTo(1));
                    }

                    if (doc.RootElement.TryGetProperty("worlds", out var worldsEl))
                    {
                        Assert.That(worldsEl[0].GetProperty("totalPlayers").GetInt32(), Is.EqualTo(1));
                    }

                    if (doc.RootElement.TryGetProperty("servers", out var serversEl))
                    {
                        Assert.That(serversEl[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
                    }
                }
            }
            finally
            {
                listener.Stop();
            }
        }
        finally
        {
            LicensedPlayerLimit.ResetVerification();
            LicensedPlayerLimit.Reset();
            DeveloperHub.TakePeak(0);
            DeveloperHub.ResetMemoryState();
            DeveloperHub.StateFile = previousStateFile;
        }
    }

    /// <summary>
    /// Nit #2: Verifies <c>HideBotsFromPublicListings</c> is retired so <see cref="BotConfiguration"/> exposes strictly
    /// one bot-counting switch (<see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>), and <c>GET /api/status</c>
    /// (<see cref="ServerController.ServerStateAsync"/>) follows <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>
    /// with <c>players</c> matching <c>playersList.Count</c> while Website endpoints always stay humans-only.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ServerControllerStatus_AndBotConfiguration_FollowSingleIncludeBotsSwitchAsync()
    {
        Assert.That(
            typeof(BotConfiguration).GetProperty("HideBotsFromPublicListings"),
            Is.Null,
            "Owner requires strictly ONE switch (IncludeBotsInLoadIndicators); HideBotsFromPublicListings must be removed.");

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

        var plugInManager = new PlugInManager(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()),
                },
            ],
            NullLoggerFactory.Instance,
            null,
            null);
        await using var gameServer = new GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            new ConfigurationChangeMediator());
        var activeBotConfig = BotFeaturePlugIn.GetConfiguration(gameServer.Context)!;

        var human = new TestWebPlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "human_nit2", IsBot = false },
        };
        var humanChar = new Persistence.BasicModel.Character
        {
            Name = "StatusHero",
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
            Account = new Persistence.BasicModel.Account { LoginName = "bot_nit2", IsBot = true },
        };
        var botChar = new Persistence.BasicModel.Character
        {
            Name = "StatusBot",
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
        var websiteController = new WebsiteController(
            new Dictionary<int, IGameServer> { [1] = gameServer },
            new WorldRegistryService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // Default OFF (IncludeBotsInLoadIndicators = false): /api/status reports humans-only (0 bots) and Website stays humans-only.
        var resOff = (OkObjectResult)await serverController.ServerStateAsync().ConfigureAwait(false);
        using (var docOff = JsonDocument.Parse((string)resOff.Value!))
        {
            var listOff = docOff.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(docOff.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(1));
            Assert.That(listOff, Is.EqualTo(new[] { "StatusHero" }));
        }

        var webOff = (OkObjectResult)await websiteController.GetAsync().ConfigureAwait(false);
        using (var webDocOff = JsonDocument.Parse(JsonSerializer.Serialize(webOff.Value!)))
        {
            Assert.That(webDocOff.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
        }

        // Switch ON (IncludeBotsInLoadIndicators = true): /api/status follows IncludeBotsInLoadIndicators while Website stays humans-only.
        activeBotConfig.IncludeBotsInLoadIndicators = true;
        var resOn = (OkObjectResult)await serverController.ServerStateAsync().ConfigureAwait(false);
        using (var docOn = JsonDocument.Parse((string)resOn.Value!))
        {
            var listOn = docOn.RootElement.GetProperty("playersList").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.That(docOn.RootElement.GetProperty("players").GetInt32(), Is.EqualTo(2));
            Assert.That(listOn, Is.EquivalentTo(new[] { "StatusHero", "StatusBot" }));
        }
    }

    /// <summary>
    /// Nit #3: Verifies stopped or cached realms on Website endpoints (<c>/api/website/worlds</c>,
    /// <c>/api/website/launcher-info</c>, <c>/api/website</c>) never reuse bot-including <c>CachedOnlinePlayers</c>
    /// values populated by admin operations or stale realm metadata.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Website_StoppedAndCachedRealms_AlwaysReportHumansOnlyNeverReusingBotsAsync()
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
                    CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { IncludeBotsInLoadIndicators = true }),
                },
            ],
            NullLoggerFactory.Instance,
            null,
            null);
        await using var gameServer = new GameServer(
            gameServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            Mock.Of<IFriendServer>(),
            NullLoggerFactory.Instance,
            plugInManager,
            new ConfigurationChangeMediator());

        var human = new TestWebPlayer(gameServer.Context)
        {
            Account = new Persistence.BasicModel.Account { LoginName = "human_w", IsBot = false },
        };
        await human.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await human.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await human.SetSelectedCharacterAsync(new Persistence.BasicModel.Character
        {
            Name = "WebHuman",
            CharacterClass = charClass,
            CurrentMap = mapDef,
            Inventory = new Persistence.BasicModel.ItemStorage(),
        }).ConfigureAwait(false);
        await gameServer.Context.AddPlayerAsync(human).ConfigureAwait(false);

        for (var i = 0; i < 2; i++)
        {
            var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameServer.Context)
            {
                Account = new Persistence.BasicModel.Account { LoginName = $"bot_w_{i}", IsBot = true },
            };
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await bot.SetSelectedCharacterAsync(new Persistence.BasicModel.Character
            {
                Name = $"WebBot{i}",
                CharacterClass = charClass,
                CurrentMap = mapDef,
                Inventory = new Persistence.BasicModel.ItemStorage(),
            }).ConfigureAwait(false);
            await gameServer.Context.AddPlayerAsync(bot).ConfigureAwait(false);
        }

        var registry = new WorldRegistryService();
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "main",
            NameEn = "Main Realm",
            ServerIds = [1],
            IsRunning = true,
            IsDefault = true,
            CachedOnlinePlayers = 3,
        });
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "stopped-realm",
            NameEn = "Stopped Realm",
            ServerIds = [2],
            IsRunning = false,
            CachedOnlinePlayers = 5, // Stale cached count including bots before stop.
        });
        registry.UpsertWorld(new WorldDefinition
        {
            WorldId = "offline-cached",
            NameEn = "Offline Cached Realm",
            ServerIds = [99],
            IsRunning = true,
            CachedOnlinePlayers = 4, // External/cached count that could include bots.
        });

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(p => p.Servers).Returns([gameServer]);
        var worldsOps = new WorldsOperations(registry, serverProvider.Object, persistence, AdminOperationTestServices.CreateExecutor());
        var adminWorlds = await worldsOps.GetWorldsAsync().ConfigureAwait(false);
        Assert.That(adminWorlds.Single(w => w.WorldId == "main").CachedOnlinePlayers, Is.EqualTo(3));

        var website = new WebsiteController(new Dictionary<int, IGameServer> { [1] = gameServer }, registry)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        foreach (var result in new[] { await website.GetAsync().ConfigureAwait(false), await website.GetWorldsAsync().ConfigureAwait(false) })
        {
            var ok = (OkObjectResult)result;
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(ok.Value!, JsonSerializerOptions.Web));
            var worldsById = doc.RootElement.GetProperty("worlds").EnumerateArray()
                .ToDictionary(w => w.GetProperty("worldId").GetString()!, w => w.GetProperty("totalPlayers").GetInt32());
            Assert.Multiple(() =>
            {
                Assert.That(worldsById["main"], Is.EqualTo(1));
                Assert.That(worldsById["stopped-realm"], Is.EqualTo(0));
                Assert.That(worldsById["offline-cached"], Is.EqualTo(0));
            });
        }

        var launcherOk = (OkObjectResult)await website.GetLauncherInfoAsync().ConfigureAwait(false);
        using (var launcherDoc = JsonDocument.Parse(JsonSerializer.Serialize(launcherOk.Value!, JsonSerializerOptions.Web)))
        {
            Assert.That(launcherDoc.RootElement.GetProperty("playersOnline").GetInt32(), Is.EqualTo(1));
        }

        var directOfflineSnapshot = registry.BuildGroupedSnapshot([], DateTimeOffset.UtcNow).ToDictionary(w => w.WorldId, w => w.TotalPlayers);
        Assert.Multiple(() =>
        {
            Assert.That(directOfflineSnapshot["main"], Is.EqualTo(0));
            Assert.That(directOfflineSnapshot["stopped-realm"], Is.EqualTo(0));
            Assert.That(directOfflineSnapshot["offline-cached"], Is.EqualTo(0));
        });

        // Stopping the main realm via SetWorldRunningAsync must also drop Website totalPlayers to 0 even if gameServer remains registered.
        await registry.SetWorldRunningAsync("main", start: false).ConfigureAwait(false);
        var afterStop = (OkObjectResult)await website.GetWorldsAsync().ConfigureAwait(false);
        using var stopDoc = JsonDocument.Parse(JsonSerializer.Serialize(afterStop.Value!, JsonSerializerOptions.Web));
        var mainAfterStop = stopDoc.RootElement.GetProperty("worlds").EnumerateArray()
            .Single(w => w.GetProperty("worldId").GetString() == "main");
        Assert.That(mainAfterStop.GetProperty("totalPlayers").GetInt32(), Is.EqualTo(0));
    }

    private sealed class SqlSimulatingActivityBackend : IHnmoPlayerStateRowQueryBackend
    {
        private readonly Dictionary<(string Feature, string ScopeId), HnmoFeatureRow> _rows = new();

        public int LoadAllCalls { get; private set; }

        public int ItemPageCalls { get; private set; }

        public int RecentPageCalls { get; private set; }

        public void ResetCounters()
        {
            this.LoadAllCalls = 0;
            this.ItemPageCalls = 0;
            this.RecentPageCalls = 0;
        }

        public void EnsureSchema()
        {
        }

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            this.LoadAllCalls++;
            return this._rows.Values.Where(r => r.Feature == feature).ToList();
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
            foreach (var (feature, scopeId) in deletes)
            {
                this._rows.Remove((feature, scopeId));
            }

            foreach (var row in upserts)
            {
                this._rows[(row.Feature, row.ScopeId)] = row;
            }
        }

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => 0;

        public int CountRows(string? feature = null)
            => feature is null ? this._rows.Count : this._rows.Values.Count(r => r.Feature == feature);

        public int CountArchivedRows(string? feature = null) => 0;

        public HnmoFeatureRow? FindRow(string feature, string scopeId)
            => this._rows.GetValueOrDefault((feature, scopeId));

        public IReadOnlyList<HnmoFeatureRow> LoadScopePage(string feature, string scopePrefix, int offset, int limit)
            => this._rows.Values
                .Where(r => r.Feature == feature && r.ScopeId.StartsWith(scopePrefix, StringComparison.Ordinal))
                .OrderByDescending(r => r.UpdatedAtUtc)
                .ThenBy(r => r.ScopeId, StringComparer.Ordinal)
                .Skip(offset)
                .Take(limit)
                .ToList();

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(Guid serial, DateTime fromUtc, int limit)
            => this.LoadActivityItemPage(serial, fromUtc, limit, false, null);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(
            Guid serial,
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys = null)
            => this.LoadActivityItemPage(serial, fromUtc, limit, excludeBots, excludedKeys, allowedKinds: null, requireAccount: false);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityItemPage(
            Guid serial,
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys,
            IReadOnlyCollection<int>? allowedKinds,
            bool requireAccount)
        {
            this.ItemPageCalls++;
            return this.QuerySql(fromUtc, limit, serial.ToString("N"), excludeBots, excludedKeys, allowedKinds, requireAccount);
        }

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys = null,
            IReadOnlyCollection<int>? allowedKinds = null)
            => this.LoadActivityRecentPage(fromUtc, limit, excludeBots, excludedKeys, allowedKinds, requireAccount: false);

        public IReadOnlyList<HnmoFeatureRow>? LoadActivityRecentPage(
            DateTime fromUtc,
            int limit,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys,
            IReadOnlyCollection<int>? allowedKinds,
            bool requireAccount)
        {
            this.RecentPageCalls++;
            return this.QuerySql(fromUtc, limit, serialToken: null, excludeBots, excludedKeys, allowedKinds, requireAccount);
        }

        private IReadOnlyList<HnmoFeatureRow> QuerySql(
            DateTime fromUtc,
            int limit,
            string? serialToken,
            bool excludeBots,
            IReadOnlyCollection<string>? excludedKeys,
            IReadOnlyCollection<int>? allowedKinds,
            bool requireAccount)
        {
            var excludedSet = excludedKeys is { Count: > 0 }
                ? new HashSet<string>(excludedKeys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.OrdinalIgnoreCase)
                : null;
            var kindSet = allowedKinds is { Count: > 0 } ? new HashSet<int>(allowedKinds) : null;
            var cutoff = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);

            var query = this._rows.Values
                .Where(r => r.Feature == ActivityLogStore.FeatureKey && r.UpdatedAtUtc >= cutoff)
                .Select(r => (Row: r, Entry: JsonSerializer.Deserialize<ActivityLogEntry>(r.PayloadJson, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })))
                .Where(x => x.Entry is not null);

            if (!string.IsNullOrEmpty(serialToken))
            {
                query = query.Where(x => x.Entry!.ItemSerials?.Split(',').Contains(serialToken, StringComparer.Ordinal) is true);
            }

            if (excludeBots)
            {
                query = query.Where(x => !x.Entry!.IsBot);
            }

            if (excludedSet is not null)
            {
                query = query.Where(x =>
                    !excludedSet.Contains(x.Entry!.Account ?? string.Empty)
                    && !excludedSet.Contains(x.Entry!.PartnerAccount ?? string.Empty)
                    && !excludedSet.Contains(x.Entry!.Character ?? string.Empty)
                    && !excludedSet.Contains(x.Entry!.PartnerCharacter ?? string.Empty));
            }

            if (kindSet is not null)
            {
                query = query.Where(x => kindSet.Contains((int)x.Entry!.Kind));
            }

            if (requireAccount)
            {
                query = query.Where(x => !string.IsNullOrWhiteSpace(x.Entry!.Account));
            }

            return query
                .OrderByDescending(x => x.Row.UpdatedAtUtc)
                .ThenByDescending(x => x.Row.ScopeId, StringComparer.Ordinal)
                .Take(limit)
                .Select(x => x.Row)
                .ToList();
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
