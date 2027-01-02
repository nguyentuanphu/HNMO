// <copyright file="PostgresSharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>The shared accounts and coins in the shared (Season 6.3) PostgreSQL database.</summary>
/// <param name="connectionString">The connection string of the shared database.</param>
/// <param name="loggerFactory">Optional logger factory for EF contexts.</param>
/// <param name="isSeparateDatabase">
/// <see langword="true"/> when this store targets a database separate from the process's primary realm database;
/// <see langword="false"/> when it points at the same database (e.g. standalone Shared Host on <c>hnmo</c>).
/// </param>
/// <param name="resolveConnectionString">Optional resolver returning the current shared connection string after live credential changes.</param>
public sealed class PostgresSharedAccountStore(
    string connectionString,
    ILoggerFactory? loggerFactory = null,
    bool isSeparateDatabase = true,
    Func<string>? resolveConnectionString = null)
    : ICoordinatedSharedCoinStore, ISharedPersistenceContextProvider
{
    // The prepared changes of this process whose connection is still held; the identifiers are unique.
    private static readonly ConcurrentDictionary<string, AdvisoryLockLease> HeldForPrepared = new(StringComparer.Ordinal);

    private readonly ILoggerFactory _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
    private readonly CacheAwareRepositoryProvider _sharedRepositoryProvider = new(loggerFactory ?? NullLoggerFactory.Instance, null);
    private readonly PostgresHnmoPlayerStateRowBackend _sharedRowBackend = new(connectionString, () => resolveConnectionString?.Invoke() ?? connectionString);

    private string CurrentConnectionString => resolveConnectionString?.Invoke() ?? connectionString;

    /// <inheritdoc />
    public bool IsSeparateDatabase => isSeparateDatabase;

    /// <inheritdoc />
    public IHnmoPlayerStateRowBackend RowBackend => this._sharedRowBackend;

    /// <inheritdoc />
    public IPlayerContext CreateNewPlayerContext(DataModel.Configuration.GameConfiguration gameConfiguration)
    {
        var accountContext = new AccountContext
        {
            ConnectionStringOverride = this.CurrentConnectionString,
            CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
        };
        return new PlayerContext(accountContext, this._sharedRepositoryProvider, this._loggerFactory.CreateLogger<PlayerContext>());
    }

    /// <inheritdoc />
    public IPlayerContext CreateSharedPlayerContext(DataModel.Configuration.GameConfiguration? gameConfiguration)
    {
        var accountContext = new AccountContext
        {
            ConnectionStringOverride = this.CurrentConnectionString,
            CurrentGameConfiguration = isSeparateDatabase
                ? null
                : gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
        };
        return new PlayerContext(accountContext, this._sharedRepositoryProvider, this._loggerFactory.CreateLogger<PlayerContext>());
    }

    /// <summary>Whether a connection string opens the shared database. Only the name counts, as the same server can be written in several ways.</summary>
    /// <param name="otherConnectionString">The connection string.</param>
    /// <returns>Whether it opens the shared database.</returns>
    internal bool IsDatabaseOf(string otherConnectionString)
        => string.Equals(
            new NpgsqlConnectionStringBuilder(this.CurrentConnectionString).Database,
            new NpgsqlConnectionStringBuilder(otherConnectionString).Database,
            StringComparison.Ordinal);

    /// <summary>
    /// Ensures the shared <c>hnmo</c> database has the EF Core <see cref="EntityDataContext"/> migrations and shared HNMO schema
    /// applied before secondary realms (e.g. Season 9 running while Season 6.3 is off) read or write shared accounts.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task EnsureSharedSchemaMigratedAsync(CancellationToken cancellationToken = default)
    {
        var currentConnectionString = this.CurrentConnectionString;
        try
        {
            await using var checkConn = new NpgsqlConnection(currentConnectionString);
            await checkConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var tablesPresent = await PostgresBootstrap.AreTablesPresentAsync(checkConn, cancellationToken, PostgresBootstrap.SharedRuntimeTableNames).ConfigureAwait(false);
            await using var checkContext = new EntityDataContext { ConnectionStringOverride = currentConnectionString };
            var hasPending = (await checkContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
            if (!hasPending && tablesPresent)
            {
                return;
            }
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            // Database does not exist yet; WithDatabaseBootstrapLockAsync creates it as owner.
        }

        var bootstrapLogger = this._loggerFactory.CreateLogger(typeof(PostgresBootstrap));
        await PostgresBootstrap.WithDatabaseBootstrapLockAsync(
            currentConnectionString,
            async conn =>
            {
                await using var migrationContext = new EntityDataContext { ConnectionStringOverride = currentConnectionString };
                if ((await migrationContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any())
                {
                    if (!await PostgresBootstrap.CanCreateSchemaObjectsAsync(conn, cancellationToken, "data", "config", "friend", "guild", "hnmo", "public").ConfigureAwait(false))
                    {
                        throw new InvalidOperationException(
                            $"Pending Entity Framework migrations exist on shared database and login '{conn.UserName}' cannot apply them. Run owner database bootstrap first.");
                    }

                    await migrationContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                }

                await PostgresBootstrap.EnsureSharedSchemaUnlockedAsync(conn, currentConnectionString, bootstrapLogger, cancellationToken).ConfigureAwait(false);
            },
            bootstrapLogger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var row = await SelectUniqueAccountAsync(connection, tx, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
        if (row is not { } target)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var settled = await SettlePendingGrantsInTransactionAsync(
            connection,
            tx,
            target.Id,
            target.Account.Coins.WCoinC,
            target.Account.Coins.WCoinP,
            target.Account.Coins.GoblinPoints,
            nowUtc,
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        SharedAccountHealth.RecordSuccess();
        return settled;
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
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(hostDay) || amount <= 0 || !Enum.IsDefined(coinType))
        {
            return null;
        }

        try
        {
            await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            var row = await SelectUniqueAccountAsync(connection, tx, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
            if (row is not { } target)
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                SharedAccountHealth.RecordSuccess();
                return null;
            }

            var accountId = target.Id;
            var startC = target.Account.Coins.WCoinC;
            var startP = target.Account.Coins.WCoinP;
            var startG = target.Account.Coins.GoblinPoints;

            var resolvedRealm = SharedCoinRealm.Resolve(realm);
            var canonicalReference = $"vip-daily:{resolvedRealm}:{accountId:N}:{hostDay}";
            bool wasInserted;
            await using (var insertCmd = connection.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO data."CashShopCoinGrant" ("Id", "AccountId", "Amount", "AppliedAt", "CoinType", "CreatedAt", "GrantedBy", "Reason", "Reference")
                    VALUES (@id, @accountId, @amount, NULL, @coinType, @createdAt, @grantedBy, @reason, @reference)
                    ON CONFLICT ("Reference") DO NOTHING;
                    """;
                insertCmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
                insertCmd.Parameters.AddWithValue("accountId", accountId);
                insertCmd.Parameters.AddWithValue("amount", amount);
                insertCmd.Parameters.AddWithValue("coinType", (int)coinType);
                insertCmd.Parameters.AddWithValue("createdAt", DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
                insertCmd.Parameters.AddWithValue("grantedBy", (object?)grantedBy ?? "VIP");
                insertCmd.Parameters.AddWithValue("reason", (object?)reason ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("reference", canonicalReference);
                wasInserted = await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
            }

            var settled = await SettlePendingGrantsInTransactionAsync(connection, tx, accountId, startC, startP, startG, nowUtc, cancellationToken).ConfigureAwait(false);

            bool isRefApplied;
            await using (var statusCmd = connection.CreateCommand())
            {
                statusCmd.Transaction = tx;
                statusCmd.CommandText = """
                    SELECT "AppliedAt" IS NOT NULL FROM data."CashShopCoinGrant"
                    WHERE "Reference" = @reference
                    LIMIT 1;
                    """;
                statusCmd.Parameters.AddWithValue("reference", canonicalReference);
                isRefApplied = Convert.ToBoolean(await statusCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? false, System.Globalization.CultureInfo.InvariantCulture);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            SharedAccountHealth.RecordSuccess();
            return new SharedDailyOutboxResult(settled.Balances, settled.AppliedCount, wasInserted, isRefApplied, !isRefApplied);
        }
        catch (AccountLoginCaseConflictException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        => this.UpdateAccountColumnAsync(
            loginName,
            """
            UPDATE data."Account"
            SET "State" = @value
            WHERE "Id" = @id;
            """,
            "value",
            (int)state,
            cancellationToken);

    /// <inheritdoc />
    public ValueTask<bool> SetAccountLanguageAsync(string loginName, string languageIsoCode, CancellationToken cancellationToken = default)
        => this.UpdateAccountColumnAsync(
            loginName,
            """
            UPDATE data."Account"
            SET "LanguageIsoCode" = @value
            WHERE "Id" = @id;
            """,
            "value",
            languageIsoCode,
            cancellationToken);

    private async ValueTask<bool> UpdateAccountColumnAsync(
        string loginName,
        string sql,
        string parameterName,
        object value,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var row = await SelectUniqueAccountAsync(connection, tx, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
            if (row is not { } target)
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                SharedAccountHealth.RecordSuccess();
                return false;
            }

            await using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            command.Parameters.AddWithValue(parameterName, value);
            command.Parameters.AddWithValue("id", target.Id);
            var updated = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            SharedAccountHealth.RecordSuccess();
            return updated;
        }
        catch (AccountLoginCaseConflictException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            throw;
        }
    }

    /// <summary>
    /// Adds accounts which a season's own database has and the shared database doesn't: the test accounts of a new
    /// season, which are made in its own database while every login is checked in the shared one.
    /// An account which the shared database already has, in any spelling, is never changed.
    /// </summary>
    /// <param name="seasonConnectionString">The connection string of the season's own database.</param>
    /// <param name="loginNames">The login names to add.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of added accounts.</returns>
    public async Task<int> AddMissingAccountsAsync(string seasonConnectionString, IReadOnlyCollection<string> loginNames, CancellationToken cancellationToken = default)
    {
        // The vault stays in the season's own database, so no vault is named here.
        const string columns = """
            "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone",
            "VaultPassword", "IsVaultExtended", "ChatBanUntil", "IsTemplate", "LanguageIsoCode", "IsBot",
            "IsNetworkObservationActive", "GoblinPoints", "WCoinC", "WCoinP"
            """;
        string rows;
        await using (var season = new NpgsqlConnection(seasonConnectionString))
        {
            await season.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var read = season.CreateCommand();
            read.CommandText = $"""
                SELECT coalesce(json_agg(a), '[]')::text
                FROM (SELECT {columns} FROM data."Account" WHERE "LoginName" = ANY(@logins) AND NOT "IsTemplate" AND NOT "IsBot") a;
                """;
            read.Parameters.AddWithValue("logins", loginNames.ToArray());
            rows = (string)(await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await using var shared = new NpgsqlConnection(this.CurrentConnectionString);
        await shared.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var insert = shared.CreateCommand();
        insert.CommandText = $"""
            INSERT INTO data."Account" ({columns})
            SELECT {columns} FROM json_populate_recordset(NULL::data."Account", @rows::json) a
            WHERE NOT EXISTS (SELECT 1 FROM data."Account" b WHERE lower(b."LoginName") = lower(a."LoginName"))
            ON CONFLICT DO NOTHING;
            """;
        insert.Parameters.AddWithValue("rows", rows);
        return await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var row = await SelectUniqueAccountAsync(connection, null, loginName, forUpdate: false, cancellationToken).ConfigureAwait(false);
            SharedAccountHealth.RecordSuccess();
            return row?.Account;
        }
        catch (AccountLoginCaseConflictException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var row = await SelectUniqueAccountAsync(connection, tx, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
            if (row is not { } target)
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                SharedAccountHealth.RecordSuccess();
                return null;
            }

            await using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = """
                UPDATE data."Account"
                SET "WCoinC" = ("WCoinC"::bigint + @c)::int,
                    "WCoinP" = ("WCoinP"::bigint + @p)::int,
                    "GoblinPoints" = ("GoblinPoints"::bigint + @g)::int
                WHERE "Id" = @id
                  AND ("WCoinC"::bigint + @c) BETWEEN 0 AND 2147483647
                  AND ("WCoinP"::bigint + @p) BETWEEN 0 AND 2147483647
                  AND ("GoblinPoints"::bigint + @g) BETWEEN 0 AND 2147483647
                RETURNING "WCoinC", "WCoinP", "GoblinPoints";
                """;
            command.Parameters.AddWithValue("id", target.Id);
            command.Parameters.AddWithValue("c", change.WCoinC);
            command.Parameters.AddWithValue("p", change.WCoinP);
            command.Parameters.AddWithValue("g", change.GoblinPoints);
            CoinBalances? result;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                result = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                    ? new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2))
                    : (CoinBalances?)null;
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            SharedAccountHealth.RecordSuccess();
            return result;
        }
        catch (AccountLoginCaseConflictException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var row = await SelectUniqueAccountAsync(connection, tx, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
        if (row is not { } target)
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = tx;

        // Update the verified single account locked FOR UPDATE; before belongs to this exact change.
        command.CommandText = """
            UPDATE data."Account" AS a
            SET "WCoinC" = GREATEST(0, a."WCoinC" + @c), "WCoinP" = GREATEST(0, a."WCoinP" + @p), "GoblinPoints" = GREATEST(0, a."GoblinPoints" + @g)
            WHERE a."Id" = @id
            RETURNING a."WCoinC", a."WCoinP", a."GoblinPoints";
            """;
        command.Parameters.AddWithValue("id", target.Id);
        command.Parameters.AddWithValue("c", change.WCoinC);
        command.Parameters.AddWithValue("p", change.WCoinP);
        command.Parameters.AddWithValue("g", change.GoblinPoints);
        CoinBalances? after;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            after = await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2))
                : null;
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return after is { } afterValue ? (target.Account.Coins, afterValue) : null;
    }

    /// <inheritdoc />
    public async ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(
        string loginName,
        CoinBalances change,
        string gid,
        long operationLockKey,
        CancellationToken cancellationToken = default)
    {
        if (!SharedCoinGid.IsValid(gid))
        {
            throw new ArgumentException($"Invalid prepared transaction id: {gid}", nameof(gid));
        }

        // The lock, the change and its end use this one connection. The lock is a session lock: PREPARE TRANSACTION fails
        // if the same key is also locked by the transaction, so nothing here may take it with pg_advisory_xact_lock.
        var opLock = await this.TryTakeAdvisoryLockAsync(operationLockKey, cancellationToken).ConfigureAwait(false);
        if (opLock is null)
        {
            throw new InvalidOperationException($"Another worker already holds the coordinator lock for {gid}.");
        }

        var keepLock = false;
        try
        {
            var connection = opLock.Connection;
            opLock.MayHaveTransaction = true;
            await using (var begin = new NpgsqlCommand("BEGIN; SET LOCAL lock_timeout = '5000ms';", connection))
            {
                await begin.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            (Guid Id, SharedAccount Account)? unique;
            try
            {
                unique = await SelectUniqueAccountAsync(connection, null, loginName, forUpdate: true, cancellationToken).ConfigureAwait(false);
            }
            catch (AccountLoginCaseConflictException)
            {
                await using var conflictRollback = new NpgsqlCommand("ROLLBACK", connection);
                await conflictRollback.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            CoinBalances? before = null;
            CoinBalances? after = null;
            if (unique is { } target)
            {
                await using var update = connection.CreateCommand();
                // A fee the shared balance cannot cover is refused in full (all coin columns stay non-negative).
                update.CommandText = """
                    UPDATE data."Account" AS a
                    SET "WCoinC" = a."WCoinC" + @c,
                        "WCoinP" = a."WCoinP" + @p,
                        "GoblinPoints" = a."GoblinPoints" + @g
                    WHERE a."Id" = @id
                      AND a."WCoinC" + @c >= 0
                      AND a."WCoinP" + @p >= 0
                      AND a."GoblinPoints" + @g >= 0
                    RETURNING a."WCoinC", a."WCoinP", a."GoblinPoints";
                    """;
                update.Parameters.AddWithValue("id", target.Id);
                update.Parameters.AddWithValue("c", change.WCoinC);
                update.Parameters.AddWithValue("p", change.WCoinP);
                update.Parameters.AddWithValue("g", change.GoblinPoints);
                await using var reader = await update.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    before = target.Account.Coins;
                    after = new CoinBalances(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
                }
            }

            if (before is null || after is null)
            {
                await using var rollback = new NpgsqlCommand("ROLLBACK", connection);
                await rollback.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return null;
            }

            await AssetOperationTestBarrier.ReachAsync("before-prepare", cancellationToken).ConfigureAwait(false);
            await using (var prepare = new NpgsqlCommand($"PREPARE TRANSACTION '{gid}'", connection))
            {
                try
                {
                    await prepare.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.ObjectNotInPrerequisiteState or PostgresErrorCodes.OutOfMemory)
                {
                    // max_prepared_transactions is 0, or that many are open already: PostgreSQL has rolled the change back, so it's certain that nothing was taken.
                    throw new PersistenceConflictException(ex);
                }
            }

            await AssetOperationTestBarrier.ReachAsync("after-prepare", cancellationToken).ConfigureAwait(false);
            keepLock = true;
            opLock.HoldFor(gid);
            return new PreparedCoinTransaction(gid, before.Value, after.Value, opLock);
        }
        finally
        {
            if (!keepLock)
            {
                await opLock.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        if (!SharedCoinGid.IsValid(gid))
        {
            throw new ArgumentException($"Invalid prepared transaction id: {gid}", nameof(gid));
        }

        await AssetOperationTestBarrier.ReachAsync("before-canonical-commit", cancellationToken).ConfigureAwait(false);
        try
        {
            await this.EndPreparedAsync($"COMMIT PREPARED '{gid}'", gid, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == "42704")
        {
            // Already committed or rolled back by another pass.
        }

        await AssetOperationTestBarrier.ReachAsync("after-canonical-commit", cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
    {
        if (!SharedCoinGid.IsValid(gid))
        {
            throw new ArgumentException($"Invalid prepared transaction id: {gid}", nameof(gid));
        }

        try
        {
            await this.EndPreparedAsync($"ROLLBACK PREPARED '{gid}'", gid, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == "42704")
        {
            // Already resolved.
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT gid FROM pg_prepared_xacts
            WHERE database = current_database()
              AND gid LIKE @pattern ESCAPE '!'
              AND (owner = current_user OR EXISTS (SELECT 1 FROM pg_roles r WHERE r.rolname = current_user AND r.rolsuper))
            ORDER BY prepared;
            """;
        cmd.Parameters.AddWithValue("pattern", SharedCoinGid.LikePatternForRealm(realmId));
        var result = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
        => this.TryAdvisoryLockAsync(SharedCoinGid.RecoveryLockKey(realmId), cancellationToken);

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
        => this.TryAdvisoryLockAsync(operationLockKey, cancellationToken);

    private async ValueTask<IAsyncDisposable?> TryAdvisoryLockAsync(long key, CancellationToken cancellationToken)
        => await this.TryTakeAdvisoryLockAsync(key, cancellationToken).ConfigureAwait(false);

    /// <summary>Ends a prepared change on the connection which prepared it, or on another one if that is gone.</summary>
    private async ValueTask EndPreparedAsync(string sql, string gid, CancellationToken cancellationToken)
    {
        if (HeldForPrepared.TryGetValue(gid, out var held)
            && await held.TryExecuteAsync(sql, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await using var connection = new NpgsqlConnection(this.CurrentConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AdvisoryLockLease?> TryTakeAdvisoryLockAsync(long key, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(this.CurrentConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT pg_try_advisory_lock(@key);";
            cmd.Parameters.AddWithValue("key", key);

            // Not cancelable (it doesn't wait): otherwise the lock may be taken although the caller got no lease.
            var acquired = await cmd.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false) is true;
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

    private static async ValueTask<SharedCoinGrantApplyResult> SettlePendingGrantsInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        Guid accountId,
        int startC,
        int startP,
        int startG,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var grants = new List<(Guid Id, CashShopCoinType CoinType, int Amount)>();
        await using (var selectGrants = connection.CreateCommand())
        {
            selectGrants.Transaction = tx;
            selectGrants.CommandText = """
                SELECT "Id", "CoinType", "Amount" FROM data."CashShopCoinGrant"
                WHERE "AccountId" = @accountId AND "AppliedAt" IS NULL
                ORDER BY "CreatedAt";
                """;
            selectGrants.Parameters.AddWithValue("accountId", accountId);
            await using var reader = await selectGrants.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                grants.Add((reader.GetGuid(0), (CashShopCoinType)reader.GetInt32(1), reader.GetInt32(2)));
            }
        }

        var curC = startC;
        var curP = startP;
        var curG = startG;
        var appliedIds = new List<Guid>();
        foreach (var (grantId, coinType, amount) in grants)
        {
            if (!Enum.IsDefined(coinType))
            {
                continue;
            }

            var current = coinType switch
            {
                CashShopCoinType.WCoinC => curC,
                CashShopCoinType.WCoinP => curP,
                _ => curG,
            };
            var next = (long)current + amount;
            if (next > int.MaxValue)
            {
                continue;
            }

            var clamped = (int)Math.Max(next, 0);
            switch (coinType)
            {
                case CashShopCoinType.WCoinC:
                    curC = clamped;
                    break;
                case CashShopCoinType.WCoinP:
                    curP = clamped;
                    break;
                default:
                    curG = clamped;
                    break;
            }

            appliedIds.Add(grantId);
        }

        if (appliedIds.Count > 0)
        {
            await using (var updateAcc = connection.CreateCommand())
            {
                updateAcc.Transaction = tx;
                updateAcc.CommandText = """
                    UPDATE data."Account"
                    SET "WCoinC" = @c, "WCoinP" = @p, "GoblinPoints" = @g
                    WHERE "Id" = @accountId;
                    """;
                updateAcc.Parameters.AddWithValue("c", curC);
                updateAcc.Parameters.AddWithValue("p", curP);
                updateAcc.Parameters.AddWithValue("g", curG);
                updateAcc.Parameters.AddWithValue("accountId", accountId);
                await updateAcc.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var markApplied = connection.CreateCommand())
            {
                markApplied.Transaction = tx;
                markApplied.CommandText = """
                    UPDATE data."CashShopCoinGrant"
                    SET "AppliedAt" = @now
                    WHERE "Id" = ANY(@ids) AND "AppliedAt" IS NULL;
                    """;
                markApplied.Parameters.AddWithValue("now", DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
                markApplied.Parameters.AddWithValue("ids", appliedIds.ToArray());
                await markApplied.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var before = new CoinBalances(startC, startP, startG);
        var after = new CoinBalances(curC, curP, curG);
        return new SharedCoinGrantApplyResult(after, after - before, appliedIds.Count);
    }

    private static async ValueTask<(Guid Id, SharedAccount Account)?> SelectUniqueAccountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? tx,
        string loginName,
        bool forUpdate,
        CancellationToken cancellationToken)
    {
        if (SharedAccountHealth.IsCaseConflictLogin(loginName))
        {
            if (tx is not null)
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw new AccountLoginCaseConflictException(loginName);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = forUpdate
            ? """
              SELECT "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "State", "LanguageIsoCode", "ChatBanUntil", "WCoinC", "WCoinP", "GoblinPoints"
              FROM data."Account"
              WHERE lower("LoginName") = lower(@login) AND NOT "IsTemplate" AND NOT "IsBot"
              ORDER BY "Id"
              LIMIT 2 FOR UPDATE;
              """
            : """
              SELECT "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "State", "LanguageIsoCode", "ChatBanUntil", "WCoinC", "WCoinP", "GoblinPoints"
              FROM data."Account"
              WHERE lower("LoginName") = lower(@login) AND NOT "IsTemplate" AND NOT "IsBot"
              ORDER BY "Id"
              LIMIT 2;
              """;
        command.Parameters.AddWithValue("login", loginName);

        Guid id;
        SharedAccount account;
        var count = 0;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            async ValueTask<string?> TextAsync(int column) =>
                await reader.IsDBNullAsync(column, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(column);

            id = reader.GetGuid(0);
            account = new SharedAccount(
                reader.GetString(1),
                await TextAsync(2).ConfigureAwait(false) ?? string.Empty,
                await TextAsync(3).ConfigureAwait(false) ?? string.Empty,
                await TextAsync(4).ConfigureAwait(false) ?? string.Empty,
                (AccountState)reader.GetInt32(5),
                await TextAsync(6).ConfigureAwait(false),
                await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false) ? null : reader.GetDateTime(7),
                new CoinBalances(reader.GetInt32(8), reader.GetInt32(9), reader.GetInt32(10)));
            count = 1;

            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                count = 2;
            }
        }

        if (count > 1)
        {
            if (tx is not null)
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw new AccountLoginCaseConflictException(loginName, count);
        }

        return (id, account);
    }

    /// <summary>
    /// A held session advisory lock. It is unlocked explicitly: closing the connection only gives it back to the pool,
    /// where the session (and its lock) lives on until the connection is used again, so the next recovery found the
    /// operation or the realm "busy" and skipped it (a transaction kept pending while the local database was unreadable
    /// then stayed prepared).
    /// </summary>
    private sealed class AdvisoryLockLease(NpgsqlConnection connection, long key) : IAsyncDisposable
    {
        // A repeated request may end the same change at the same time; a connection runs one command at once.
        private readonly SemaphoreSlim _gate = new(1, 1);

        private string? _gid;

        private bool _released;

        public NpgsqlConnection Connection => connection;

        /// <summary>Gets or sets a value indicating whether a transaction which must be rolled back may be open.</summary>
        public bool MayHaveTransaction { get; set; }

        /// <summary>Keeps the connection for the end of the prepared change.</summary>
        /// <param name="gid">The prepared transaction identifier.</param>
        public void HoldFor(string gid)
        {
            this.MayHaveTransaction = false;
            this._gid = gid;
            HeldForPrepared[gid] = this;
        }

        /// <summary>Runs a command on the held connection.</summary>
        /// <param name="sql">The command.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>false</c> when the connection is gone; the command may have run then.</returns>
        public async ValueTask<bool> TryExecuteAsync(string sql, CancellationToken cancellationToken)
        {
            await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (this._released || connection.State != System.Data.ConnectionState.Open)
                {
                    return false;
                }

                await using var cmd = new NpgsqlCommand(sql, connection);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (NpgsqlException) when (connection.State != System.Data.ConnectionState.Open)
            {
                return false;
            }
            finally
            {
                this._gate.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (this._gid is { } gid)
            {
                HeldForPrepared.TryRemove(new KeyValuePair<string, AdvisoryLockLease>(gid, this));
            }

            await this._gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!this._released)
                {
                    this._released = true;
                    await this.ReleaseAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                this._gate.Release();
            }
        }

        private async ValueTask ReleaseAsync()
        {
            try
            {
                if (this.MayHaveTransaction)
                {
                    // Otherwise the unlock is refused in the failed transaction.
                    await using var rollback = new NpgsqlCommand("ROLLBACK", connection);
                    await rollback.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT pg_advisory_unlock(@key);";
                cmd.Parameters.AddWithValue("key", key);
                await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
            {
                // The connection is gone, and with it the session and its lock: clear it from the pool so it isn't reused.
                NpgsqlConnection.ClearPool(connection);
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
