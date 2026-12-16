// <copyright file="BotFairnessAndAntiLeakWebTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Web API and service tests for Track 3 bot guards (<see cref="CashShopCoinService"/>, <see cref="BankTopUpService"/>,
/// and <see cref="ServerController"/>).
/// </summary>
[TestFixture]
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

    private sealed class TestWebPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() =>
            Mock.Of<ICustomPlugInContainer<IViewPlugIn>>();
    }
}
