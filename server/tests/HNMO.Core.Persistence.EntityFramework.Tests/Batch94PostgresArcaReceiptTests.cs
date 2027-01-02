// <copyright file="Batch94PostgresArcaReceiptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using Npgsql;

/// <summary>
/// Tests Batch #94: PostgreSQL receipt-table atomicity for Arca Battle rewards.
/// Contains 1 always-run normalization test and 8 real-PostgreSQL tests (gated by <c>HNMO_TEST_POSTGRES</c>) for SC.
/// </summary>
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

    /// <summary>1. Stop before save: transaction never committed, no receipt and no reward saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopBeforeSaveLeavesNothingSavedAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-1-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero1");

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var tx = await conn.BeginTransactionAsync().ConfigureAwait(false);
            await tx.RollbackAsync().ConfigureAwait(false);
        }

        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        Assert.Multiple(async () =>
        {
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.False);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero1").ConfigureAwait(false), Is.Zero);
        });
    }

    /// <summary>2. Stop in the middle: exception after receipt insert rolls back both receipt and reward (both or neither).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopInMiddleRollsBackBothReceiptAndRewardAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-2-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero2");
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);

        Assert.ThrowsAsync<InvalidOperationException>(() => ledger.DeliverRewardTransactionAsync(
            key,
            battleId,
            "Hero2",
            100,
            async (conn, tx, ct) =>
            {
                await InsertTestRewardAsync(conn, tx, battleId, "Hero2", 500, ct).ConfigureAwait(false);
                throw new InvalidOperationException("Simulated crash before commit.");
            }));

        Assert.Multiple(async () =>
        {
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.False);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero2").ConfigureAwait(false), Is.Zero);
        });
    }

    /// <summary>3. Stop after save before progress list: committed receipt and reward stay persisted, duplicate blocked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopAfterSaveBeforeMarkKeepsSingleRewardAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-3-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero3");
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);

        var first = await ledger.DeliverRewardTransactionAsync(
            key,
            battleId,
            "Hero3",
            100,
            (conn, tx, ct) => InsertTestRewardAsync(conn, tx, battleId, "Hero3", 500, ct)).ConfigureAwait(false);

        var duplicate = await ledger.DeliverRewardTransactionAsync(
            key,
            battleId,
            "Hero3",
            100,
            (conn, tx, ct) => InsertTestRewardAsync(conn, tx, battleId, "Hero3", 500, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(first, Is.True);
            Assert.That(duplicate, Is.False);
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.True);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero3").ConfigureAwait(false), Is.EqualTo(500));
        });
    }

    /// <summary>4. Second start: lookup still sees receipt and duplicate delivery still grants zero extra rewards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondStartStillGrantsOnlyOnceAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-4-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero4");
        var ledgerStart1 = new PostgresArcaBattleDeliveryLedger(connStr);
        var ledgerStart2 = new PostgresArcaBattleDeliveryLedger(connStr);

        Assert.That(
            await ledgerStart1.DeliverRewardTransactionAsync(
                key, battleId, "Hero4", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "Hero4", 300, ct)).ConfigureAwait(false),
            Is.True);

        var checks = await Task.WhenAll(ledgerStart1.ContainsKeyAsync(key), ledgerStart2.ContainsKeyAsync(key)).ConfigureAwait(false);
        var secondAttempt = await ledgerStart2.DeliverRewardTransactionAsync(
            key, battleId, "Hero4", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "Hero4", 300, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(checks, Is.All.True);
            Assert.That(secondAttempt, Is.False);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero4").ConfigureAwait(false), Is.EqualTo(300));
        });
    }

    /// <summary>5. Different upper/lower case of battle and character collide on the same normalized unique key.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DifferentCasingDeduplicatesToSingleRewardAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-5-{Guid.NewGuid():N}";
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);

        var lowerKey = $"arca-reward:{battleId.ToLowerInvariant()}:herofive";
        var upperKey = $"ARCA-REWARD:{battleId.ToUpperInvariant()}:HEROFIVE";

        var first = await ledger.DeliverRewardTransactionAsync(
            lowerKey, battleId, "HeroFive", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "HeroFive", 250, ct)).ConfigureAwait(false);
        var second = await ledger.DeliverRewardTransactionAsync(
            upperKey, battleId.ToUpperInvariant(), "HEROFIVE", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "HeroFive", 250, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(await ledger.ContainsKeyAsync(upperKey).ConfigureAwait(false), Is.True);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "HeroFive").ConfigureAwait(false), Is.EqualTo(250));
        });
    }

    /// <summary>6. Full bag: reward callback returns false -> entire transaction rolls back, later retry succeeds once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullBagSavesNothingAndLaterRetrySucceedsOnceAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-6-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero6");
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);

        var fullBag = await ledger.DeliverRewardTransactionAsync(
            key, battleId, "Hero6", 100, (_, _, _) => Task.FromResult(false)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(fullBag, Is.False);
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.False);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero6").ConfigureAwait(false), Is.Zero);
        });

        var retry = await ledger.DeliverRewardTransactionAsync(
            key, battleId, "Hero6", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "Hero6", 400, ct)).ConfigureAwait(false);
        Assert.Multiple(async () =>
        {
            Assert.That(retry, Is.True);
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.True);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero6").ConfigureAwait(false), Is.EqualTo(400));
        });
    }

    /// <summary>7. Player offline at end: nothing saved at battle end, committed once on next login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflinePlayerClaimsOnceOnNextLoginAsync()
    {
        var connStr = RequirePostgres();
        await EnsureTablesAsync(connStr).ConfigureAwait(false);
        var battleId = $"b94-7-{Guid.NewGuid():N}";
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:{battleId}:Hero7");
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);

        // At battle end: player offline, no delivery run yet.
        Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.False);

        // On next login: deliver once inside one transaction.
        var login1 = await ledger.DeliverRewardTransactionAsync(
            key, battleId, "Hero7", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "Hero7", 600, ct)).ConfigureAwait(false);
        var login2 = await ledger.DeliverRewardTransactionAsync(
            key, battleId, "Hero7", 100, (c, t, ct) => InsertTestRewardAsync(c, t, battleId, "Hero7", 600, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(login1, Is.True);
            Assert.That(login2, Is.False);
            Assert.That(await GetRewardTotalAsync(connStr, battleId, "Hero7").ConfigureAwait(false), Is.EqualTo(600));
        });
    }

    /// <summary>8. Save/DB not readable at start: ContainsKeyAsync returns null (never false/Pending).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableDatabaseReturnsNullNeverFalseAsync()
    {
        _ = RequirePostgres();
        var brokenLedger = new PostgresArcaBattleDeliveryLedger("Host=127.0.0.1;Port=1;Database=nope;Username=nope;Timeout=1");
        var result = await brokenLedger.ContainsKeyAsync("arca-reward:b94:hero8").ConfigureAwait(false);
        Assert.That(result, Is.Null);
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

    private static async Task EnsureTablesAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            PostgresArcaBattleDeliveryLedger.EnsureTableSql
            + """
              CREATE TABLE IF NOT EXISTS hnmo.arca_battle_test_reward (
                  id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                  battle_id text NOT NULL,
                  character_name text NOT NULL,
                  amount integer NOT NULL);
              """,
            conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<bool> InsertTestRewardAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string battleId, string charName, int amount, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO hnmo.arca_battle_test_reward (battle_id, character_name, amount) VALUES ($1, $2, $3)",
            conn,
            tx);
        cmd.Parameters.Add(new() { Value = battleId });
        cmd.Parameters.Add(new() { Value = charName });
        cmd.Parameters.Add(new() { Value = amount });
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    private static async Task<long> GetRewardTotalAsync(string connStr, string battleId, string charName)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT COALESCE(SUM(amount), 0)::bigint FROM hnmo.arca_battle_test_reward WHERE battle_id = $1 AND lower(character_name) = lower($2)",
            conn);
        cmd.Parameters.Add(new() { Value = battleId });
        cmd.Parameters.Add(new() { Value = charName });
        return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false) ?? 0L);
    }
}
