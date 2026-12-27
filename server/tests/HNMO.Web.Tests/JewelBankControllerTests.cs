// <copyright file="JewelBankControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Integration tests for <see cref="WebsiteJewelBankController"/>: public rules, website jewel withdrawal,
/// and offline master skill point clearing.
/// </summary>
[TestFixture]
public class JewelBankControllerTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates an isolated state directory per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-jb-web-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Public GET lists enabled jewels; website withdraw queues pending delivery; clear-master refunds points.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PublicGetWithdrawAndClearMasterFlow()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            ClearMasterZen = 1000,
        };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(JewelBankPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(jbCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = acctCtx.CreateNew<Account>();
            account.LoginName = "hero1";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123");

            var character = acctCtx.CreateNew<Character>();
            character.Name = "BladeMaster";
            character.MasterLevelUpPoints = 5;
            character.Inventory = acctCtx.CreateNew<ItemStorage>();
            character.Inventory.Money = 5000;

            var mSkill = acctCtx.CreateNew<Skill>();
            mSkill.Number = 335;
            mSkill.MasterDefinition = acctCtx.CreateNew<MasterSkillDefinition>();
            var entry = acctCtx.CreateNew<SkillEntry>();
            entry.Skill = mSkill;
            entry.Level = 10;
            character.LearnedSkills.Add(entry);
            account.Characters.Add(character);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        Guid accountId;
        using (var bankCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            accountId = (await bankCtx.GetAccountByLoginNameAsync("hero1").ConfigureAwait(false))!.GetId();
            var seed = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-deposit", "seed", "test", null, [new JewelBankDelta("bless", 7, 100), new JewelBankDelta("bound:bless", 2, 100)]);
            Assert.That(await bankCtx.SaveChangesWithAssetOperationAsync(seed).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        }

        async Task<(int Bank, int Waiting)> BankAsync()
        {
            using var read = persistence.CreateNewPlayerContext(gameConfig);
            var balances = await read.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false);
            var waiting = await read.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
            return (balances.GetValueOrDefault("bless"), waiting.Sum(w => w.PendingCount));
        }

        var controller = new WebsiteJewelBankController(
            persistence,
            configSource.Object,
            loginServer.Object,
            serverProvider.Object,
            NullLogger<WebsiteJewelBankController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var pubResult = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(pubResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("jewels").GetArrayLength(), Is.EqualTo(7));
        }

        // The same request sent twice (a lost answer, a retry): withdrawn once.
        var withdrawal = new JewelBankWithdrawRequest("hero1", "pass123", "bless", 3, Guid.NewGuid());
        foreach (var attempt in Enumerable.Range(0, 2))
        {
            var wdResult = (ContentResult)await controller.WithdrawAsync(withdrawal).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(wdResult.Content!);
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Queued"), $"attempt {attempt}");
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("pending")[0].GetProperty("quantity").GetInt32(), Is.EqualTo(3));
        }

        Assert.That(await BankAsync().ConfigureAwait(false), Is.EqualTo((4, 3)));
        Assert.That(await controller.WithdrawAsync(withdrawal with { Quantity = 4 }).ConfigureAwait(false), Is.InstanceOf<ConflictObjectResult>(), "the same id with another payload");
        var overdraw = (ContentResult)await controller.WithdrawAsync(new JewelBankWithdrawRequest("hero1", "pass123", "bless", 5)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(overdraw.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("InsufficientBalance"));
        }

        Assert.That(await BankAsync().ConfigureAwait(false), Is.EqualTo((4, 3)));

        // K3: the bound balance is shown on the website but is taken out in game only (its jewels come out bound).
        var boundTry = (ContentResult)await controller.WithdrawAsync(new JewelBankWithdrawRequest("hero1", "pass123", "bound:bless", 1)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(boundTry.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("JewelNotAllowed"));
            var bless = doc.RootElement.GetProperty("state").GetProperty("jewels").EnumerateArray().Single(j => j.GetProperty("key").GetString() == "bless");
            Assert.That(bless.GetProperty("boundBalance").GetInt32(), Is.EqualTo(2));
            Assert.That(bless.GetProperty("balance").GetInt32(), Is.EqualTo(4));
        }

        using (var read = persistence.CreateNewPlayerContext(gameConfig))
        {
            Assert.That((await read.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false)).GetValueOrDefault("bound:bless"), Is.EqualTo(2), "the bound balance is untouched");
        }

        var cmResult = (ContentResult)await controller.ClearMasterAsync(new JewelBankClearMasterRequest("hero1", "pass123", "BladeMaster")).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(cmResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("ClearedMaster"));
            var ch = doc.RootElement.GetProperty("characters")[0];
            Assert.That(ch.GetProperty("masterFreePoints").GetInt32(), Is.EqualTo(15));
            Assert.That(ch.GetProperty("masterSpentPoints").GetInt32(), Is.EqualTo(0));
            Assert.That(ch.GetProperty("zen").GetInt32(), Is.EqualTo(4000));
        }
    }

    /// <summary>Account endpoint projects bounded newest-first (max 50) Jewel Bank history isolated to the signed-in account.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task AccountEndpointProjectsBoundedPerAccountHistoryNewestFirstAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var jbCfg = new JewelBankConfiguration { FileName = Path.Combine(this._tempDir, "hnmo-state.json"), AllowWebsite = true };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(JewelBankPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(jbCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = acctCtx.CreateNew<Account>();
            account.LoginName = "hero1";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var store = JewelBankStore.Open(jbCfg.FileName);
        var baseTime = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        store.Mutate(d =>
        {
            for (var i = 0; i < 55; i++)
            {
                d.Log.Insert(0, new JewelBankLogEntry
                {
                    AtUtc = baseTime.AddMinutes(i),
                    LoginName = "hero1",
                    Action = "Deposit",
                    Detail = "bless",
                    Amount = i + 1,
                    Source = "game",
                });
            }

            d.Log.Insert(0, new JewelBankLogEntry
            {
                AtUtc = baseTime.AddMinutes(99),
                LoginName = "otherSecret",
                Action = "Withdraw",
                Detail = "soul",
                Amount = 88,
                Source = "website",
            });
            return (true, true);
        });

        var controller = new WebsiteJewelBankController(persistence, configSource.Object, loginServer.Object, serverProvider.Object, NullLogger<WebsiteJewelBankController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var result = (ContentResult)await controller.AccountAsync(new JewelBankAccountRequest("hero1", "pass123")).ConfigureAwait(false);
        Assert.That(result.Content, Does.Not.Contain("otherSecret").And.Not.Contain("\"amount\":88"));

        using var doc = JsonDocument.Parse(result.Content!);
        var history = doc.RootElement.GetProperty("state").GetProperty("history");
        Assert.That(history.GetArrayLength(), Is.EqualTo(50));
        Assert.That(history[0].GetProperty("amount").GetInt32(), Is.EqualTo(55));
        Assert.That(history[0].GetProperty("jewelNameEn").GetString(), Does.Contain("Bless"));
        Assert.That(history[49].GetProperty("amount").GetInt32(), Is.EqualTo(6));
    }

    /// <summary>Website ClearMaster records a ResetCoinHistory ClearMaster grant receipt and ActivityLog entry.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterRecordsCoinReceiptAndActivityLogAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            ClearMasterZen = 500,
            ClearMasterCoins = 25,
            ClearMasterCoinType = CashShopCoinType.WCoinC,
        };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(JewelBankPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(jbCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var charName = $"Mst{Guid.NewGuid():N}"[..10];
        Guid accountId;
        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = acctCtx.CreateNew<Account>();
            account.LoginName = "coinhero1";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            account.WCoinC = 100;

            var character = acctCtx.CreateNew<Character>();
            character.Name = charName;
            character.MasterLevelUpPoints = 2;
            character.Inventory = acctCtx.CreateNew<ItemStorage>();
            character.Inventory.Money = 2000;

            var mSkill = acctCtx.CreateNew<Skill>();
            mSkill.Number = 335;
            mSkill.MasterDefinition = acctCtx.CreateNew<MasterSkillDefinition>();
            var entry = acctCtx.CreateNew<SkillEntry>();
            entry.Skill = mSkill;
            entry.Level = 7;
            character.LearnedSkills.Add(entry);
            account.Characters.Add(character);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
            accountId = account.GetId();
        }

        var controller = new WebsiteJewelBankController(
            persistence,
            configSource.Object,
            loginServer.Object,
            serverProvider.Object,
            NullLogger<WebsiteJewelBankController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = (ContentResult)await controller.ClearMasterAsync(new JewelBankClearMasterRequest("coinhero1", "pass123", charName)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(result.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("ClearedMaster"));
        }

        using (var read = persistence.CreateNewPlayerContext(gameConfig))
        {
            var updated = await read.GetAccountByLoginNameAsync("coinhero1").ConfigureAwait(false);
            Assert.That(updated!.WCoinC, Is.EqualTo(75));

            var grants = await read.GetCashShopCoinHistoryAsync(accountId, 0, 10).ConfigureAwait(false);
            Assert.That(grants.Any(g => g.Amount == -25 && g.CoinType == CashShopCoinType.WCoinC && CashShopBalanceReceipt.Read(g.Reason)?.Action == nameof(CashShopBalanceReason.ClearMaster)), Is.True);
        }

        var entries = ActivityLogStore.Open().Query(new ActivityLogQuery { Account = "coinhero1", Kind = ActivityKind.Administration });
        Assert.That(entries.Any(e => e.Character == charName && e.ZenDelta == -500 && e.Details.Contains("25 WCoinC", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>Withdraw rejects non-positive quantities cleanly without modifying balances and sets no-store Cache-Control.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task WithdrawRejectsNonPositiveQuantityAndSetsNoStoreHeadersAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var jbCfg = new JewelBankConfiguration { FileName = Path.Combine(this._tempDir, "hnmo-state.json"), AllowWebsite = true };
        await SeedJewelBankPlugInAsync(persistence, jbCfg).ConfigureAwait(false);
        var login = $"jbqty{Guid.NewGuid():N}"[..10];
        var accountId = await SeedAccountWithMasterCharacterAsync(persistence, gameConfig, login, "CharQty", wCoinC: 50, zen: 1000).ConfigureAwait(false);
        var seed = new AssetOperationRequest(Guid.NewGuid(), accountId, "jewel-deposit", "seed", "test", null, [new JewelBankDelta("bless", 7, 100)]);
        using (var bankCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            Assert.That(await bankCtx.SaveChangesWithAssetOperationAsync(seed).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));
        }

        var controller = CreateController(persistence, configSource.Object, loginServer.Object, serverProvider.Object);
        var acctRes = await controller.AccountAsync(new JewelBankAccountRequest(login, "pass123")).ConfigureAwait(false);
        Assert.That(acctRes, Is.InstanceOf<ContentResult>());
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));

        foreach (var badQty in new[] { 0, -5 })
        {
            var badResult = await controller.WithdrawAsync(new JewelBankWithdrawRequest(login, "pass123", "bless", badQty)).ConfigureAwait(false);
            Assert.That(badResult, Is.InstanceOf<BadRequestObjectResult>(), $"Quantity {badQty} must be rejected cleanly.");
            Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        }

        using var read = persistence.CreateNewPlayerContext(gameConfig);
        Assert.That((await read.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false)).GetValueOrDefault("bless"), Is.EqualTo(7));
        Assert.That((await read.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false)).Count, Is.EqualTo(0));
    }

    /// <summary>ClearMaster blocks accounts with an active offline-leveling session before reserving or mutating state.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterBlocksOfflineLevelingAccountBeforeMutatingAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

        var jbCfg = new JewelBankConfiguration { FileName = Path.Combine(this._tempDir, "hnmo-state.json"), AllowWebsite = true, ClearMasterZen = 500 };
        await SeedJewelBankPlugInAsync(persistence, jbCfg).ConfigureAwait(false);
        var login = $"jboff{Guid.NewGuid():N}"[..10];
        var charName = $"Off{Guid.NewGuid():N}"[..10];
        await SeedAccountWithMasterCharacterAsync(persistence, gameConfig, login, charName, wCoinC: 100, zen: 5000).ConfigureAwait(false);

        var manager = new OfflinePlayerManager();
        var gameContextMock = new Mock<IGameServerContext>();
        gameContextMock.SetupGet(c => c.OfflinePlayerManager).Returns(manager);
        gameContextMock.Setup(c => c.GetPlayersAsync()).ReturnsAsync([]);
        gameContextMock.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);
        gameContextMock.SetupGet(c => c.PersistenceContextProvider).Returns(persistence);
        gameContextMock.SetupGet(c => c.Configuration).Returns(gameConfig);
        gameContextMock.SetupGet(c => c.PlugInManager).Returns(new PlugInManager(null, NullLoggerFactory.Instance, null, null));

        await using var offlinePlayer = new OfflinePlayer(gameContextMock.Object);
        Assert.That(manager.TryAdd(login, offlinePlayer), Is.True);

        var serverMock = new Mock<IManageableServer>();
        serverMock.As<IGameServerContextProvider>().SetupGet(p => p.Context).Returns(gameContextMock.Object);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([serverMock.Object]);

        var controller = CreateController(persistence, configSource.Object, loginServer.Object, serverProvider.Object);
        var acctRes = (ContentResult)await controller.AccountAsync(new JewelBankAccountRequest(login, "pass123")).ConfigureAwait(false);
        using (var acctDoc = JsonDocument.Parse(acctRes.Content!))
        {
            Assert.That(acctDoc.RootElement.GetProperty("busy").GetBoolean(), Is.True);
        }

        var cmRes = (ContentResult)await controller.ClearMasterAsync(new JewelBankClearMasterRequest(login, "pass123", charName)).ConfigureAwait(false);
        using (var cmDoc = JsonDocument.Parse(cmRes.Content!))
        {
            Assert.That(cmDoc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Online"));
        }

        loginServer.Verify(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
    }

    /// <summary>When ClearMaster fails to persist changes, no ClearMaster history or ActivityLog entry is recorded.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterSaveFailureDoesNotRecordLogsOrMutationAsync()
    {
        var innerPersistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            ClearMasterZen = 500,
            ClearMasterCoins = 25,
            ClearMasterCoinType = CashShopCoinType.WCoinC,
        };
        await SeedJewelBankPlugInAsync(innerPersistence, jbCfg).ConfigureAwait(false);
        var login = $"jbsav{Guid.NewGuid():N}"[..10];
        var charName = $"Sav{Guid.NewGuid():N}"[..10];
        await SeedAccountWithMasterCharacterAsync(innerPersistence, gameConfig, login, charName, wCoinC: 100, zen: 5000).ConfigureAwait(false);

        var blockingPersistence = new BlockingPersistenceProvider(innerPersistence);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(() =>
            {
                blockingPersistence.BlockNextPlayerContext = true;
                return true;
            });
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var controller = CreateController(blockingPersistence, configSource.Object, loginServer.Object, serverProvider.Object);
        var result = (ContentResult)await controller.ClearMasterAsync(new JewelBankClearMasterRequest(login, "pass123", charName)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(result.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Failed"));
        }

        var logEntries = ActivityLogStore.Open().Query(new ActivityLogQuery { Account = login, Kind = ActivityKind.Administration });
        Assert.That(logEntries, Is.Empty, "Failed ClearMaster persistence must not emit ActivityLog entries.");

        var jbHistory = JewelBankStore.Open(jbCfg.FileName).Read(d => d.Log.Where(e => string.Equals(e.LoginName, login, StringComparison.OrdinalIgnoreCase)).ToList());
        Assert.That(jbHistory, Is.Empty, "Failed ClearMaster persistence must not record JewelBankStore history.");
        loginServer.Verify(l => l.ReleaseAccountReservationAsync(login, It.IsAny<int>()), Times.Once);
    }

    /// <summary>
    /// On separate secondary-realm stores, ClearMaster prevents spending coins beyond the canonical balance
    /// and rolls back canonical coin debits if the local realm save fails.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterSecondaryRealmPreventsDoubleSpendAndRollsBackOnLocalSaveFailureAsync()
    {
        var localInner = new InMemoryPersistenceContextProvider();
        var sharedInner = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            ClearMasterZen = 500,
            ClearMasterCoins = 25,
            ClearMasterCoinType = CashShopCoinType.WCoinC,
        };
        await SeedJewelBankPlugInAsync(localInner, jbCfg).ConfigureAwait(false);

        var loginLow = $"jblow{Guid.NewGuid():N}"[..10];
        var charLow = $"Low{Guid.NewGuid():N}"[..10];
        await SeedAccountWithMasterCharacterAsync(localInner, gameConfig, loginLow, charLow, wCoinC: 100, zen: 5000).ConfigureAwait(false);
        await SeedAccountWithMasterCharacterAsync(sharedInner, gameConfig, loginLow, charLow, wCoinC: 10, zen: 5000).ConfigureAwait(false);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var sharedDouble = new SharedAccountDouble(sharedInner, gameConfig);
        var lowController = CreateController(localInner, configSource.Object, loginServer.Object, serverProvider.Object, sharedDouble);
        var lowResult = (ContentResult)await lowController.ClearMasterAsync(new JewelBankClearMasterRequest(loginLow, "pass123", charLow)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(lowResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("NotEnoughCoins"));
        }

        using (var sharedRead = sharedInner.CreateNewPlayerContext(gameConfig))
        {
            Assert.That((await sharedRead.GetAccountByLoginNameAsync(loginLow).ConfigureAwait(false))!.WCoinC, Is.EqualTo(10));
        }

        var loginRb = $"jbrb{Guid.NewGuid():N}"[..10];
        var charRb = $"Rb{Guid.NewGuid():N}"[..10];
        await SeedAccountWithMasterCharacterAsync(localInner, gameConfig, loginRb, charRb, wCoinC: 100, zen: 5000).ConfigureAwait(false);
        await SeedAccountWithMasterCharacterAsync(sharedInner, gameConfig, loginRb, charRb, wCoinC: 100, zen: 5000).ConfigureAwait(false);

        var blockingLocal = new BlockingPersistenceProvider(localInner);
        var rbLoginServer = new Mock<ILoginServer>();
        rbLoginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        rbLoginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(() =>
            {
                blockingLocal.BlockNextPlayerContext = true;
                return true;
            });

        var rbController = CreateController(blockingLocal, configSource.Object, rbLoginServer.Object, serverProvider.Object, sharedDouble);
        var rbResult = (ContentResult)await rbController.ClearMasterAsync(new JewelBankClearMasterRequest(loginRb, "pass123", charRb)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(rbResult.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Failed"));
        }

        using (var sharedRead = sharedInner.CreateNewPlayerContext(gameConfig))
        {
            Assert.That((await sharedRead.GetAccountByLoginNameAsync(loginRb).ConfigureAwait(false))!.WCoinC, Is.EqualTo(100), "Canonical shared coin debit must roll back when local ClearMaster save fails.");
        }

        Assert.That(ActivityLogStore.Open().Query(new ActivityLogQuery { Account = loginRb, Kind = ActivityKind.Administration }), Is.Empty);
    }

    /// <summary>
    /// Coordinated two-phase shared coin stores commit ClearMaster canonically and fail closed on insufficient canonical balance;
    /// login case conflicts return HTTP 409.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterCoordinatedStoreAndCaseConflictBehaveCorrectlyAsync()
    {
        var localInner = new InMemoryPersistenceContextProvider();
        var sharedInner = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            ClearMasterZen = 500,
            ClearMasterCoins = 25,
            ClearMasterCoinType = CashShopCoinType.WCoinC,
        };
        await SeedJewelBankPlugInAsync(localInner, jbCfg).ConfigureAwait(false);

        var loginOk = $"jb2pc{Guid.NewGuid():N}"[..10];
        var charOk = $"Ok{Guid.NewGuid():N}"[..10];
        await SeedAccountWithMasterCharacterAsync(localInner, gameConfig, loginOk, charOk, wCoinC: 100, zen: 5000).ConfigureAwait(false);
        await SeedAccountWithMasterCharacterAsync(sharedInner, gameConfig, loginOk, charOk, wCoinC: 100, zen: 5000).ConfigureAwait(false);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        var coordinatedStore = new CoordinatedSharedTestStore(sharedInner, gameConfig);
        var controller = CreateController(localInner, configSource.Object, loginServer.Object, serverProvider.Object, coordinatedStore);
        var okRes = (ContentResult)await controller.ClearMasterAsync(new JewelBankClearMasterRequest(loginOk, "pass123", charOk)).ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(okRes.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("state").GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("ClearedMaster"));
        }

        using (var sharedRead = sharedInner.CreateNewPlayerContext(gameConfig))
        {
            Assert.That((await sharedRead.GetAccountByLoginNameAsync(loginOk).ConfigureAwait(false))!.WCoinC, Is.EqualTo(75));
        }

        Assert.That(coordinatedStore.PreparedGids, Is.Empty);

        var conflictProvider = new Mock<IPersistenceContextProvider>();
        conflictProvider.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()))
            .Returns((Type editType, bool useCache, GameConfiguration? cfg) => localInner.CreateNewTypedContext(editType, useCache, cfg));
        var conflictCtx = new Mock<IPlayerContext>();
        conflictCtx.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AccountLoginCaseConflictException("dup"));
        conflictProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(conflictCtx.Object);
        var conflictController = CreateController(conflictProvider.Object, configSource.Object, loginServer.Object, serverProvider.Object);
        Assert.That(await conflictController.AccountAsync(new JewelBankAccountRequest("dup", "pass123")).ConfigureAwait(false), Is.InstanceOf<ConflictObjectResult>());
        Assert.That(await conflictController.WithdrawAsync(new JewelBankWithdrawRequest("dup", "pass123", "bless", 1)).ConfigureAwait(false), Is.InstanceOf<ConflictObjectResult>());
        Assert.That(await conflictController.ClearMasterAsync(new JewelBankClearMasterRequest("dup", "pass123", "Char")).ConfigureAwait(false), Is.InstanceOf<ConflictObjectResult>());
    }

    private static WebsiteJewelBankController CreateController(
        IPersistenceContextProvider persistence,
        IDataSource<GameConfiguration> configSource,
        ILoginServer loginServer,
        IServerProvider serverProvider,
        ISharedPersistenceContextProvider? sharedPersistence = null) =>
        new(persistence, configSource, loginServer, serverProvider, NullLogger<WebsiteJewelBankController>.Instance, sharedPersistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private static async Task SeedJewelBankPlugInAsync(IPersistenceContextProvider persistence, JewelBankConfiguration cfg)
    {
        using var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true);
        var row = plugCtx.CreateNew<PlugInConfiguration>();
        row.TypeId = typeof(JewelBankPlugIn).GUID;
        row.IsActive = true;
        row.SetConfiguration(cfg, null);
        await plugCtx.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task<Guid> SeedAccountWithMasterCharacterAsync(
        IPersistenceContextProvider persistence,
        GameConfiguration gameConfig,
        string loginName,
        string characterName,
        int wCoinC,
        int zen)
    {
        using var acctCtx = persistence.CreateNewPlayerContext(gameConfig);
        var account = acctCtx.CreateNew<Account>();
        account.LoginName = loginName;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
        account.WCoinC = wCoinC;

        var character = acctCtx.CreateNew<Character>();
        character.Name = characterName;
        character.MasterLevelUpPoints = 2;
        character.Inventory = acctCtx.CreateNew<ItemStorage>();
        character.Inventory.Money = zen;

        var mSkill = acctCtx.CreateNew<Skill>();
        mSkill.Number = 335;
        mSkill.MasterDefinition = acctCtx.CreateNew<MasterSkillDefinition>();
        var entry = acctCtx.CreateNew<SkillEntry>();
        entry.Skill = mSkill;
        entry.Level = 7;
        character.LearnedSkills.Add(entry);
        account.Characters.Add(character);
        await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        return account.GetId();
    }

    private sealed class BlockingPersistenceProvider(InMemoryPersistenceContextProvider inner) : IPersistenceContextProvider
    {
        public bool BlockNextPlayerContext { get; set; }

        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        {
            var ctx = inner.CreateNewPlayerContext(gameConfiguration);
            if (this.BlockNextPlayerContext)
            {
                this.BlockNextPlayerContext = false;
                ((ISaveBlockingContext)ctx).BlockSaves();
            }

            return ctx;
        }

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    private sealed class SharedAccountDouble(InMemoryPersistenceContextProvider shared, GameConfiguration config)
        : ISharedAccountStore, ISharedPersistenceContextProvider
    {
        private readonly InMemoryHnmoPlayerStateRowBackend _rows = new();

        public IHnmoPlayerStateRowBackend RowBackend => this._rows;

        public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            return account is null
                ? null
                : new SharedAccount(
                    account.LoginName,
                    account.PasswordHash,
                    account.SecurityCode,
                    account.EMail,
                    account.State,
                    account.LanguageIsoCode,
                    account.ChatBanUntil,
                    CoinBalances.Of(account));
        }

        public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return null;
            }

            account.WCoinC = checked(Math.Max(0, account.WCoinC + change.WCoinC));
            account.WCoinP = checked(Math.Max(0, account.WCoinP + change.WCoinP));
            account.GoblinPoints = checked(Math.Max(0, account.GoblinPoints + change.GoblinPoints));
            await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CoinBalances.Of(account);
        }

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => shared.CreateNewPlayerContext(gameConfiguration);
    }

    private sealed class CoordinatedSharedTestStore(InMemoryPersistenceContextProvider shared, GameConfiguration config)
        : ICoordinatedSharedCoinStore, ISharedPersistenceContextProvider
    {
        private readonly InMemoryHnmoPlayerStateRowBackend _rows = new();
        private readonly ConcurrentDictionary<string, (string Login, CoinBalances Delta)> _prepared = new(StringComparer.Ordinal);
        private readonly HashSet<long> _activeLocks = [];

        public IHnmoPlayerStateRowBackend RowBackend => this._rows;

        public IReadOnlyCollection<string> PreparedGids => this._prepared.Keys.ToList();

        public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            return account is null
                ? null
                : new SharedAccount(
                    account.LoginName,
                    account.PasswordHash,
                    account.SecurityCode,
                    account.EMail,
                    account.State,
                    account.LanguageIsoCode,
                    account.ChatBanUntil,
                    CoinBalances.Of(account));
        }

        public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return null;
            }

            account.WCoinC = checked(Math.Max(0, account.WCoinC + change.WCoinC));
            account.WCoinP = checked(Math.Max(0, account.WCoinP + change.WCoinP));
            account.GoblinPoints = checked(Math.Max(0, account.GoblinPoints + change.GoblinPoints));
            await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CoinBalances.Of(account);
        }

        public async ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(
            string loginName,
            CoinBalances change,
            string gid,
            long operationLockKey,
            CancellationToken cancellationToken = default)
        {
            if (await this.FindAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } existing)
            {
                return null;
            }

            var before = existing.Coins;
            var after = new CoinBalances(before.WCoinC + change.WCoinC, before.WCoinP + change.WCoinP, before.GoblinPoints + change.GoblinPoints);
            if (after.WCoinC < 0 || after.WCoinP < 0 || after.GoblinPoints < 0)
            {
                return null;
            }

            this._prepared[gid] = (loginName, change);
            this._activeLocks.Add(operationLockKey);
            return new PreparedCoinTransaction(gid, before, after, new FakeAsyncLock(() => this._activeLocks.Remove(operationLockKey)));
        }

        public async ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this._prepared.TryRemove(gid, out var entry))
            {
                await this.AddCoinsAsync(entry.Login, entry.Delta, cancellationToken).ConfigureAwait(false);
            }
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            this._prepared.TryRemove(gid, out _);
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<string>>(this._prepared.Keys.ToList());

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(new FakeAsyncLock(() => { }));

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(this._activeLocks.Contains(operationLockKey) ? null : new FakeAsyncLock(() => { }));

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => shared.CreateNewPlayerContext(gameConfiguration);

        private sealed class FakeAsyncLock(Action release) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                release();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>
    /// Canceling <c>ClearMasterAsync</c> while <see cref="ILoginServer.TryReserveAccountAsync"/> is still pending
    /// must release the reservation once the reserve task later resolves to <see langword="true"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task ClearMasterAsyncReleasesReservationWhenCanceledDuringPendingReserveAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            AllowClearMasterSkills = true,
        };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(JewelBankPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(jbCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = acctCtx.CreateNew<Account>();
            account.LoginName = "hero1";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            var character = acctCtx.CreateNew<Character>();
            character.Name = "BladeMaster";
            character.Inventory = acctCtx.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var reserveStartedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reserveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasedTcs = new TaskCompletionSource<(string Login, int Reservation)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int capturedReservation = 0;
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer
            .Setup(l => l.TryReserveAccountAsync("hero1", It.IsAny<int>()))
            .Callback<string, int>((_, res) =>
            {
                capturedReservation = res;
                reserveStartedTcs.TrySetResult();
            })
            .Returns(() => new ValueTask<bool>(reserveTcs.Task));
        loginServer
            .Setup(l => l.ReleaseAccountReservationAsync("hero1", It.IsAny<int>()))
            .Callback<string, int>((login, res) => releasedTcs.TrySetResult((login, res)))
            .Returns(ValueTask.CompletedTask);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        using var abortCts = new CancellationTokenSource();
        var httpContext = new DefaultHttpContext { RequestAborted = abortCts.Token };
        var controller = new WebsiteJewelBankController(
            persistence,
            configSource.Object,
            loginServer.Object,
            serverProvider.Object,
            NullLogger<WebsiteJewelBankController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var callTask = controller.ClearMasterAsync(new JewelBankClearMasterRequest("hero1", "pass123", "BladeMaster"));
        await reserveStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await abortCts.CancelAsync().ConfigureAwait(false);

        Assert.CatchAsync<OperationCanceledException>(async () => await callTask.ConfigureAwait(false));
        reserveTcs.SetResult(true);

        var released = await releasedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(released.Login, Is.EqualTo("hero1"));
            Assert.That(released.Reservation, Is.EqualTo(capturedReservation));
        });
        loginServer.Verify(l => l.ReleaseAccountReservationAsync("hero1", capturedReservation), Times.Once);
    }

    /// <summary>
    /// Canceling <c>ClearMasterAsync</c> while <see cref="ILoginServer.TryReserveAccountAsync"/> is pending
    /// must NOT release the reservation when the task later resolves to <see langword="false"/> or faults.
    /// </summary>
    /// <param name="reserved">The late result of the reserve task; <see langword="null"/> faults it.</param>
    /// <param name="expectedReleases">The expected number of releases. The successful reserve is the control: its release
    /// is already seen at the check, so a wrong one of the other cases would be seen, too.</param>
    /// <returns>Async task.</returns>
    [TestCase(false, 0)]
    [TestCase(null, 0)]
    [TestCase(true, 1)]
    public async Task ClearMasterAsyncReleasesACanceledReservationOnlyWhenItSucceedsLaterAsync(bool? reserved, int expectedReleases)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new GameConfiguration();
        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var jbCfg = new JewelBankConfiguration
        {
            FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            AllowWebsite = true,
            AllowClearMasterSkills = true,
        };
        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(JewelBankPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(jbCfg, null);
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var acctCtx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = acctCtx.CreateNew<Account>();
            account.LoginName = "hero1";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pass123", 4);
            var character = acctCtx.CreateNew<Character>();
            character.Name = "BladeMaster";
            character.Inventory = acctCtx.CreateNew<ItemStorage>();
            account.Characters.Add(character);
            await acctCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var reserveStartedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Without RunContinuationsAsynchronously, so that its result is handled before SetResult / SetException returns.
        var reserveTcs = new TaskCompletionSource<bool>();
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer
            .Setup(l => l.TryReserveAccountAsync("hero1", It.IsAny<int>()))
            .Callback(() => reserveStartedTcs.TrySetResult())
            .Returns(() => new ValueTask<bool>(reserveTcs.Task));
        loginServer
            .Setup(l => l.ReleaseAccountReservationAsync("hero1", It.IsAny<int>()))
            .Returns(ValueTask.CompletedTask);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.Setup(s => s.Servers).Returns([]);

        using var abortCts = new CancellationTokenSource();
        var httpContext = new DefaultHttpContext { RequestAborted = abortCts.Token };
        var controller = new WebsiteJewelBankController(
            persistence,
            configSource.Object,
            loginServer.Object,
            serverProvider.Object,
            NullLogger<WebsiteJewelBankController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var callTask = controller.ClearMasterAsync(new JewelBankClearMasterRequest("hero1", "pass123", "BladeMaster"));
        await reserveStartedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await abortCts.CancelAsync().ConfigureAwait(false);

        Assert.CatchAsync<OperationCanceledException>(async () => await callTask.ConfigureAwait(false));

        // The detached continuation runs within these calls (see reserveTcs), so there is nothing to wait for.
        if (reserved is { } result)
        {
            reserveTcs.SetResult(result);
        }
        else
        {
            reserveTcs.SetException(new InvalidOperationException("simulated reserve failure"));
        }

        loginServer.Verify(l => l.ReleaseAccountReservationAsync("hero1", It.IsAny<int>()), Times.Exactly(expectedReleases));
    }
}
