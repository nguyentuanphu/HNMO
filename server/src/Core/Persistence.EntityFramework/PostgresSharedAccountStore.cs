// <copyright file="PostgresSharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>PostgreSQL-backed <see cref="ICoordinatedSharedCoinStore"/> executing parameterized atomic and two-phase queries against <c>data."Account"</c> and <c>data."CashShopCoinGrant"</c>.</summary>
/// <remarks>Two-phase commit operations (<see cref="BeginPreparedCoinChangeAsync"/>, <see cref="CommitPreparedAsync"/>, <see cref="RollbackPreparedAsync"/>) require PostgreSQL <c>max_prepared_transactions &gt; 0</c>.</remarks>
public sealed class PostgresSharedAccountStore : ICoordinatedSharedCoinStore
{
    /// <summary>SQL querying the PostgreSQL <c>max_prepared_transactions</c> setting.</summary>
    internal const string ShowMaxPreparedTransactionsSql = "SHOW max_prepared_transactions";

    /// <summary>SQL setting the per-transaction lock timeout before preparing a coin change.</summary>
    internal const string SetLockTimeoutSql = "SET LOCAL lock_timeout = '5000ms'";

    /// <summary>Parameterized SQL listing prepared transactions belonging to a realm.</summary>
    internal const string ListPreparedTransactionsSql =
        """
        SELECT gid
        FROM pg_prepared_xacts
        WHERE database = current_database() AND gid LIKE @pattern ESCAPE '!'
        ORDER BY gid
        """;

    /// <summary>Parameterized SQL listing HNMO prepared transactions belonging to other realms.</summary>
    internal const string ListOtherRealmPreparedTransactionsSql =
        """
        SELECT gid
        FROM pg_prepared_xacts
        WHERE database = current_database() AND gid LIKE 'hnmo:%' AND gid NOT LIKE @pattern ESCAPE '!'
        ORDER BY gid
        """;

    /// <summary>Parameterized SQL creating the durable cross-season pending prepared-transaction marker table.</summary>
    internal const string EnsurePendingCoinTxTableSql =
        """
        CREATE SCHEMA IF NOT EXISTS data;
        CREATE TABLE IF NOT EXISTS data."HnmoPendingCoinTx" (
            "Gid" text NOT NULL,
            "Login" text NOT NULL,
            "Realm" text NOT NULL,
            "CreatedUtc" timestamp with time zone NOT NULL,
            PRIMARY KEY ("Gid")
        );
        CREATE INDEX IF NOT EXISTS "IX_HnmoPendingCoinTx_LoginLower" ON data."HnmoPendingCoinTx" (lower("Login"));
        """;

    /// <summary>Parameterized SQL recording a pending prepared transaction marker for an account.</summary>
    internal const string InsertPendingCoinTxSql =
        """
        INSERT INTO data."HnmoPendingCoinTx" ("Gid", "Login", "Realm", "CreatedUtc")
        VALUES (@gid, @login, @realm, @createdUtc)
        ON CONFLICT ("Gid") DO NOTHING
        """;

    /// <summary>Parameterized SQL deleting a pending prepared transaction marker.</summary>
    internal const string DeletePendingCoinTxSql =
        """
        DELETE FROM data."HnmoPendingCoinTx"
        WHERE "Gid" = @gid
        """;

    /// <summary>Parameterized SQL selecting pending prepared transaction GIDs and creation timestamps for an account (case-insensitive).</summary>
    internal const string SelectPendingCoinTxByLoginSql =
        """
        SELECT "Gid", "CreatedUtc"
        FROM data."HnmoPendingCoinTx"
        WHERE lower("Login") = lower(@login)
        """;

    /// <summary>Parameterized SQL acquiring a transaction-scoped advisory lock keyed by lowercase login name.</summary>
    internal const string AcquireCrossSeasonLoginLockSql = "SELECT pg_advisory_xact_lock(hashtext(lower(@login)))";

    /// <summary>Parameterized SQL checking which of the candidate GIDs remain open in <c>pg_prepared_xacts</c>.</summary>
    internal const string SelectOpenPreparedGidsSql =
        """
        SELECT gid
        FROM pg_prepared_xacts
        WHERE database = current_database() AND gid = ANY(@gids)
        """;

    /// <summary>Parameterized SQL acquiring or refreshing an exclusive cross-season session row in <c>data."HnmoOnlinePlayer"</c> with lease expiry and case-insensitive matching.</summary>
    internal const string UpsertCrossSeasonSessionSql =
        """
        INSERT INTO data."HnmoOnlinePlayer" ("Login", "Character", "Season", "ServerId", "UpdatedUtc")
        VALUES (@login, '', @season, @serverId, @updatedUtc)
        ON CONFLICT ("Login") DO UPDATE
        SET "Season" = EXCLUDED."Season", "ServerId" = EXCLUDED."ServerId", "UpdatedUtc" = EXCLUDED."UpdatedUtc"
        WHERE (lower(data."HnmoOnlinePlayer"."Season") = lower(EXCLUDED."Season") AND data."HnmoOnlinePlayer"."ServerId" = EXCLUDED."ServerId")
           OR data."HnmoOnlinePlayer"."UpdatedUtc" <= @staleBeforeUtc
        """;

    /// <summary>Parameterized SQL selecting an active cross-season session row from <c>data."HnmoOnlinePlayer"</c>.</summary>
    internal const string SelectCrossSeasonSessionSql =
        """
        SELECT "Login", "Season", "ServerId", "UpdatedUtc"
        FROM data."HnmoOnlinePlayer"
        WHERE lower("Login") = lower(@login)
        LIMIT 1
        """;

    /// <summary>Parameterized SQL renewing an active cross-season session heartbeat timestamp.</summary>
    internal const string RenewCrossSeasonSessionSql =
        """
        UPDATE data."HnmoOnlinePlayer"
        SET "UpdatedUtc" = @updatedUtc
        WHERE lower("Login") = lower(@login) AND lower("Season") = lower(@season) AND "ServerId" = @serverId
        """;

    /// <summary>Parameterized SQL deleting an expired cross-season session row for a login.</summary>
    internal const string DeleteExpiredCrossSeasonSessionForLoginSql =
        """
        DELETE FROM data."HnmoOnlinePlayer"
        WHERE lower("Login") = lower(@login) AND "UpdatedUtc" <= @staleBeforeUtc
        """;

    /// <summary>Parameterized SQL cleaning up all expired cross-season session rows left by stopped servers.</summary>
    internal const string CleanupExpiredCrossSeasonSessionsSql =
        """
        DELETE FROM data."HnmoOnlinePlayer"
        WHERE "UpdatedUtc" <= @staleBeforeUtc
        """;

    /// <summary>Parameterized SQL releasing an exclusive cross-season session row owned by the specified season and server (case-insensitive).</summary>
    internal const string DeleteCrossSeasonSessionSql =
        """
        DELETE FROM data."HnmoOnlinePlayer"
        WHERE lower("Login") = lower(@login) AND lower("Season") = lower(@season) AND "ServerId" = @serverId
        """;

    /// <summary>Parameterized SQL attempting a non-blocking session advisory lock.</summary>
    internal const string TryAdvisoryLockSql = "SELECT pg_try_advisory_lock(@key)";

    /// <summary>Parameterized SQL releasing a session advisory lock.</summary>
    internal const string AdvisoryUnlockSql = "SELECT pg_advisory_unlock(@key)";

    /// <summary>Parameterized SQL mirroring a local account row when absent.</summary>
    internal const string InsertAccountIfAbsentSql =
        """
        INSERT INTO data."Account" (
            "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail",
            "LanguageIsoCode", "ChatBanUntil", "RegistrationDate", "State",
            "TimeZone", "VaultPassword", "IsVaultExtended",
            "WCoinC", "WCoinP", "GoblinPoints",
            "IsTemplate", "IsBot", "IsNetworkObservationActive")
        VALUES (
            @id, @login, @passwordHash, @securityCode, @email,
            @language, @chatBanUntil, @registrationDate, @state,
            0, '', FALSE,
            @wc, @wp, @gp,
            FALSE, FALSE, FALSE)
        ON CONFLICT DO NOTHING
        """;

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

    /// <summary>Parameterized SQL conditionally marking a pending coin grant row as applied.</summary>
    internal const string MarkGrantAppliedSql =
        """
        UPDATE data."CashShopCoinGrant"
        SET "AppliedAt" = @appliedAt
        WHERE "Id" = @id AND "AppliedAt" IS NULL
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
    private readonly SemaphoreSlim _pendingCoinTxTableGate = new(1, 1);
    private volatile bool _pendingCoinTxTableEnsured;

    /// <summary>Initializes a new instance of the <see cref="PostgresSharedAccountStore"/> class.</summary>
    /// <param name="connectionString">The PostgreSQL connection string for the shared account database.</param>
    public PostgresSharedAccountStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        this._connectionString = connectionString;
    }

    /// <summary>Gets the configured PostgreSQL connection string.</summary>
    public string ConnectionString => this._connectionString;

    /// <summary>Determines whether two PostgreSQL connection strings target the same host, port, and database (ignoring casing, options, credentials, and default port 5432).</summary>
    /// <param name="firstConnectionString">The first connection string.</param>
    /// <param name="secondConnectionString">The second connection string.</param>
    /// <returns><c>true</c> if both parse cleanly and target the same database; otherwise <c>false</c>.</returns>
    public static bool TargetsSameDatabase(string? firstConnectionString, string? secondConnectionString)
    {
        if (!TryNormalizeTarget(firstConnectionString, out var first)
            || !TryNormalizeTarget(secondConnectionString, out var second))
        {
            return false;
        }

        return string.Equals(first.Host, second.Host, StringComparison.OrdinalIgnoreCase)
            && first.Port == second.Port
            && string.Equals(first.Database, second.Database, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Parses the value returned by <c>SHOW max_prepared_transactions</c>.</summary>
    /// <param name="rawValue">The raw server setting value.</param>
    /// <returns>The non-negative integer value, or <c>null</c> when unparseable or negative.</returns>
    public static int? ParseMaxPreparedTransactions(string? rawValue)
        => int.TryParse(rawValue?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : null;

    /// <summary>Builds the startup warning message when <c>max_prepared_transactions</c> is disabled (<c>0</c>).</summary>
    /// <param name="maxPreparedTransactions">The parsed <c>max_prepared_transactions</c> value.</param>
    /// <returns>An actionable English warning message when <paramref name="maxPreparedTransactions"/> is <c>0</c>; otherwise <c>null</c>.</returns>
    public static string? BuildMaxPreparedTransactionsWarning(int? maxPreparedTransactions)
        => maxPreparedTransactions == 0
            ? "PostgreSQL max_prepared_transactions is 0; two-phase shared-coin commits will fail. Set 'max_prepared_transactions = 64' in postgresql.conf and restart PostgreSQL."
            : null;

    /// <summary>Builds the Vietnamese startup warning message when <c>max_prepared_transactions</c> is disabled (<c>0</c>).</summary>
    /// <param name="maxPreparedTransactions">The parsed <c>max_prepared_transactions</c> value.</param>
    /// <returns>An actionable Vietnamese warning message when <paramref name="maxPreparedTransactions"/> is <c>0</c>; otherwise <c>null</c>.</returns>
    public static string? BuildMaxPreparedTransactionsWarningVi(int? maxPreparedTransactions)
        => maxPreparedTransactions == 0
            ? "PostgreSQL max_prepared_transactions đang bằng 0; lưu xu dùng chung hai pha sẽ thất bại. Hãy đặt 'max_prepared_transactions = 64' trong postgresql.conf và khởi động lại PostgreSQL."
            : null;

    /// <summary>Builds the combined English and Vietnamese startup warning message when <c>max_prepared_transactions</c> is disabled (<c>0</c>).</summary>
    /// <param name="maxPreparedTransactions">The parsed <c>max_prepared_transactions</c> value.</param>
    /// <returns>A bilingual English and Vietnamese warning when <paramref name="maxPreparedTransactions"/> is <c>0</c>; otherwise <c>null</c>.</returns>
    public static string? BuildMaxPreparedTransactionsWarningBilingual(int? maxPreparedTransactions)
        => BuildMaxPreparedTransactionsWarning(maxPreparedTransactions) is { } en
            && BuildMaxPreparedTransactionsWarningVi(maxPreparedTransactions) is { } vi
            ? $"{en}{Environment.NewLine}{vi}"
            : null;

    /// <summary>Checks <c>SHOW max_prepared_transactions</c> and logs an actionable English and Vietnamese error if it is <c>0</c>.</summary>
    /// <param name="logger">The logger receiving any warning or error.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The parsed setting value, or <c>null</c> if unavailable or unparseable.</returns>
    public async ValueTask<int?> CheckPreparedTransactionsAsync(ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logger);
        try
        {
            await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(ShowMaxPreparedTransactionsSql, connection);
            var raw = (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))?.ToString();
            var parsed = ParseMaxPreparedTransactions(raw);
            if (BuildMaxPreparedTransactionsWarningBilingual(parsed) is { } warning)
            {
                logger.LogError("{Warning}", warning);
            }

            return parsed;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Startup diagnostic check must not crash the host when the database is unreachable.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Could not verify PostgreSQL max_prepared_transactions on the shared account database.");
            return null;
        }
    }

    /// <inheritdoc />
    public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        var trimmed = loginName.Trim();
        return await ExecuteIdempotentWithRetryAsync(
            async ct =>
            {
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(FindAccountSql, connection);
                command.Parameters.AddWithValue("login", trimmed);
                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                return (SharedAccount?)new SharedAccount(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    (AccountState)reader.GetInt32(4),
                    await reader.IsDBNullAsync(5, ct).ConfigureAwait(false) ? null : reader.GetString(5),
                    await reader.IsDBNullAsync(6, ct).ConfigureAwait(false) ? null : reader.GetDateTime(6),
                    new CoinBalances(reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(9)));
            },
            cancellationToken).ConfigureAwait(false);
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
    public async ValueTask<bool> EnsureAccountAsync(SharedAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (string.IsNullOrWhiteSpace(account.LoginName))
        {
            return false;
        }

        return await ExecuteIdempotentWithRetryAsync(
            async ct =>
            {
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(InsertAccountIfAbsentSql, connection);
                command.Parameters.AddWithValue("id", GuidV7.NewGuid());
                command.Parameters.AddWithValue("login", account.LoginName.Trim());
                command.Parameters.AddWithValue("passwordHash", account.PasswordHash ?? string.Empty);
                command.Parameters.AddWithValue("securityCode", account.SecurityCode ?? string.Empty);
                command.Parameters.AddWithValue("email", account.EMail ?? string.Empty);
                command.Parameters.AddWithValue("language", string.IsNullOrWhiteSpace(account.LanguageIsoCode) ? "en" : account.LanguageIsoCode.Trim());
                command.Parameters.AddWithValue("chatBanUntil", account.ChatBanUntil.HasValue ? account.ChatBanUntil.Value.ToUniversalTime() : DBNull.Value);
                command.Parameters.AddWithValue("registrationDate", DateTime.UtcNow);
                command.Parameters.AddWithValue("state", (int)account.State);
                command.Parameters.AddWithValue("wc", account.Coins.WCoinC);
                command.Parameters.AddWithValue("wp", account.Coins.WCoinP);
                command.Parameters.AddWithValue("gp", account.Coins.GoblinPoints);
                await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(
        string loginName,
        CoinBalances change,
        string gid,
        long operationLockKey,
        CancellationToken cancellationToken = default)
    {
        ValidateGid(gid);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        var opLock = await this.TryLockOperationAsync(operationLockKey, cancellationToken).ConfigureAwait(false);
        if (opLock is null)
        {
            return null;
        }

        try
        {
            await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var beginCmd = new NpgsqlCommand($"BEGIN; {SetLockTimeoutSql}", connection))
            {
                await beginCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            (Guid AccountId, CoinBalances Balances)? locked;
            await using (var lockCmd = new NpgsqlCommand(LockAccountForUpdateSql, connection))
            {
                lockCmd.Parameters.AddWithValue("login", loginName.Trim());
                await using var reader = await lockCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                locked = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? (reader.GetGuid(0), new CoinBalances(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)))
                    : null;
            }

            if (locked is not var (accountId, before))
            {
                await TryRollbackOpenTransactionAsync(connection).ConfigureAwait(false);
                await opLock.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            var wc = (long)before.WCoinC + change.WCoinC;
            var wp = (long)before.WCoinP + change.WCoinP;
            var gp = (long)before.GoblinPoints + change.GoblinPoints;
            if (wc is < 0 or > int.MaxValue || wp is < 0 or > int.MaxValue || gp is < 0 or > int.MaxValue)
            {
                await TryRollbackOpenTransactionAsync(connection).ConfigureAwait(false);
                await opLock.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            var after = new CoinBalances((int)wc, (int)wp, (int)gp);
            await using (var updateCmd = new NpgsqlCommand(UpdateBalancesSql, connection))
            {
                updateCmd.Parameters.AddWithValue("wc", after.WCoinC);
                updateCmd.Parameters.AddWithValue("wp", after.WCoinP);
                updateCmd.Parameters.AddWithValue("gp", after.GoblinPoints);
                updateCmd.Parameters.AddWithValue("id", accountId);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var markerRealm = SharedCoinGid.TryParse(gid, out var parsedRealm, out _) ? parsedRealm : string.Empty;
            var markerRecorded = false;
            try
            {
                await this.RecordPendingMarkerAsync(gid, loginName.Trim().ToLowerInvariant(), markerRealm, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
                markerRecorded = true;
                await using var prepareCmd = new NpgsqlCommand(BuildPrepareTransactionSql(gid), connection);
                await prepareCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (markerRecorded)
                {
                    await this.TryDeletePendingMarkerAsync(gid).ConfigureAwait(false);
                }

                throw;
            }

            return new PreparedCoinTransaction(gid, before, after, opLock);
        }
        catch
        {
            await opLock.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        var sql = BuildCommitPreparedSql(gid);
        _ = await ExecuteIdempotentWithRetryAsync(
            async ct =>
            {
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(sql, connection);
                try
                {
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (PostgresException ex) when (string.Equals(ex.SqlState, "42704", StringComparison.Ordinal))
                {
                    // Already committed.
                }

                return true;
            },
            cancellationToken).ConfigureAwait(false);
        await this.TryDeletePendingMarkerAsync(gid).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        var sql = BuildRollbackPreparedSql(gid);
        _ = await ExecuteIdempotentWithRetryAsync(
            async ct =>
            {
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(sql, connection);
                try
                {
                    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (PostgresException ex) when (string.Equals(ex.SqlState, "42704", StringComparison.Ordinal))
                {
                    // Already rolled back.
                }

                return true;
            },
            cancellationToken).ConfigureAwait(false);
        await this.TryDeletePendingMarkerAsync(gid).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
    {
        var pattern = SharedCoinGid.LikePatternForRealm(realmId);
        return await ExecuteIdempotentWithRetryAsync<IReadOnlyList<string>>(
            async ct =>
            {
                var results = new List<string>();
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(ListPreparedTransactionsSql, connection);
                command.Parameters.AddWithValue("pattern", pattern);
                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    results.Add(reader.GetString(0));
                }

                return results;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> ListOtherRealmPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
    {
        var pattern = SharedCoinGid.LikePatternForRealm(realmId);
        return await ExecuteIdempotentWithRetryAsync<IReadOnlyList<string>>(
            async ct =>
            {
                var results = new List<string>();
                await using var connection = await this.OpenAsync(ct).ConfigureAwait(false);
                await using var command = new NpgsqlCommand(ListOtherRealmPreparedTransactionsSql, connection);
                command.Parameters.AddWithValue("pattern", pattern);
                await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    results.Add(reader.GetString(0));
                }

                return results;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
        => this.TryAcquireAdvisoryLockAsync(SharedCoinGid.RecoveryLockKey(realmId), cancellationToken);

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
        => this.TryAcquireAdvisoryLockAsync(operationLockKey, cancellationToken);

    /// <inheritdoc />
    public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
        string loginName,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string? realm = null,
        CancellationToken cancellationToken = default)
        => this.EnqueueAndApplyByReferenceAsync(
            loginName,
            hostDay,
            login => SharedCoinBalanceMath.BuildDailyGrantReference(realm, hostDay, login, coinType),
            coinType,
            amount,
            nowUtc,
            grantedBy,
            reason,
            cancellationToken);

    /// <inheritdoc />
    public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyAccountGrantAsync(
        string loginName,
        string hostKey,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        CancellationToken cancellationToken = default)
        => this.EnqueueAndApplyByReferenceAsync(
            loginName,
            hostKey,
            login => SharedCoinBalanceMath.BuildAccountGrantReference(hostKey, login, coinType),
            coinType,
            amount,
            nowUtc,
            grantedBy,
            reason,
            cancellationToken);

    /// <inheritdoc />
    public async ValueTask<CrossSeasonSessionResult> TryAcquireCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return new CrossSeasonSessionResult(false, null);
        }

        var normalizedLogin = loginName.Trim().ToLowerInvariant();
        var trimmedSeason = season.Trim();
        var utcNow = nowUtc.ToUniversalTime();
        var staleBefore = utcNow - ActiveCrossSeasonSession.DefaultLeaseDuration;

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Serialize concurrent lease attempts across casing variants of the same login within this transaction.
        await using (var lockCmd = new NpgsqlCommand(AcquireCrossSeasonLoginLockSql, connection, transaction))
        {
            lockCmd.Parameters.AddWithValue("login", normalizedLogin);
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Clean any expired mark for this login (including legacy mixed-case rows).
        await using (var cleanCmd = new NpgsqlCommand(DeleteExpiredCrossSeasonSessionForLoginSql, connection, transaction))
        {
            cleanCmd.Parameters.AddWithValue("login", normalizedLogin);
            cleanCmd.Parameters.AddWithValue("staleBeforeUtc", staleBefore);
            await cleanCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Check/refresh an existing case-insensitive active row before inserting.
        ActiveCrossSeasonSession? existing = null;
        await using (var checkCmd = new NpgsqlCommand(SelectCrossSeasonSessionSql, connection, transaction))
        {
            checkCmd.Parameters.AddWithValue("login", normalizedLogin);
            await using var checkReader = await checkCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await checkReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existing = new ActiveCrossSeasonSession(
                    checkReader.GetString(0),
                    checkReader.GetString(1),
                    checkReader.GetInt32(2),
                    checkReader.GetDateTime(3));
            }
        }

        if (existing is not null)
        {
            if (string.Equals(existing.Season, trimmedSeason, StringComparison.OrdinalIgnoreCase)
                && existing.ServerId == serverId)
            {
                await using var renewCmd = new NpgsqlCommand(RenewCrossSeasonSessionSql, connection, transaction);
                renewCmd.Parameters.AddWithValue("login", normalizedLogin);
                renewCmd.Parameters.AddWithValue("season", trimmedSeason);
                renewCmd.Parameters.AddWithValue("serverId", serverId);
                renewCmd.Parameters.AddWithValue("updatedUtc", utcNow);
                await renewCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new CrossSeasonSessionResult(true, null);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new CrossSeasonSessionResult(false, existing);
        }

        await using (var upsertCmd = new NpgsqlCommand(UpsertCrossSeasonSessionSql, connection, transaction))
        {
            upsertCmd.Parameters.AddWithValue("login", normalizedLogin);
            upsertCmd.Parameters.AddWithValue("season", trimmedSeason);
            upsertCmd.Parameters.AddWithValue("serverId", serverId);
            upsertCmd.Parameters.AddWithValue("updatedUtc", utcNow);
            upsertCmd.Parameters.AddWithValue("staleBeforeUtc", staleBefore);
            if (await upsertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new CrossSeasonSessionResult(true, null);
            }
        }

        ActiveCrossSeasonSession? blocking = null;
        await using (var selectCmd = new NpgsqlCommand(SelectCrossSeasonSessionSql, connection, transaction))
        {
            selectCmd.Parameters.AddWithValue("login", normalizedLogin);
            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                blocking = new ActiveCrossSeasonSession(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetDateTime(3));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new CrossSeasonSessionResult(false, blocking);
    }

    /// <inheritdoc />
    public async ValueTask RenewCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return;
        }

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(RenewCrossSeasonSessionSql, connection);
        cmd.Parameters.AddWithValue("login", loginName.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("season", season.Trim());
        cmd.Parameters.AddWithValue("serverId", serverId);
        cmd.Parameters.AddWithValue("updatedUtc", nowUtc.ToUniversalTime());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<int> CleanupExpiredCrossSeasonSessionsAsync(DateTime staleBeforeUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(CleanupExpiredCrossSeasonSessionsSql, connection);
        cmd.Parameters.AddWithValue("staleBeforeUtc", staleBeforeUtc.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> HasPendingPreparedTransactionAsync(string loginName, CancellationToken cancellationToken = default)
        => (await this.GetOldestPendingPreparedTransactionUtcAsync(loginName, cancellationToken).ConfigureAwait(false)).HasValue;

    /// <inheritdoc />
    public async ValueTask<DateTime?> GetOldestPendingPreparedTransactionUtcAsync(string loginName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return null;
        }

        var normalizedLogin = loginName.Trim().ToLowerInvariant();
        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<(string Gid, DateTime CreatedUtc)>();
        try
        {
            await using var selectCmd = new NpgsqlCommand(SelectPendingCoinTxByLoginSql, connection);
            selectCmd.Parameters.AddWithValue("login", normalizedLogin);
            await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                candidates.Add((reader.GetString(0), reader.GetDateTime(1).ToUniversalTime()));
            }
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
        {
            return null;
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var openGids = new HashSet<string>(StringComparer.Ordinal);
        await using (var openCmd = new NpgsqlCommand(SelectOpenPreparedGidsSql, connection))
        {
            openCmd.Parameters.AddWithValue("gids", candidates.Select(c => c.Gid).ToArray());
            await using var reader = await openCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                openGids.Add(reader.GetString(0));
            }
        }

        DateTime? oldest = null;
        foreach (var (gid, createdUtc) in candidates)
        {
            if (!openGids.Contains(gid))
            {
                await this.TryDeletePendingMarkerAsync(gid).ConfigureAwait(false);
            }
            else if (oldest is null || createdUtc < oldest.Value)
            {
                oldest = createdUtc;
            }
        }

        return oldest;
    }

    /// <inheritdoc />
    public async ValueTask ReleaseCrossSeasonSessionAsync(
        string loginName,
        string season,
        int serverId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(season))
        {
            return;
        }

        var normalizedLogin = loginName.Trim().ToLowerInvariant();
        var trimmedSeason = season.Trim();

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var deleteCmd = new NpgsqlCommand(DeleteCrossSeasonSessionSql, connection);
        deleteCmd.Parameters.AddWithValue("login", normalizedLogin);
        deleteCmd.Parameters.AddWithValue("season", trimmedSeason);
        deleteCmd.Parameters.AddWithValue("serverId", serverId);
        await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Determines whether an exception represents a transient PostgreSQL connection or serialization fault safe to retry for idempotent operations.</summary>
    /// <param name="exception">The exception to classify.</param>
    /// <returns><c>true</c> if the fault is transient; otherwise <c>false</c>.</returns>
    internal static bool IsTransientPostgresError(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException or ObjectDisposedException or ArgumentException)
            {
                return false;
            }

            if (current is PostgresException pgEx)
            {
                if (pgEx.SqlState is "08000" or "08003" or "08006" or "57P01" or "40001")
                {
                    return true;
                }

                if (pgEx.IsTransient)
                {
                    return true;
                }

                return false;
            }

            if (current is NpgsqlException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Executes a strictly idempotent database operation with bounded retry and backoff on transient PostgreSQL errors.</summary>
    /// <typeparam name="T">The return type.</typeparam>
    /// <param name="operation">The idempotent operation to invoke.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="maxAttempts">Maximum number of attempts (clamped to at least 1).</param>
    /// <param name="delaySelector">Optional retry delay calculator receiving the 1-based failed attempt number.</param>
    /// <returns>The operation result.</returns>
    internal static async ValueTask<T> ExecuteIdempotentWithRetryAsync<T>(
        Func<CancellationToken, ValueTask<T>> operation,
        CancellationToken cancellationToken,
        int maxAttempts = 3,
        Func<int, TimeSpan>? delaySelector = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var attempts = Math.Max(1, maxAttempts);
        var computeDelay = delaySelector ?? (attempt => TimeSpan.FromMilliseconds((40 * attempt) + Random.Shared.Next(10, 40)));

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < attempts && IsTransientPostgresError(ex))
            {
                var delay = computeDelay(attempt);
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Builds the validated <c>PREPARE TRANSACTION</c> statement for <paramref name="gid"/>.</summary>
    /// <param name="gid">The prepared transaction identifier.</param>
    /// <returns>The SQL statement.</returns>
    internal static string BuildPrepareTransactionSql(string gid)
    {
        ValidateGid(gid);
        return $"PREPARE TRANSACTION '{gid}'";
    }

    /// <summary>Builds the validated <c>COMMIT PREPARED</c> statement for <paramref name="gid"/>.</summary>
    /// <param name="gid">The prepared transaction identifier.</param>
    /// <returns>The SQL statement.</returns>
    internal static string BuildCommitPreparedSql(string gid)
    {
        ValidateGid(gid);
        return $"COMMIT PREPARED '{gid}'";
    }

    /// <summary>Builds the validated <c>ROLLBACK PREPARED</c> statement for <paramref name="gid"/>.</summary>
    /// <param name="gid">The prepared transaction identifier.</param>
    /// <returns>The SQL statement.</returns>
    internal static string BuildRollbackPreparedSql(string gid)
    {
        ValidateGid(gid);
        return $"ROLLBACK PREPARED '{gid}'";
    }

    private static bool TryNormalizeTarget(string? connectionString, out (string Host, int Port, string Database) target)
    {
        target = default;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var host = string.Join(',', (builder.Host ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            var database = (builder.Database ?? string.Empty).Trim();
            if (host.Length == 0 || database.Length == 0)
            {
                return false;
            }

            var port = builder.Port > 0 ? builder.Port : 5432;
            target = (host, port, database);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void ValidateGid(string gid)
    {
        if (!SharedCoinGid.IsValid(gid))
        {
            throw new ArgumentException($"Invalid prepared transaction GID '{gid}'.", nameof(gid));
        }
    }

    private static async ValueTask TryRollbackOpenTransactionAsync(NpgsqlConnection connection)
    {
        try
        {
            await using var rollbackCmd = new NpgsqlCommand("ROLLBACK", connection);
            await rollbackCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (PostgresException)
        {
        }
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
            var affected = await markCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected != 1)
            {
                throw new InvalidOperationException($"Coin grant {id} was already applied by another realm.");
            }
        }

        if (appliedCount > 0)
        {
            await UpdateBalancesAsync(connection, transaction, accountId, current, cancellationToken).ConfigureAwait(false);
        }

        return (new SharedCoinGrantApplyResult(current, appliedDelta, appliedCount), fullRefs);
    }

    private async ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyByReferenceAsync(
        string loginName,
        string hostKey,
        Func<string, string> buildReference,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(hostKey) || amount < 0)
        {
            return null;
        }

        var trimmedLogin = loginName.Trim();
        var reference = buildReference(trimmedLogin);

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

    private async ValueTask EnsurePendingCoinTxTableOnceAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        if (this._pendingCoinTxTableEnsured)
        {
            return;
        }

        await this._pendingCoinTxTableGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._pendingCoinTxTableEnsured)
            {
                return;
            }

            await using var ensureCmd = new NpgsqlCommand(EnsurePendingCoinTxTableSql, connection);
            await ensureCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            this._pendingCoinTxTableEnsured = true;
        }
        finally
        {
            this._pendingCoinTxTableGate.Release();
        }
    }

    private async ValueTask RecordPendingMarkerAsync(string gid, string normalizedLogin, string realm, DateTime createdUtc, CancellationToken cancellationToken)
    {
        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await this.EnsurePendingCoinTxTableOnceAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            await InsertMarkerAsync(connection, gid, normalizedLogin, realm, createdUtc, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (string.Equals(ex.SqlState, "42P01", StringComparison.Ordinal))
        {
            // Table was dropped externally; recreate once and retry the insert.
            this._pendingCoinTxTableEnsured = false;
            await this.EnsurePendingCoinTxTableOnceAsync(connection, cancellationToken).ConfigureAwait(false);
            await InsertMarkerAsync(connection, gid, normalizedLogin, realm, createdUtc, cancellationToken).ConfigureAwait(false);
        }

        static async ValueTask InsertMarkerAsync(NpgsqlConnection conn, string markerGid, string login, string markerRealm, DateTime timestampUtc, CancellationToken ct)
        {
            await using var insertCmd = new NpgsqlCommand(InsertPendingCoinTxSql, conn);
            insertCmd.Parameters.AddWithValue("gid", markerGid);
            insertCmd.Parameters.AddWithValue("login", login);
            insertCmd.Parameters.AddWithValue("realm", markerRealm);
            insertCmd.Parameters.AddWithValue("createdUtc", timestampUtc.ToUniversalTime());
            await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private async ValueTask TryDeletePendingMarkerAsync(string gid)
    {
        try
        {
            await using var connection = await this.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await using var deleteCmd = new NpgsqlCommand(DeletePendingCoinTxSql, connection);
            deleteCmd.Parameters.AddWithValue("gid", gid);
            await deleteCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Marker cleanup is best-effort; HasPendingPreparedTransactionAsync lazily prunes settled entries.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private async ValueTask<IAsyncDisposable?> TryAcquireAdvisoryLockAsync(long key, CancellationToken cancellationToken)
    {
        var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = new NpgsqlCommand(TryAdvisoryLockSql, connection);
            cmd.Parameters.AddWithValue("key", key);
            var acquired = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
            if (!acquired)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            return new AdvisoryLockLease(connection, key);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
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

    private sealed class AdvisoryLockLease(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await using var cmd = new NpgsqlCommand(AdvisoryUnlockSql, connection);
                cmd.Parameters.AddWithValue("key", key);
                await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Best-effort unlock before closing the owning session connection.
            catch (Exception)
#pragma warning restore CA1031
            {
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
