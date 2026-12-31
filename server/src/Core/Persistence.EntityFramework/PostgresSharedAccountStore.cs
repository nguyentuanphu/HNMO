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

    /// <summary>Parameterized SQL acquiring or refreshing an exclusive cross-season session row in <c>data."HnmoOnlinePlayer"</c>.</summary>
    internal const string UpsertCrossSeasonSessionSql =
        """
        INSERT INTO data."HnmoOnlinePlayer" ("Login", "Character", "Season", "ServerId", "UpdatedUtc")
        VALUES (@login, '', @season, @serverId, @updatedUtc)
        ON CONFLICT ("Login") DO UPDATE
        SET "Season" = EXCLUDED."Season", "ServerId" = EXCLUDED."ServerId", "UpdatedUtc" = EXCLUDED."UpdatedUtc"
        WHERE data."HnmoOnlinePlayer"."Season" = EXCLUDED."Season" AND data."HnmoOnlinePlayer"."ServerId" = EXCLUDED."ServerId"
        """;

    /// <summary>Parameterized SQL selecting an active cross-season session row from <c>data."HnmoOnlinePlayer"</c>.</summary>
    internal const string SelectCrossSeasonSessionSql =
        """
        SELECT "Login", "Season", "ServerId", "UpdatedUtc"
        FROM data."HnmoOnlinePlayer"
        WHERE lower("Login") = lower(@login)
        LIMIT 1
        """;

    /// <summary>Parameterized SQL releasing an exclusive cross-season session row owned by the specified season and server.</summary>
    internal const string DeleteCrossSeasonSessionSql =
        """
        DELETE FROM data."HnmoOnlinePlayer"
        WHERE lower("Login") = lower(@login) AND "Season" = @season AND "ServerId" = @serverId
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

            await using (var prepareCmd = new NpgsqlCommand(BuildPrepareTransactionSql(gid), connection))
            {
                await prepareCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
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

        await using var connection = await this.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var upsertCmd = new NpgsqlCommand(UpsertCrossSeasonSessionSql, connection))
        {
            upsertCmd.Parameters.AddWithValue("login", normalizedLogin);
            upsertCmd.Parameters.AddWithValue("season", trimmedSeason);
            upsertCmd.Parameters.AddWithValue("serverId", serverId);
            upsertCmd.Parameters.AddWithValue("updatedUtc", nowUtc.ToUniversalTime());
            if (await upsertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
            {
                return new CrossSeasonSessionResult(true, null);
            }
        }

        await using var selectCmd = new NpgsqlCommand(SelectCrossSeasonSessionSql, connection);
        selectCmd.Parameters.AddWithValue("login", normalizedLogin);
        await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new CrossSeasonSessionResult(false, null);
        }

        var existing = new ActiveCrossSeasonSession(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetDateTime(3));
        return new CrossSeasonSessionResult(false, existing);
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
