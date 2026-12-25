// <copyright file="SharedPlugInSettingsAndAccountTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

/// <summary>
/// Focused tests for 1.0.9 i301 Slice 2: shared plug-in settings catalog/store and world-free shared account operations.
/// </summary>
[TestFixture]
public class SharedPlugInSettingsAndAccountTests
{
    /// <summary>Verifies all 11 host/website plug-in GUIDs match the live plug-in types.</summary>
    [Test]
    public void CatalogContainsAllElevenHostAndWebsitePlugIns()
    {
        var expected = new[]
        {
            typeof(GameNamePlugIn),
            typeof(WebsitePlugIn),
            typeof(NewsPlugIn),
            typeof(BankTopUpPlugIn),
            typeof(TopUpMilestonesPlugIn),
            typeof(VipPlugIn),
            typeof(ActivityLogPlugIn),
            typeof(CommunityPlugIn),
            typeof(AccountSafetyPlugIn),
            typeof(GiftCodesPlugIn),
            typeof(EventAlertsPlugIn),
        };

        Assert.Multiple(() =>
        {
            Assert.That(SharedPlugInSettingsCatalog.TypeIds.Count, Is.EqualTo(11));
            foreach (var type in expected)
            {
                Assert.That(SharedPlugInSettingsCatalog.IsShared(type), Is.True, type.Name);
                Assert.That(SharedPlugInSettingsCatalog.IsShared(type.GUID), Is.True, type.Name);
            }
        });
    }

    /// <summary>Verifies per-realm gameplay plug-ins are excluded from <see cref="SharedPlugInSettingsCatalog"/>.</summary>
    [Test]
    public void CatalogExcludesPerRealmPlugIns()
    {
        var excluded = new[]
        {
            typeof(MarketPlugIn),
            typeof(EscrowContractsPlugIn),
            typeof(JewelBankPlugIn),
            typeof(CashShopFeaturePlugIn),
        };

        Assert.Multiple(() =>
        {
            foreach (var type in excluded)
            {
                Assert.That(SharedPlugInSettingsCatalog.IsShared(type), Is.False, type.Name);
                Assert.That(SharedPlugInSettingsCatalog.IsShared(type.GUID), Is.False, type.Name);
            }
        });
    }

    /// <summary>Verifies <see cref="InMemorySharedPlugInSettingsStore"/> upsert/get/delete idempotency.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InMemoryStoreSupportsIdempotentUpsertAndDeleteAsync()
    {
        var store = new InMemorySharedPlugInSettingsStore();
        var id = SharedPlugInSettingsCatalog.WebsitePlugInId;
        var t1 = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        var t2 = t1.AddMinutes(5);

        Assert.That(await store.GetAsync(id).ConfigureAwait(false), Is.Null);
        Assert.That(await store.DeleteAsync(id).ConfigureAwait(false), Is.False);

        await store.UpsertAsync(new SharedPlugInSettingRecord(id, true, "{\"theme\":\"dark\"}", t1)).ConfigureAwait(false);
        await store.UpsertAsync(new SharedPlugInSettingRecord(id, false, "{\"theme\":\"light\"}", t2)).ConfigureAwait(false);

        var all = await store.GetAllAsync().ConfigureAwait(false);
        var loaded = await store.GetAsync(id).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(all.Count, Is.EqualTo(1));
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.IsActive, Is.False);
            Assert.That(loaded.CustomConfiguration, Is.EqualTo("{\"theme\":\"light\"}"));
            Assert.That(loaded.UpdatedUtc, Is.EqualTo(t2));
        });

        Assert.That(await store.DeleteAsync(id).ConfigureAwait(false), Is.True);
        Assert.That(await store.DeleteAsync(id).ConfigureAwait(false), Is.False);
        Assert.That(await store.GetAsync(id).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Verifies <see cref="CashShopCoinService.CreateSharedOnly"/> grants coins without a world GameConfiguration source.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CashShopCoinServiceWorksWorldFreeWithSharedProviderAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var shared = new TestSharedProvider(persistence);
        using (var setup = shared.CreateSharedPlayerContext(null))
        {
            var account = setup.CreateNew<Account>();
            account.LoginName = "alice";
            account.PasswordHash = "hash";
            account.State = AccountState.Normal;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var coins = CashShopCoinService.CreateSharedOnly(shared);
        var (status, grant) = await coins.GrantAsync("alice", CashShopCoinType.WCoinC, 500, "test", "ref-1", "admin").ConfigureAwait(false);
        var summary = await coins.GetSummaryAsync("alice").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(CashShopCoinGrantStatus.Created));
            Assert.That(grant, Is.Not.Null);
            Assert.That(grant!.Amount, Is.EqualTo(500));
            Assert.That(summary, Is.Not.Null);
            Assert.That(summary!.Grants.Count, Is.EqualTo(1));
        });
    }

    /// <summary>Verifies <see cref="CashShopCoinService"/> fails closed when neither shared provider nor world config is supplied.</summary>
    [Test]
    public void CashShopCoinServiceFailsClosedWithoutProviders()
    {
        var coins = new CashShopCoinService(null, null, null);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await coins.GetSummaryAsync("alice").ConfigureAwait(false));
    }

    /// <summary>Verifies <see cref="AccountWriteOperations"/> creates accounts and updates state without a world GameConfiguration source.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AccountWriteOperationsWorksWorldFreeWithSharedProviderAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var shared = new TestSharedProvider(persistence);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());

        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "tester", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(
            caller.Object,
            Mock.Of<IAdminAuditRepository>(),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings());

        var ops = new AccountWriteOperations(null, null, login.Object, executor, shared);
        var created = await ops.CreateAsync("bob123", "Pass1234", "bob@example.com", CancellationToken.None).ConfigureAwait(false);
        Assert.That(created["status"]?.GetValue<string>(), Is.EqualTo("created"));

        var banned = await ops.SetStateAsync("bob123", AccountState.Banned, "world-free test", CancellationToken.None).ConfigureAwait(false);
        Assert.That(banned["state"]?.GetValue<string>(), Is.EqualTo(nameof(AccountState.Banned)));
    }

    /// <summary>Verifies <see cref="AccountWriteOperations"/> and <see cref="CashShopCoinService"/> fall back to shared context when world config throws <see cref="OwnerNotFoundException"/>.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AccountWriteAndCoinServiceFallBackOnOwnerNotFoundAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var shared = new TestSharedProvider(persistence);
        var missingConfig = new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
        missingConfig.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OwnerNotFoundException(typeof(HNMO.DataModel.Configuration.GameConfiguration), Guid.Empty));

        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "tester", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(
            caller.Object,
            Mock.Of<IAdminAuditRepository>(),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings());

        var ops = new AccountWriteOperations(null, missingConfig.Object, login.Object, executor, shared);
        var created = await ops.CreateAsync("dave99", "Pass1234", "dave@example.com", CancellationToken.None).ConfigureAwait(false);
        Assert.That(created["status"]?.GetValue<string>(), Is.EqualTo("created"));

        var coins = new CashShopCoinService(null, missingConfig.Object, shared);
        var (status, grant) = await coins.GrantAsync("dave99", HNMO.DataModel.Configuration.CashShopCoinType.WCoinC, 250, "world-free fallback", "ref-owner-missing", "admin", CancellationToken.None).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(CashShopCoinGrantStatus.Created));
            Assert.That(grant?.Amount, Is.EqualTo(250));
        });
    }

    /// <summary>Verifies <see cref="PostgresSharedPlugInSettingsStore"/> schema creation and upsert/get/delete idempotency against real PostgreSQL.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PostgresSharedPlugInSettingsStoreRoundTripWhenConfiguredAsync()
    {
        var connectionString = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run real PostgreSQL shared plug-in settings tests.");
        }

        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE SCHEMA IF NOT EXISTS hnmo;
                CREATE TABLE IF NOT EXISTS hnmo.shared_plugin_setting (
                    type_id UUID PRIMARY KEY,
                    is_active BOOLEAN NOT NULL,
                    custom_configuration TEXT NULL,
                    updated_utc TIMESTAMPTZ NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var store = new PostgresSharedPlugInSettingsStore(connectionString!);
        var testId = Guid.NewGuid();
        try
        {
            var t1 = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
            await store.UpsertAsync(new SharedPlugInSettingRecord(testId, true, "{\"a\":1}", t1)).ConfigureAwait(false);
            await store.UpsertAsync(new SharedPlugInSettingRecord(testId, false, "{\"a\":2}", t1.AddSeconds(10))).ConfigureAwait(false);

            var loaded = await store.GetAsync(testId).ConfigureAwait(false);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.IsActive, Is.False);
            Assert.That(loaded.CustomConfiguration, Is.EqualTo("{\"a\":2}"));
        }
        finally
        {
            await store.DeleteAsync(testId).ConfigureAwait(false);
        }
    }

    private sealed class TestSharedProvider(InMemoryPersistenceContextProvider inner) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration)
            => inner.CreateNewPlayerContext(gameConfiguration);

        public IPlayerContext CreateSharedPlayerContext(HNMO.DataModel.Configuration.GameConfiguration? gameConfiguration)
            => inner.CreateNewPlayerContext(gameConfiguration!);
    }
}
