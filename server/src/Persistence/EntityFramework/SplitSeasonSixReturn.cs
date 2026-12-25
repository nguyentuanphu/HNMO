// <copyright file="SplitSeasonSixReturn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Brings the Season 6.3 world back from its own database into the shared one, with everything that was played in between.
/// It's the way back of <see cref="SplitSeasonSixMigrator"/>.
/// </summary>
/// <remarks>
/// The shared database keeps what was its own in the new mode: the accounts with their passwords, states and coins, the
/// coins which are still to be paid, bans and e-mails, and its part of the activity log. All else comes from the realm's database. An account which was
/// created in the new mode has another id there, so the rows get the id of the shared account of the same name. An account
/// which was there before the move has the same id in both, also after its login name was changed.
/// Nothing is lost: both databases are kept as old copies, and an account whose shared account isn't known stops the way back.
/// </remarks>
public static class SplitSeasonSixReturn
{
    /// <summary>The columns of an account which the shared database owns in the new mode.</summary>
    private static readonly HashSet<string> SharedAccountColumns = new(StringComparer.Ordinal)
    {
        "Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "LanguageIsoCode", "ChatBanUntil", "RegistrationDate",
        "State", "WCoinC", "WCoinP", "GoblinPoints", "IsTemplate", "IsBot",
    };

    /// <summary>The feature with the login names of the accounts which the host deleted for good.</summary>
    private const string PurgedAccountsFeature = "accounts.purgedTombstones";

    /// <summary>The rows of features which the shared database owns in the new mode.</summary>
    private static readonly string SharedFeatureSql =
        "(feature IN (" + string.Join(", ", SplitSeasonSixMigrator.SharedOnlyFeatures.Select(static f => $"'{f}'"))
        + ", 'host.setupChecklist') OR feature LIKE 'moderation.%' OR feature LIKE 'website.email.%')";

    /// <summary>
    /// The rows which the Shared Host wrote since the move and Season 6.3 doesn't have, first of all its part of the activity
    /// log: they stay. An older row which Season 6.3 doesn't have was deleted there.
    /// </summary>
    private const string WrittenSinceMoveSql =
        "t.updated_at_utc > (SELECT m.started_at_utc FROM hnmo.hnmo_split_migration m WHERE m.migration_id = '" + SplitSeasonSixMigrator.MigrationId + "')";

    /// <summary>Brings the world back. All programs of the games and the admin panel have to be stopped.</summary>
    /// <param name="sharedConnectionString">The connection string of the shared database (<c>hnmo</c>).</param>
    /// <param name="realmConnectionString">The connection string of Season 6.3's own database (<c>hnmo_s6</c>).</param>
    /// <param name="saveDirectory">The package's <c>save</c> directory, or <c>null</c> to leave the files alone.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="progress">Receives the progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was brought back.</returns>
    public static async Task<SplitReturnResult> ReturnAsync(
        string sharedConnectionString,
        string realmConnectionString,
        string? saveDirectory,
        ILogger? logger = null,
        IProgress<SplitMigrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var shared = SplitSeasonSixMigrator.ToUnpooledConnectionString(sharedConnectionString);
        var realm = SplitSeasonSixMigrator.ToUnpooledConnectionString(realmConnectionString);
        var sharedDb = SplitSeasonSixMigrator.GetDatabaseName(shared, nameof(sharedConnectionString));
        var realmDb = SplitSeasonSixMigrator.GetDatabaseName(realm, nameof(realmConnectionString));

        progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Checking, 0, 0));
        if (saveDirectory is not null)
        {
            await SplitStateFiles.FinishReturnAsync(shared, saveDirectory, cancellationToken).ConfigureAwait(false);
        }

        if (!await CheckAsync(shared, realm, sharedDb, realmDb, cancellationToken).ConfigureAwait(false))
        {
            // Season 6.3 was off, so its data never moved; the host may have changed settings in the new mode all the same.
            await SharedSettingsTransfer.BringBackAsync(shared, logger, cancellationToken).ConfigureAwait(false);
            return new SplitReturnResult(false, 0, 0, null, null);
        }

        if (!await HasWorldAsync(realm, cancellationToken).ConfigureAwait(false))
        {
            // There was nothing to move, and Season 6.3 wasn't started since.
            await SharedSettingsTransfer.BringBackAsync(shared, logger, cancellationToken).ConfigureAwait(false);
            await SplitSeasonSixMigrator.RollbackAsync(shared, realm, logger, cancellationToken).ConfigureAwait(false);
            return new SplitReturnResult(true, 0, 0, null, null);
        }

        progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Preparing, 0, 0));

        // PostgreSQL refuses the copy while another program is connected, so it's also the check that nobody plays.
        var keptShared = await OldWorldDatabase.CopyAsync(shared, cancellationToken).ConfigureAwait(false);
        logger?.LogInformation("The database '{SharedDb}' is kept as '{Kept}' before Season 6.3 comes back into it.", sharedDb, keptShared);
        int tables;
        long rows;
        try
        {
            await MigrateToLatestAsync(shared, cancellationToken).ConfigureAwait(false);
            await MigrateToLatestAsync(realm, cancellationToken).ConfigureAwait(false);
            await PostgresBootstrap.EnsureSharedSchemaAsync(shared, logger, cancellationToken).ConfigureAwait(false);
            (tables, rows) = await CopyBackLockedAsync(shared, realm, sharedDb, realmDb, saveDirectory, progress, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // The copy is only needed when the shared database was changed. Without this, each try would leave one.
            if (await IsStillMovedAsync(shared).ConfigureAwait(false))
            {
                await OldWorldDatabase.TryDeleteCopyAsync(shared, keptShared, logger).ConfigureAwait(false);
            }

            throw;
        }

        // The data is back now; what follows is repeated at the next start if it is interrupted.
        if (saveDirectory is not null)
        {
            await SplitStateFiles.FinishReturnAsync(shared, saveDirectory, cancellationToken).ConfigureAwait(false);
        }

        string? keptRealm = null;
        try
        {
            keptRealm = await OldWorldDatabase.SetAsideAsync(realm, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex)
        {
            // The next move sets it aside.
            logger?.LogWarning(ex, "The database '{RealmDb}' could not be renamed; it stays as it is.", realmDb);
        }

        logger?.LogInformation("Season 6.3 is back in '{SharedDb}': {Tables} tables, {Rows} rows. Its own database is kept as '{Kept}'.", sharedDb, tables, rows, keptRealm ?? realmDb);
        return new SplitReturnResult(true, tables, rows, keptShared, keptRealm);
    }

    private static async Task<(int Tables, long Rows)> CopyBackLockedAsync(
        string shared,
        string realm,
        string sharedDb,
        string realmDb,
        string? saveDirectory,
        IProgress<SplitMigrationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var sharedConn = new NpgsqlConnection(shared);
        await using (sharedConn.ConfigureAwait(false))
        {
            await sharedConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            var lockKey = PostgresBootstrap.ComputeAdvisoryLockKey(shared, SplitSeasonSixMigrator.AdvisoryLockPurpose);
            await SplitSeasonSixMigrator.AcquireAdvisoryLockAsync(sharedConn, lockKey, cancellationToken).ConfigureAwait(false);
            try
            {
                await SharedSettingsTransfer.WriteToOtherSeasonsAsync(sharedConn, shared, cancellationToken).ConfigureAwait(false);
                return await CopyBackAsync(sharedConn, realm, sharedDb, realmDb, saveDirectory, progress, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await SplitSeasonSixMigrator.ReleaseAdvisoryLockAsync(sharedConn, lockKey).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Whether a try surely didn't write anything. A connection can also end right after the data was saved.</summary>
    private static async Task<bool> IsStillMovedAsync(string shared)
    {
        try
        {
            await using var conn = new NpgsqlConnection(shared);
            await conn.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            return await SplitSeasonSixMigrator.ReadMarkerStatusAsync(conn, CancellationToken.None).ConfigureAwait(false) == SplitSeasonSixMigrator.StatusCompleted;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or System.IO.IOException)
        {
            return false;
        }
    }

    private static async Task<bool> CheckAsync(string shared, string realm, string sharedDb, string realmDb, CancellationToken cancellationToken)
    {
        var sharedConn = await SplitSeasonSixMigrator.TryOpenAsync(shared, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The database '{sharedDb}' doesn't exist.");
        await using (sharedConn.ConfigureAwait(false))
        {
            var status = await SplitSeasonSixMigrator.ReadMarkerStatusAsync(sharedConn, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(status, SplitSeasonSixMigrator.StatusCompleted, StringComparison.Ordinal))
            {
                // The shared database is still, or again, the right one.
                return false;
            }

            await SplitSeasonSixMigrator.EnsureNoPreparedTransactionsAsync(sharedConn, sharedDb, cancellationToken).ConfigureAwait(false);
            await SplitSeasonSixMigrator.EnsureReplicationRolePrivilegeAsync(sharedConn, sharedDb, cancellationToken).ConfigureAwait(false);
        }

        var realmConn = await SplitSeasonSixMigrator.TryOpenAsync(realm, cancellationToken).ConfigureAwait(false);
        var hasWorld = realmConn is not null && await SplitSeasonSixMigrator.HasLegacyWorldAsync(realmConn, cancellationToken).ConfigureAwait(false);
        if (!hasWorld && await HasWorldAsync(shared, cancellationToken).ConfigureAwait(false))
        {
            if (realmConn is not null)
            {
                await realmConn.DisposeAsync().ConfigureAwait(false);
            }

            throw new InvalidOperationException($"The database '{realmDb}' has no world, although Season 6.3 moved into it.");
        }

        if (realmConn is null)
        {
            return true;
        }

        await using (realmConn.ConfigureAwait(false))
        {
            await SplitSeasonSixMigrator.EnsureNoPreparedTransactionsAsync(realmConn, realmDb, cancellationToken).ConfigureAwait(false);
        }

        foreach (var connectionString in new[] { shared, realm })
        {
            await using var context = new EntityDataContext { ConnectionStringOverride = connectionString };
            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var unknown = (await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(m => !known.Contains(m));
            if (unknown is not null)
            {
                throw new InvalidOperationException($"A newer HNMO version changed the database ('{unknown}'). Only that version can bring Season 6.3 back.");
            }
        }

        return true;
    }

    private static async Task<bool> HasWorldAsync(string connectionString, CancellationToken cancellationToken)
    {
        var conn = await SplitSeasonSixMigrator.TryOpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        if (conn is null)
        {
            return false;
        }

        await using (conn.ConfigureAwait(false))
        {
            return await SplitSeasonSixMigrator.HasLegacyWorldAsync(conn, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task MigrateToLatestAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new EntityDataContext { ConnectionStringOverride = connectionString };
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(int Tables, long Rows)> CopyBackAsync(
        NpgsqlConnection sharedConn,
        string realm,
        string sharedDb,
        string realmDb,
        string? saveDirectory,
        IProgress<SplitMigrationProgress>? progress,
        CancellationToken cancellationToken)
    {
        await using var realmConn = new NpgsqlConnection(realm);
        await realmConn.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var realmTx = await realmConn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await SplitSeasonSixMigrator.ExecuteNonQueryAsync(realmConn, realmTx, "SET TRANSACTION READ ONLY;", cancellationToken).ConfigureAwait(false);
        await using var tx = await sharedConn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var db = new Session(sharedConn, tx, cancellationToken);
        await db.RunAsync("SET LOCAL session_replication_role = replica;").ConfigureAwait(false);

        var tables = await StageAsync(db, realmConn, realmTx, sharedDb, realmDb, progress).ConfigureAwait(false);
        progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Comparing, tables.Count, tables.Count));
        await MapAccountsAsync(db, tables).ConfigureAwait(false);
        await StopWhenWrittenTwiceAsync(db, tables).ConfigureAwait(false);
        await DeleteOldRowsAsync(db, tables).ConfigureAwait(false);
        var rows = await InsertRowsAsync(db, tables).ConfigureAwait(false);
        await BringSharedSettingsBackAsync(db).ConfigureAwait(false);
        await DeleteLostAccountsAsync(db).ConfigureAwait(false);
        await CheckReferencesAsync(db).ConfigureAwait(false);
        await SplitSeasonSixMigrator.SyncSequencesAsync(
            sharedConn,
            tx,
            tables.Select(static t => (t.Schema, t.Name, (IReadOnlyList<string>)t.Columns.Select(static c => c.Name).ToList(), (string?)null)).ToList(),
            cancellationToken).ConfigureAwait(false);

        await db.RunAsync($"""
            UPDATE hnmo.hnmo_split_migration
            SET status = '{SplitSeasonSixMigrator.StatusRolledBack}', rolled_back_at_utc = now(), updated_at_utc = now()
            WHERE migration_id = '{SplitSeasonSixMigrator.MigrationId}';
            """).ConfigureAwait(false);
        if (saveDirectory is not null)
        {
            SplitStateFiles.PrepareReturn(saveDirectory);
        }

        progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Finishing, tables.Count, tables.Count));
        await SplitSeasonSixMigrator.EnsureNoPreparedTransactionsAsync(realmConn, realmDb, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (tables.Count, rows);
    }

    /// <summary>Copies the realm's tables into temporary tables of the shared database.</summary>
    private static async Task<List<StagedTable>> StageAsync(
        Session db,
        NpgsqlConnection realmConn,
        NpgsqlTransaction realmTx,
        string sharedDb,
        string realmDb,
        IProgress<SplitMigrationProgress>? progress)
    {
        var all = await SplitSeasonSixMigrator.ListBaseTablesAsync(realmConn, realmTx, db.CancellationToken).ConfigureAwait(false);
        SplitSeasonSixMigrator.StopAtUnknownTables(all);
        var names = all
            .Where(static t => SplitSeasonSixMigrator.ShouldCopyTable(t.Schema, t.Table))
            .ToList();
        var tables = new List<StagedTable>(names.Count);
        foreach (var (schema, name) in names)
        {
            progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Copying, tables.Count, names.Count));
            var columns = await SplitSeasonSixMigrator.GetCopyableColumnsAsync(realmConn, realmTx, schema, name, db.CancellationToken).ConfigureAwait(false);
            if (!await SplitSeasonSixMigrator.TableExistsAsync(db.Connection, db.Transaction, schema, name, db.CancellationToken).ConfigureAwait(false))
            {
                if (await SplitSeasonSixMigrator.CountRowsAsync(realmConn, realmTx, schema, name, null, db.CancellationToken).ConfigureAwait(false) == 0)
                {
                    continue;
                }

                // A table which a store creates when it's used first.
                var auxiliary = name switch
                {
                    "GiftItemTag" => PostgresGiftItemStore.EnsureTableSql,
                    "GmCommandLog" => PostgresGmCommandLogStore.EnsureTableSql,
                    _ => throw new InvalidOperationException($"The database '{sharedDb}' has no table '{schema}.{name}'."),
                };
                await db.RunAsync(auxiliary).ConfigureAwait(false);
            }

            var sharedColumns = await SplitSeasonSixMigrator.GetCopyableColumnsAsync(db.Connection, db.Transaction, schema, name, db.CancellationToken).ConfigureAwait(false);
            if (SplitSeasonSixMigrator.FindColumnMismatch(columns, sharedColumns) is { } mismatch)
            {
                throw new InvalidOperationException($"The table '{schema}.{name}' differs between '{realmDb}' and '{sharedDb}': {mismatch}.");
            }

            var table = new StagedTable(schema, name, $"r{tables.Count}", columns);
            await db.RunAsync($"CREATE TEMP TABLE {table.Staged} ON COMMIT DROP AS SELECT {table.ColumnList} FROM {table.Live} WITH NO DATA;").ConfigureAwait(false);
            await using (var source = await realmConn.BeginRawBinaryCopyAsync($"COPY {table.Live} ({table.ColumnList}) TO STDOUT (FORMAT BINARY)", db.CancellationToken).ConfigureAwait(false))
            await using (var target = await db.Connection.BeginRawBinaryCopyAsync($"COPY {table.Staged} ({table.ColumnList}) FROM STDIN (FORMAT BINARY)", db.CancellationToken).ConfigureAwait(false))
            {
                await source.CopyToAsync(target, db.CancellationToken).ConfigureAwait(false);
                await target.FlushAsync(db.CancellationToken).ConfigureAwait(false);
            }

            table.Rows = await SplitSeasonSixMigrator.CountRowsAsync(realmConn, realmTx, schema, name, null, db.CancellationToken).ConfigureAwait(false);
            if (await db.CountAsync($"SELECT count(*) FROM {table.Staged}").ConfigureAwait(false) != table.Rows)
            {
                throw new InvalidOperationException($"Not all rows of '{schema}.{name}' were read.");
            }

            tables.Add(table);
        }

        return tables;
    }

    /// <summary>Finds the shared account of every realm account, and gives the realm's rows its id.</summary>
    private static async Task MapAccountsAsync(Session db, List<StagedTable> tables)
    {
        var accounts = Find(tables, "Account");
        await db.RunAsync($"""
            CREATE TEMP TABLE account_map ON COMMIT DROP AS
            SELECT r."Id" AS realm_id, COALESCE(i."Id", s."Id", r."Id") AS shared_id, COALESCE(i."Id", s."Id") IS NOT NULL AS is_shared,
                   r."IsBot" OR r."IsTemplate" AS is_own, r."LoginName" AS login_name,
                   i."Id" IS NOT NULL AND s."Id" IS NOT NULL AND lower(i."LoginName") <> lower(r."LoginName") AS is_unclear
            FROM {accounts.Staged} r
            LEFT JOIN data."Account" i ON i."Id" = r."Id"
            LEFT JOIN LATERAL (
                SELECT a."Id" FROM data."Account" a
                WHERE lower(a."LoginName") = lower(r."LoginName")
                ORDER BY a."LoginName" = r."LoginName" DESC, a."Id" = r."Id" DESC
                LIMIT 1) s ON TRUE;
            """).ConfigureAwait(false);
        await StopAtAccountsAsync(db, isMissing: false, "is_unclear OR shared_id IN (SELECT shared_id FROM account_map GROUP BY shared_id HAVING count(*) > 1)").ConfigureAwait(false);

        // Only an account which the host deleted for good has a tombstone. Any other one is missing by a mistake.
        await db.RunAsync($"""
            CREATE TEMP TABLE lost_account ON COMMIT DROP AS
            SELECT m.shared_id AS id FROM account_map m
            JOIN hnmo.player_feature_state t ON t.feature = '{PurgedAccountsFeature}' AND lower(t.scope_id) = lower(m.login_name)
            WHERE NOT m.is_shared AND NOT m.is_own;
            """).ConfigureAwait(false);
        await StopAtAccountsAsync(db, isMissing: true, "NOT is_shared AND NOT is_own AND shared_id NOT IN (SELECT id FROM lost_account)").ConfigureAwait(false);

        // Accounts which are only in the shared database never entered Season 6.3; they keep their vault.
        await db.RunAsync("""
            CREATE TEMP TABLE kept_account ON COMMIT DROP AS
            SELECT a."Id" AS id, a."VaultId" AS vault_id FROM data."Account" a WHERE NOT EXISTS (SELECT 1 FROM account_map m WHERE m.shared_id = a."Id");
            """).ConfigureAwait(false);
        await db.RunAsync("CREATE TEMP TABLE moved_id ON COMMIT DROP AS SELECT realm_id, shared_id FROM account_map WHERE realm_id <> shared_id;").ConfigureAwait(false);
        if (await db.CountAsync("SELECT count(*) FROM moved_id").ConfigureAwait(false) == 0)
        {
            return;
        }

        await db.RunAsync($"""UPDATE {accounts.Staged} r SET "Id" = m.shared_id FROM moved_id m WHERE r."Id" = m.realm_id;""").ConfigureAwait(false);
        foreach (var table in tables)
        {
            foreach (var column in table.Columns.Where(static c => c.Name is "AccountId" or "account_id"))
            {
                await db.RunAsync($"UPDATE {table.Staged} r SET {Quote(column.Name)} = m.shared_id FROM moved_id m WHERE r.{Quote(column.Name)} = m.realm_id;").ConfigureAwait(false);
            }

            // References and saved states name the account in their text, with or without the hyphens.
            if (table.Schema != "hnmo" && table.Name is not ("CashShopCoinGrant" or "AssetOperation"))
            {
                continue;
            }

            foreach (var column in table.Columns.Where(static c => c.UdtName is "text" or "varchar" or "jsonb" or "json"))
            {
                var name = Quote(column.Name);
                var sql = $"""
                    UPDATE {table.Staged} r
                    SET {name} = replace(replace(r.{name}::text, m.realm_id::text, m.shared_id::text), replace(m.realm_id::text, '-', ''), replace(m.shared_id::text, '-', ''))::{column.UdtName}
                    FROM moved_id m
                    WHERE strpos(r.{name}::text, m.realm_id::text) > 0 OR strpos(r.{name}::text, replace(m.realm_id::text, '-', '')) > 0;
                    """;

                // One run changes one account per row; a row can name several.
                while (await db.RunAsync(sql).ConfigureAwait(false) > 0)
                {
                }
            }
        }
    }

    private static async Task StopAtAccountsAsync(Session db, bool isMissing, string condition)
    {
        const int maximumNames = 20;
        var names = new List<string>();
        await using (var cmd = db.Connection.CreateCommand())
        {
            cmd.Transaction = db.Transaction;
            cmd.CommandTimeout = 0;
            cmd.CommandText = $"SELECT login_name::text FROM account_map WHERE {condition} ORDER BY 1;";
            await using var reader = await cmd.ExecuteReaderAsync(db.CancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(db.CancellationToken).ConfigureAwait(false))
            {
                names.Add(reader.GetString(0));
            }
        }

        if (names.Count > 0)
        {
            var more = names.Count > maximumNames ? string.Create(CultureInfo.InvariantCulture, $" (+{names.Count - maximumNames})") : string.Empty;
            throw new AccountPartnerException(isMissing, string.Join(", ", names.Take(maximumNames)) + more);
        }
    }

    /// <summary>
    /// The Shared Host doesn't write a season's rows (<see cref="HnmoStateOwnership"/>). If one was changed on both sides since
    /// the move all the same, only one can stay, so nothing is brought back instead of dropping the other one silently.
    /// </summary>
    private static async Task StopWhenWrittenTwiceAsync(Session db, List<StagedTable> tables)
    {
        foreach (var table in tables.Where(static t => t is { Schema: "hnmo", Name: "player_feature_state" or "archived_feature_state" }))
        {
            var same = string.Join(" AND ", table.Columns.Select(static c => $"r.{Quote(c.Name)}::text IS NOT DISTINCT FROM t.{Quote(c.Name)}::text"));
            await using var cmd = db.Connection.CreateCommand();
            cmd.Transaction = db.Transaction;
            cmd.CommandTimeout = 0;
            cmd.CommandText = $"""
                SELECT string_agg(DISTINCT t.feature, ', ') FROM {table.Live} t
                JOIN {table.Staged} r ON r.feature = t.feature AND r.scope_id = t.scope_id
                WHERE NOT {SharedFeatureSql.Replace("feature", "t.feature", StringComparison.Ordinal)} AND {WrittenSinceMoveSql} AND NOT ({same});
                """;
            if (await cmd.ExecuteScalarAsync(db.CancellationToken).ConfigureAwait(false) is string features)
            {
                throw new ChangedTwiceException(features);
            }
        }
    }

    /// <summary>Removes the world as it was before the move. Its copy was made before.</summary>
    private static async Task DeleteOldRowsAsync(Session db, List<StagedTable> tables)
    {
        foreach (var table in tables.OrderBy(static t => t.Name switch { "ItemStorage" => 0, "Item" => 1, _ => 2 }))
        {
            table.Kept = 0;
            var where = table switch
            {
                { Schema: "data", Name: "Account" or "CashShopCoinGrant" or "AssetOperation" } => null,
                { Schema: "hnmo", Name: "player_feature_state" or "archived_feature_state" } => $"NOT {SharedFeatureSql} AND NOT ({WrittenSinceMoveSql} AND NOT EXISTS (SELECT 1 FROM {table.Staged} r WHERE r.feature = t.feature AND r.scope_id = t.scope_id))",
                { Schema: "data", Name: "ItemStorage" } => """NOT EXISTS (SELECT 1 FROM kept_account k WHERE k.vault_id = t."Id")""",
                { Schema: "data", Name: "Item" } => """NOT EXISTS (SELECT 1 FROM data."ItemStorage" s WHERE s."Id" = t."ItemStorageId")""",
                { Schema: "data" } when table.Has("AccountId") => """NOT EXISTS (SELECT 1 FROM kept_account k WHERE k.id = t."AccountId")""",
                { Schema: "data" } when table.Has("ItemId") => """NOT EXISTS (SELECT 1 FROM data."Item" i WHERE i."Id" = t."ItemId")""",
                _ => "TRUE",
            };
            if (where is not null)
            {
                await db.RunAsync($"DELETE FROM {table.Live} t WHERE {where};").ConfigureAwait(false);
            }

            table.Kept = await db.CountAsync($"SELECT count(*) FROM {table.Live}").ConfigureAwait(false);
        }
    }

    private static async Task<long> InsertRowsAsync(Session db, List<StagedTable> tables)
    {
        long rows = 0;
        foreach (var table in tables)
        {
            var expected = table.Kept + table.Rows;
            switch (table)
            {
                case { Schema: "data", Name: "Account" }:
                    var own = table.Columns.Select(static c => c.Name).Where(static c => !SharedAccountColumns.Contains(c)).Select(Quote).ToList();
                    await db.RunAsync($"UPDATE {table.Live} a SET {string.Join(", ", own.Select(static c => $"{c} = r.{c}"))} FROM {table.Staged} r WHERE r.\"Id\" = a.\"Id\";").ConfigureAwait(false);
                    await db.RunAsync($"INSERT INTO {table.Live} ({table.ColumnList}) SELECT {table.ColumnList} FROM {table.Staged} r WHERE NOT EXISTS (SELECT 1 FROM {table.Live} a WHERE a.\"Id\" = r.\"Id\");").ConfigureAwait(false);
                    expected = await db.CountAsync("SELECT (SELECT count(*) FROM kept_account) + (SELECT count(*) FROM account_map)").ConfigureAwait(false);
                    break;
                case { Schema: "data", Name: "CashShopCoinGrant" }:
                    // Daily VIP coins which the shared database already has under its own name are paid from there.
                    await db.RunAsync($"""
                        UPDATE {table.Staged} r SET "AppliedAt" = r."CreatedAt"
                        WHERE r."AppliedAt" IS NULL AND r."Reference" LIKE 'vipdaily:%'
                          AND EXISTS (SELECT 1 FROM {table.Live} g WHERE g."Reference" = 'vip-daily:s6:' || substr(r."Reference", length('vipdaily:') + 1));
                        """).ConfigureAwait(false);
                    expected = table.Kept + await db.RunAsync($"INSERT INTO {table.Live} ({table.ColumnList}) SELECT {table.ColumnList} FROM {table.Staged} ON CONFLICT DO NOTHING;").ConfigureAwait(false);
                    break;
                case { Schema: "data", Name: "AssetOperation" }:
                    var set = string.Join(", ", table.Columns.Where(static c => c.Name != "Id").Select(static c => $"{Quote(c.Name)} = EXCLUDED.{Quote(c.Name)}"));
                    var added = await db.CountAsync($"SELECT count(*) FROM {table.Staged} r WHERE NOT EXISTS (SELECT 1 FROM {table.Live} a WHERE a.\"Id\" = r.\"Id\")").ConfigureAwait(false);
                    await db.RunAsync($"INSERT INTO {table.Live} ({table.ColumnList}) SELECT {table.ColumnList} FROM {table.Staged} ON CONFLICT (\"Id\") DO UPDATE SET {set};").ConfigureAwait(false);
                    expected = table.Kept + added;
                    break;
                case { Schema: "hnmo", Name: "player_feature_state" or "archived_feature_state" }:
                    expected = table.Kept + await db.RunAsync($"INSERT INTO {table.Live} ({table.ColumnList}) SELECT {table.ColumnList} FROM {table.Staged} WHERE NOT {SharedFeatureSql};").ConfigureAwait(false);
                    break;
                default:
                    await db.RunAsync($"INSERT INTO {table.Live} ({table.ColumnList}) SELECT {table.ColumnList} FROM {table.Staged};").ConfigureAwait(false);
                    break;
            }

            var actual = await db.CountAsync($"SELECT count(*) FROM {table.Live}").ConfigureAwait(false);
            if (actual != expected)
            {
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The table '{table.Schema}.{table.Name}' has {actual} rows instead of {expected}."));
            }

            rows += table.Rows;
        }

        return rows;
    }

    /// <summary>
    /// The settings of the whole server (name, website, news, VIP levels, bank transfers) are in a table of their own in the
    /// new mode. The old mode reads them from the world's plug-in rows. The table is emptied, so that a later move starts with
    /// what was set in between.
    /// </summary>
    private static async Task BringSharedSettingsBackAsync(Session db)
    {
        if (await db.CountAsync("SELECT count(*) FROM pg_tables WHERE schemaname = 'hnmo' AND tablename = 'shared_plugin_setting'").ConfigureAwait(false) == 0)
        {
            return;
        }

        await db.RunAsync(SharedSettingsTransfer.WriteHereSql).ConfigureAwait(false);
        await db.RunAsync("DELETE FROM hnmo.shared_plugin_setting;").ConfigureAwait(false);
    }

    /// <summary>An account which the host deleted for good in the new mode doesn't come back, and neither do its characters.</summary>
    private static async Task DeleteLostAccountsAsync(Session db)
    {
        if (await db.CountAsync("SELECT count(*) FROM lost_account").ConfigureAwait(false) == 0)
        {
            return;
        }

        await db.RunAsync("""CREATE TEMP TABLE lost_character ON COMMIT DROP AS SELECT c."Id" AS id, c."InventoryId" AS inventory_id FROM data."Character" c JOIN lost_account l ON l.id = c."AccountId";""").ConfigureAwait(false);
        await db.RunAsync("""
            CREATE TEMP TABLE lost_storage ON COMMIT DROP AS
            SELECT a."VaultId" AS id FROM data."Account" a JOIN lost_account l ON l.id = a."Id" WHERE a."VaultId" IS NOT NULL
            UNION SELECT inventory_id FROM lost_character WHERE inventory_id IS NOT NULL;
            """).ConfigureAwait(false);

        // No foreign key does this.
        await db.RunAsync("""DELETE FROM friend."Friend" f USING lost_character l WHERE f."CharacterId" = l.id OR f."FriendId" = l.id;""").ConfigureAwait(false);
        await db.RunAsync("""DELETE FROM data."LetterBody" b USING data."LetterHeader" h, lost_character l WHERE b."HeaderId" = h."Id" AND h."ReceiverId" = l.id;""").ConfigureAwait(false);

        // The foreign keys delete the rest of what belongs to the account.
        await db.RunAsync("SET LOCAL session_replication_role = origin;").ConfigureAwait(false);
        await db.RunAsync("""DELETE FROM data."Account" a USING lost_account l WHERE a."Id" = l.id;""").ConfigureAwait(false);
        await db.RunAsync("""DELETE FROM data."ItemStorage" s USING lost_storage l WHERE s."Id" = l.id;""").ConfigureAwait(false);
        await db.RunAsync("SET LOCAL session_replication_role = replica;").ConfigureAwait(false);
    }

    /// <summary>Checks all foreign keys of a database, for rows which were written without the checks.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="transaction">The transaction which wrote the rows.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static Task CheckReferencesAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
        => CheckReferencesAsync(new Session(connection, transaction, cancellationToken));

    /// <summary>The foreign keys weren't checked while the rows were written, so they are checked now.</summary>
    private static async Task CheckReferencesAsync(Session db)
    {
        var checks = new List<(string Name, string Sql)>();
        await using (var cmd = db.Connection.CreateCommand())
        {
            cmd.Transaction = db.Transaction;
            cmd.CommandText = """
                SELECT c.conname::text,
                       format('SELECT count(*) FROM %s f WHERE %s AND NOT EXISTS (SELECT 1 FROM %s p WHERE %s)',
                              c.conrelid::regclass,
                              (SELECT string_agg(format('f.%I IS NOT NULL', a.attname), ' AND ') FROM unnest(c.conkey) k JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k),
                              c.confrelid::regclass,
                              (SELECT string_agg(format('p.%I = f.%I', pa.attname, fa.attname), ' AND ')
                               FROM unnest(c.conkey, c.confkey) AS k(f, p)
                               JOIN pg_attribute fa ON fa.attrelid = c.conrelid AND fa.attnum = k.f
                               JOIN pg_attribute pa ON pa.attrelid = c.confrelid AND pa.attnum = k.p))
                FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace
                WHERE c.contype = 'f' AND n.nspname IN ('data', 'guild', 'friend', 'config')
                ORDER BY 1;
                """;
            await using var reader = await cmd.ExecuteReaderAsync(db.CancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(db.CancellationToken).ConfigureAwait(false))
            {
                checks.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var (name, sql) in checks)
        {
            if (await db.CountAsync(sql).ConfigureAwait(false) is > 0 and var broken)
            {
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"{broken} rows break the reference '{name}'."));
            }
        }
    }

    private static StagedTable Find(List<StagedTable> tables, string name)
        => tables.Find(t => t.Schema == "data" && t.Name == name) ?? throw new InvalidOperationException($"The database of Season 6.3 has no table 'data.{name}'.");

    private static string Quote(string identifier) => SplitSeasonSixMigrator.QuoteIdentifier(identifier);

    private sealed class StagedTable(string schema, string name, string staged, List<(string Name, string UdtName, string DataType)> columns)
    {
        public string Schema { get; } = schema;

        public string Name { get; } = name;

        public string Staged { get; } = staged;

        public string Live { get; } = $"{Quote(schema)}.{Quote(name)}";

        public List<(string Name, string UdtName, string DataType)> Columns { get; } = columns;

        public string ColumnList { get; } = string.Join(", ", columns.Select(static c => Quote(c.Name)));

        /// <summary>Gets or sets the number of rows in the realm's database.</summary>
        public long Rows { get; set; }

        /// <summary>Gets or sets the number of rows which the shared database keeps.</summary>
        public long Kept { get; set; }

        public bool Has(string column) => this.Columns.Exists(c => c.Name == column);
    }

    private sealed record Session(NpgsqlConnection Connection, NpgsqlTransaction Transaction, CancellationToken CancellationToken)
    {
        public async Task<int> RunAsync(string sql)
        {
            await using var cmd = this.Connection.CreateCommand();
            cmd.Transaction = this.Transaction;
            cmd.CommandText = sql;
            cmd.CommandTimeout = 0;
            return await cmd.ExecuteNonQueryAsync(this.CancellationToken).ConfigureAwait(false);
        }

        public async Task<long> CountAsync(string sql)
        {
            await using var cmd = this.Connection.CreateCommand();
            cmd.Transaction = this.Transaction;
            cmd.CommandText = sql;
            cmd.CommandTimeout = 0;
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(this.CancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }
    }
}

/// <summary>The Shared Host and Season 6.3 both changed the same data since the move.</summary>
/// <param name="features">The names of the data.</param>
internal sealed class ChangedTwiceException(string features) : InvalidOperationException($"Changed in the shared admin panel and in Season 6.3 since the move: {features}.")
{
    /// <summary>Gets the names of the data.</summary>
    public string Features { get; } = features;
}

/// <summary>It isn't clear to which shared account some accounts of Season 6.3 belong, so nothing was changed.</summary>
/// <param name="isMissing">Whether there is no shared account at all, or else more than one could be meant.</param>
/// <param name="loginNames">The login names in Season 6.3.</param>
internal sealed class AccountPartnerException(bool isMissing, string loginNames)
    : InvalidOperationException(isMissing ? $"The shared database has no account for: {loginNames}." : $"The shared account isn't clear for: {loginNames}.")
{
    /// <summary>Gets a value indicating whether there is no shared account at all.</summary>
    public bool IsMissing { get; } = isMissing;

    /// <summary>Gets the login names in Season 6.3.</summary>
    public string LoginNames { get; } = loginNames;
}

/// <summary>The result of <see cref="SplitSeasonSixReturn.ReturnAsync"/>.</summary>
/// <param name="Returned"><c>false</c>, when Season 6.3 is in the shared database already, so there was nothing to do.</param>
/// <param name="Tables">The number of tables which were brought back.</param>
/// <param name="Rows">The number of rows which were read from Season 6.3's own database.</param>
/// <param name="KeptSharedDatabase">The name of the copy of the shared database, made before.</param>
/// <param name="KeptRealmDatabase">The name under which Season 6.3's own database is kept.</param>
public sealed record SplitReturnResult(bool Returned, int Tables, long Rows, string? KeptSharedDatabase, string? KeptRealmDatabase);
