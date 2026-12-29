// <copyright file="SharedAccountStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests <see cref="InMemorySharedAccountStore"/> and <see cref="PostgresSharedAccountStore"/>.</summary>
[TestFixture]
internal sealed class SharedAccountStoreTests
{
    /// <summary>InMemorySharedAccountStore supports lookup, atomic coin updates, clamping, state updates, and pending/daily grants.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InMemoryStoreCoversFullContractAsync()
    {
        var store = new InMemorySharedAccountStore();
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        store.UpsertAccount(new SharedAccount("Alice", "hash", "sec", "a@b.c", AccountState.Normal, "en", null, new CoinBalances(100, 20, 5)));

        Assert.That(await store.FindAsync("missing").ConfigureAwait(false), Is.Null);
        var found = await store.FindAsync("ALICE").ConfigureAwait(false);
        Assert.That(found?.Coins, Is.EqualTo(new CoinBalances(100, 20, 5)));

        // AddCoinsAndReportAsync reports exact before/after and clamps negative to 0 and overflow to int.MaxValue.
        var report = await store.AddCoinsAndReportAsync("alice", new CoinBalances(-500, 10, int.MaxValue)).ConfigureAwait(false);
        Assert.That(report, Is.EqualTo((new CoinBalances(100, 20, 5), new CoinBalances(0, 30, int.MaxValue))));

        // SetAccountStateAsync updates existing account and returns false for unknown account.
        Assert.That(await store.SetAccountStateAsync("alice", AccountState.Banned).ConfigureAwait(false), Is.True);
        Assert.That(await store.SetAccountStateAsync("nobody", AccountState.Banned).ConfigureAwait(false), Is.False);
        Assert.That((await store.FindAsync("alice").ConfigureAwait(false))!.State, Is.EqualTo(AccountState.Banned));

        // EnqueuePendingGrant + ApplyPendingGrantsAsync applies fitting grants and skips overflowing ones.
        Assert.That(store.EnqueuePendingGrant("alice", CashShopCoinType.WCoinC, 25, now, "ref-1"), Is.True);
        Assert.That(store.EnqueuePendingGrant("alice", CashShopCoinType.WCoinC, 25, now, "ref-1"), Is.False);
        Assert.That(store.EnqueuePendingGrant("alice", CashShopCoinType.GoblinPoints, 10, now, "ref-overflow"), Is.True);

        var applied = await store.ApplyPendingGrantsAsync("alice", now).ConfigureAwait(false);
        Assert.That(applied, Is.EqualTo(new SharedCoinGrantApplyResult(new CoinBalances(25, 30, int.MaxValue), new CoinBalances(25, 0, 0), 1)));

        // Second call is idempotent (0 newly applied).
        var appliedAgain = await store.ApplyPendingGrantsAsync("alice", now).ConfigureAwait(false);
        Assert.That(appliedAgain?.AppliedCount, Is.Zero);

        // Daily grant is idempotent per realm+day+login+coinType.
        var daily1 = await store.EnqueueAndApplyKeyedDailyGrantAsync("alice", "2026-06-01", CashShopCoinType.WCoinP, 15, now, "sys", "daily", "s9").ConfigureAwait(false);
        Assert.That(daily1, Is.EqualTo(new SharedDailyOutboxResult(new CoinBalances(25, 45, int.MaxValue), 1, true, true, false)));

        var daily2 = await store.EnqueueAndApplyKeyedDailyGrantAsync("alice", "2026-06-01", CashShopCoinType.WCoinP, 15, now, "sys", "daily", "s9").ConfigureAwait(false);
        Assert.That(daily2, Is.EqualTo(new SharedDailyOutboxResult(new CoinBalances(25, 45, int.MaxValue), 0, false, true, false)));

        // Overflowing daily grant sets WasBalanceFull = true and IsReferenceApplied = false.
        var dailyFull = await store.EnqueueAndApplyKeyedDailyGrantAsync("alice", "2026-06-01", CashShopCoinType.GoblinPoints, 1, now, "sys", "daily", "s9").ConfigureAwait(false);
        Assert.That(dailyFull?.WasInserted, Is.True);
        Assert.That(dailyFull?.IsReferenceApplied, Is.False);
        Assert.That(dailyFull?.WasBalanceFull, Is.True);
    }

    /// <summary>Concurrent coin updates on InMemorySharedAccountStore never lose updates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InMemoryStoreHandlesConcurrentCoinUpdatesAtomicallyAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount("hero", "h", "s", "e@x", AccountState.Normal, "en", null, default));

        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
            Task.Run(async () => await store.AddCoinsAsync("hero", new CoinBalances(3, 2, 1)).ConfigureAwait(false)))).ConfigureAwait(false);

        var final = (await store.FindAsync("hero").ConfigureAwait(false))!.Coins;
        Assert.That(final, Is.EqualTo(new CoinBalances(300, 200, 100)));
    }

    /// <summary>InMemorySharedAccountStore supports ICoordinatedSharedCoinStore prepare/commit/rollback and locks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InMemoryStoreSupportsCoordinatedTwoPhaseOperationsAsync()
    {
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount("alice", "h", "s", "a@x", AccountState.Normal, "en", null, new CoinBalances(100, 50, 10)));

        // Insufficient funds refuses without mutating balance.
        Assert.That(await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-200, 0, 0), "hnmo:s9:bad", 1).ConfigureAwait(false), Is.Null);
        Assert.That((await store.FindAsync("alice").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(100));

        // Prepare reserves funds and rejects concurrent over-spend.
        var gid1 = "hnmo:s9:tx1";
        await using (var tx1 = await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-60, 0, 0), gid1, 10).ConfigureAwait(false))
        {
            Assert.That(tx1, Is.Not.Null);
            Assert.That(tx1!.Before, Is.EqualTo(new CoinBalances(100, 50, 10)));
            Assert.That(tx1.After, Is.EqualTo(new CoinBalances(40, 50, 10)));
            Assert.That(await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-50, 0, 0), "hnmo:s9:tx2", 11).ConfigureAwait(false), Is.Null);
            Assert.That(await store.TryLockOperationAsync(10).ConfigureAwait(false), Is.Null);
            Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.EqualTo(new[] { gid1 }));

            await store.RollbackPreparedAsync(gid1).ConfigureAwait(false);
            await store.RollbackPreparedAsync(gid1).ConfigureAwait(false); // idempotent
        }

        Assert.That((await store.FindAsync("alice").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(100));
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);

        // Commit keeps the applied delta and is idempotent.
        var gid2 = "hnmo:s9:tx3";
        await using (var tx2 = await store.BeginPreparedCoinChangeAsync("alice", new CoinBalances(-25, 5, 0), gid2, 10).ConfigureAwait(false))
        {
            Assert.That(tx2, Is.Not.Null);
            await store.CommitPreparedAsync(gid2).ConfigureAwait(false);
            await store.CommitPreparedAsync(gid2).ConfigureAwait(false); // idempotent
        }

        Assert.That((await store.FindAsync("alice").ConfigureAwait(false))!.Coins, Is.EqualTo(new CoinBalances(75, 55, 10)));

        // Recovery lock is exclusive until disposed.
        await using (var lock1 = await store.TryAcquireRecoveryLockAsync("s9").ConfigureAwait(false))
        {
            Assert.That(lock1, Is.Not.Null);
            Assert.That(await store.TryAcquireRecoveryLockAsync("s9").ConfigureAwait(false), Is.Null);
        }

        await using var lock2 = await store.TryAcquireRecoveryLockAsync("s9").ConfigureAwait(false);
        Assert.That(lock2, Is.Not.Null);
    }

    /// <summary>PostgresSharedAccountStore validates connection string and uses parameterized SQL against data schema tables.</summary>
    [Test]
    public void PostgresStoreValidatesInputsAndUsesParameterizedSql()
    {
        Assert.Throws<ArgumentException>(() => _ = new PostgresSharedAccountStore(string.Empty));
        Assert.Throws<ArgumentException>(() => _ = new PostgresSharedAccountStore("   "));

        string[] accountSqls =
        [
            PostgresSharedAccountStore.FindAccountSql,
            PostgresSharedAccountStore.LockAccountForUpdateSql,
            PostgresSharedAccountStore.UpdateBalancesSql,
            PostgresSharedAccountStore.UpdateAccountStateSql,
        ];
        foreach (var sql in accountSqls)
        {
            Assert.That(sql, Does.Contain("data.\"Account\""));
            Assert.That(sql, Does.Contain("@"));
            Assert.That(sql, Does.Not.Contain("{"));
        }

        string[] grantSqls =
        [
            PostgresSharedAccountStore.SelectPendingGrantsSql,
            PostgresSharedAccountStore.MarkGrantAppliedSql,
            PostgresSharedAccountStore.InsertDailyGrantSql,
            PostgresSharedAccountStore.SelectGrantAppliedAtSql,
        ];
        foreach (var sql in grantSqls)
        {
            Assert.That(sql, Does.Contain("data.\"CashShopCoinGrant\""));
            Assert.That(sql, Does.Contain("@"));
            Assert.That(sql, Does.Not.Contain("{"));
        }

        Assert.That(PostgresSharedAccountStore.LockAccountForUpdateSql, Does.Contain("FOR UPDATE"));
        Assert.That(PostgresSharedAccountStore.SelectPendingGrantsSql, Does.Contain("FOR UPDATE"));
        Assert.That(PostgresSharedAccountStore.InsertDailyGrantSql, Does.Contain("ON CONFLICT (\"Reference\") DO NOTHING"));

        // Coordinated 2PC contract and strict GID validation.
        var pgStore = new PostgresSharedAccountStore("Host=127.0.0.1;Database=hnmo_offline;Username=u;Password=p");
        Assert.That(pgStore, Is.InstanceOf<ICoordinatedSharedCoinStore>());

        var validGid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        Assert.That(PostgresSharedAccountStore.BuildPrepareTransactionSql(validGid), Is.EqualTo($"PREPARE TRANSACTION '{validGid}'"));
        Assert.That(PostgresSharedAccountStore.BuildCommitPreparedSql(validGid), Is.EqualTo($"COMMIT PREPARED '{validGid}'"));
        Assert.That(PostgresSharedAccountStore.BuildRollbackPreparedSql(validGid), Is.EqualTo($"ROLLBACK PREPARED '{validGid}'"));

        Assert.Throws<ArgumentException>(() => PostgresSharedAccountStore.BuildPrepareTransactionSql("hnmo:s9:bad' OR 1=1;--"));
        Assert.Throws<ArgumentException>(() => PostgresSharedAccountStore.BuildCommitPreparedSql("invalid"));
        Assert.Throws<ArgumentException>(() => PostgresSharedAccountStore.BuildRollbackPreparedSql(string.Empty));

        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.SetLockTimeoutSql, Does.Contain("lock_timeout"));
            Assert.That(PostgresSharedAccountStore.ListPreparedTransactionsSql, Does.Contain("pg_prepared_xacts"));
            Assert.That(PostgresSharedAccountStore.ListPreparedTransactionsSql, Does.Contain("ESCAPE '!'"));
            Assert.That(PostgresSharedAccountStore.TryAdvisoryLockSql, Does.Contain("pg_try_advisory_lock(@key)"));
            Assert.That(PostgresSharedAccountStore.AdvisoryUnlockSql, Does.Contain("pg_advisory_unlock(@key)"));
            Assert.That(PostgresSharedAccountStore.InsertAccountIfAbsentSql, Does.Contain("ON CONFLICT DO NOTHING"));
            Assert.That(PostgresSharedAccountStore.InsertAccountIfAbsentSql, Does.Contain("\"RegistrationDate\""));
            Assert.That(PostgresSharedAccountStore.InsertAccountIfAbsentSql, Does.Contain("\"IsNetworkObservationActive\""));
        });
    }

    /// <summary>Real PostgreSQL integration test covering shared account lookup, atomic coins, state updates, and daily grants.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PostgresStoreWorksEndToEndOnPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));
        using (var seed = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var account = seed.CreateNew<HNMO.Persistence.EntityFramework.Model.Account>();
            account.LoginName = "shared1";
            account.PasswordHash = "hash";
            account.SecurityCode = "sec";
            account.EMail = "s@x.io";
            account.State = AccountState.Normal;
            account.LanguageIsoCode = "en";
            account.WCoinC = 50;
            account.WCoinP = 10;
            account.GoblinPoints = 5;
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var store = new PostgresSharedAccountStore(db.ConnectionString);
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var loaded = await store.FindAsync("SHARED1").ConfigureAwait(false);
        Assert.That(loaded?.Coins, Is.EqualTo(new CoinBalances(50, 10, 5)));

        var report = await store.AddCoinsAndReportAsync("shared1", new CoinBalances(-100, 5, 20)).ConfigureAwait(false);
        Assert.That(report, Is.EqualTo((new CoinBalances(50, 10, 5), new CoinBalances(0, 15, 25))));

        Assert.That(await store.SetAccountStateAsync("shared1", AccountState.TemporarilyBanned).ConfigureAwait(false), Is.True);
        Assert.That((await store.FindAsync("shared1").ConfigureAwait(false))!.State, Is.EqualTo(AccountState.TemporarilyBanned));

        var daily1 = await store.EnqueueAndApplyKeyedDailyGrantAsync("shared1", "2026-06-01", CashShopCoinType.WCoinC, 30, now, "sys", "daily", "s9").ConfigureAwait(false);
        Assert.That(daily1, Is.EqualTo(new SharedDailyOutboxResult(new CoinBalances(30, 15, 25), 1, true, true, false)));

        var daily2 = await store.EnqueueAndApplyKeyedDailyGrantAsync("shared1", "2026-06-01", CashShopCoinType.WCoinC, 30, now, "sys", "daily", "s9").ConfigureAwait(false);
        Assert.That(daily2, Is.EqualTo(new SharedDailyOutboxResult(new CoinBalances(30, 15, 25), 0, false, true, false)));

        // EnsureAccountAsync mirrors a new account without overwriting existing balances.
        Assert.That(await store.EnsureAccountAsync(new SharedAccount("shared2", "h", "s", "s2@x.io", AccountState.Normal, "en", null, new CoinBalances(40, 0, 0))).ConfigureAwait(false), Is.True);
        Assert.That(await store.EnsureAccountAsync(new SharedAccount("shared2", "h", "s", "s2@x.io", AccountState.Normal, "en", null, new CoinBalances(999, 0, 0))).ConfigureAwait(false), Is.True);
        Assert.That((await store.FindAsync("shared2").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(40));

        // 2PC prepare/rollback/commit and advisory locks (requires PostgreSQL max_prepared_transactions > 0).
        var gid1 = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        await using (var tx1 = await store.BeginPreparedCoinChangeAsync("shared2", new CoinBalances(-15, 0, 0), gid1, SharedCoinGid.OperationLockKey(gid1)).ConfigureAwait(false))
        {
            Assert.That(tx1, Is.Not.Null);
            Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Does.Contain(gid1));
            await store.RollbackPreparedAsync(gid1).ConfigureAwait(false);
            await store.RollbackPreparedAsync(gid1).ConfigureAwait(false);
        }

        Assert.That((await store.FindAsync("shared2").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(40));

        var gid2 = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        await using (var tx2 = await store.BeginPreparedCoinChangeAsync("shared2", new CoinBalances(-10, 5, 0), gid2, SharedCoinGid.OperationLockKey(gid2)).ConfigureAwait(false))
        {
            Assert.That(tx2, Is.Not.Null);
            await store.CommitPreparedAsync(gid2).ConfigureAwait(false);
            await store.CommitPreparedAsync(gid2).ConfigureAwait(false);
        }

        Assert.That((await store.FindAsync("shared2").ConfigureAwait(false))!.Coins, Is.EqualTo(new CoinBalances(30, 5, 0)));

        await using var recoveryLock = await store.TryAcquireRecoveryLockAsync("s9").ConfigureAwait(false);
        Assert.That(recoveryLock, Is.Not.Null);
        Assert.That(await store.TryAcquireRecoveryLockAsync("s9").ConfigureAwait(false), Is.Null);
    }
}
