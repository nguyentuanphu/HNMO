// <copyright file="PostgresBootstrap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Coordinates all PostgreSQL schema, role, and migration bootstrap steps using a database-scoped
/// <c>pg_advisory_lock</c> so concurrent processes and feature stores never race on catalog DDL.
/// </summary>
public static class PostgresBootstrap
{
    /// <summary>PostgreSQL partial unique index name enforcing case-insensitive uniqueness for player <c>Account.LoginName</c>.</summary>
    public const string AccountLoginLowerIndexName = "ix_account_login_name_lower";

    /// <summary>PostgreSQL unique index name enforcing case-insensitive uniqueness for <c>Character.Name</c>.</summary>
    public const string CharacterNameLowerIndexName = "ix_character_name_lower";

    /// <summary>PostgreSQL unique index name enforcing case-insensitive uniqueness for <c>Guild.Name</c>.</summary>
    public const string GuildNameLowerIndexName = "ix_guild_name_lower";

    /// <summary>PostgreSQL unique index name enforcing one character per slot per account.</summary>
    public const string CharacterAccountSlotIndexName = "ux_character_account_slot";

    /// <summary>
    /// Repairs duplicate <c>(AccountId, CharacterSlot)</c> rows in <c>data."Character"</c> once per startup by moving
    /// later-created characters to the next free slot in <c>[0, maximumCharactersPerAccount)</c>. When
    /// <paramref name="maximumCharactersPerAccount"/> is 0 or negative, reads <c>MaximumCharactersPerAccount</c>
    /// from <c>config."GameConfiguration"</c> (falling back to 5). Never deletes or hides a character. Drops any
    /// invalid <see cref="CharacterAccountSlotIndexName"/> left behind by a failed concurrent build and creates the
    /// unique index only when zero duplicate slots remain.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string for the season database.</param>
    /// <param name="maximumCharactersPerAccount">Maximum allowed characters per account (0 to read from the season DB).</param>
    /// <param name="logger">Optional logger for repair and conflict warnings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of moved characters, remaining unresolved duplicate groups, and whether the valid index exists.</returns>
    public static async Task<(int MovedCount, int RemainingDuplicateGroups, bool IndexCreated)> RepairDuplicateCharacterSlotsAndEnsureIndexAsync(
        string connectionString,
        int maximumCharactersPerAccount = 0,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return (0, 0, false);
        }

        var moved = 0;
        var remainingDuplicateGroups = 0;
        var indexCreated = false;

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (!await TableExistsAsync(conn, "data.\"Character\"", cancellationToken).ConfigureAwait(false))
        {
            return (0, 0, false);
        }

        const long repairLockKey = 0x4E3930_534C4F54L; // "N90SLOT"
        var lockDeadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        var lockAcquired = false;
        while (!lockAcquired)
        {
            await using (var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", conn))
            {
                lockCmd.Parameters.AddWithValue("key", repairLockKey);
                lockAcquired = await lockCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
            }

            if (lockAcquired)
            {
                break;
            }

            if (DateTimeOffset.UtcNow >= lockDeadline)
            {
                logger?.LogError(
                    "Timed out waiting for PostgreSQL advisory lock {LockKey} to repair duplicate character slots and ensure {IndexName}. Refusing to start silently.",
                    repairLockKey,
                    CharacterAccountSlotIndexName);
                throw new TimeoutException(
                    $"Timed out waiting for PostgreSQL advisory lock {repairLockKey} to repair duplicate character slots and ensure {CharacterAccountSlotIndexName}.");
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        try
        {

        var maxSlots = maximumCharactersPerAccount;
        if (maxSlots <= 0)
        {
            maxSlots = 5;
            if (await TableExistsAsync(conn, "config.\"GameConfiguration\"", cancellationToken).ConfigureAwait(false))
            {
                await using var maxCmd = new NpgsqlCommand(
                    "SELECT COALESCE(MAX(\"MaximumCharactersPerAccount\"), 5) FROM config.\"GameConfiguration\"",
                    conn);
                var raw = await maxCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (raw is not null && raw != DBNull.Value)
                {
                    maxSlots = Math.Max(1, Convert.ToInt32(raw));
                }
            }
        }

        // Recover any INVALID index left behind by an interrupted CREATE UNIQUE INDEX CONCURRENTLY.
        if (await IsIndexInvalidAsync(conn, "data", CharacterAccountSlotIndexName, cancellationToken).ConfigureAwait(false))
        {
            logger?.LogWarning(
                "Dropping invalid unique index data.{IndexName} left behind by an earlier failed build before re-checking character slots.",
                CharacterAccountSlotIndexName);
            try
            {
                await ExecuteNonQueryAsync(
                    conn,
                    $"DROP INDEX CONCURRENTLY IF EXISTS data.{CharacterAccountSlotIndexName};",
                    cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                logger?.LogWarning(
                    "The login of this season may not replace {IndexName}; it is replaced the next time the database is prepared with the owner login.",
                    CharacterAccountSlotIndexName);
                return (0, 0, false);
            }
        }

        if (await IsValidUniqueIndexPresentAsync(conn, "data", CharacterAccountSlotIndexName, cancellationToken).ConfigureAwait(false))
        {
            return (0, 0, true);
        }

        // Repair duplicates in deterministic creation order (earliest stays, later moves to lowest free slot).
        var duplicateAccounts = new List<Guid>();
        await using (var dupCmd = new NpgsqlCommand("""
            SELECT "AccountId"
            FROM data."Character"
            WHERE "AccountId" IS NOT NULL
            GROUP BY "AccountId", "CharacterSlot"
            HAVING COUNT(*) > 1
            """, conn))
        await using (var reader = await dupCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                duplicateAccounts.Add(reader.GetGuid(0));
            }
        }

        foreach (var accountId in duplicateAccounts.Distinct())
        {
            var chars = new List<(Guid Id, string Name, short Slot)>();
            await using (var charsCmd = new NpgsqlCommand("""
                SELECT "Id", "Name", "CharacterSlot"
                FROM data."Character"
                WHERE "AccountId" = @accountId
                ORDER BY "CreateDate" ASC, "Id" ASC
                """, conn))
            {
                charsCmd.Parameters.AddWithValue("accountId", accountId);
                await using var reader = await charsCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    chars.Add((reader.GetGuid(0), reader.GetString(1), reader.GetInt16(2)));
                }
            }

            var occupied = new HashSet<int>();
            var toMove = new List<(Guid Id, string Name, short Slot)>();
            foreach (var c in chars)
            {
                if (!occupied.Add(c.Slot))
                {
                    toMove.Add(c);
                }
            }

            foreach (var c in toMove)
            {
                int? freeSlot = null;
                for (var candidate = 0; candidate < maxSlots && candidate <= byte.MaxValue; candidate++)
                {
                    if (!occupied.Contains(candidate))
                    {
                        freeSlot = candidate;
                        break;
                    }
                }

                if (freeSlot is null)
                {
                    logger?.LogWarning(
                        "Character '{CharacterName}' ({CharacterId}) on account {AccountId} shares slot {Slot}, and no free slot (0..{MaxSlot}) is available; left unchanged for host review.",
                        c.Name,
                        c.Id,
                        accountId,
                        c.Slot,
                        maxSlots - 1);
                    continue;
                }

                await using var updateCmd = new NpgsqlCommand("""
                    UPDATE data."Character"
                    SET "CharacterSlot" = @slot
                    WHERE "Id" = @id
                    """, conn);
                updateCmd.Parameters.AddWithValue("slot", (short)freeSlot.Value);
                updateCmd.Parameters.AddWithValue("id", c.Id);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                occupied.Add(freeSlot.Value);
                moved++;
                logger?.LogInformation(
                    "Moved duplicate-slot character '{CharacterName}' ({CharacterId}) on account {AccountId} from slot {OldSlot} to free slot {NewSlot}.",
                    c.Name,
                    c.Id,
                    accountId,
                    c.Slot,
                    freeSlot.Value);
            }
        }

        // Re-check for any unresolved duplicates before creating the unique index.
        await using (var checkCmd = new NpgsqlCommand("""
            SELECT COUNT(*)
            FROM (
                SELECT 1
                FROM data."Character"
                WHERE "AccountId" IS NOT NULL
                GROUP BY "AccountId", "CharacterSlot"
                HAVING COUNT(*) > 1
            ) dup
            """, conn))
        {
            remainingDuplicateGroups = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }

        if (remainingDuplicateGroups == 0)
        {
            try
            {
                await ExecuteNonQueryAsync(
                    conn,
                    $"CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS {CharacterAccountSlotIndexName} ON data.\"Character\" (\"AccountId\", \"CharacterSlot\") WHERE \"AccountId\" IS NOT NULL;",
                    cancellationToken).ConfigureAwait(false);
                indexCreated = true;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                // The login of one season doesn't own the tables. The owner's preparation step creates the index;
                // without it the account lock still keeps two characters apart, so the season starts.
                logger?.LogWarning(
                    "The login of this season may not create {IndexName}; it is created the next time the database is prepared with the owner login.",
                    CharacterAccountSlotIndexName);
            }
        }
        else
        {
            logger?.LogWarning(
                "Skipped creating unique index {IndexName} because {GroupCount} duplicate (AccountId, CharacterSlot) group(s) could not be repaired automatically.",
                CharacterAccountSlotIndexName,
                remainingDuplicateGroups);
        }

        return (moved, remainingDuplicateGroups, indexCreated);
        }
        finally
        {
            try
            {
                await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", conn);
                unlockCmd.Parameters.AddWithValue("key", repairLockKey);
                await unlockCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogDebug(ex, "Could not release N90 character-slot advisory lock on connection close.");
            }
        }
    }

    /// <summary>Core shared <c>hnmo</c> schema, feature state tables, and role grants.</summary>
    internal const string SharedSchemaSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (
            feature TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            payload_json JSONB NOT NULL,
            updated_at_utc TIMESTAMPTZ NOT NULL,
            expires_at_utc TIMESTAMPTZ NULL,
            PRIMARY KEY (feature, scope_id)
        );
        DO $$
        BEGIN
            -- Optimistic concurrency of rows which several processes change (account safety): incremented by every write.
            IF NOT EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'hnmo' AND table_name = 'player_feature_state' AND column_name = 'version') THEN
                ALTER TABLE hnmo.player_feature_state ADD COLUMN version BIGINT NOT NULL DEFAULT 0;
            END IF;
        END
        $$;
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_safety_login
            ON hnmo.player_feature_state (scope_id text_pattern_ops)
            WHERE feature = 'accountSafety.login';
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_expires
            ON hnmo.player_feature_state (expires_at_utc)
            WHERE expires_at_utc IS NOT NULL;
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_feature_recent
            ON hnmo.player_feature_state (feature, updated_at_utc DESC, scope_id);
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_activity_item_serials
            ON hnmo.player_feature_state USING GIN (string_to_array(payload_json ->> 'itemSerials', ','))
            WHERE feature = 'activityLog.entry';
        CREATE INDEX IF NOT EXISTS ix_hnmo_pfs_activity_combat
            ON hnmo.player_feature_state ((payload_json ->> 'kind'), (payload_json ->> 'pvpMode'), updated_at_utc DESC, scope_id DESC)
            WHERE feature = 'activityLog.entry';
        CREATE TABLE IF NOT EXISTS hnmo.archived_feature_state (
            feature TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            payload_json JSONB NOT NULL,
            updated_at_utc TIMESTAMPTZ NOT NULL,
            archived_at_utc TIMESTAMPTZ NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_afs_feature_archived
            ON hnmo.archived_feature_state (feature, archived_at_utc);
        CREATE TABLE IF NOT EXISTS hnmo.chat_log (
            id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            time_utc TIMESTAMPTZ NOT NULL,
            server_id INT NOT NULL,
            map_name TEXT NOT NULL,
            sender TEXT NOT NULL,
            account_id UUID NOT NULL,
            kind INT NOT NULL,
            receiver TEXT NULL,
            text TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_chat_log_time_utc ON hnmo.chat_log (time_utc);
        CREATE TABLE IF NOT EXISTS hnmo.shared_plugin_setting (
            type_id UUID PRIMARY KEY,
            is_active BOOLEAN NOT NULL,
            custom_configuration TEXT NULL,
            updated_utc TIMESTAMPTZ NOT NULL
        );
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'account') THEN
                GRANT USAGE ON SCHEMA hnmo TO account;
                GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE hnmo.player_feature_state TO account;
            END IF;
        END
        $$;
        """;

    /// <summary>
    /// Isolated sub-block that attempts to create <c>ix_account_login_name_lower</c> while catching
    /// <c>unique_violation</c> (<c>23505</c>) inside its own PL/pgSQL subtransaction so earlier DDL/GRANTs never roll back.
    /// </summary>
    internal const string AccountLoginIndexSubBlockSql = """
        DO $$
        BEGIN
            IF to_regclass('data."Account"') IS NOT NULL THEN
                BEGIN
                    CREATE UNIQUE INDEX IF NOT EXISTS ix_account_login_name_lower
                        ON data."Account" (lower("LoginName"))
                        WHERE NOT "IsTemplate" AND NOT "IsBot";
                EXCEPTION WHEN unique_violation THEN
                    NULL;
                END;
            END IF;
        END
        $$;
        """;

    private const string MaintenanceDatabase = "postgres";

    /// <summary>The longest name PostgreSQL stores for a database (NAMEDATALEN - 1).</summary>
    private const int MaxIdentifierBytes = 63;

    /// <summary>The comment on an <c>_old_</c> copy which the cleanup must never drop, because it's not certain that its data exists elsewhere.</summary>
    private const string KeepSnapshotCopyComment = "hnmo:keep";

    private static readonly IReadOnlyList<NameIndexTarget> NameIndexTargets =
    [
        new(
            Scope: "Account",
            Schema: "data",
            TableName: "Account",
            QualifiedTable: "data.\"Account\"",
            ColumnName: "LoginName",
            IndexName: AccountLoginLowerIndexName,
            WhereFilter: "NOT \"IsTemplate\" AND NOT \"IsBot\""),
        new(
            Scope: "Character",
            Schema: "data",
            TableName: "Character",
            QualifiedTable: "data.\"Character\"",
            ColumnName: "Name",
            IndexName: CharacterNameLowerIndexName,
            WhereFilter: null),
        new(
            Scope: "Guild",
            Schema: "guild",
            TableName: "Guild",
            QualifiedTable: "guild.\"Guild\"",
            ColumnName: "Name",
            IndexName: GuildNameLowerIndexName,
            WhereFilter: null),
    ];
    private static readonly ConcurrentDictionary<string, byte> EnsuredSharedSchema = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim ProcessGate = new(1, 1);

    /// <summary>Computes a stable 64-bit advisory lock key for the target PostgreSQL database matching <see cref="DatabaseMigrationLockKey.MigrationPurpose"/>.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <returns>A deterministic big-endian 64-bit key scoped to the normalized host, port, and database name.</returns>
    public static long ComputeAdvisoryLockKey(string connectionString)
        => DatabaseMigrationLockKey.Compute(connectionString, DatabaseMigrationLockKey.MigrationPurpose);

    /// <summary>Computes a stable 64-bit advisory lock key for one purpose on the target PostgreSQL database.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="purpose">The purpose (for example <see cref="DatabaseMigrationLockKey.MigrationPurpose"/>).</param>
    /// <returns>A deterministic big-endian 64-bit key scoped to the purpose and normalized host, port, and database name.</returns>
    public static long ComputeAdvisoryLockKey(string connectionString, string purpose)
        => DatabaseMigrationLockKey.Compute(connectionString, purpose);

    /// <summary>Executes <paramref name="action"/> while holding the shared database migration advisory lock (<see cref="DatabaseMigrationLockKey.MigrationPurpose"/>).</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="action">The bootstrap action to run under the lock.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task WithDatabaseBootstrapLockAsync(
        string connectionString,
        Func<NpgsqlConnection, Task> action,
        CancellationToken cancellationToken = default)
        => WithDatabaseBootstrapLockAsync(connectionString, action, logger: null, cancellationToken);

    /// <summary>Executes <paramref name="action"/> while holding the shared database migration advisory lock, after recovering an interrupted snapshot swap.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="action">The bootstrap action to run under the lock.</param>
    /// <param name="logger">Optional logger used for crash-recovery and leftover snapshot cleanup diagnostics.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="recoverInterruptedSwap">
    /// <see langword="false"/> only when the live database was deleted on purpose, so that a leftover copy isn't put in its place.
    /// </param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static async Task WithDatabaseBootstrapLockAsync(
        string connectionString,
        Func<NpgsqlConnection, Task> action,
        ILogger? logger,
        CancellationToken cancellationToken = default,
        bool recoverInterruptedSwap = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(action);

        await ProcessGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Hold the advisory lock on the maintenance database (matching DatabaseSnapshotService and AdminUserRepository)
            // because pg_advisory_lock(bigint) is scoped to the connected database OID; then open/create the target DB inside it.
            await DatabaseMigrationLockKey.WithLockAsync(
                connectionString,
                DatabaseMigrationLockKey.MigrationPurpose,
                async maintenanceConn =>
                {
                    if (recoverInterruptedSwap)
                    {
                        // Before the target is opened: a missing live database must not be replaced by an empty one while its data is in a copy.
                        await RecoverInterruptedSwapLockedAsync(maintenanceConn, connectionString, logger, cancellationToken).ConfigureAwait(false);
                    }

                    await using var targetConn = await OpenCreatingDatabaseAsync(
                        connectionString,
                        static (c, ct) => c.OpenAsync(ct),
                        CreateDatabaseAsync,
                        cancellationToken).ConfigureAwait(false);
                    await CleanupStaleSnapshotDatabasesForConnectionStringAsync(connectionString, logger, cancellationToken).ConfigureAwait(false);
                    await action(targetConn).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    /// <summary>Ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    public static void EnsureSharedSchema(string connectionString)
        => EnsureSharedSchema(connectionString, null);

    /// <summary>All non-EF runtime shared/store tables created during owner bootstrap so runtime stores check read-only.</summary>
    internal static readonly string[] SharedRuntimeTableNames =
    [
        "hnmo.player_feature_state",
        "hnmo.archived_feature_state",
        "hnmo.chat_log",
        "hnmo.shared_plugin_setting",
        "hnmo.item_origin",
        "hnmo.item_trace_event",
        "hnmo.item_trace_meta",
        "data.\"GiftItemTag\"",
        "data.\"GmCommandLog\"",
        "hnmo.item_auctions",
        "hnmo.item_auction_bids",
        "hnmo.item_auction_deliveries",
        "hnmo.item_auction_payouts",
        "public.hnmo_login_ticket",
        "hnmo.one_time_job",
        "data.\"HnmoArenaAccount\"",
        "data.\"HnmoArenaPurchase\"",
        "data.\"HnmoArenaSchedule\"",
        "data.\"HnmoArenaGuildXp\"",
        "data.\"HnmoArenaGuildMember\"",
        "data.\"HnmoOnlinePlayer\"",
        "data.\"HnmoLicensedLogin\"",
        "data.\"HnmoSeasonLogin\"",
        "data.\"HnmoCrossWhisper\"",
    ];

    /// <summary>The <c>admin</c> RBAC tables created during owner admin bootstrap.</summary>
    internal static readonly string[] AdminRbacTableNames =
    [
        "admin.\"AdminUser\"",
        "admin.\"Role\"",
        "admin.\"RoleGrant\"",
        "admin.\"UserRole\"",
        "admin.\"KeyRole\"",
    ];

    private const string CanCreateSchemaObjectsSql = """
        SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper)
            OR has_database_privilege(current_user, current_database(), 'CREATE')
            OR (
                NOT EXISTS (
                    SELECT 1 FROM unnest(@schemas) AS s
                    WHERE NOT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = s))
                AND COALESCE(
                    (SELECT bool_and(has_schema_privilege(current_user, s, 'CREATE')) FROM unnest(@schemas) AS s),
                    false));
        """;

    private const int RuntimeDdlAdvisoryLockKey = 724819203;

    /// <summary>Ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="logger">Optional logger used to record count-only warnings if pre-existing case-duplicate logins defer index creation.</param>
    public static void EnsureSharedSchema(string connectionString, ILogger? logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var cacheKey = NormalizeCacheKey(connectionString);
        if (EnsuredSharedSchema.ContainsKey(cacheKey))
        {
            return;
        }

        EnsureSharedSchemaAsync(connectionString, logger, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>Asynchronously ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static Task EnsureSharedSchemaAsync(string connectionString, CancellationToken cancellationToken = default)
        => EnsureSharedSchemaAsync(connectionString, null, cancellationToken);

    /// <summary>Asynchronously ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist.</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="logger">Optional logger used to record count-only warnings if pre-existing case-duplicate logins defer index creation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task EnsureSharedSchemaAsync(string connectionString, ILogger? logger, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var cacheKey = NormalizeCacheKey(connectionString);
        if (EnsuredSharedSchema.ContainsKey(cacheKey))
        {
            return;
        }

        // Non-owner runtime logins never run DDL or take locks on the maintenance database when tables already exist.
        if (await TryVerifySharedSchemaReadyReadOnlyAsync(connectionString, cacheKey, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await WithDatabaseBootstrapLockAsync(
            connectionString,
            conn => EnsureSharedSchemaUnlockedAsync(conn, connectionString, logger, cancellationToken),
            logger,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Read-only check whether all specified <paramref name="regclasses"/> already exist in the connected database.</summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="regclasses">Schema-qualified table names passed to <c>to_regclass</c>.</param>
    /// <returns><see langword="true"/> when every table exists.</returns>
    internal static bool AreTablesPresent(NpgsqlConnection conn, params string[] regclasses)
    {
        if (regclasses.Length == 0)
        {
            return true;
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(bool_and(to_regclass(t) IS NOT NULL), true) FROM unnest(@tables) AS t;";
        cmd.Parameters.AddWithValue("tables", regclasses);
        return cmd.ExecuteScalar() is true;
    }

    /// <summary>Asynchronously checks (read-only) whether all specified <paramref name="regclasses"/> already exist.</summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="regclasses">Schema-qualified table names passed to <c>to_regclass</c>.</param>
    /// <returns><see langword="true"/> when every table exists.</returns>
    internal static async Task<bool> AreTablesPresentAsync(NpgsqlConnection conn, CancellationToken cancellationToken, params string[] regclasses)
    {
        if (regclasses.Length == 0)
        {
            return true;
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(bool_and(to_regclass(t) IS NOT NULL), true) FROM unnest(@tables) AS t;";
        cmd.Parameters.AddWithValue("tables", regclasses);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Checks whether the current login can create schemas/tables for <paramref name="schemas"/>.</summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="schemas">Schemas that DDL would create or modify.</param>
    /// <returns><see langword="true"/> when the login is permitted to create objects.</returns>
    internal static bool CanCreateSchemaObjects(NpgsqlConnection conn, params string[] schemas)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = CanCreateSchemaObjectsSql;
        cmd.Parameters.AddWithValue("schemas", schemas);
        return cmd.ExecuteScalar() is true;
    }

    /// <summary>Asynchronously checks whether the current login can create schemas/tables for <paramref name="schemas"/>.</summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="schemas">Schemas that DDL would create or modify.</param>
    /// <returns><see langword="true"/> when the login is permitted to create objects.</returns>
    internal static async Task<bool> CanCreateSchemaObjectsAsync(NpgsqlConnection conn, CancellationToken cancellationToken, params string[] schemas)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = CanCreateSchemaObjectsSql;
        cmd.Parameters.AddWithValue("schemas", schemas);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// Verifies runtime tables read-only via <c>to_regclass</c>. When already created by owner bootstrap, zero DDL runs.
    /// When missing, creates them under the DDL advisory lock only if the connected login has create privileges;
    /// otherwise throws before attempting forbidden DDL.
    /// </summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="regclasses">Required table names.</param>
    /// <param name="schemas">Schemas touched if creation runs.</param>
    /// <param name="ddlSql">Idempotent creation SQL when missing and allowed.</param>
    internal static void EnsureRuntimeTables(NpgsqlConnection conn, string[] regclasses, string[] schemas, string ddlSql)
    {
        if (AreTablesPresent(conn, regclasses))
        {
            return;
        }

        if (!CanCreateSchemaObjects(conn, schemas))
        {
            throw new InvalidOperationException(
                $"Required PostgreSQL table(s) ({string.Join(", ", regclasses)}) do not exist and login '{conn.UserName}' is not permitted to create them. Run owner database bootstrap first.");
        }

        using var tx = conn.BeginTransaction();
        using (var lockCmd = new NpgsqlCommand($"SELECT pg_advisory_xact_lock({RuntimeDdlAdvisoryLockKey});", conn, tx))
        {
            lockCmd.ExecuteNonQuery();
        }

        using (var cmd = new NpgsqlCommand(ddlSql, conn, tx))
        {
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>
    /// Asynchronously verifies runtime tables read-only via <c>to_regclass</c>, creating them only when missing and permitted.
    /// </summary>
    /// <param name="conn">Open PostgreSQL connection.</param>
    /// <param name="regclasses">Required table names.</param>
    /// <param name="schemas">Schemas touched if creation runs.</param>
    /// <param name="ddlSql">Idempotent creation SQL when missing and allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async Task EnsureRuntimeTablesAsync(
        NpgsqlConnection conn,
        string[] regclasses,
        string[] schemas,
        string ddlSql,
        CancellationToken cancellationToken)
    {
        if (await AreTablesPresentAsync(conn, cancellationToken, regclasses).ConfigureAwait(false))
        {
            return;
        }

        if (!await CanCreateSchemaObjectsAsync(conn, cancellationToken, schemas).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"Required PostgreSQL table(s) ({string.Join(", ", regclasses)}) do not exist and login '{conn.UserName}' is not permitted to create them. Run owner database bootstrap first.");
        }

        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var lockCmd = new NpgsqlCommand($"SELECT pg_advisory_xact_lock({RuntimeDdlAdvisoryLockKey});", conn, tx))
        {
            await lockCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var cmd = new NpgsqlCommand(ddlSql, conn, tx))
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Clears the in-process shared-schema cache entry for <paramref name="connectionString"/> (e.g. after database recreation).</summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    internal static void InvalidateSharedSchemaCache(string connectionString)
    {
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            EnsuredSharedSchema.TryRemove(NormalizeCacheKey(connectionString), out _);
        }
    }

    /// <summary>
    /// Ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist while the caller
    /// already holds <see cref="WithDatabaseBootstrapLockAsync"/> on <paramref name="conn"/>.
    /// </summary>
    /// <param name="conn">Open connection holding the bootstrap advisory lock.</param>
    /// <param name="connectionString">The connection string used to compute the process schema cache key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static Task EnsureSharedSchemaUnlockedAsync(
        NpgsqlConnection conn,
        string connectionString,
        CancellationToken cancellationToken = default)
        => EnsureSharedSchemaUnlockedAsync(conn, connectionString, null, cancellationToken);

    /// <summary>
    /// Ensures the shared <c>hnmo</c> schema, feature tables, indexes, and role grants exist while the caller
    /// already holds <see cref="WithDatabaseBootstrapLockAsync"/> on <paramref name="conn"/>.
    /// </summary>
    /// <param name="conn">Open connection holding the bootstrap advisory lock.</param>
    /// <param name="connectionString">The connection string used to compute the process schema cache key.</param>
    /// <param name="logger">Optional logger used to record count-only warnings if pre-existing case-duplicate logins defer index creation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task EnsureSharedSchemaUnlockedAsync(
        NpgsqlConnection conn,
        string connectionString,
        ILogger? logger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var cacheKey = NormalizeCacheKey(connectionString);
        if (EnsuredSharedSchema.ContainsKey(cacheKey))
        {
            return;
        }

        if (await IsSharedSchemaReadyAsync(conn, cancellationToken).ConfigureAwait(false))
        {
            // When tables exist, still let owner attempts install the Account login index if missing and allowed, without re-running table DDL.
            if (!await CanCreateSchemaObjectsAsync(conn, cancellationToken, "hnmo", "data", "public").ConfigureAwait(false))
            {
                EnsuredSharedSchema.TryAdd(cacheKey, 0);
                return;
            }
        }

        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = string.Join(
                Environment.NewLine,
                SharedSchemaSql,
                PostgresItemTraceStore.SchemaSql,
                PostgresGiftItemStore.EnsureTableSql,
                PostgresGmCommandLogStore.EnsureTableSql,
                PostgresItemAuctionStore.SchemaSql,
                PostgresSharedLoginTicketStore.CreateTable,
                PostgresMissedWelcomeCoins.SchemaSql,
                PostgresArenaShared.SeasonLoginSchemaSql,
                PostgresArenaShared.SchemaSql);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var indexEnsured = await EnsureAccountLoginIndexSafelyAsync(conn, tx, cacheKey, logger, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        if (indexEnsured)
        {
            EnsuredSharedSchema.TryAdd(cacheKey, 0);
        }
    }

    private static async Task<bool> TryVerifySharedSchemaReadyReadOnlyAsync(string connectionString, string cacheKey, CancellationToken cancellationToken)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (await CanCreateSchemaObjectsAsync(conn, cancellationToken, "hnmo", "data", "public").ConfigureAwait(false))
            {
                return false;
            }

            if (await IsSharedSchemaReadyAsync(conn, cancellationToken).ConfigureAwait(false))
            {
                EnsuredSharedSchema.TryAdd(cacheKey, 0);
                return true;
            }

            throw new InvalidOperationException(
                $"Shared PostgreSQL runtime tables are missing and login '{conn.UserName}' is not permitted to create them. Run owner database bootstrap first.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            // Target DB does not exist yet; WithDatabaseBootstrapLockAsync creates it as owner.
        }

        return false;
    }

    private static async Task<bool> IsSharedSchemaReadyAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(bool_and(to_regclass(t) IS NOT NULL), true)
                   AND EXISTS (
                       SELECT 1 FROM information_schema.columns
                       WHERE table_schema = 'hnmo' AND table_name = 'player_feature_state' AND column_name = 'version')
            FROM unnest(@tables) AS t;
            """;
        cmd.Parameters.AddWithValue("tables", SharedRuntimeTableNames);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// Opens a connection to the target database. When the database doesn't exist yet (SqlState 3D000, for example
    /// <c>hnmo_s9</c> on a fresh install) it is created through the maintenance database and the open is tried once more,
    /// so the bootstrap lock never stops EF's migration from creating the database.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <param name="open">Opens a connection (a seam for tests).</param>
    /// <param name="createDatabase">Creates the target database of a connection string (a seam for tests).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The open connection; the caller disposes it.</returns>
    internal static async Task<NpgsqlConnection> OpenCreatingDatabaseAsync(
        string connectionString,
        Func<NpgsqlConnection, CancellationToken, Task> open,
        Func<string, CancellationToken, Task> createDatabase,
        CancellationToken cancellationToken)
    {
        var conn = new NpgsqlConnection(connectionString);
        try
        {
            await open(conn, cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            await conn.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await createDatabase(connectionString, cancellationToken).ConfigureAwait(false);
        conn = new NpgsqlConnection(connectionString);
        try
        {
            await open(conn, cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Creates the target database of <paramref name="connectionString"/> through the maintenance database
    /// (<c>postgres</c>) with the same credentials. A database which another process created meanwhile counts as success.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static async Task CreateDatabaseAsync(string connectionString, CancellationToken cancellationToken)
    {
        var (maintenanceConnectionString, sql) = BuildCreateDatabaseCommand(connectionString);
        await using var conn = new NpgsqlConnection(maintenanceConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        try
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (IsDatabaseCreatedElsewhere(ex.SqlState))
        {
            // Another process (Season 9 and the Arena start together) created it first.
        }
    }

    /// <summary>
    /// Computes the deterministic, collision-resistant snapshot database prefix used for <c>_old_</c> and
    /// <c>_rst_</c> copies (<c>{short}_{hash8}</c>, max 26 ASCII bytes so <c>{prefix}_old_{32hex}</c> and
    /// <c>{prefix}_rst_{32hex}</c> always stay within PostgreSQL's 63-byte identifier limit).
    /// </summary>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns>The prefix used for temporary snapshot databases.</returns>
    internal static string GetSnapshotPrefix(string targetDatabase) => SnapshotCopyNames.GetPrefix(targetDatabase);

    /// <summary>Returns whether <paramref name="candidateDatabase"/> is an <c>_old_</c> backup copy belonging to <paramref name="targetDatabase"/>.</summary>
    /// <param name="candidateDatabase">The candidate database name.</param>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns><c>true</c> if the candidate matches <c>{prefix}_old_{32-hex}</c>; otherwise <c>false</c>.</returns>
    internal static bool IsOldSnapshotDatabaseForTarget(string candidateDatabase, string targetDatabase)
        => MatchesSnapshotPattern(candidateDatabase, targetDatabase, "old");

    /// <summary>Returns whether <paramref name="candidateDatabase"/> is a <c>_rst_</c> staging copy belonging to <paramref name="targetDatabase"/>.</summary>
    /// <param name="candidateDatabase">The candidate database name.</param>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns><c>true</c> if the candidate matches <c>{prefix}_rst_{32-hex}</c>; otherwise <c>false</c>.</returns>
    internal static bool IsStagingSnapshotDatabaseForTarget(string candidateDatabase, string targetDatabase)
        => MatchesSnapshotPattern(candidateDatabase, targetDatabase, "rst");

    private static bool MatchesSnapshotPattern(string candidateDatabase, string targetDatabase, string kind)
    {
        var hashedPrefix = GetSnapshotPrefix(targetDatabase);
        return Regex.IsMatch(candidateDatabase, $"^{Regex.Escape(hashedPrefix)}_{kind}_[0-9a-f]{{32}}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// Creates the names of the two copies of one snapshot restore. Both share the same identifier: as long as the
    /// <c>_rst_</c> copy exists next to its <c>_old_</c> copy, the swap wasn't finished and the <c>_old_</c> copy holds the
    /// data of the live database (see <see cref="IsPartOfUnfinishedSwap"/>).
    /// </summary>
    /// <param name="targetDatabase">The target live database name.</param>
    /// <returns>The names of the staging (<c>_rst_</c>) and of the backup (<c>_old_</c>) database.</returns>
    internal static (string StagingDatabase, string BackupDatabase) CreateSnapshotCopyNames(string? targetDatabase)
    {
        if (string.IsNullOrWhiteSpace(targetDatabase))
        {
            throw new InvalidOperationException("The target connection string does not specify a database name.");
        }

        if (string.Equals(targetDatabase, MaintenanceDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to restore a snapshot over the maintenance database '{MaintenanceDatabase}'.");
        }

        var prefix = GetSnapshotPrefix(targetDatabase);
        var swapId = Guid.NewGuid().ToString("N");
        var (staging, backup) = ($"{prefix}_rst_{swapId}", $"{prefix}_old_{swapId}");
        if (Encoding.UTF8.GetByteCount(targetDatabase) > MaxIdentifierBytes || Encoding.UTF8.GetByteCount(staging) > MaxIdentifierBytes)
        {
            // PostgreSQL would silently shorten the name, and the copies wouldn't be found again.
            throw new InvalidOperationException($"The name of database '{targetDatabase}' is too long to restore a snapshot (PostgreSQL allows {MaxIdentifierBytes} bytes).");
        }

        return (staging, backup);
    }

    /// <summary>Returns whether both the <c>_rst_</c> and the <c>_old_</c> copy of the same restore exist, so its swap was never finished.</summary>
    /// <param name="snapshotDatabase">The name of one of the copies.</param>
    /// <param name="existingCopies">The names of all copies of the target database.</param>
    /// <returns><c>true</c>, if the copy belongs to an unfinished swap; otherwise <c>false</c>.</returns>
    internal static bool IsPartOfUnfinishedSwap(string snapshotDatabase, IReadOnlyCollection<string> existingCopies)
    {
        const int IdLength = 32;
        const int MarkerLength = 5; // "_rst_" or "_old_"
        var prefix = snapshotDatabase[..^(IdLength + MarkerLength)];
        var id = snapshotDatabase[^IdLength..];
        return existingCopies.Contains($"{prefix}_rst_{id}", StringComparer.OrdinalIgnoreCase)
            && existingCopies.Contains($"{prefix}_old_{id}", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Recovers a snapshot swap of <see cref="DatabaseSnapshotService"/> which was interrupted at any point, under the
    /// migration lock of the target database:
    /// <list type="bullet">
    ///   <item><description>The live database still has its name, but refuses connections: they are allowed again.</description></item>
    ///   <item><description>The live database is missing, or was only created empty meanwhile (e.g. by the launcher): the <c>_old_</c> copy is renamed back.</description></item>
    ///   <item><description>The restored database is already live: nothing to do here; <see cref="CleanupStaleSnapshotDatabasesAsync"/> removes the copy.</description></item>
    /// </list>
    /// </summary>
    /// <param name="connectionString">The target database connection string.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the target database was recovered from an <c>_old_</c> copy; otherwise <c>false</c>.</returns>
    public static async Task<bool> RecoverInterruptedSwapIfMissingAsync(
        string? connectionString,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString) || GetRecoverableDatabaseName(connectionString) is null)
        {
            return false;
        }

        // The lock makes sure that a swap which is still running in another process isn't taken for an interrupted one.
        var recovered = false;
        await DatabaseMigrationLockKey.WithLockAsync(
            connectionString,
            DatabaseMigrationLockKey.MigrationPurpose,
            async conn => recovered = await RecoverInterruptedSwapLockedAsync(conn, connectionString, logger, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        return recovered;
    }

    private static async Task<bool> RecoverInterruptedSwapLockedAsync(
        NpgsqlConnection conn,
        string connectionString,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        if (GetRecoverableDatabaseName(connectionString) is not { } targetDatabase)
        {
            return false;
        }

        // The launcher creates a missing database without our lock. When that happens between the check and the rename,
        // the state is looked at again.
        const int MaxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var liveAllowsConnections = await GetAllowConnectionsAsync(conn, targetDatabase, cancellationToken).ConfigureAwait(false);
            if (liveAllowsConnections is false)
            {
                await SetAllowConnectionsAsync(conn, targetDatabase, true, cancellationToken).ConfigureAwait(false);
                logger?.LogWarning(
                    "Database '{TargetDatabase}' refused connections after an interrupted snapshot restore; it accepts them again. (Cơ sở dữ liệu '{TargetDatabaseVi}' từ chối kết nối sau khi quá trình khôi phục snapshot bị gián đoạn; hiện đã chấp nhận kết nối trở lại.)",
                    targetDatabase,
                    targetDatabase);
            }

            var copies = await FindMatchingSnapshotDatabasesAsync(conn, targetDatabase, cancellationToken).ConfigureAwait(false);
            var oldDatabases = copies.Where(name => IsOldSnapshotDatabaseForTarget(name, targetDatabase)).ToList();
            if (oldDatabases.Count == 0
                || (liveAllowsConnections is not null && !await IsDatabaseEmptyAsync(connectionString, cancellationToken).ConfigureAwait(false)))
            {
                return false;
            }

            // The copy of an unfinished swap is certainly the live data. Otherwise, the newest one is the best guess.
            var unfinished = oldDatabases.Find(name => IsPartOfUnfinishedSwap(name, copies));
            var backupToRestore = unfinished ?? oldDatabases[0];
            NpgsqlConnection.ClearAllPools();
            try
            {
                if (liveAllowsConnections is not null)
                {
                    // An empty database took the name. It's moved out of the way, not dropped, and cleaned up as a leftover later.
                    var (emptyDatabase, _) = CreateSnapshotCopyNames(targetDatabase);
                    await SetAllowConnectionsAsync(conn, targetDatabase, false, cancellationToken).ConfigureAwait(false);
                    await RenameDatabaseAsync(conn, targetDatabase, emptyDatabase, cancellationToken).ConfigureAwait(false);
                }

                await RenameDatabaseAsync(conn, backupToRestore, targetDatabase, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (attempt < MaxAttempts && ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.InvalidCatalogName)
            {
                continue;
            }

            await SetAllowConnectionsAsync(conn, targetDatabase, true, cancellationToken).ConfigureAwait(false);
            if (await IsMarkedToKeepAsync(conn, targetDatabase, cancellationToken).ConfigureAwait(false))
            {
                // It's the live database again; its next copy is an ordinary one.
                await ExecuteNonQueryAsync(conn, $"COMMENT ON DATABASE {QuoteIdentifier(targetDatabase)} IS NULL;", cancellationToken).ConfigureAwait(false);
            }

            InvalidateSharedSchemaCache(connectionString);
            DatabaseRecoveryHealth.RecordCrashRecovery(targetDatabase, backupToRestore);
            logger?.LogWarning(
                "Recovered database '{TargetDatabase}' from backup copy '{BackupDatabase}' after an interrupted snapshot restore; original data was preserved. (Đã khôi phục cơ sở dữ liệu '{TargetDatabaseVi}' từ bản sao '{BackupDatabaseVi}' sau khi quá trình khôi phục snapshot bị gián đoạn; dữ liệu gốc đã được giữ nguyên.)",
                targetDatabase,
                backupToRestore,
                targetDatabase,
                backupToRestore);

            if (unfinished is null && oldDatabases.Count > 1)
            {
                foreach (var keptCopy in oldDatabases.Skip(1))
                {
                    await ExecuteNonQueryAsync(conn, $"COMMENT ON DATABASE {QuoteIdentifier(keptCopy)} IS '{KeepSnapshotCopyComment}';", cancellationToken).ConfigureAwait(false);
                }

                var keptCopies = string.Join(", ", oldDatabases.Skip(1));
                logger?.LogWarning(
                    "Several old copies of database '{TargetDatabase}' exist and the newest one was used. The others are kept and not deleted automatically: {KeptCopies}. (Có nhiều bản sao cũ của cơ sở dữ liệu '{TargetDatabaseVi}' và bản mới nhất đã được dùng. Các bản còn lại được giữ và không tự động xóa: {KeptCopiesVi}.)",
                    targetDatabase,
                    keptCopies,
                    targetDatabase,
                    keptCopies);
            }

            return true;
        }
    }

    /// <summary>
    /// Best-effort cleanup of leftover <c>_old_</c> and stale <c>_rst_</c> snapshot databases for
    /// <paramref name="targetDatabase"/> when safe: it never runs if <paramref name="targetDatabase"/> is missing or
    /// holds no migrated data, and never drops the copies of an unfinished swap or <c>_rst_</c> databases with active connections.
    /// </summary>
    /// <param name="maintenanceConnectionString">The maintenance (<c>postgres</c>) connection string.</param>
    /// <param name="targetDatabase">The live target database name.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="excludeDatabase">Optional database name to skip (e.g. one that just failed to drop).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    internal static async Task CleanupStaleSnapshotDatabasesAsync(
        string maintenanceConnectionString,
        string targetDatabase,
        ILogger? logger = null,
        string? excludeDatabase = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(maintenanceConnectionString) || string.IsNullOrWhiteSpace(targetDatabase))
        {
            return;
        }

        try
        {
            var unpooledMaint = new NpgsqlConnectionStringBuilder(maintenanceConnectionString)
            {
                Database = MaintenanceDatabase,
                Pooling = false,
            }.ConnectionString;

            await using var conn = new NpgsqlConnection(unpooledMaint);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            // Safety invariant: never drop _old_ unless the live target database exists!
            if (!await MaintenanceDatabaseExistsAsync(conn, targetDatabase, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            var candidates = await FindMatchingSnapshotDatabasesAsync(conn, targetDatabase, cancellationToken).ConfigureAwait(false);
            if (candidates.Count == 0)
            {
                return;
            }

            // An existing live database isn't enough: it could be an empty one which was created in place of the real one.
            var targetConnectionString = new NpgsqlConnectionStringBuilder(maintenanceConnectionString) { Database = targetDatabase }.ConnectionString;
            if (!await HasAppliedMigrationsAsync(targetConnectionString, cancellationToken).ConfigureAwait(false))
            {
                logger?.LogWarning(
                    "Database '{TargetDatabase}' holds no data yet, so its snapshot copies are kept: {KeptCopies}. (Cơ sở dữ liệu '{TargetDatabaseVi}' chưa có dữ liệu nên các bản sao snapshot được giữ lại: {KeptCopiesVi}.)",
                    targetDatabase,
                    string.Join(", ", candidates),
                    targetDatabase,
                    string.Join(", ", candidates));
                return;
            }

            foreach (var candidate in candidates)
            {
                if (!string.IsNullOrEmpty(excludeDatabase)
                    && string.Equals(candidate, excludeDatabase, StringComparison.Ordinal))
                {
                    continue;
                }

                var isOld = IsOldSnapshotDatabaseForTarget(candidate, targetDatabase);
                var isStaging = !isOld && IsStagingSnapshotDatabaseForTarget(candidate, targetDatabase);
                if (!isOld && !isStaging)
                {
                    continue;
                }

                if (IsPartOfUnfinishedSwap(candidate, candidates))
                {
                    logger?.LogWarning(
                        "Snapshot copy '{CandidateDatabase}' of '{TargetDatabase}' belongs to an unfinished restore and may hold its only data; it is kept. (Bản sao snapshot '{CandidateDatabaseVi}' của '{TargetDatabaseVi}' thuộc một lần khôi phục chưa hoàn tất và có thể chứa dữ liệu duy nhất; bản sao được giữ lại.)",
                        candidate,
                        targetDatabase,
                        candidate,
                        targetDatabase);
                    continue;
                }

                if (isOld && await IsMarkedToKeepAsync(conn, candidate, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                if (isStaging && await HasActiveConnectionsAsync(conn, candidate, cancellationToken).ConfigureAwait(false))
                {
                    // Another restore may be actively populating this staging database.
                    continue;
                }

                try
                {
                    await TerminateMaintenanceConnectionsAsync(conn, candidate, cancellationToken).ConfigureAwait(false);
                    await ExecuteNonQueryAsync(
                        conn,
                        $"DROP DATABASE IF EXISTS {QuoteIdentifier(candidate)};",
                        cancellationToken).ConfigureAwait(false);

                    if (isOld)
                    {
                        DatabaseRecoveryHealth.ClearPendingOldDatabaseCleanup(candidate);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    logger?.LogWarning(
                        ex,
                        "Could not clean up leftover snapshot database '{CandidateDatabase}' for '{TargetDatabase}'; will retry later. (Chưa thể dọn dẹp bản sao snapshot thừa '{CandidateDatabaseVi}' của '{TargetDatabaseVi}'; sẽ thử lại sau.)",
                        candidate,
                        targetDatabase,
                        candidate,
                        targetDatabase);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning(
                ex,
                "Best-effort cleanup of leftover snapshot databases for '{TargetDatabase}' failed.",
                targetDatabase);
        }
    }

    /// <summary>Builds the maintenance connection string and the <c>CREATE DATABASE</c> command for a target database.</summary>
    /// <param name="connectionString">The Npgsql connection string of the target database.</param>
    /// <returns>The connection string of the maintenance database and the command, with the name quoted as an identifier.</returns>
    internal static (string MaintenanceConnectionString, string Sql) BuildCreateDatabaseCommand(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database;
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("The connection string names no database.", nameof(connectionString));
        }

        if (string.Equals(database, MaintenanceDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The maintenance database itself doesn't exist.");
        }

        builder.Database = MaintenanceDatabase;
        builder.Pooling = false;
        return (builder.ConnectionString, $"CREATE DATABASE \"{database.Replace("\"", "\"\"", StringComparison.Ordinal)}\";");
    }

    /// <summary>Whether a <c>CREATE DATABASE</c> error means the database exists now (42P04, or 23505 when two creates race in the catalog).</summary>
    /// <param name="sqlState">The SqlState of the error.</param>
    /// <returns><c>true</c> if the database exists.</returns>
    internal static bool IsDatabaseCreatedElsewhere(string? sqlState)
        => sqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation;

    /// <summary>
    /// Ensures the case-insensitive unique name indexes exist on <c>data."Account"</c> (excluding templates and bots),
    /// <c>data."Character"</c>, and <c>guild."Guild"</c>. Acquires the session-level bootstrap advisory lock, executes all DDL
    /// <c>CONCURRENTLY</c> outside any transaction, drops leftover <c>INVALID</c> indexes before retrying, and records any
    /// blocking duplicates cleanly into <see cref="NameDuplicateReportStore"/> and <c>hnmo.player_feature_state</c> without crashing startup.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="logger">An optional logger for warning diagnostics when duplicates or invalid indexes are found.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The duplicate scan report (empty <see cref="CaseInsensitiveNameDuplicateReport.Issues"/> when clean).</returns>
    public static async Task<CaseInsensitiveNameDuplicateReport> EnsureCaseInsensitiveNameIndexesAsync(
        string connectionString,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        CaseInsensitiveNameDuplicateReport? report = null;
        await WithDatabaseBootstrapLockAsync(
            connectionString,
            async _ =>
            {
                report = await EnsureCaseInsensitiveNameIndexesLockedAsync(connectionString, logger, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        return report!;
    }

    /// <summary>
    /// Reads the latest duplicate-name diagnostic report for <paramref name="connectionString"/> from durable PostgreSQL storage
    /// (falling back to the in-process report cache). Returns <c>null</c> when clean or unavailable.
    /// </summary>
    /// <param name="connectionString">The Npgsql connection string.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The active duplicate report, or <c>null</c> when no duplicates exist.</returns>
    public static async Task<CaseInsensitiveNameDuplicateReport?> GetDuplicateReportAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var key = NormalizeCacheKey(connectionString);
        try
        {
            await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (await TableExistsAsync(conn, "hnmo.player_feature_state", cancellationToken).ConfigureAwait(false))
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT payload_json::text FROM hnmo.player_feature_state WHERE feature = @f AND scope_id = @s LIMIT 1;";
                cmd.Parameters.AddWithValue("f", NameDuplicateReportStore.FeatureKey);
                cmd.Parameters.AddWithValue("s", NameDuplicateReportStore.ScopeId);
                if (await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string json
                    && NameDuplicateReportStore.Deserialize(json) is { Issues.Count: > 0 } stored)
                {
                    return stored;
                }

                return null;
            }
        }
        catch (PostgresException)
        {
        }

        return NameDuplicateReportStore.TryGet(key);
    }

    /// <summary>Clears the in-process schema cache and test conflict state (used by tests after recreating a database).</summary>
    internal static void ResetCacheForTests()
    {
        EnsuredSharedSchema.Clear();
        SharedAccountHealth.ClearAllLoginCaseConflicts();
        NameDuplicateReportStore.ClearAll();
        DatabaseRecoveryHealth.ClearAll();
    }

    private static async Task CleanupStaleSnapshotDatabasesForConnectionStringAsync(
        string connectionString,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        if (GetRecoverableDatabaseName(connectionString) is not { } targetDatabase)
        {
            return;
        }

        var maintenanceConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = MaintenanceDatabase,
            Pooling = false,
        }.ConnectionString;

        await CleanupStaleSnapshotDatabasesAsync(maintenanceConnectionString, targetDatabase, logger, excludeDatabase: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the database name of a connection string, if it's one which can have snapshot copies (not the maintenance database).</summary>
    private static string? GetRecoverableDatabaseName(string connectionString)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        return string.IsNullOrWhiteSpace(database) || string.Equals(database, MaintenanceDatabase, StringComparison.Ordinal) ? null : database;
    }

    /// <summary>Whether the database accepts connections; <see langword="null"/>, if it doesn't exist.</summary>
    private static async Task<bool?> GetAllowConnectionsAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT datallowconn FROM pg_database WHERE datname = @name;";
        cmd.Parameters.AddWithValue("name", databaseName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as bool?;
    }

    private static Task SetAllowConnectionsAsync(NpgsqlConnection conn, string databaseName, bool allow, CancellationToken cancellationToken)
        => ExecuteNonQueryAsync(conn, $"ALTER DATABASE {QuoteIdentifier(databaseName)} WITH ALLOW_CONNECTIONS {(allow ? "true" : "false")};", cancellationToken);

    private static async Task RenameDatabaseAsync(NpgsqlConnection conn, string databaseName, string newName, CancellationToken cancellationToken)
    {
        await TerminateMaintenanceConnectionsAsync(conn, databaseName, cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryAsync(conn, $"ALTER DATABASE {QuoteIdentifier(databaseName)} RENAME TO {QuoteIdentifier(newName)};", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the database has no table at all. Reads the catalog, so tables without access rights count, too.</summary>
    private static async Task<bool> IsDatabaseEmptyAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT NOT EXISTS (SELECT 1 FROM pg_catalog.pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema'));";
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Whether the database was set up by the game server, so it isn't just an empty placeholder.</summary>
    private static async Task<bool> HasAppliedMigrationsAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (!await TableExistsAsync(conn, "public.\"__EFMigrationsHistory\"", cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM public.\"__EFMigrationsHistory\");";
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> IsMarkedToKeepAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = @name;";
        cmd.Parameters.AddWithValue("name", databaseName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is KeepSnapshotCopyComment;
    }

    private static async Task<bool> MaintenanceDatabaseExistsAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name;";
        cmd.Parameters.AddWithValue("name", databaseName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private static async Task<List<string>> FindMatchingSnapshotDatabasesAsync(
        NpgsqlConnection conn,
        string targetDatabase,
        CancellationToken cancellationToken)
    {
        static string EscapeLike(string value)
            => value
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);

        var hashedPattern = EscapeLike(GetSnapshotPrefix(targetDatabase)) + "\\_%";

        var result = new List<string>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT datname
            FROM pg_database
            WHERE datname LIKE @hashedPattern ESCAPE '\'
              AND datname <> @target
            ORDER BY oid DESC;
            """;
        cmd.Parameters.AddWithValue("hashedPattern", hashedPattern);
        cmd.Parameters.AddWithValue("target", targetDatabase);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            if (IsOldSnapshotDatabaseForTarget(name, targetDatabase) || IsStagingSnapshotDatabaseForTarget(name, targetDatabase))
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>Whether a client is connected. Background workers such as autovacuum come and go on their own and don't count.</summary>
    private static async Task<bool> HasActiveConnectionsAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_stat_activity
                WHERE datname = @name
                  AND pid <> pg_backend_pid()
                  AND backend_type = 'client backend'
            );
            """;
        cmd.Parameters.AddWithValue("name", databaseName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task TerminateMaintenanceConnectionsAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid();";
        cmd.Parameters.AddWithValue("name", databaseName);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Quotes a name, so that it can be used as an identifier in a SQL statement.</summary>
    /// <param name="identifier">The name.</param>
    /// <returns>The quoted name.</returns>
    internal static string QuoteIdentifier(string identifier)
        => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static async Task<CaseInsensitiveNameDuplicateReport> EnsureCaseInsensitiveNameIndexesLockedAsync(
        string connectionString,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        // Use an unpooled dedicated connection with no explicit transaction so DROP/CREATE INDEX CONCURRENTLY never
        // runs inside a transaction block or inherits stale pooled session state.
        var nonTxConnString = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;
        await using var conn = new NpgsqlConnection(nonTxConnString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var issues = new List<CaseInsensitiveNameDuplicateIssue>();
        foreach (var target in NameIndexTargets)
        {
            if (!await TableExistsAsync(conn, target.QualifiedTable, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (await IsIndexInvalidAsync(conn, target.Schema, target.IndexName, cancellationToken).ConfigureAwait(false))
            {
                logger?.LogWarning(
                    "Found invalid index {IndexName} on {TableName}; dropping CONCURRENTLY before retry.",
                    target.IndexName,
                    target.QualifiedTable);
                await ExecuteNonQueryAsync(
                    conn,
                    $"DROP INDEX CONCURRENTLY IF EXISTS {target.Schema}.{target.IndexName};",
                    cancellationToken).ConfigureAwait(false);
            }

            if (await IsValidUniqueIndexPresentAsync(conn, target.Schema, target.IndexName, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var issue = await ScanDuplicatesAsync(conn, target, cancellationToken).ConfigureAwait(false);
            if (issue is not null)
            {
                issues.Add(issue);
                logger?.LogWarning(
                    "Cannot create unique case-insensitive index {IndexName} on {TableName}: {GroupCount} duplicate group(s) ({RowCount} row(s)) found: {SampleKeys}.",
                    target.IndexName,
                    target.QualifiedTable,
                    issue.DuplicateGroupCount,
                    issue.ConflictingRowCount,
                    string.Join(", ", issue.Samples.Select(s => $"{s.LoweredName} (x{s.RowCount})")));
                continue;
            }

            var whereClause = target.WhereFilter is null ? string.Empty : $" WHERE {target.WhereFilter}";
            var createSql = $"CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS {target.IndexName} ON {target.QualifiedTable} (lower(\"{target.ColumnName}\")){whereClause};";
            try
            {
                await ExecuteNonQueryAsync(conn, createSql, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                if (await IsIndexInvalidAsync(conn, target.Schema, target.IndexName, cancellationToken).ConfigureAwait(false))
                {
                    await ExecuteNonQueryAsync(
                        conn,
                        $"DROP INDEX CONCURRENTLY IF EXISTS {target.Schema}.{target.IndexName};",
                        cancellationToken).ConfigureAwait(false);
                }

                var racedIssue = await ScanDuplicatesAsync(conn, target, cancellationToken).ConfigureAwait(false);
                if (racedIssue is not null)
                {
                    issues.Add(racedIssue);
                    logger?.LogWarning(
                        ex,
                        "Concurrent duplicate blocked creation of unique index {IndexName} on {TableName} ({GroupCount} group(s)).",
                        target.IndexName,
                        target.QualifiedTable,
                        racedIssue.DuplicateGroupCount);
                }
            }
        }

        var report = new CaseInsensitiveNameDuplicateReport(DateTime.UtcNow, issues);
        NameDuplicateReportStore.Record(NormalizeCacheKey(connectionString), report);
        await PersistDuplicateReportAsync(conn, report, logger, cancellationToken).ConfigureAwait(false);
        return report;
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection conn, string qualifiedTable, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT to_regclass(@name) IS NOT NULL;";
        cmd.Parameters.AddWithValue("name", qualifiedTable);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> IsIndexInvalidAsync(NpgsqlConnection conn, string schema, string indexName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_index i
                JOIN pg_class c ON c.oid = i.indexrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = @schema AND c.relname = @indexName AND NOT i.indisvalid
            );
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("indexName", indexName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> IsValidUniqueIndexPresentAsync(NpgsqlConnection conn, string schema, string indexName, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_index i
                JOIN pg_class c ON c.oid = i.indexrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = @schema AND c.relname = @indexName AND i.indisvalid AND i.indisunique
            );
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("indexName", indexName);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<CaseInsensitiveNameDuplicateIssue?> ScanDuplicatesAsync(
        NpgsqlConnection conn,
        NameIndexTarget target,
        CancellationToken cancellationToken)
    {
        var whereSql = target.WhereFilter is null ? string.Empty : $"WHERE {target.WhereFilter}";
        await using var countCmd = conn.CreateCommand();
        countCmd.CommandText = $"""
            SELECT COUNT(*)::int, COALESCE(SUM(grp.cnt), 0)::int
            FROM (
                SELECT lower("{target.ColumnName}") AS lowered, COUNT(*) AS cnt
                FROM {target.QualifiedTable}
                {whereSql}
                GROUP BY lower("{target.ColumnName}")
                HAVING COUNT(*) > 1
            ) grp;
            """;

        int groupCount = 0;
        int rowCount = 0;
        await using (var reader = await countCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                groupCount = reader.GetInt32(0);
                rowCount = reader.GetInt32(1);
            }
        }

        if (groupCount == 0)
        {
            return null;
        }

        var samples = new List<CaseInsensitiveNameDuplicateSample>();
        await using var sampleCmd = conn.CreateCommand();
        sampleCmd.CommandText = $"""
            SELECT lower("{target.ColumnName}") AS lowered, COUNT(*)::int AS cnt, array_agg(DISTINCT "{target.ColumnName}" ORDER BY "{target.ColumnName}") AS variants
            FROM {target.QualifiedTable}
            {whereSql}
            GROUP BY lower("{target.ColumnName}")
            HAVING COUNT(*) > 1
            ORDER BY COUNT(*) DESC, lowered
            LIMIT 20;
            """;
        await using (var reader = await sampleCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var lowered = await reader.GetFieldValueAsync<string>(0, cancellationToken).ConfigureAwait(false);
                var cnt = await reader.GetFieldValueAsync<int>(1, cancellationToken).ConfigureAwait(false);
                var variants = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false)
                    ? []
                    : await reader.GetFieldValueAsync<string[]>(2, cancellationToken).ConfigureAwait(false);
                samples.Add(new CaseInsensitiveNameDuplicateSample(lowered, cnt, variants));
            }
        }

        return new CaseInsensitiveNameDuplicateIssue(
            target.Scope,
            target.QualifiedTable,
            target.IndexName,
            groupCount,
            rowCount,
            samples);
    }

    private static async Task PersistDuplicateReportAsync(
        NpgsqlConnection conn,
        CaseInsensitiveNameDuplicateReport report,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!await TableExistsAsync(conn, "hnmo.player_feature_state", cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            await using var cmd = conn.CreateCommand();
            if (report.Issues.Count == 0)
            {
                cmd.CommandText = "DELETE FROM hnmo.player_feature_state WHERE feature = @f AND scope_id = @s;";
                cmd.Parameters.AddWithValue("f", NameDuplicateReportStore.FeatureKey);
                cmd.Parameters.AddWithValue("s", NameDuplicateReportStore.ScopeId);
            }
            else
            {
                cmd.CommandText = """
                    INSERT INTO hnmo.player_feature_state (feature, scope_id, payload_json, updated_at_utc, expires_at_utc)
                    VALUES (@f, @s, @p::jsonb, @u, NULL)
                    ON CONFLICT (feature, scope_id) DO UPDATE
                    SET payload_json = EXCLUDED.payload_json,
                        updated_at_utc = EXCLUDED.updated_at_utc;
                    """;
                cmd.Parameters.AddWithValue("f", NameDuplicateReportStore.FeatureKey);
                cmd.Parameters.AddWithValue("s", NameDuplicateReportStore.ScopeId);
                cmd.Parameters.AddWithValue("p", NameDuplicateReportStore.Serialize(report));
                cmd.Parameters.AddWithValue("u", DateTime.UtcNow);
            }

            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex)
        {
            logger?.LogWarning(ex, "Could not persist case-insensitive duplicate name diagnostic report to hnmo.player_feature_state.");
        }
    }

    private static async Task ExecuteNonQueryAsync(NpgsqlConnection conn, string sql, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed record NameIndexTarget(
        string Scope,
        string Schema,
        string TableName,
        string QualifiedTable,
        string ColumnName,
        string IndexName,
        string? WhereFilter);

    private static string NormalizeCacheKey(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        return $"{(builder.Host ?? "localhost").Trim().ToLowerInvariant()}:{builder.Port}/{(builder.Database ?? string.Empty).Trim().ToLowerInvariant()}";
    }

    private static async Task<bool> EnsureAccountLoginIndexSafelyAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string cacheKey,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        await using (var tableCheck = conn.CreateCommand())
        {
            tableCheck.Transaction = tx;
            tableCheck.CommandText = """SELECT to_regclass('data."Account"') IS NOT NULL;""";
            if (await tableCheck.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return false;
            }
        }

        var (clashingLogins, groupCount) = await FindCaseDuplicateLoginsAsync(conn, tx, cancellationToken).ConfigureAwait(false);
        if (groupCount > 0)
        {
            RecordCaseConflictWarning(cacheKey, clashingLogins, groupCount, logger);
            return false;
        }

        await using (var idxCmd = conn.CreateCommand())
        {
            idxCmd.Transaction = tx;
            idxCmd.CommandText = AccountLoginIndexSubBlockSql;
            await idxCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        bool indexExists;
        await using (var idxCheck = conn.CreateCommand())
        {
            idxCheck.Transaction = tx;
            idxCheck.CommandText = """SELECT to_regclass('data.ix_account_login_name_lower') IS NOT NULL;""";
            indexExists = await idxCheck.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }

        if (indexExists)
        {
            SharedAccountHealth.ClearLoginCaseConflicts(cacheKey);
            return true;
        }

        var (raceLogins, raceGroups) = await FindCaseDuplicateLoginsAsync(conn, tx, cancellationToken).ConfigureAwait(false);
        if (raceGroups > 0)
        {
            RecordCaseConflictWarning(cacheKey, raceLogins, raceGroups, logger);
        }

        return false;
    }

    private static async Task<(List<string> ClashingLogins, int GroupCount)> FindCaseDuplicateLoginsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        CancellationToken cancellationToken)
    {
        var duplicateLowerGroups = new List<string>();
        await using (var groupCmd = conn.CreateCommand())
        {
            groupCmd.Transaction = tx;
            groupCmd.CommandText = """
                SELECT lower("LoginName")
                FROM data."Account"
                WHERE NOT "IsTemplate" AND NOT "IsBot"
                GROUP BY 1
                HAVING count(*) > 1;
                """;
            await using var reader = await groupCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
                {
                    duplicateLowerGroups.Add(reader.GetString(0));
                }
            }
        }

        if (duplicateLowerGroups.Count == 0)
        {
            return ([], 0);
        }

        var clashingLogins = new List<string>();
        await using (var namesCmd = conn.CreateCommand())
        {
            namesCmd.Transaction = tx;
            namesCmd.CommandText = """
                SELECT "LoginName"
                FROM data."Account"
                WHERE NOT "IsTemplate" AND NOT "IsBot"
                  AND lower("LoginName") = ANY(@groups)
                ORDER BY lower("LoginName"), "LoginName";
                """;
            namesCmd.Parameters.AddWithValue("groups", duplicateLowerGroups.ToArray());
            await using var reader = await namesCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
                {
                    clashingLogins.Add(reader.GetString(0));
                }
            }
        }

        return (clashingLogins, duplicateLowerGroups.Count);
    }

    private static void RecordCaseConflictWarning(
        string cacheKey,
        IReadOnlyList<string> clashingLogins,
        int groupCount,
        ILogger? logger)
    {
        SharedAccountHealth.RecordLoginCaseConflicts(cacheKey, clashingLogins, groupCount);

        // Log counts only; never emit player login names into server log files.
        logger?.LogWarning(
            "Case-insensitive login uniqueness check found {ClashingAccountCount} clashing account(s) across {ClashingGroupCount} group(s); skipped creating unique index ix_account_login_name_lower so startup continues. Rename duplicate accounts manually in Admin Panel. (Kiểm tra trùng tên đăng nhập không phân biệt hoa/thường phát hiện {ClashingAccountCountVi} tài khoản thuộc {ClashingGroupCountVi} nhóm bị trùng; tạm bỏ qua chỉ mục ix_account_login_name_lower để server tiếp tục khởi động, vui lòng đổi tên thủ công trong Trang Quản Trị.)",
            clashingLogins.Count,
            groupCount,
            clashingLogins.Count,
            groupCount);
    }
}
