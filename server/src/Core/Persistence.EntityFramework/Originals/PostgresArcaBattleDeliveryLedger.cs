// <copyright file="PostgresArcaBattleDeliveryLedger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using Npgsql;

/// <summary>
/// PostgreSQL receipt store persisting unique delivery keys in <c>hnmo.arca_battle_receipt</c>
/// inside the same transaction as the player's item, Zen, or coin reward.
/// </summary>
public sealed class PostgresArcaBattleDeliveryLedger
{
    /// <summary>SQL creating the unique-key receipt table if it does not already exist.</summary>
    public const string EnsureTableSql =
        """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.arca_battle_receipt (
            delivery_key text PRIMARY KEY,
            battle_id text NOT NULL,
            character_name text NOT NULL,
            score integer NOT NULL DEFAULT 0,
            created_at_utc timestamptz NOT NULL);
        """;

    /// <summary>Maximum Zen or WCoinC balance enforced during transactional reward payout.</summary>
    public const int MaxCurrencyBalance = 2_000_000_000;

    /// <summary>Parameterized SQL crediting Zen to the character's inventory <c>ItemStorage</c> row without ever lowering an existing balance above the limit.</summary>
    public const string CreditZenSql =
        """
        UPDATE data."ItemStorage"
        SET "Money" = GREATEST("Money", LEAST(2000000000, ("Money"::bigint + $1))::integer)
        WHERE "Id" = (SELECT "InventoryId" FROM data."Character" WHERE lower("Name") = lower($2))
        """;

    /// <summary>Parameterized SQL crediting WCoinC to the account row without ever lowering an existing balance above the limit.</summary>
    public const string CreditCoinsSql =
        """
        UPDATE data."Account"
        SET "WCoinC" = GREATEST("WCoinC", LEAST(2000000000, ("WCoinC"::bigint + $1))::integer)
        WHERE lower("LoginName") = lower($2)
        """;

    private readonly string _connectionString;

    /// <summary>Initializes a new instance of the <see cref="PostgresArcaBattleDeliveryLedger"/> class.</summary>
    /// <param name="connectionString">PostgreSQL connection string for the realm database.</param>
    public PostgresArcaBattleDeliveryLedger(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        this._connectionString = connectionString;
    }

    /// <summary>Normalizes a delivery key consistently across reads and writes.</summary>
    /// <param name="deliveryKey">The raw key.</param>
    /// <returns>The trimmed lowercase key.</returns>
    public static string NormalizeKey(string deliveryKey) => (deliveryKey ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// Inserts a unique receipt row inside the caller's PostgreSQL transaction so the receipt and the
    /// player's item/Zen/coin reward commit or roll back atomically together.
    /// </summary>
    /// <param name="connection">Open PostgreSQL connection.</param>
    /// <param name="transaction">Active transaction containing the reward write.</param>
    /// <param name="deliveryKey">Fixed delivery key (<see cref="ArcaBattleSession.MakeDeliveryKey"/>).</param>
    /// <param name="battleId">Battle identifier.</param>
    /// <param name="characterName">Winning character name.</param>
    /// <param name="score">Winning score.</param>
    /// <param name="createdAtUtc">UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if newly inserted; <c>false</c> if the unique key already existed.</returns>
    public static async Task<bool> InsertReceiptAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string deliveryKey,
        string battleId,
        string characterName,
        int score,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        var normalized = NormalizeKey(deliveryKey);

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO hnmo.arca_battle_receipt (delivery_key, battle_id, character_name, score, created_at_utc)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (delivery_key) DO NOTHING
            """,
            connection,
            transaction);
        cmd.Parameters.Add(new() { Value = normalized });
        cmd.Parameters.Add(new() { Value = battleId ?? string.Empty });
        cmd.Parameters.Add(new() { Value = characterName ?? string.Empty });
        cmd.Parameters.Add(new() { Value = score });
        cmd.Parameters.Add(new() { Value = createdAtUtc.ToUniversalTime() });

        var rows = await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return rows == 1;
    }

    /// <summary>
    /// Writes a player's Zen (into <c>data."ItemStorage"."Money"</c> via <c>data."Character"."InventoryId"</c>)
    /// and WCoinC (into <c>data."Account"."WCoinC"</c>, clamped at <see cref="MaxCurrencyBalance"/>) on the SAME
    /// PostgreSQL connection and transaction as the receipt row.
    /// Returns <c>false</c> when <paramref name="hasBagRoom"/> is <c>false</c> OR when a required character/inventory/account
    /// row is missing (affected rows != 1), causing the caller to roll back both receipt and reward.
    /// </summary>
    /// <param name="connection">Open PostgreSQL connection.</param>
    /// <param name="transaction">Active transaction holding the receipt insert.</param>
    /// <param name="accountLogin">Account login name.</param>
    /// <param name="characterName">Winning character name.</param>
    /// <param name="zenDelta">Zen amount to add (&gt;= 0).</param>
    /// <param name="coinDelta">WCoinC amount to add (&gt;= 0).</param>
    /// <param name="hasBagRoom">Whether the player's bag has room for accompanying item rewards.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if all requested rewards updated exactly 1 row each; <c>false</c> to roll back.</returns>
    public static async Task<bool> WritePlayerRewardAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string accountLogin,
        string characterName,
        int zenDelta,
        int coinDelta,
        bool hasBagRoom,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (!hasBagRoom)
        {
            return false;
        }

        if (zenDelta > 0)
        {
            if (string.IsNullOrWhiteSpace(characterName))
            {
                return false;
            }

            await using var zenCmd = new NpgsqlCommand(CreditZenSql, connection, transaction);
            zenCmd.Parameters.Add(new() { Value = (long)zenDelta });
            zenCmd.Parameters.Add(new() { Value = characterName });
            var zenRows = await zenCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (zenRows != 1)
            {
                return false;
            }
        }

        if (coinDelta > 0)
        {
            if (string.IsNullOrWhiteSpace(accountLogin))
            {
                return false;
            }

            await using var coinCmd = new NpgsqlCommand(CreditCoinsSql, connection, transaction);
            coinCmd.Parameters.Add(new() { Value = (long)coinDelta });
            coinCmd.Parameters.Add(new() { Value = accountLogin });
            var coinRows = await coinCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (coinRows != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Executes the receipt insert and the player's reward write (items, Zen, or coins) inside ONE PostgreSQL transaction.
    /// Guarantees both-or-neither semantics: if the receipt already exists, returns <c>false</c> without running the reward;
    /// if <paramref name="writeRewardAsync"/> returns <c>false</c> (e.g. full bag) or throws, rolls back the entire transaction.
    /// </summary>
    /// <param name="deliveryKey">Fixed delivery key.</param>
    /// <param name="battleId">Battle identifier.</param>
    /// <param name="characterName">Winning character name.</param>
    /// <param name="score">Winning score.</param>
    /// <param name="writeRewardAsync">Reward write callback sharing the open connection and transaction; return <c>true</c> to commit or <c>false</c> to roll back.</param>
    /// <param name="createdAtUtc">UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if receipt and reward committed together; <c>false</c> if duplicate or refused (e.g. full bag).</returns>
    public async Task<bool> DeliverRewardTransactionAsync(
        string deliveryKey,
        string battleId,
        string characterName,
        int score,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task<bool>> writeRewardAsync,
        DateTimeOffset? createdAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deliveryKey);
        ArgumentNullException.ThrowIfNull(writeRewardAsync);

        var normalized = NormalizeKey(deliveryKey);
        await using var connection = new NpgsqlConnection(this._connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var inserted = await InsertReceiptAsync(
            connection,
            tx,
            normalized,
            battleId,
            characterName,
            score,
            createdAtUtc ?? DateTimeOffset.UtcNow,
            cancellationToken).ConfigureAwait(false);
        if (!inserted)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var written = await writeRewardAsync(connection, tx, cancellationToken).ConfigureAwait(false);
        if (!written)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Checks whether <paramref name="deliveryKey"/> exists in <c>hnmo.arca_battle_receipt</c>.</summary>
    /// <param name="deliveryKey">The fixed delivery key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if present, <c>false</c> if absent, or <c>null</c> if lookup failed.</returns>
    public async Task<bool?> ContainsKeyAsync(string deliveryKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deliveryKey))
        {
            return false;
        }

        var normalized = NormalizeKey(deliveryKey);
        try
        {
            await using var connection = new NpgsqlConnection(this._connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                "SELECT 1 FROM hnmo.arca_battle_receipt WHERE delivery_key = $1 LIMIT 1",
                connection);
            cmd.Parameters.Add(new() { Value = normalized });
            return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
        }
#pragma warning disable CA1031 // Lookup failure must return null so Unknown records stay Unknown.
        catch
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>Checks whether <paramref name="deliveryKey"/> exists in <c>hnmo.arca_battle_receipt</c>.</summary>
    /// <param name="deliveryKey">The fixed delivery key.</param>
    /// <returns><c>true</c> if present, <c>false</c> if absent, or <c>null</c> if lookup failed.</returns>
    public bool? ContainsKey(string deliveryKey)
#pragma warning disable VSTHRD002 // Synchronous lookup bridge for startup reconciliation.
        => this.ContainsKeyAsync(deliveryKey).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    /// <summary>Persists <paramref name="deliveryKey"/> inside a PostgreSQL transaction alongside <paramref name="saveReward"/>.</summary>
    /// <param name="deliveryKey">The fixed delivery key.</param>
    /// <param name="saveReward">Callback writing the reward; return <c>true</c> to commit or <c>false</c> to roll back.</param>
    /// <returns><c>true</c> if the receipt and reward committed together.</returns>
    public bool SaveRewardWithKey(string deliveryKey, Func<bool> saveReward)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deliveryKey);
        ArgumentNullException.ThrowIfNull(saveReward);

        var normalized = NormalizeKey(deliveryKey);
        using var connection = new NpgsqlConnection(this._connectionString);
        connection.Open();
        using var tx = connection.BeginTransaction();
#pragma warning disable VSTHRD002 // Sync interface wrapper around the transactional insert.
        var inserted = InsertReceiptAsync(connection, tx, normalized, string.Empty, string.Empty, 0, DateTimeOffset.UtcNow).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        if (!inserted)
        {
            tx.Rollback();
            return false;
        }

        if (!saveReward())
        {
            tx.Rollback();
            return false;
        }

        tx.Commit();
        return true;
    }
}
