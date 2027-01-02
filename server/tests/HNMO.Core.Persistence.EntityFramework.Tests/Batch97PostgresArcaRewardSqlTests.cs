// <copyright file="Batch97PostgresArcaRewardSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Threading;
using Npgsql;

/// <summary>
/// Tests Batch #97: real-schema Zen (<c>ItemStorage.Money</c> via <c>Character.InventoryId</c>),
/// WCoinC upper-limit clamp, and missing-row rollback in <see cref="PostgresArcaBattleDeliveryLedger.WritePlayerRewardAsync"/>.
/// </summary>
[TestFixture]
internal sealed class Batch97PostgresArcaRewardSqlTests
{
    /// <summary>SQL contract targets ItemStorage via InventoryId and clamps both Zen and WCoinC at 2,000,000,000.</summary>
    [Test]
    public void SqlTargetsItemStorageAndClampsBothCurrencies()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditZenSql, Does.Contain("data.\"ItemStorage\""));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditZenSql, Does.Contain("InventoryId"));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditZenSql, Does.Contain("GREATEST(\"Money\""));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditZenSql, Does.Contain("LEAST(2000000000"));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditCoinsSql, Does.Contain("data.\"Account\""));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditCoinsSql, Does.Contain("GREATEST(\"WCoinC\""));
            Assert.That(PostgresArcaBattleDeliveryLedger.CreditCoinsSql, Does.Contain("LEAST(2000000000"));
        });
    }

    /// <summary>Real PG: pays Zen into ItemStorage.Money and WCoinC into Account.WCoinC in one transaction, clamped at 2,000,000,000.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PaysZenAndCoinsWithClampOnRealSchemaAsync()
    {
        var connStr = RequirePostgres();
        await EnsureSchemaAsync(connStr).ConfigureAwait(false);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var login = $"b97_acc_{suffix}";
        var charName = $"b97_chr_{suffix}";
        var storageId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var charId = Guid.NewGuid();

        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using (var accCmd = new NpgsqlCommand(
                "INSERT INTO data.\"Account\" (\"Id\", \"LoginName\", \"WCoinC\") VALUES ($1, $2, 1999999900)",
                conn))
            {
                accCmd.Parameters.Add(new() { Value = accountId });
                accCmd.Parameters.Add(new() { Value = login });
                await accCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await using (var storageCmd = new NpgsqlCommand(
                "INSERT INTO data.\"ItemStorage\" (\"Id\", \"Money\") VALUES ($1, 1999999500)",
                conn))
            {
                storageCmd.Parameters.Add(new() { Value = storageId });
                await storageCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            await using (var charCmd = new NpgsqlCommand(
                "INSERT INTO data.\"Character\" (\"Id\", \"Name\", \"InventoryId\") VALUES ($1, $2, $3)",
                conn))
            {
                charCmd.Parameters.Add(new() { Value = charId });
                charCmd.Parameters.Add(new() { Value = charName });
                charCmd.Parameters.Add(new() { Value = storageId });
                await charCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }

        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        var key = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:b97-{suffix}:{charName}");
        var committed = await ledger.DeliverRewardTransactionAsync(
            key,
            $"b97-{suffix}",
            charName,
            100,
            (c, tx, ct) => PostgresArcaBattleDeliveryLedger.WritePlayerRewardAsync(c, tx, login, charName, 1_000, 500, true, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(committed, Is.True);
            Assert.That(await ledger.ContainsKeyAsync(key).ConfigureAwait(false), Is.True);
            Assert.That(await ScalarIntAsync(connStr, "SELECT \"Money\" FROM data.\"ItemStorage\" WHERE \"Id\" = $1", storageId).ConfigureAwait(false), Is.EqualTo(2_000_000_000));
            Assert.That(await ScalarIntAsync(connStr, "SELECT \"WCoinC\" FROM data.\"Account\" WHERE \"Id\" = $1", accountId).ConfigureAwait(false), Is.EqualTo(2_000_000_000));
        });
    }

    /// <summary>Real PG: missing character or account row rolls back the entire transaction so no receipt is stored.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingCharacterOrAccountRollsBackReceiptAsync()
    {
        var connStr = RequirePostgres();
        await EnsureSchemaAsync(connStr).ConfigureAwait(false);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var ledger = new PostgresArcaBattleDeliveryLedger(connStr);
        var missingKey = PostgresArcaBattleDeliveryLedger.NormalizeKey($"arca-reward:b97-miss-{suffix}:nobody");

        var committed = await ledger.DeliverRewardTransactionAsync(
            missingKey,
            $"b97-miss-{suffix}",
            "nobody",
            100,
            (c, tx, ct) => PostgresArcaBattleDeliveryLedger.WritePlayerRewardAsync(c, tx, "no_such_account", "nobody", 500, 100, true, ct)).ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(committed, Is.False);
            Assert.That(await ledger.ContainsKeyAsync(missingKey).ConfigureAwait(false), Is.False);
        });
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

    private static async Task EnsureSchemaAsync(string connStr)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            PostgresArcaBattleDeliveryLedger.EnsureTableSql
            + """
              CREATE SCHEMA IF NOT EXISTS data;
              CREATE TABLE IF NOT EXISTS data."Account" ("Id" uuid PRIMARY KEY, "LoginName" text NOT NULL, "WCoinC" integer NOT NULL DEFAULT 0);
              CREATE TABLE IF NOT EXISTS data."ItemStorage" ("Id" uuid PRIMARY KEY, "Money" integer NOT NULL DEFAULT 0);
              CREATE TABLE IF NOT EXISTS data."Character" ("Id" uuid PRIMARY KEY, "Name" text NOT NULL, "InventoryId" uuid NULL);
              """,
            conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<int> ScalarIntAsync(string connStr, string sql, Guid id)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.Add(new() { Value = id });
        return (int)(await cmd.ExecuteScalarAsync().ConfigureAwait(false) ?? 0);
    }
}
