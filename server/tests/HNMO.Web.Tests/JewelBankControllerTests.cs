// <copyright file="JewelBankControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;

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
}
