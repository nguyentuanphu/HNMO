// <copyright file="Batch55PolishBTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.DataModel.Entities;
using Npgsql;

/// <summary>SQL contract and PostgreSQL integration tests for Batch #55 polish Track P2 (Notes 1 and 2).</summary>
[TestFixture]
internal sealed class Batch55PolishBTests
{
    /// <summary>Note 1 and Note 2: verifies transactional advisory lock, case-insensitive lease queries, and marker timestamp column in SQL constants.</summary>
    [Test]
    public void Note1_And_Note2_PostgresSqlContractsAreValid()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.AcquireCrossSeasonLoginLockSql, Does.Contain("pg_advisory_xact_lock(hashtext(lower(@login)))"));
            Assert.That(PostgresSharedAccountStore.DeleteExpiredCrossSeasonSessionForLoginSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.SelectCrossSeasonSessionSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.RenewCrossSeasonSessionSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.DeleteCrossSeasonSessionSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.SelectPendingCoinTxByLoginSql, Does.Contain("\"CreatedUtc\""));
        });
    }

    /// <summary>PG-gated: verifies atomic mixed-case cross-season lease acquisition and single-creation pending marker table + timestamp lookup.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note1_And_Note2_PostgresEndToEndAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await SharedRealmSchemaSql.EnsureSharedRealmTablesAsync(db.ConnectionString).ConfigureAwait(false);
        var store = new PostgresSharedAccountStore(db.ConnectionString);
        var now = DateTime.UtcNow;

        // Concurrent mixed-case lease acquisition: exactly one caller wins.
        var taskA = store.TryAcquireCrossSeasonSessionAsync("MixedRace", "s9", 1, now).AsTask();
        var taskB = store.TryAcquireCrossSeasonSessionAsync("mixedrace", "classic", 2, now).AsTask();
        var results = await Task.WhenAll(taskA, taskB).ConfigureAwait(false);
        Assert.That(results.Count(r => r.Acquired), Is.EqualTo(1));
        Assert.That(results.Count(r => !r.Acquired && r.ExistingSession is not null), Is.EqualTo(1));

        // Legacy mixed-case expired row is removed and replaced within the same transaction.
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var seedLegacy = new NpgsqlCommand(
                """
                INSERT INTO data."HnmoOnlinePlayer" ("Login", "Character", "Season", "ServerId", "UpdatedUtc")
                VALUES ('LegacyCase', '', 's9', 1, @expired)
                ON CONFLICT ("Login") DO UPDATE SET "UpdatedUtc" = @expired
                """,
                conn);
            seedLegacy.Parameters.AddWithValue("expired", now - TimeSpan.FromMinutes(10));
            await seedLegacy.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        var replaced = await store.TryAcquireCrossSeasonSessionAsync("legacycase", "classic", 2, now).ConfigureAwait(false);
        Assert.That(replaced.Acquired, Is.True);

        // Seed account, prepare two coin transactions (ensures marker table once), verify oldest timestamp.
        var ensured = await store.EnsureAccountAsync(new SharedAccount("markeruser", "h", "s", "m@x.io", AccountState.Normal, "en", null, new CoinBalances(500, 0, 0))).ConfigureAwait(false);
        Assert.That(ensured, Is.True);

        var gid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        await using var prepared = await store.BeginPreparedCoinChangeAsync("markeruser", new CoinBalances(-10, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false);
        Assert.That(prepared, Is.Not.Null);
        var oldestUtc = await store.GetOldestPendingPreparedTransactionUtcAsync("MARKERUSER").ConfigureAwait(false);
        Assert.That(oldestUtc, Is.Not.Null);

        await store.RollbackPreparedAsync(gid).ConfigureAwait(false);
        Assert.That(await store.GetOldestPendingPreparedTransactionUtcAsync("markeruser").ConfigureAwait(false), Is.Null);
    }
}
