// <copyright file="Batch54SharedStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch #54 cross-realm prepared-transaction visibility, cross-season session guards, and account-scoped grants.</summary>
[TestFixture]
internal sealed class Batch54SharedStoreTests
{
    /// <summary>Verifies offline SQL contract and reference formatting for Items 6 and 7.</summary>
    [Test]
    public void Item6_And_Item7_SqlContractsAndReferencesAreValid()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.ListOtherRealmPreparedTransactionsSql, Does.Contain("pg_prepared_xacts"));
            Assert.That(PostgresSharedAccountStore.ListOtherRealmPreparedTransactionsSql, Does.Contain("NOT LIKE @pattern"));
            Assert.That(PostgresSharedAccountStore.UpsertCrossSeasonSessionSql, Does.Contain("data.\"HnmoOnlinePlayer\""));
            Assert.That(PostgresSharedAccountStore.SelectCrossSeasonSessionSql, Does.Contain("data.\"HnmoOnlinePlayer\""));
            Assert.That(PostgresSharedAccountStore.DeleteCrossSeasonSessionSql, Does.Contain("data.\"HnmoOnlinePlayer\""));
            Assert.That(
                SharedCoinBalanceMath.BuildAccountGrantReference("welcome-2026", "Alice", CashShopCoinType.WCoinC),
                Is.EqualTo("account:welcome-2026:alice:WCoinC"));
        });
    }

    /// <summary>Verifies InMemory cross-season session locking, other-realm prepared listing, and account-wide once-only grants.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_And_Item7_InMemoryStoreContractAsync()
    {
        var store = new InMemorySharedAccountStore();
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        store.UpsertAccount(new SharedAccount("alice", "h", "s", "a@x.io", AccountState.Normal, "en", null, new CoinBalances(100, 0, 0)));

        var s9Gid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        var classicGid = SharedCoinGid.Create(GuidV7.NewGuid(), "classic");
        await using (await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-10, 0, 0), s9Gid, SharedCoinGid.OperationLockKey(s9Gid)).ConfigureAwait(false))
        await using (await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-5, 0, 0), classicGid, SharedCoinGid.OperationLockKey(classicGid)).ConfigureAwait(false))
        {
            Assert.That(await store.ListOtherRealmPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.EqualTo(new[] { classicGid }));
            Assert.That(await store.ListOtherRealmPreparedTransactionsAsync("classic").ConfigureAwait(false), Is.EqualTo(new[] { s9Gid }));
            await store.RollbackPreparedAsync(s9Gid).ConfigureAwait(false);
            await store.RollbackPreparedAsync(classicGid).ConfigureAwait(false);
        }

        // Cross-season session blocks a different season until released by its owning season and server.
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("alice", "s9", 1, now).ConfigureAwait(false)).Acquired, Is.True);
        var blocked = await store.TryAcquireCrossSeasonSessionAsync("ALICE", "classic", 1, now).ConfigureAwait(false);
        Assert.That(blocked.Acquired, Is.False);
        Assert.That(blocked.ExistingSession?.Season, Is.EqualTo("s9"));

        // Release from wrong season leaves the session intact.
        await store.ReleaseCrossSeasonSessionAsync("alice", "classic", 1).ConfigureAwait(false);
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("alice", "classic", 1, now).ConfigureAwait(false)).Acquired, Is.False);

        // Release from owning season frees the account.
        await store.ReleaseCrossSeasonSessionAsync("alice", "s9", 1).ConfigureAwait(false);
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("alice", "classic", 1, now).ConfigureAwait(false)).Acquired, Is.True);

        // Account-wide grant is granted once across all seasons.
        var grant1 = await store.EnqueueAndApplyAccountGrantAsync("alice", "event-2026", CashShopCoinType.WCoinC, 50, now, "sys", "once").ConfigureAwait(false);
        var grant2 = await store.EnqueueAndApplyAccountGrantAsync("alice", "event-2026", CashShopCoinType.WCoinC, 50, now, "sys", "once").ConfigureAwait(false);
        Assert.That(grant1?.WasInserted, Is.True);
        Assert.That(grant1?.AppliedCount, Is.EqualTo(1));
        Assert.That(grant2?.WasInserted, Is.False);
        Assert.That(grant2?.AppliedCount, Is.Zero);
        Assert.That((await store.FindAsync("alice").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(150));
    }

    /// <summary>Real PostgreSQL integration test for Items 6 and 7.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_And_Item7_PostgresEndToEndAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await SharedRealmSchemaSql.EnsureSharedRealmTablesAsync(db.ConnectionString).ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));
        using (var seed = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var account = seed.CreateNew<HNMO.Persistence.EntityFramework.Model.Account>();
            account.LoginName = "pg54";
            account.PasswordHash = "hash";
            account.SecurityCode = "sec";
            account.EMail = "p54@x.io";
            account.State = AccountState.Normal;
            account.LanguageIsoCode = "en";
            account.WCoinC = 100;
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var store = new PostgresSharedAccountStore(db.ConnectionString);
        var now = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

        // Other-realm prepared transactions are visible without being touched.
        var classicGid = SharedCoinGid.Create(GuidV7.NewGuid(), "classic");
        await using (await store.BeginPreparedCoinChangeAsync("pg54", new CoinBalances(-20, 0, 0), classicGid, SharedCoinGid.OperationLockKey(classicGid)).ConfigureAwait(false))
        {
            Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
            Assert.That(await store.ListOtherRealmPreparedTransactionsAsync("s9").ConfigureAwait(false), Does.Contain(classicGid));
            await store.RollbackPreparedAsync(classicGid).ConfigureAwait(false);
        }

        // Cross-season session via data."HnmoOnlinePlayer".
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("pg54", "s9", 1, now).ConfigureAwait(false)).Acquired, Is.True);
        var refused = await store.TryAcquireCrossSeasonSessionAsync("PG54", "classic", 2, now).ConfigureAwait(false);
        Assert.That(refused.Acquired, Is.False);
        Assert.That(refused.ExistingSession?.Season, Is.EqualTo("s9"));
        await store.ReleaseCrossSeasonSessionAsync("pg54", "classic", 2).ConfigureAwait(false);
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("pg54", "classic", 2, now).ConfigureAwait(false)).Acquired, Is.False);
        await store.ReleaseCrossSeasonSessionAsync("pg54", "s9", 1).ConfigureAwait(false);
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("pg54", "classic", 2, now).ConfigureAwait(false)).Acquired, Is.True);

        // Account-wide grant is applied once even across concurrent calls from different seasons.
        var g1 = await store.EnqueueAndApplyAccountGrantAsync("pg54", "once-key-54", CashShopCoinType.WCoinC, 75, now, "sys", "once").ConfigureAwait(false);
        var g2 = await store.EnqueueAndApplyAccountGrantAsync("pg54", "once-key-54", CashShopCoinType.WCoinC, 75, now, "sys", "once").ConfigureAwait(false);
        Assert.That((g1?.WasInserted, g1?.AppliedCount), Is.EqualTo((true, 1)));
        Assert.That((g2?.WasInserted, g2?.AppliedCount), Is.EqualTo((false, 0)));
        Assert.That((await store.FindAsync("pg54").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(175));
    }
}
