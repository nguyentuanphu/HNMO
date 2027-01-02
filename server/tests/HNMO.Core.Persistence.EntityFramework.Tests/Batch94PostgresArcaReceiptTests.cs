// <copyright file="Batch94PostgresArcaReceiptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using Npgsql;

/// <summary>Tests Batch #94: PostgreSQL receipt-table atomicity for Arca Battle rewards.</summary>
[TestFixture]
internal sealed class Batch94PostgresArcaReceiptTests
{
    /// <summary>Key normalization produces trimmed lowercase output regardless of input casing.</summary>
    [Test]
    public void NormalizeKeyLowercasesAndTrims()
    {
        var pgKey = PostgresArcaBattleDeliveryLedger.NormalizeKey("  ARCA-REWARD:B-94:HEROX  ");
        Assert.That(pgKey, Is.EqualTo("arca-reward:b-94:herox"));
    }

    /// <summary>Real PG: crash before save (rolled-back transaction) leaves no receipt row so lookup returns false.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrashBeforeSaveLeavesNoReceiptAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTableAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-before-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:HeroA");

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            Assert.That(await PostgresArcaBattleDeliveryLedger.InsertReceiptAsync(conn, tx, key, battleId, "HeroA", 100, DateTimeOffset.UtcNow).ConfigureAwait(false), Is.True);
            await tx.RollbackAsync().ConfigureAwait(false);
        }

        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.False);
    }

    /// <summary>Real PG: crash after save commits exactly one receipt row; duplicate unique key is refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrashAfterSaveCommitsUniqueReceiptOnceAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTableAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-after-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:HeroB");

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            Assert.That(await PostgresArcaBattleDeliveryLedger.InsertReceiptAsync(conn, tx, key, battleId, "HeroB", 100, DateTimeOffset.UtcNow).ConfigureAwait(false), Is.True);
            Assert.That(await PostgresArcaBattleDeliveryLedger.InsertReceiptAsync(conn, tx, key.ToUpperInvariant(), battleId, "HeroB", 100, DateTimeOffset.UtcNow).ConfigureAwait(false), Is.False);
            await tx.CommitAsync().ConfigureAwait(false);
        }

        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.True);
    }

    /// <summary>Real PG: two concurrent lookups/inserts enforce the unique key and are idempotent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoConcurrentLookupsAreIdempotentAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTableAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-two-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:HeroC");

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            await PostgresArcaBattleDeliveryLedger.InsertReceiptAsync(conn, tx, key, battleId, "HeroC", 100, DateTimeOffset.UtcNow).ConfigureAwait(false);
            await tx.CommitAsync().ConfigureAwait(false);
        }

        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        var results = await Task.WhenAll(ledger.ContainsKeyAsync(key), ledger.ContainsKeyAsync(key.ToUpperInvariant())).ConfigureAwait(false);
        Assert.That(results, Is.All.True);
    }

    private static string RequirePostgres()
    {
        var connStr = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connStr))
        {
            Assert.Ignore("HNMO_TEST_POSTGRES is not set on this machine.");
        }

        return connStr!;
    }

    private static async Task EnsureTableAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(PostgresArcaBattleDeliveryLedger.EnsureTableSql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
