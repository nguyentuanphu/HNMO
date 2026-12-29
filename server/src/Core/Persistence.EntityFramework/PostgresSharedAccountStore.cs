// <copyright file="PostgresSharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Npgsql;

/// <summary>PostgreSQL-backed <see cref="ISharedAccountStore"/> executing parameterized atomic queries against <c>data."Account"</c> and <c>data."CashShopCoinGrant"</c>.</summary>
public sealed class PostgresSharedAccountStore : ISharedAccountStore
{
    /// <summary>Parameterized SQL selecting a shared account row.</summary>
    internal const string FindAccountSql =
        """
        SELECT "LoginName", "PasswordHash", "SecurityCode", "EMail", "State", "LanguageIsoCode", "ChatBanUntil", "WCoinC", "WCoinP", "GoblinPoints"
        FROM data."Account"
        WHERE lower("LoginName") = lower(@login)
        LIMIT 1
        """;

    /// <summary>Parameterized SQL locking an account row for atomic balance/grant mutations.</summary>
    internal const string LockAccountForUpdateSql =
        """
        SELECT "Id", "WCoinC", "WCoinP", "GoblinPoints"
        FROM data."Account"
        WHERE lower("LoginName") = lower(@login)
        LIMIT 1
        FOR UPDATE
        """;

    /// <summary>Parameterized SQL updating the three coin balance columns on an account row.</summary>
    internal const string UpdateBalancesSql =
        """
        UPDATE data."Account"
        SET "WCoinC" = @wc, "WCoinP" = @wp, "GoblinPoints" = @gp
        WHERE "Id" = @id
        """;

    /// <summary>Parameterized SQL updating the state of an account row.</summary>
    internal const string UpdateAccountStateSql =
        """
        UPDATE data."Account"
        SET "State" = @state
        WHERE lower("LoginName") = lower(@login)
        """;

    /// <summary>Parameterized SQL locking pending coin grant rows for an account.</summary>
    internal const string SelectPendingGrantsSql =
        """
        SELECT "Id", "CoinType", "Amount", "Reference"
        FROM data."CashShopCoinGrant"
        WHERE "AccountId" = @accountId AND "AppliedAt" IS NULL
        ORDER BY "CreatedAt", "Id"
        FOR UPDATE
        """;

    /// <summary>Parameterized SQL marking a coin grant row as applied.</summary>
    internal const string MarkGrantAppliedSql =
        """
        UPDATE data."CashShopCoinGrant"
        SET "AppliedAt" = @appliedAt
        WHERE "Id" = @id
        """;

    /// <summary>Parameterized SQL inserting an idempotent daily grant row.</summary>
    internal const string InsertDailyGrantSql =
        """
        INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "AppliedAt", "CoinType", "CreatedAt", "GrantedBy", "Reason", "Reference")
        VALUES (@id, @accountId, @amount, NULL, @coinType, @createdAt, @grantedBy, @reason, @reference)
        ON CONFLICT ("Reference") DO NOTHING
        """;

    /// <summary>Parameterized SQL checking whether a grant reference has been applied.</summary>
    internal const string SelectGrantAppliedAtSql =
        """
        SELECT "AppliedAt"
        FROM data."CashShopCoinGrant"
        WHERE "Reference" = @reference
        LIMIT 1
        """;

    private readonly string _connectionString;

    /// <summary>Initializes a new instance of the <see cref="PostgresSharedAccountStore"/> class.</summary>
    /// <param name="connectionString">The PostgreSQL connection string for the shared account database.</param>
    public PostgresSharedAccountStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        this._connectionString = connectionString;
    }

    /// <inheritdoc />
    public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(FindAccountSql, connection);
        command.Parameters.AddWithValue("login", loginName.Trim());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new SharedAccount(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            (AccountState)reader.GetInt32(4),
            await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetDateTime(6),
            new CoinBalances(reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(9)));
    }

    /// <inheritdoc />
    public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        => (await this.AddCoinsAndReportAsync(loginName, change, cancellationToken).ConfigureAwait(false))?.After;

    /// <inheritdoc />
    public async ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var locked = await LockAccountAsync(connection, transaction, loginName.Trim(), cancellationToken).ConfigureAwait(false);
        if (locked is not var (accountId, before))
        {
            return null;
        }

        var after = SharedCoinBalanceMath.ApplyClamped(before, change);
        await UpdateBalancesAsync(connection, transaction, accountId, after, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (before, after);
    }

    /// <inheritdoc />
    public async ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var locked = await LockAccountAsync(connection, transaction, loginName.Trim(), cancellationToken).ConfigureAwait(false);
        if (locked is not var (accountId, before))
        {
            return null;
        }

        var (result, _) = await ApplyPendingGrantsInTransactionAsync(connection, transaction, accountId, before, nowUtc, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(UpdateAccountStateSql, connection);
        command.Parameters.AddWithValue("state", (int)state);
        command.Parameters.AddWithValue("login", loginName.Trim());
        var rows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return rows > 0;
    }

    /// <inheritdoc />
    public async ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
        string loginName,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string? realm = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(hostDay) || amount < 0)
        {
            return null;
        }

        var trimmedLogin = loginName.Trim();
        var reference = SharedCoinBalanceMath.BuildDailyGrantReference(realm, hostDay, trimmedLogin, coinType);

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var locked = await LockAccountAsync(connection, transaction, trimmedLogin, cancellationToken).ConfigureAwait(false);
        if (locked is not var (accountId, before))
        {
            return null;
        }

        bool wasInserted;
        await using (var insertCmd = new NpgsqlCommand(InsertDailyGrantSql, connection, transaction))
        {
            insertCmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
            insertCmd.Parameters.AddWithValue("accountId", accountId);
            insertCmd.Parameters.AddWithValue("amount", amount);
            insertCmd.Parameters.AddWithValue("coinType", (int)coinType);
            insertCmd.Parameters.AddWithValue("createdAt", nowUtc.ToUniversalTime());
            insertCmd.Parameters.AddWithValue("grantedBy", (object?)grantedBy ?? DBNull.Value);
            insertCmd.Parameters.AddWithValue("reason", (object?)reason ?? DBNull.Value);
            insertCmd.Parameters.AddWithValue("reference", reference);
            wasInserted = await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        }

        var (applied, fullRefs) = await ApplyPendingGrantsInTransactionAsync(connection, transaction, accountId, before, nowUtc, cancellationToken).ConfigureAwait(false);

        bool isReferenceApplied;
        await using (var checkCmd = new NpgsqlCommand(SelectGrantAppliedAtSql, connection, transaction))
        {
            checkCmd.Parameters.AddWithValue("reference", reference);
            var appliedAt = await checkCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            isReferenceApplied = appliedAt is not null and not DBNull;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SharedDailyOutboxResult(applied.Balances, applied.AppliedCount, wasInserted, isReferenceApplied, fullRefs.Contains(reference));
    }

    private static async Task<(Guid AccountId, CoinBalances Balances)?> LockAccountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string loginName,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(LockAccountForUpdateSql, connection, transaction);
        command.Parameters.AddWithValue("login", loginName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return (reader.GetGuid(0), new CoinBalances(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)));
    }

    private static async Task UpdateBalancesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        CoinBalances balances,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(UpdateBalancesSql, connection, transaction);
        command.Parameters.AddWithValue("wc", balances.WCoinC);
        command.Parameters.AddWithValue("wp", balances.WCoinP);
        command.Parameters.AddWithValue("gp", balances.GoblinPoints);
        command.Parameters.AddWithValue("id", accountId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(SharedCoinGrantApplyResult Result, HashSet<string> FullReferences)> ApplyPendingGrantsInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        CoinBalances before,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var pending = new List<(Guid Id, CashShopCoinType CoinType, int Amount, string Reference)>();
        await using (var selectCmd = new NpgsqlCommand(SelectPendingGrantsSql, connection, transaction))
        {
            selectCmd.Parameters.AddWithValue("accountId", accountId);
            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pending.Add((
                    reader.GetGuid(0),
                    (CashShopCoinType)reader.GetInt32(1),
                    reader.GetInt32(2),
                    await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? string.Empty : reader.GetString(3)));
            }
        }

        var current = before;
        var appliedDelta = default(CoinBalances);
        var appliedCount = 0;
        var fullRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var appliedAt = nowUtc.ToUniversalTime();

        foreach (var (id, coinType, amount, reference) in pending)
        {
            if (!SharedCoinBalanceMath.TryApplyGrant(current, coinType, amount, out var next, out var delta))
            {
                if (reference.Length > 0)
                {
                    fullRefs.Add(reference);
                }

                continue;
            }

            current = next;
            appliedDelta = new CoinBalances(
                appliedDelta.WCoinC + delta.WCoinC,
                appliedDelta.WCoinP + delta.WCoinP,
                appliedDelta.GoblinPoints + delta.GoblinPoints);
            appliedCount++;

            await using var markCmd = new NpgsqlCommand(MarkGrantAppliedSql, connection, transaction);
            markCmd.Parameters.AddWithValue("appliedAt", appliedAt);
            markCmd.Parameters.AddWithValue("id", id);
            await markCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (appliedCount > 0)
        {
            await UpdateBalancesAsync(connection, transaction, accountId, current, cancellationToken).ConfigureAwait(false);
        }

        return (new SharedCoinGrantApplyResult(current, appliedDelta, appliedCount), fullRefs);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(this._connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
