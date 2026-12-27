// <copyright file="SplitSeasonSixMigrator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Reason why <see cref="SplitSeasonSixMigrator"/> skipped executing the one-time <c>hnmo -&gt; hnmo_s6</c> split migration.
/// </summary>
public enum SplitSkipReason
{
    /// <summary>No skip condition matched; migration guards and execution should proceed.</summary>
    None = 0,

    /// <summary>Split Season 6.3 database mode is disabled.</summary>
    SplitDisabled = 1,

    /// <summary>The current process is not the Season 6.3 realm instance.</summary>
    NotSeasonSixRealm = 2,

    /// <summary>The source database is missing, empty, or has no legacy seeded world (<c>config."GameConfiguration"</c>).</summary>
    NoLegacyWorld = 3,

    /// <summary>The migration ledger already records <c>completed</c> for <see cref="SplitSeasonSixMigrator.MigrationId"/>.</summary>
    AlreadyCompleted = 4,
}

/// <summary>
/// High-level outcome returned by <see cref="SplitSeasonSixMigrator.MigrateIfNeededAsync"/>.
/// </summary>
public enum SplitMigrationOutcome
{
    /// <summary>The migration was skipped safely according to <see cref="SplitSeasonSixMigrationResult.SkipReason"/>.</summary>
    Skipped = 0,

    /// <summary>The migration copied, verified, forward-migrated, and indexed <c>hnmo_s6</c>.</summary>
    Migrated = 1,
}

/// <summary>
/// Options controlling a run of <see cref="SplitSeasonSixMigrator.MigrateIfNeededAsync"/>.
/// </summary>
/// <param name="SourceConnectionString">Connection string for the shared legacy database (e.g. <c>hnmo</c>).</param>
/// <param name="TargetConnectionString">Connection string for the split Season 6.3 realm database (e.g. <c>hnmo_s6</c>).</param>
/// <param name="SplitEnabled">Whether split Season 6.3 mode is enabled.</param>
/// <param name="IsSeasonSixRealm">Whether the calling process is the Season 6.3 realm (not Shared Host or a secondary realm).</param>
/// <param name="CopyChatLog">Whether to copy <c>hnmo.chat_log</c> rows and sync its identity sequence.</param>
/// <param name="AllowRetryFailed">Whether a previously <c>failed</c> ledger marker may be retried when target tables hold no migrated data.</param>
/// <param name="SaveDirectory">Optional package <c>save</c> directory used to copy <c>hnmo-state.json</c> to <c>s6/hnmo-state.json</c>.</param>
/// <param name="Logger">Optional logger for progress and diagnostic output.</param>
/// <param name="StartOver">
/// Whether an earlier try which didn't complete is never continued: the source may have been played on since, so
/// everything is copied anew. A target which already holds rows is renamed and kept, never emptied or dropped.
/// </param>
/// <param name="Progress">Optional receiver of the progress, called for every step and after every copied table.</param>
public sealed record SplitSeasonSixMigrationOptions(
    string SourceConnectionString,
    string TargetConnectionString,
    bool SplitEnabled,
    bool IsSeasonSixRealm,
    bool CopyChatLog = true,
    bool AllowRetryFailed = false,
    string? SaveDirectory = null,
    ILogger? Logger = null,
    bool StartOver = false,
    IProgress<SplitMigrationProgress>? Progress = null);

/// <summary>The steps of <see cref="SplitSeasonSixMigrator.MigrateIfNeededAsync"/>, in their order.</summary>
public enum SplitMigrationStep
{
    /// <summary>The checks before anything is written.</summary>
    Checking,

    /// <summary>The new database gets its tables.</summary>
    Preparing,

    /// <summary>The rows are copied.</summary>
    Copying,

    /// <summary>The copy is compared with the source.</summary>
    Comparing,

    /// <summary>The new database gets its last updates and is marked as the right one.</summary>
    Finishing,
}

/// <summary>How far a running migration is.</summary>
/// <param name="Step">The current step.</param>
/// <param name="TablesDone">The number of tables which are copied.</param>
/// <param name="TablesTotal">The number of tables to copy; 0 while it isn't known.</param>
public sealed record SplitMigrationProgress(SplitMigrationStep Step, int TablesDone, int TablesTotal);

/// <summary>
/// Result returned by <see cref="SplitSeasonSixMigrator.MigrateIfNeededAsync"/>.
/// </summary>
/// <param name="Outcome">Whether the migration ran or was skipped.</param>
/// <param name="SkipReason">The skip reason when <paramref name="Outcome"/> is <see cref="SplitMigrationOutcome.Skipped"/>.</param>
/// <param name="TablesCopied">Number of tables copied into the target database.</param>
/// <param name="RowsCopied">Total number of rows verified in the target database across copied tables.</param>
/// <param name="StateFileCopied">Whether <c>save/hnmo-state.json</c> was copied to <c>save/s6/hnmo-state.json</c>.</param>
/// <param name="Detail">Human-readable summary of the result.</param>
public sealed record SplitSeasonSixMigrationResult(
    SplitMigrationOutcome Outcome,
    SplitSkipReason SkipReason,
    int TablesCopied,
    long RowsCopied,
    bool StateFileCopied,
    string Detail);

/// <summary>
/// Result returned by <see cref="SplitSeasonSixMigrator.RollbackAsync"/>.
/// </summary>
/// <param name="RolledBack">Whether a ledger row existed and was updated to <c>rolled_back</c>.</param>
/// <param name="PreviousStatus">The ledger status prior to rollback, if a marker row existed.</param>
/// <param name="TargetDatabasePreserved">Whether the target database exists and was preserved untouched (never auto-dropped).</param>
/// <param name="Detail">Human-readable summary of the rollback operation.</param>
public sealed record SplitRollbackResult(
    bool RolledBack,
    string? PreviousStatus,
    bool TargetDatabasePreserved,
    string Detail);

/// <summary>
/// One-time, idempotent, verified, reversible migration copying legacy Season 6.3 realm data from the shared
/// database (<c>hnmo</c>) into the dedicated Season 6.3 realm database (<c>hnmo_s6</c>) while keeping the source
/// rows frozen in <c>hnmo</c> and never copying shared-only tables or features.
/// </summary>
public static class SplitSeasonSixMigrator
{
    /// <summary>Ledger identifier for the v1 <c>hnmo -&gt; hnmo_s6</c> split migration.</summary>
    public const string MigrationId = "hnmo->hnmo_s6:v1";

    /// <summary>Dedicated PostgreSQL advisory lock purpose (distinct from <c>bootstrap</c> and <c>k4-baseline</c>).</summary>
    public const string AdvisoryLockPurpose = "split-s6-migration";

    /// <summary>Ledger status while a migration run is actively executing.</summary>
    public const string StatusInProgress = "in_progress";

    /// <summary>Ledger status after the source-to-target binary copy transaction committed, before finalization completes.</summary>
    public const string StatusCopyCommitted = "copy_committed";

    /// <summary>Ledger status after copy, verification, forward migration, and indexing succeed.</summary>
    public const string StatusCompleted = "completed";

    /// <summary>Ledger status after a migration attempt fails or fails verification.</summary>
    public const string StatusFailed = "failed";

    /// <summary>Ledger status after <see cref="RollbackAsync"/> marks the split reverted.</summary>
    public const string StatusRolledBack = "rolled_back";

    /// <summary>Shared-only feature keys stored in <c>hnmo.player_feature_state</c> and <c>hnmo.archived_feature_state</c> that are never copied to <c>hnmo_s6</c>.</summary>
    public static IReadOnlyList<string> SharedOnlyFeatures { get; } =
    [
        "accounts.softDelete",
        "accounts.purgedTombstones",
        "accounts.lastLogin",
        "bootstrap.nameDuplicates",
        "accountSafety.login",
    ];

    internal const string LedgerSchemaSql = """
        CREATE SCHEMA IF NOT EXISTS hnmo;
        CREATE TABLE IF NOT EXISTS hnmo.hnmo_split_migration (
            migration_id TEXT PRIMARY KEY,
            status TEXT NOT NULL,
            source_database TEXT NOT NULL,
            target_database TEXT NOT NULL,
            source_last_migration TEXT NULL,
            started_at_utc TIMESTAMPTZ NOT NULL,
            completed_at_utc TIMESTAMPTZ NULL,
            rolled_back_at_utc TIMESTAMPTZ NULL,
            tables_copied INT NOT NULL DEFAULT 0,
            rows_copied BIGINT NOT NULL DEFAULT 0,
            state_file_copied BOOLEAN NOT NULL DEFAULT FALSE,
            error_message TEXT NULL,
            updated_at_utc TIMESTAMPTZ NOT NULL,
            CONSTRAINT ck_hnmo_split_migration_status CHECK (status IN ('in_progress', 'copy_committed', 'completed', 'failed', 'rolled_back'))
        );
        CREATE TABLE IF NOT EXISTS hnmo.hnmo_split_migration_check (
            id BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            migration_id TEXT NOT NULL REFERENCES hnmo.hnmo_split_migration (migration_id) ON DELETE CASCADE,
            check_name TEXT NOT NULL,
            passed BOOLEAN NOT NULL,
            source_value TEXT NOT NULL,
            target_value TEXT NOT NULL,
            detail TEXT NULL,
            checked_at_utc TIMESTAMPTZ NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_hnmo_split_migration_check_mig
            ON hnmo.hnmo_split_migration_check (migration_id, id);
        """;

    /// <summary>
    /// Marks the copied daily VIP coins as paid. The shared database keeps the original rows and pays the open ones at the
    /// next login, so an open copy would be paid a second time.
    /// </summary>
    internal const string SettleCopiedDailyCoinsSql = """UPDATE data."CashShopCoinGrant" SET "AppliedAt" = "CreatedAt" WHERE "AppliedAt" IS NULL AND "Reference" LIKE 'vipdaily:%';""";

    private static readonly HashSet<string> SharedOnlyFeatureSet = new(SharedOnlyFeatures, StringComparer.Ordinal);

    private static readonly HashSet<string> SharedOnlyDataTables = new(StringComparer.Ordinal)
    {
        "HnmoOnlinePlayer",
        "HnmoLicensedLogin",
        "HnmoSeasonLogin",
        "HnmoCrossWhisper",
    };

    private static readonly HashSet<string> SharedOnlyHnmoTables = new(StringComparer.Ordinal)
    {
        "shared_plugin_setting",
        "hnmo_split_migration",
        "hnmo_split_migration_check",

        // The jobs which ran once for the accounts; they stay with the accounts.
        "one_time_job",
    };

    private static readonly HashSet<string> CopiedHnmoTables = new(StringComparer.Ordinal)
    {
        "player_feature_state",
        "archived_feature_state",
        "item_origin",
        "item_trace_event",
        "item_trace_meta",
        "item_auctions",
        "item_auction_bids",
        "item_auction_deliveries",
        "item_auction_payouts",
    };

    private static readonly HashSet<string> RealmSchemas = new(StringComparer.Ordinal)
    {
        "config",
        "guild",
        "friend",
    };

    private static readonly string ExcludedFeatureListSql = string.Join(
        ", ",
        SharedOnlyFeatures.Select(static f => $"'{f.Replace("'", "''", StringComparison.Ordinal)}'"));

    private static readonly JsonSerializerOptions StateJsonOptions = new() { WriteIndented = true };

    /// <summary>Returns whether a <c>hnmo.player_feature_state</c> / <c>hnmo.archived_feature_state</c> feature key is shared-only and excluded from <c>hnmo_s6</c>.</summary>
    /// <param name="feature">The feature key.</param>
    /// <returns><see langword="true"/> when the feature is shared-only; otherwise <see langword="false"/>.</returns>
    public static bool IsSharedOnlyFeature(string? feature)
        => feature is not null && SharedOnlyFeatureSet.Contains(feature);

    /// <summary>Returns whether a source table should be copied into <c>hnmo_s6</c>.</summary>
    /// <param name="schema">The PostgreSQL schema name.</param>
    /// <param name="table">The PostgreSQL table name.</param>
    /// <param name="copyChatLog">Whether <c>hnmo.chat_log</c> should be copied.</param>
    /// <returns><see langword="true"/> if rows should be copied into <c>hnmo_s6</c>; <see langword="false"/> for shared-only, migration-history, or unknown tables.</returns>
    public static bool ShouldCopyTable(string schema, string table, bool copyChatLog = true)
    {
        if (string.IsNullOrWhiteSpace(schema) || string.IsNullOrWhiteSpace(table))
        {
            return false;
        }

        if (string.Equals(schema, "admin", StringComparison.Ordinal)
            || string.Equals(schema, "public", StringComparison.Ordinal))
        {
            return false;
        }

        if (RealmSchemas.Contains(schema))
        {
            return true;
        }

        if (string.Equals(schema, "data", StringComparison.Ordinal))
        {
            if (table.StartsWith("HnmoArena", StringComparison.Ordinal)
                || SharedOnlyDataTables.Contains(table))
            {
                return false;
            }

            return true;
        }

        if (string.Equals(schema, "hnmo", StringComparison.Ordinal))
        {
            if (SharedOnlyHnmoTables.Contains(table))
            {
                return false;
            }

            if (string.Equals(table, "chat_log", StringComparison.Ordinal))
            {
                return copyChatLog;
            }

            return CopiedHnmoTables.Contains(table);
        }

        return false;
    }

    /// <summary>
    /// Builds the optional SQL <c>WHERE</c> filter applied when copying and counting rows for <paramref name="schema"/>.<paramref name="table"/>.
    /// Returns <see langword="null"/> when all rows are copied without filtering.
    /// </summary>
    /// <param name="schema">The PostgreSQL schema name.</param>
    /// <param name="table">The PostgreSQL table name.</param>
    /// <returns>A SQL <c>WHERE ...</c> clause, or <see langword="null"/> for an unfiltered copy.</returns>
    public static string? BuildCopyFilterSql(string schema, string table)
    {
        if (string.Equals(schema, "data", StringComparison.Ordinal)
            && string.Equals(table, "CashShopCoinGrant", StringComparison.Ordinal))
        {
            // Season 6.3's own daily VIP coins, the paid ones too: without them a player could claim twice on the day of
            // the move. The open ones stay open in the shared database, which pays them; see SettleCopiedDailyCoinsSql.
            return """WHERE "Reference" LIKE 'vipdaily:%'""";
        }

        if (string.Equals(schema, "hnmo", StringComparison.Ordinal)
            && (string.Equals(table, "player_feature_state", StringComparison.Ordinal)
                || string.Equals(table, "archived_feature_state", StringComparison.Ordinal)))
        {
            return $"WHERE feature NOT IN ({ExcludedFeatureListSql})";
        }

        return null;
    }

    /// <summary>Evaluates whether the migration should skip before creating <c>hnmo_s6</c> or taking destructive action.</summary>
    /// <param name="splitEnabled">Whether split Season 6.3 mode is enabled.</param>
    /// <param name="isSeasonSixRealm">Whether the calling process is the Season 6.3 realm.</param>
    /// <param name="sourceHasLegacyWorld">Whether the source database has a seeded legacy world (<c>config."GameConfiguration"</c> row + EF migration history).</param>
    /// <param name="markerStatus">Existing ledger status for <see cref="MigrationId"/>, or <see langword="null"/> if absent.</param>
    /// <returns>The <see cref="SplitSkipReason"/>, or <see cref="SplitSkipReason.None"/> when guards/execution should continue.</returns>
    public static SplitSkipReason EvaluateSkipConditions(
        bool splitEnabled,
        bool isSeasonSixRealm,
        bool sourceHasLegacyWorld,
        string? markerStatus)
    {
        if (!splitEnabled)
        {
            return SplitSkipReason.SplitDisabled;
        }

        if (!isSeasonSixRealm)
        {
            return SplitSkipReason.NotSeasonSixRealm;
        }

        if (string.Equals(markerStatus, StatusCompleted, StringComparison.Ordinal))
        {
            return SplitSkipReason.AlreadyCompleted;
        }

        if (!sourceHasLegacyWorld
            && (string.IsNullOrEmpty(markerStatus) || string.Equals(markerStatus, StatusRolledBack, StringComparison.Ordinal)))
        {
            return SplitSkipReason.NoLegacyWorld;
        }

        return SplitSkipReason.None;
    }

    /// <summary>Evaluates whether the current PostgreSQL role can execute <c>SET LOCAL session_replication_role = replica</c>.</summary>
    /// <param name="isSuperuser">Whether the current role has <c>rolsuper</c>.</param>
    /// <param name="serverVersionNum">PostgreSQL <c>server_version_num</c> (e.g. 150000 for 15.0).</param>
    /// <param name="hasParameterSetPrivilege">Result of <c>has_parameter_privilege(current_user, 'session_replication_role', 'SET')</c> on PG 15+.</param>
    /// <returns><see langword="true"/> if setting <c>session_replication_role</c> is permitted.</returns>
    internal static bool EvaluateReplicationRolePrivilege(bool isSuperuser, int serverVersionNum, bool hasParameterSetPrivilege)
        => isSuperuser || (serverVersionNum >= 150000 && hasParameterSetPrivilege);

    /// <summary>Checks copyable source columns against target columns for missing names or mismatched PostgreSQL <c>udt_name</c>.</summary>
    /// <param name="sourceColumns">Source column specs ordered by ordinal position.</param>
    /// <param name="targetColumns">Target column specs ordered by ordinal position.</param>
    /// <returns>An error description when incompatible, or <see langword="null"/> when compatible.</returns>
    internal static string? FindColumnMismatch(
        IReadOnlyList<(string Name, string UdtName, string DataType)> sourceColumns,
        IReadOnlyList<(string Name, string UdtName, string DataType)> targetColumns)
    {
        var targetByName = targetColumns.ToDictionary(static c => c.Name, StringComparer.Ordinal);
        var missing = new List<string>();
        var mismatched = new List<string>();
        foreach (var src in sourceColumns)
        {
            if (!targetByName.TryGetValue(src.Name, out var dst))
            {
                missing.Add(src.Name);
                continue;
            }

            if (!string.Equals(src.UdtName, dst.UdtName, StringComparison.OrdinalIgnoreCase))
            {
                mismatched.Add($"{src.Name} (source={src.UdtName}/{src.DataType}, target={dst.UdtName}/{dst.DataType})");
            }
        }

        if (missing.Count > 0)
        {
            return $"missing column(s): {string.Join(", ", missing)}";
        }

        if (mismatched.Count > 0)
        {
            return $"column type mismatch(es): {string.Join(", ", mismatched)}";
        }

        return null;
    }

    /// <summary>Validates <c>{saveDirectory}/hnmo-state.json</c> before copying database rows when the split target file does not yet exist.</summary>
    /// <param name="saveDirectory">The package <c>save</c> directory.</param>
    internal static void ValidateStateFile(string saveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        var sourcePath = Path.Combine(saveDirectory, "hnmo-state.json");
        var targetPath = Path.Combine(saveDirectory, HnmoSeasonInstance.SeasonSix, "hnmo-state.json");
        if (!File.Exists(sourcePath) || File.Exists(targetPath))
        {
            return;
        }

        var content = File.ReadAllText(sourcePath, Encoding.UTF8);
        var node = JsonNode.Parse(content)
            ?? throw new InvalidDataException($"State file '{sourcePath}' is empty or null JSON.");
        if (node is not JsonObject)
        {
            throw new InvalidDataException($"Expected a JSON object in state file '{sourcePath}'.");
        }
    }

    /// <summary>
    /// Copies <c>{saveDirectory}/hnmo-state.json</c> to <c>{saveDirectory}/s6/hnmo-state.json</c>, excluding <c>s9Events</c>,
    /// never deleting the original, and returning <see langword="false"/> without overwriting when the target already exists or source is absent.
    /// </summary>
    /// <param name="saveDirectory">The package <c>save</c> directory.</param>
    /// <returns><see langword="true"/> when the target file was created; otherwise <see langword="false"/>.</returns>
    public static bool SplitStateFile(string saveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        var sourcePath = Path.Combine(saveDirectory, "hnmo-state.json");
        var targetPath = Path.Combine(saveDirectory, HnmoSeasonInstance.SeasonSix, "hnmo-state.json");
        return SplitStateFile(sourcePath, targetPath);
    }

    /// <summary>
    /// Copies the worlds list <c>{saveDirectory}/hnmo-worlds.json</c> to <c>{saveDirectory}/s6/hnmo-worlds.json</c>, so that Season
    /// 6.3 keeps its worlds, names and rates when it gets a file of its own. The original stays for the Shared Host and
    /// for the way back; an existing target is left as it is.
    /// </summary>
    /// <param name="saveDirectory">The package <c>save</c> directory.</param>
    /// <returns><see langword="true"/> when the target file was created; otherwise <see langword="false"/>.</returns>
    public static bool SplitWorldsFile(string saveDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        const string fileName = "hnmo-worlds.json";
        var sourcePath = Path.Combine(saveDirectory, fileName);
        var targetPath = Path.Combine(saveDirectory, HnmoSeasonInstance.SeasonSix, fileName);
        if (!File.Exists(sourcePath) || File.Exists(targetPath))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(sourcePath, tempPath);
            File.Move(tempPath, targetPath, overwrite: false);
            return true;
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /// <summary>
    /// Copies <paramref name="sourcePath"/> to <paramref name="targetPath"/> while removing top-level <c>s9Events</c>.
    /// Never deletes <paramref name="sourcePath"/> and leaves an existing <paramref name="targetPath"/> untouched.
    /// </summary>
    /// <param name="sourcePath">Path to the legacy <c>hnmo-state.json</c>.</param>
    /// <param name="targetPath">Destination path for the split Season 6.3 state file.</param>
    /// <returns><see langword="true"/> when <paramref name="targetPath"/> was written; otherwise <see langword="false"/>.</returns>
    public static bool SplitStateFile(string sourcePath, string targetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        if (!File.Exists(sourcePath) || File.Exists(targetPath))
        {
            return false;
        }

        var content = File.ReadAllText(sourcePath, Encoding.UTF8);
        var node = JsonNode.Parse(content)
            ?? throw new InvalidDataException($"State file '{sourcePath}' is empty or null JSON.");
        if (node is not JsonObject obj)
        {
            throw new InvalidDataException($"Expected a JSON object in state file '{sourcePath}'.");
        }

        var excludedKeys = obj.Select(static kvp => kvp.Key)
            .Where(static k => string.Equals(k, "s9Events", StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var key in excludedKeys)
        {
            obj.Remove(key);
        }

        var targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        var tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tempPath, obj.ToJsonString(StateJsonOptions), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            try
            {
                File.Move(tempPath, targetPath, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                return false;
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Runs the one-time <c>hnmo -&gt; hnmo_s6</c> migration when eligible, skipping cleanly on disabled mode, non-Season-6.3
    /// realms, brand-new/S9-only/Classic-only/empty sources, or an already-completed marker, and failing closed on unsafe states.
    /// </summary>
    /// <param name="options">Migration options and connection strings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <see cref="SplitSeasonSixMigrationResult"/>.</returns>
    public static async Task<SplitSeasonSixMigrationResult> MigrateIfNeededAsync(
        SplitSeasonSixMigrationOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SourceConnectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.TargetConnectionString);

        var earlySkip = EvaluateSkipConditions(
            options.SplitEnabled,
            options.IsSeasonSixRealm,
            sourceHasLegacyWorld: true,
            markerStatus: null);
        if (earlySkip != SplitSkipReason.None)
        {
            return new SplitSeasonSixMigrationResult(
                SplitMigrationOutcome.Skipped,
                earlySkip,
                TablesCopied: 0,
                RowsCopied: 0,
                StateFileCopied: false,
                Detail: $"Skipped: {earlySkip}.");
        }

        var sourceConnStr = ToUnpooledConnectionString(options.SourceConnectionString);
        var targetConnStr = ToUnpooledConnectionString(options.TargetConnectionString);
        var sourceDb = GetDatabaseName(sourceConnStr, nameof(options.SourceConnectionString));
        var targetDb = GetDatabaseName(targetConnStr, nameof(options.TargetConnectionString));
        if (string.Equals(sourceDb, targetDb, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Split Season 6.3 migration requires distinct source and target databases (both resolved to '{sourceDb}').");
        }

        var lockConn = await TryOpenAsync(sourceConnStr, cancellationToken).ConfigureAwait(false);
        if (lockConn is null)
        {
            return new SplitSeasonSixMigrationResult(
                SplitMigrationOutcome.Skipped,
                SplitSkipReason.NoLegacyWorld,
                TablesCopied: 0,
                RowsCopied: 0,
                StateFileCopied: false,
                Detail: $"Source database '{sourceDb}' does not exist yet; nothing to migrate.");
        }

        var lockKey = PostgresBootstrap.ComputeAdvisoryLockKey(sourceConnStr, AdvisoryLockPurpose);
        await using (lockConn.ConfigureAwait(false))
        {
            await AcquireAdvisoryLockAsync(lockConn, lockKey, cancellationToken).ConfigureAwait(false);
            try
            {
                return await ExecuteLockedMigrationAsync(
                    lockConn,
                    sourceConnStr,
                    targetConnStr,
                    sourceDb,
                    targetDb,
                    options,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await ReleaseAdvisoryLockAsync(lockConn, lockKey).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Marks the split migration <c>rolled_back</c> in <c>hnmo.hnmo_split_migration</c> after verifying there are no pending
    /// prepared transactions on either database. Keeps <c>hnmo</c> shared tables writable and preserves <c>hnmo_s6</c> (never auto-dropped).
    /// </summary>
    /// <param name="sourceConnectionString">Connection string for the shared database (<c>hnmo</c>).</param>
    /// <param name="targetConnectionString">Connection string for the split Season 6.3 database (<c>hnmo_s6</c>).</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The <see cref="SplitRollbackResult"/>.</returns>
    public static async Task<SplitRollbackResult> RollbackAsync(
        string sourceConnectionString,
        string targetConnectionString,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceConnectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetConnectionString);

        var sourceConnStr = ToUnpooledConnectionString(sourceConnectionString);
        var targetConnStr = ToUnpooledConnectionString(targetConnectionString);
        var sourceDb = GetDatabaseName(sourceConnStr, nameof(sourceConnectionString));
        var targetDb = GetDatabaseName(targetConnStr, nameof(targetConnectionString));

        var lockConn = await TryOpenAsync(sourceConnStr, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Source database '{sourceDb}' does not exist.");

        var lockKey = PostgresBootstrap.ComputeAdvisoryLockKey(sourceConnStr, AdvisoryLockPurpose);
        await using (lockConn.ConfigureAwait(false))
        {
            await AcquireAdvisoryLockAsync(lockConn, lockKey, cancellationToken).ConfigureAwait(false);
            try
            {
                await EnsureNoPreparedTransactionsAsync(lockConn, sourceDb, cancellationToken).ConfigureAwait(false);

                var targetExists = false;
                var targetConn = await TryOpenAsync(targetConnStr, cancellationToken).ConfigureAwait(false);
                if (targetConn is not null)
                {
                    targetExists = true;
                    await using (targetConn.ConfigureAwait(false))
                    {
                        await EnsureNoPreparedTransactionsAsync(targetConn, targetDb, cancellationToken).ConfigureAwait(false);
                    }
                }

                var previousStatus = await ReadMarkerStatusAsync(lockConn, cancellationToken).ConfigureAwait(false);
                if (previousStatus is null)
                {
                    return new SplitRollbackResult(
                        RolledBack: false,
                        PreviousStatus: null,
                        TargetDatabasePreserved: targetExists,
                        Detail: $"No '{MigrationId}' ledger marker found in '{sourceDb}'. Target database '{targetDb}' preserved: {targetExists}.");
                }

                await using (var cmd = lockConn.CreateCommand())
                {
                    cmd.CommandText = """
                        UPDATE hnmo.hnmo_split_migration
                        SET status = @status,
                            rolled_back_at_utc = @now,
                            updated_at_utc = @now
                        WHERE migration_id = @id;
                        """;
                    cmd.Parameters.AddWithValue("status", StatusRolledBack);
                    cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
                    cmd.Parameters.AddWithValue("id", MigrationId);
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                logger?.LogInformation(
                    "Split Season 6.3 migration {MigrationId} marked rolled_back (previous={PreviousStatus}); '{SourceDb}' shared tables remain writable and '{TargetDb}' preserved={TargetPreserved}.",
                    MigrationId,
                    previousStatus,
                    sourceDb,
                    targetDb,
                    targetExists);

                return new SplitRollbackResult(
                    RolledBack: true,
                    PreviousStatus: previousStatus,
                    TargetDatabasePreserved: targetExists,
                    Detail: $"Marked '{MigrationId}' as '{StatusRolledBack}' (previous='{previousStatus}'). Source '{sourceDb}' remains writable; target '{targetDb}' preserved={targetExists}.");
            }
            finally
            {
                await ReleaseAdvisoryLockAsync(lockConn, lockKey).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A newer version, or a store which was forgotten here, made a table in the schema <c>hnmo</c>: whether its rows belong to
    /// Season 6.3 or to the shared database isn't known, so nothing is moved instead of leaving them behind silently.
    /// </summary>
    /// <param name="tables">All tables of the database which is read.</param>
    internal static void StopAtUnknownTables(IEnumerable<(string Schema, string Table)> tables)
    {
        var unknown = tables.Where(static t => t.Schema == "hnmo" && !IsKnownHnmoTable(t.Table)).Select(static t => $"{t.Schema}.{t.Table}").Order(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new UnknownTableException(string.Join(", ", unknown));
        }
    }

    /// <summary>Determines whether it's decided where the rows of a table of the schema <c>hnmo</c> belong.</summary>
    /// <param name="table">The table name.</param>
    /// <returns><c>true</c>, if it is.</returns>
    internal static bool IsKnownHnmoTable(string table)
        => table == "chat_log" || CopiedHnmoTables.Contains(table) || SharedOnlyHnmoTables.Contains(table);

    /// <summary>
    /// Reads the <see cref="MigrationId"/> status from <c>hnmo.hnmo_split_migration</c> if the database and table exist,
    /// without touching <c>config."GameConfiguration"</c> or acquiring an owner migration lock.
    /// </summary>
    /// <param name="connectionString">The connection string targeting the shared database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recorded status string, or <see langword="null"/> if absent.</returns>
    public static async Task<string?> TryReadMarkerStatusAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var unpooled = ToUnpooledConnectionString(connectionString);
        var conn = await TryOpenAsync(unpooled, cancellationToken).ConfigureAwait(false);
        if (conn is null)
        {
            return null;
        }

        await using (conn.ConfigureAwait(false))
        {
            return await ReadMarkerStatusAsync(conn, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<SplitSeasonSixMigrationResult> ExecuteLockedMigrationAsync(
        NpgsqlConnection ledgerConn,
        string sourceConnStr,
        string targetConnStr,
        string sourceDb,
        string targetDb,
        SplitSeasonSixMigrationOptions options,
        CancellationToken cancellationToken)
    {
        var markerStatus = await ReadMarkerStatusAsync(ledgerConn, cancellationToken).ConfigureAwait(false);
        if (string.Equals(markerStatus, StatusCompleted, StringComparison.Ordinal))
        {
            return new SplitSeasonSixMigrationResult(
                SplitMigrationOutcome.Skipped,
                SplitSkipReason.AlreadyCompleted,
                TablesCopied: 0,
                RowsCopied: 0,
                StateFileCopied: false,
                Detail: $"Skipped: {SplitSkipReason.AlreadyCompleted}.");
        }

        var sourceHasLegacyWorld = await HasLegacyWorldAsync(ledgerConn, cancellationToken).ConfigureAwait(false);

        var skip = EvaluateSkipConditions(options.SplitEnabled, options.IsSeasonSixRealm, sourceHasLegacyWorld, markerStatus);
        if (skip != SplitSkipReason.None)
        {
            return new SplitSeasonSixMigrationResult(
                SplitMigrationOutcome.Skipped,
                skip,
                TablesCopied: 0,
                RowsCopied: 0,
                StateFileCopied: false,
                Detail: $"Skipped: {skip}.");
        }

        if (string.Equals(markerStatus, StatusCopyCommitted, StringComparison.Ordinal))
        {
            // The games may have opened on the source since, so a finished copy of that time is never taken over.
            options = options with { StartOver = true };
        }

        if (options.StartOver)
        {
            // This run holds the lock, so an earlier one which is still "in progress" was interrupted.
            if (markerStatus is not null)
            {
                options.Logger?.LogWarning("The earlier move of the Season 6.3 data didn't complete (status '{Status}'); it starts over.", markerStatus);
                markerStatus = StatusFailed;
            }
        }
        else if (string.Equals(markerStatus, StatusInProgress, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Split Season 6.3 migration '{MigrationId}' is already '{StatusInProgress}' in '{sourceDb}'. " +
                "Investigate before retrying or call RollbackAsync.");
        }

        if (string.Equals(markerStatus, StatusFailed, StringComparison.Ordinal) && !options.AllowRetryFailed && !options.StartOver)
        {
            throw new InvalidOperationException(
                $"Split Season 6.3 migration '{MigrationId}' previously '{StatusFailed}' in '{sourceDb}'. " +
                "Investigate the failure in hnmo.hnmo_split_migration_check and pass AllowRetryFailed = true to retry, or call RollbackAsync.");
        }

        options.Progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Checking, 0, 0));
        await EnsureNoPreparedTransactionsAsync(ledgerConn, sourceDb, cancellationToken).ConfigureAwait(false);
        await EnsureLedgerTablesAsync(ledgerConn, cancellationToken).ConfigureAwait(false);

        if (options.StartOver && !string.IsNullOrWhiteSpace(options.SaveDirectory))
        {
            // Files of an earlier try or of an earlier time in the new mode.
            await SplitStateFiles.FinishReturnAsync(sourceConnStr, options.SaveDirectory, cancellationToken).ConfigureAwait(false);
            SplitStateFiles.SetRealmFilesAside(options.SaveDirectory, DateTime.UtcNow);
        }

        // Validate save/hnmo-state.json and session_replication_role privilege BEFORE creating hnmo_s6 or copying rows.
        if (!string.IsNullOrWhiteSpace(options.SaveDirectory))
        {
            ValidateStateFile(options.SaveDirectory);
        }

        await EnsureReplicationRolePrivilegeAsync(ledgerConn, targetDb, cancellationToken).ConfigureAwait(false);

        if (options.StartOver)
        {
            await SetFilledTargetAsideAsync(targetConnStr, targetDb, markerStatus is null, options.Logger, cancellationToken).ConfigureAwait(false);
        }

        var targetExists = await InspectTargetBeforeMigrationAsync(
            targetConnStr,
            targetDb,
            markerStatus,
            cancellationToken).ConfigureAwait(false);

        await MarkInProgressAsync(ledgerConn, sourceDb, targetDb, cancellationToken).ConfigureAwait(false);

        var copyCommitted = false;
        try
        {
            options.Progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Preparing, 0, 0));
            if (!targetExists)
            {
                await PostgresBootstrap.CreateDatabaseAsync(targetConnStr, cancellationToken).ConfigureAwait(false);
            }

            await using var sourceSnapshotConn = new NpgsqlConnection(sourceConnStr);
            await sourceSnapshotConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var sourceSnapshotTx = await sourceSnapshotConn.BeginTransactionAsync(
                System.Data.IsolationLevel.RepeatableRead,
                cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(sourceSnapshotConn, sourceSnapshotTx, "SET TRANSACTION READ ONLY;", cancellationToken).ConfigureAwait(false);

            var sourceLastMigration = await ReadLastAppliedMigrationAsync(sourceSnapshotConn, sourceSnapshotTx, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(sourceLastMigration))
            {
                throw new InvalidOperationException(
                    $"Source database '{sourceDb}' has no applied EF Core migrations in public.\"__EFMigrationsHistory\".");
            }

            await UpdateSourceLastMigrationAsync(ledgerConn, sourceLastMigration, cancellationToken).ConfigureAwait(false);

            // Populate target schema via EF Core IMigrator at the source's exact migration level (never binary-COPY __EFMigrationsHistory).
            await using (var targetEfContext = new EntityDataContext { ConnectionStringOverride = targetConnStr })
            {
                var migrator = targetEfContext.GetService<IMigrator>();
                await migrator.MigrateAsync(sourceLastMigration, cancellationToken).ConfigureAwait(false);
            }

            var sourceTables = await ListBaseTablesAsync(sourceSnapshotConn, sourceSnapshotTx, cancellationToken).ConfigureAwait(false);
            StopAtUnknownTables(sourceTables);
            var tablesToCopy = sourceTables
                .Where(t => ShouldCopyTable(t.Schema, t.Table, options.CopyChatLog))
                .ToList();

            var needsGiftTagTable = tablesToCopy.Any(static t => t.Schema == "data" && t.Table == "GiftItemTag");
            var needsGmLogTable = tablesToCopy.Any(static t => t.Schema == "data" && t.Table == "GmCommandLog");

            await using (var targetSchemaConn = new NpgsqlConnection(targetConnStr))
            {
                await targetSchemaConn.OpenAsync(cancellationToken).ConfigureAwait(false);
                var auxSql = string.Join(
                    Environment.NewLine,
                    PostgresBootstrap.SharedSchemaSql,
                    PostgresItemTraceStore.SchemaSql,
                    PostgresItemAuctionStore.SchemaSql,
                    needsGiftTagTable ? PostgresGiftItemStore.EnsureTableSql : string.Empty,
                    needsGmLogTable ? PostgresGmCommandLogStore.EnsureTableSql : string.Empty);
                await ExecuteNonQueryAsync(targetSchemaConn, null, auxSql, cancellationToken).ConfigureAwait(false);
            }

            var checks = new List<MigrationCheckRecord>();
            long totalRowsCopied = 0;

            await using (var targetConn = new NpgsqlConnection(targetConnStr))
            {
                await targetConn.OpenAsync(cancellationToken).ConfigureAwait(false);
                await using var targetTx = await targetConn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                // Requires superuser or (PG 15+) GRANT SET ON PARAMETER session_replication_role; verified above in EnsureReplicationRolePrivilegeAsync.
                await ExecuteNonQueryAsync(targetConn, targetTx, "SET LOCAL session_replication_role = replica;", cancellationToken).ConfigureAwait(false);

                var copiedPlan = new List<(string Schema, string Table, IReadOnlyList<string> Columns, string? FilterSql)>(tablesToCopy.Count);
                foreach (var (schema, table) in tablesToCopy)
                {
                    options.Progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Copying, copiedPlan.Count, tablesToCopy.Count));
                    if (!await TableExistsAsync(targetConn, targetTx, schema, table, cancellationToken).ConfigureAwait(false))
                    {
                        throw new InvalidOperationException(
                            $"Target database '{targetDb}' is missing table '{schema}.{table}' after migrating to '{sourceLastMigration}'.");
                    }

                    var sourceColumns = await GetCopyableColumnsAsync(sourceSnapshotConn, sourceSnapshotTx, schema, table, cancellationToken).ConfigureAwait(false);
                    var targetColumns = await GetCopyableColumnsAsync(targetConn, targetTx, schema, table, cancellationToken).ConfigureAwait(false);
                    if (FindColumnMismatch(sourceColumns, targetColumns) is { } columnError)
                    {
                        throw new InvalidOperationException(
                            $"Target table '{schema}.{table}' in '{targetDb}' is incompatible with '{sourceDb}': {columnError}.");
                    }

                    var sourceColumnNames = sourceColumns.Select(static c => c.Name).ToList();
                    var filterSql = BuildCopyFilterSql(schema, table);
                    copiedPlan.Add((schema, table, sourceColumnNames, filterSql));
                    await CopyTableBinaryAsync(sourceSnapshotConn, targetConn, schema, table, sourceColumnNames, filterSql, cancellationToken).ConfigureAwait(false);
                }

                options.Progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Comparing, copiedPlan.Count, tablesToCopy.Count));
                await SyncSequencesAsync(targetConn, targetTx, copiedPlan, cancellationToken).ConfigureAwait(false);
                if (copiedPlan.Any(static t => t.Schema == "data" && t.Table == "CashShopCoinGrant"))
                {
                    await ExecuteNonQueryAsync(targetConn, targetTx, SettleCopiedDailyCoinsSql, cancellationToken).ConfigureAwait(false);
                }

                var copiedAccount = false;
                foreach (var (schema, table, _, filterSql) in copiedPlan)
                {
                    var sourceCount = await CountRowsAsync(sourceSnapshotConn, sourceSnapshotTx, schema, table, filterSql, cancellationToken).ConfigureAwait(false);
                    var targetCount = await CountRowsAsync(targetConn, targetTx, schema, table, filterSql: null, cancellationToken).ConfigureAwait(false);
                    var passed = sourceCount == targetCount;
                    checks.Add(new MigrationCheckRecord(
                        $"row_count:{schema}.{table}",
                        passed,
                        sourceCount.ToString(CultureInfo.InvariantCulture),
                        targetCount.ToString(CultureInfo.InvariantCulture),
                        filterSql));
                    totalRowsCopied += targetCount;

                    if (schema == "data" && table == "Account")
                    {
                        copiedAccount = true;
                    }
                }

                if (copiedAccount)
                {
                    var sourceSums = await SumAccountCoinsAsync(sourceSnapshotConn, sourceSnapshotTx, cancellationToken).ConfigureAwait(false);
                    var targetSums = await SumAccountCoinsAsync(targetConn, targetTx, cancellationToken).ConfigureAwait(false);
                    checks.Add(new MigrationCheckRecord(
                        "coin_sum:data.Account.WCoinC",
                        sourceSums.WCoinC == targetSums.WCoinC,
                        sourceSums.WCoinC.ToString(CultureInfo.InvariantCulture),
                        targetSums.WCoinC.ToString(CultureInfo.InvariantCulture),
                        null));
                    checks.Add(new MigrationCheckRecord(
                        "coin_sum:data.Account.WCoinP",
                        sourceSums.WCoinP == targetSums.WCoinP,
                        sourceSums.WCoinP.ToString(CultureInfo.InvariantCulture),
                        targetSums.WCoinP.ToString(CultureInfo.InvariantCulture),
                        null));
                    checks.Add(new MigrationCheckRecord(
                        "coin_sum:data.Account.GoblinPoints",
                        sourceSums.GoblinPoints == targetSums.GoblinPoints,
                        sourceSums.GoblinPoints.ToString(CultureInfo.InvariantCulture),
                        targetSums.GoblinPoints.ToString(CultureInfo.InvariantCulture),
                        null));
                }

                await RecordChecksAsync(ledgerConn, checks, cancellationToken).ConfigureAwait(false);
                var failedChecks = checks.Where(static c => !c.Passed).ToList();
                if (failedChecks.Count > 0)
                {
                    await targetTx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    var summary = string.Join("; ", failedChecks.Take(5).Select(static c => $"{c.CheckName} (source={c.SourceValue}, target={c.TargetValue})"));
                    throw new InvalidOperationException(
                        $"Split Season 6.3 migration verification failed ({failedChecks.Count} check(s)): {summary}. Target transaction was rolled back.");
                }

                // The rows were written without the checks of the foreign keys.
                await SplitSeasonSixReturn.CheckReferencesAsync(targetConn, targetTx, cancellationToken).ConfigureAwait(false);

                // Re-check pg_prepared_xacts immediately prior to commit to narrow the prepared-transaction window.
                await EnsureNoPreparedTransactionsAsync(ledgerConn, sourceDb, cancellationToken).ConfigureAwait(false);
                await targetTx.CommitAsync(cancellationToken).ConfigureAwait(false);
                copyCommitted = true;
                await sourceSnapshotTx.CommitAsync(cancellationToken).ConfigureAwait(false);
                await MarkCopyCommittedAsync(ledgerConn, tablesToCopy.Count, totalRowsCopied, cancellationToken).ConfigureAwait(false);
            }

            options.Progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Finishing, tablesToCopy.Count, tablesToCopy.Count));
            return await FinalizeTargetAsync(
                ledgerConn,
                targetConnStr,
                sourceDb,
                targetDb,
                tablesToCopy.Count,
                totalRowsCopied,
                options,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Whoever starts over doesn't continue this copy: the games open on the source again after the failure.
            if (await TryMarkFailedAsync(ledgerConn, ex.Message, preserveCopyCommitted: copyCommitted && !options.StartOver).ConfigureAwait(false) && options.StartOver)
            {
                await TryDropUnfinishedCopyAsync(targetConnStr, targetDb, options.Logger).ConfigureAwait(false);
            }

            throw;
        }
    }

    private static async Task<SplitSeasonSixMigrationResult> FinalizeTargetAsync(
        NpgsqlConnection ledgerConn,
        string targetConnStr,
        string sourceDb,
        string targetDb,
        int tablesCopied,
        long rowsCopied,
        SplitSeasonSixMigrationOptions options,
        CancellationToken cancellationToken)
    {
        // Forward-migrate target to latest EF Core migration and ensure case-insensitive unique name indexes.
        await using (var forwardContext = new EntityDataContext { ConnectionStringOverride = targetConnStr })
        {
            await forwardContext.GetService<IMigrator>().MigrateAsync(null, cancellationToken).ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureCaseInsensitiveNameIndexesAsync(targetConnStr, options.Logger, cancellationToken).ConfigureAwait(false);

        var stateFileCopied = false;
        if (!string.IsNullOrWhiteSpace(options.SaveDirectory))
        {
            stateFileCopied = SplitStateFile(options.SaveDirectory);
            SplitStateFiles.RememberMovedFiles(options.SaveDirectory);
            SplitWorldsFile(options.SaveDirectory);
        }

        await MarkCompletedAsync(ledgerConn, tablesCopied, rowsCopied, stateFileCopied, cancellationToken).ConfigureAwait(false);

        options.Logger?.LogInformation(
            "Split Season 6.3 migration {MigrationId} completed: {Tables} table(s), {Rows} row(s), stateFileCopied={StateFileCopied}. Source '{SourceDb}' kept frozen.",
            MigrationId,
            tablesCopied,
            rowsCopied,
            stateFileCopied,
            sourceDb);

        return new SplitSeasonSixMigrationResult(
            SplitMigrationOutcome.Migrated,
            SplitSkipReason.None,
            TablesCopied: tablesCopied,
            RowsCopied: rowsCopied,
            StateFileCopied: stateFileCopied,
            Detail: $"Migrated {tablesCopied} table(s) and {rowsCopied} row(s) from '{sourceDb}' to '{targetDb}'.");
    }

    /// <summary>Renames a target database which already holds rows, or which this migration didn't make, so that it is kept.</summary>
    private static async Task SetFilledTargetAsideAsync(string targetConnStr, string targetDb, bool isUnknown, ILogger? logger, CancellationToken cancellationToken)
    {
        if (await TryOpenAsync(targetConnStr, cancellationToken).ConfigureAwait(false) is not { } targetConn)
        {
            return;
        }

        await using (targetConn.ConfigureAwait(false))
        {
            await EnsureNoPreparedTransactionsAsync(targetConn, targetDb, cancellationToken).ConfigureAwait(false);
            var tables = await ListBaseTablesAsync(targetConn, null, cancellationToken).ConfigureAwait(false);
            var hasRows = isUnknown && tables.Count > 0;
            foreach (var (schema, table) in hasRows ? [] : tables)
            {
                if ((schema, table) is not ("public", "__EFMigrationsHistory")
                    && await HasAnyRowAsync(targetConn, null, schema, table, cancellationToken).ConfigureAwait(false))
                {
                    hasRows = true;
                    break;
                }
            }

            if (!hasRows)
            {
                return;
            }
        }

        var keptName = await OldWorldDatabase.SetAsideAsync(targetConnStr, cancellationToken).ConfigureAwait(false);
        logger?.LogWarning("The database '{TargetDb}' already held data. It is kept as '{KeptName}'.", targetDb, keptName);
    }

    private static async Task<bool> InspectTargetBeforeMigrationAsync(
        string targetConnStr,
        string targetDb,
        string? markerStatus,
        CancellationToken cancellationToken)
    {
        var targetConn = await TryOpenAsync(targetConnStr, cancellationToken).ConfigureAwait(false);
        if (targetConn is null)
        {
            return false;
        }

        await using (targetConn.ConfigureAwait(false))
        {
            await EnsureNoPreparedTransactionsAsync(targetConn, targetDb, cancellationToken).ConfigureAwait(false);

            var tables = await ListBaseTablesAsync(targetConn, null, cancellationToken).ConfigureAwait(false);
            if (tables.Count == 0)
            {
                return true;
            }

            if (markerStatus is null)
            {
                throw new InvalidOperationException(
                    $"Target database '{targetDb}' already contains {tables.Count} table(s) without a '{MigrationId}' ledger marker. " +
                    "Refusing to overwrite or merge into an unmarked database.");
            }

            // On retry after failed or rolled_back, allow reusing schema-only target DBs (where COPY rolled back),
            // but fail closed if any copied realm/aux table already holds data rows.
            foreach (var (schema, table) in tables)
            {
                if (string.Equals(schema, "public", StringComparison.Ordinal)
                    && string.Equals(table, "__EFMigrationsHistory", StringComparison.Ordinal))
                {
                    continue;
                }

                if (await HasAnyRowAsync(targetConn, null, schema, table, cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        $"Target database '{targetDb}' already contains rows in '{schema}.{table}' (ledger status='{markerStatus}'). " +
                        "Never auto-dropping target database; archive or drop it explicitly before re-running the migration.");
                }
            }

            return true;
        }
    }

    private static async Task CopyTableBinaryAsync(
        NpgsqlConnection sourceConn,
        NpgsqlConnection targetConn,
        string schema,
        string table,
        IReadOnlyList<string> columns,
        string? filterSql,
        CancellationToken cancellationToken)
    {
        var quotedTable = $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
        var colList = string.Join(", ", columns.Select(QuoteIdentifier));
        var copyOutSql = filterSql is null
            ? $"COPY {quotedTable} ({colList}) TO STDOUT (FORMAT BINARY)"
            : $"COPY (SELECT {colList} FROM {quotedTable} {filterSql}) TO STDOUT (FORMAT BINARY)";
        var copyInSql = $"COPY {quotedTable} ({colList}) FROM STDIN (FORMAT BINARY)";

        await using var sourceStream = await sourceConn.BeginRawBinaryCopyAsync(copyOutSql, cancellationToken).ConfigureAwait(false);
        await using var targetStream = await targetConn.BeginRawBinaryCopyAsync(copyInSql, cancellationToken).ConfigureAwait(false);
        await sourceStream.CopyToAsync(targetStream, cancellationToken).ConfigureAwait(false);
        await targetStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task SyncSequencesAsync(
        NpgsqlConnection targetConn,
        NpgsqlTransaction targetTx,
        IReadOnlyList<(string Schema, string Table, IReadOnlyList<string> Columns, string? FilterSql)> copiedPlan,
        CancellationToken cancellationToken)
    {
        foreach (var (schema, table, columns, _) in copiedPlan)
        {
            var quotedTable = $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
            foreach (var column in columns)
            {
                string? sequenceName;
                await using (var seqCmd = targetConn.CreateCommand())
                {
                    seqCmd.Transaction = targetTx;
                    seqCmd.CommandText = "SELECT pg_get_serial_sequence(@tbl, @col);";
                    seqCmd.Parameters.AddWithValue("tbl", quotedTable);
                    seqCmd.Parameters.AddWithValue("col", column);
                    sequenceName = await seqCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
                }

                if (string.IsNullOrEmpty(sequenceName))
                {
                    continue;
                }

                var quotedCol = QuoteIdentifier(column);
                await using var setCmd = targetConn.CreateCommand();
                setCmd.Transaction = targetTx;
                setCmd.CommandText = $"""
                    SELECT setval(
                        @seq,
                        COALESCE((SELECT MAX({quotedCol}) FROM {quotedTable}), 1),
                        EXISTS (SELECT 1 FROM {quotedTable})
                    );
                    """;
                setCmd.Parameters.AddWithValue("seq", sequenceName);
                await setCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Records that Season 6.3 lives in its own database from now on, although it had no world to move.</summary>
    /// <param name="sourceConnectionString">Connection string for the shared database.</param>
    /// <param name="targetConnectionString">Connection string for Season 6.3's own database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async Task MarkNothingToMoveAsync(string sourceConnectionString, string targetConnectionString, CancellationToken cancellationToken)
    {
        await using var conn = await TryOpenAsync(ToUnpooledConnectionString(sourceConnectionString), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The shared database doesn't exist yet.");
        await EnsureLedgerTablesAsync(conn, cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO hnmo.hnmo_split_migration (migration_id, status, source_database, target_database, started_at_utc, completed_at_utc, updated_at_utc)
            VALUES (@id, @status, @source, @target, now(), now(), now())
            ON CONFLICT (migration_id) DO UPDATE
            SET status = EXCLUDED.status, tables_copied = 0, rows_copied = 0, error_message = NULL,
                started_at_utc = now(), completed_at_utc = now(), rolled_back_at_utc = NULL, updated_at_utc = now();
            """;
        cmd.Parameters.AddWithValue("id", MigrationId);
        cmd.Parameters.AddWithValue("status", StatusCompleted);
        cmd.Parameters.AddWithValue("source", GetDatabaseName(sourceConnectionString, nameof(sourceConnectionString)));
        cmd.Parameters.AddWithValue("target", GetDatabaseName(targetConnectionString, nameof(targetConnectionString)));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<bool> HasLegacyWorldAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(conn, null, "public", "__EFMigrationsHistory", cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (!await TableExistsAsync(conn, null, "config", "GameConfiguration", cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        return await HasAnyRowAsync(conn, null, "config", "GameConfiguration", cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string?> ReadMarkerStatusAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(conn, null, "hnmo", "hnmo_split_migration", cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT status FROM hnmo.hnmo_split_migration WHERE migration_id = @id LIMIT 1;";
        cmd.Parameters.AddWithValue("id", MigrationId);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    internal static async Task EnsureNoPreparedTransactionsAsync(NpgsqlConnection conn, string databaseName, CancellationToken cancellationToken)
    {
        var gids = new List<string>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT gid FROM pg_prepared_xacts WHERE database = current_database() ORDER BY gid;";
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                gids.Add(reader.GetString(0));
            }
        }

        if (gids.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot proceed with split Season 6.3 migration because database '{databaseName}' has {gids.Count} pending prepared transaction(s): {string.Join(", ", gids)}.");
        }
    }

    internal static async Task EnsureReplicationRolePrivilegeAsync(
        NpgsqlConnection conn,
        string targetDb,
        CancellationToken cancellationToken)
    {
        int serverVersionNum;
        bool isSuperuser;
        await using (var roleCmd = conn.CreateCommand())
        {
            roleCmd.CommandText = """
                SELECT current_setting('server_version_num')::int,
                       COALESCE((SELECT r.rolsuper FROM pg_roles r WHERE r.rolname = current_user), FALSE);
                """;
            await using var reader = await roleCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            serverVersionNum = reader.GetInt32(0);
            isSuperuser = reader.GetBoolean(1);
        }

        var hasParamPrivilege = false;
        if (!isSuperuser && serverVersionNum >= 150000)
        {
            await using var privCmd = conn.CreateCommand();
            privCmd.CommandText = "SELECT has_parameter_privilege(current_user, 'session_replication_role', 'SET');";
            hasParamPrivilege = await privCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }

        if (!EvaluateReplicationRolePrivilege(isSuperuser, serverVersionNum, hasParamPrivilege))
        {
            throw new InvalidOperationException(
                $"Split Season 6.3 migration requires PostgreSQL privilege to run 'SET LOCAL session_replication_role = replica' while copying into '{targetDb}'. " +
                "Run with a superuser role or (on PostgreSQL 15+) execute: GRANT SET ON PARAMETER session_replication_role TO <role>;");
        }
    }

    private static async Task EnsureLedgerTablesAsync(NpgsqlConnection conn, CancellationToken cancellationToken)
    {
        await ExecuteNonQueryAsync(conn, null, LedgerSchemaSql, cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryAsync(
            conn,
            null,
            """
            ALTER TABLE hnmo.hnmo_split_migration DROP CONSTRAINT IF EXISTS ck_hnmo_split_migration_status;
            ALTER TABLE hnmo.hnmo_split_migration ADD CONSTRAINT ck_hnmo_split_migration_status
                CHECK (status IN ('in_progress', 'copy_committed', 'completed', 'failed', 'rolled_back'));
            """,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task MarkCopyCommittedAsync(
        NpgsqlConnection conn,
        int tablesCopied,
        long rowsCopied,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE hnmo.hnmo_split_migration
            SET status = @status,
                tables_copied = @tablesCopied,
                rows_copied = @rowsCopied,
                error_message = NULL,
                updated_at_utc = @now
            WHERE migration_id = @id;
            """;
        cmd.Parameters.AddWithValue("status", StatusCopyCommitted);
        cmd.Parameters.AddWithValue("tablesCopied", tablesCopied);
        cmd.Parameters.AddWithValue("rowsCopied", rowsCopied);
        cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
        cmd.Parameters.AddWithValue("id", MigrationId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task MarkInProgressAsync(
        NpgsqlConnection conn,
        string sourceDb,
        string targetDb,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var upsertCmd = conn.CreateCommand())
        {
            upsertCmd.Transaction = tx;
            upsertCmd.CommandText = """
                INSERT INTO hnmo.hnmo_split_migration
                    (migration_id, status, source_database, target_database, source_last_migration, started_at_utc, completed_at_utc, rolled_back_at_utc, tables_copied, rows_copied, state_file_copied, error_message, updated_at_utc)
                VALUES
                    (@id, @status, @sourceDb, @targetDb, NULL, @now, NULL, NULL, 0, 0, FALSE, NULL, @now)
                ON CONFLICT (migration_id) DO UPDATE SET
                    status = EXCLUDED.status,
                    source_database = EXCLUDED.source_database,
                    target_database = EXCLUDED.target_database,
                    source_last_migration = NULL,
                    started_at_utc = EXCLUDED.started_at_utc,
                    completed_at_utc = NULL,
                    rolled_back_at_utc = NULL,
                    tables_copied = 0,
                    rows_copied = 0,
                    state_file_copied = FALSE,
                    error_message = NULL,
                    updated_at_utc = EXCLUDED.updated_at_utc;
                """;
            upsertCmd.Parameters.AddWithValue("id", MigrationId);
            upsertCmd.Parameters.AddWithValue("status", StatusInProgress);
            upsertCmd.Parameters.AddWithValue("sourceDb", sourceDb);
            upsertCmd.Parameters.AddWithValue("targetDb", targetDb);
            upsertCmd.Parameters.AddWithValue("now", now);
            await upsertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var clearChecksCmd = conn.CreateCommand())
        {
            clearChecksCmd.Transaction = tx;
            clearChecksCmd.CommandText = "DELETE FROM hnmo.hnmo_split_migration_check WHERE migration_id = @id;";
            clearChecksCmd.Parameters.AddWithValue("id", MigrationId);
            await clearChecksCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateSourceLastMigrationAsync(NpgsqlConnection conn, string sourceLastMigration, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE hnmo.hnmo_split_migration
            SET source_last_migration = @lastMigration,
                updated_at_utc = @now
            WHERE migration_id = @id;
            """;
        cmd.Parameters.AddWithValue("lastMigration", sourceLastMigration);
        cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
        cmd.Parameters.AddWithValue("id", MigrationId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task RecordChecksAsync(
        NpgsqlConnection conn,
        IReadOnlyList<MigrationCheckRecord> checks,
        CancellationToken cancellationToken)
    {
        if (checks.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(conn, tx);
        foreach (var check in checks)
        {
            var batchCmd = new NpgsqlBatchCommand("""
                INSERT INTO hnmo.hnmo_split_migration_check
                    (migration_id, check_name, passed, source_value, target_value, detail, checked_at_utc)
                VALUES
                    (@id, @name, @passed, @sourceValue, @targetValue, @detail, @now);
                """);
            batchCmd.Parameters.AddWithValue("id", MigrationId);
            batchCmd.Parameters.AddWithValue("name", check.CheckName);
            batchCmd.Parameters.AddWithValue("passed", check.Passed);
            batchCmd.Parameters.AddWithValue("sourceValue", check.SourceValue);
            batchCmd.Parameters.AddWithValue("targetValue", check.TargetValue);
            batchCmd.Parameters.AddWithValue("detail", (object?)check.Detail ?? DBNull.Value);
            batchCmd.Parameters.AddWithValue("now", now);
            batch.BatchCommands.Add(batchCmd);
        }

        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task MarkCompletedAsync(
        NpgsqlConnection conn,
        int tablesCopied,
        long rowsCopied,
        bool stateFileCopied,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE hnmo.hnmo_split_migration
            SET status = @status,
                completed_at_utc = @now,
                tables_copied = @tablesCopied,
                rows_copied = @rowsCopied,
                state_file_copied = @stateFileCopied,
                error_message = NULL,
                updated_at_utc = @now
            WHERE migration_id = @id;
            """;
        cmd.Parameters.AddWithValue("status", StatusCompleted);
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("tablesCopied", tablesCopied);
        cmd.Parameters.AddWithValue("rowsCopied", rowsCopied);
        cmd.Parameters.AddWithValue("stateFileCopied", stateFileCopied);
        cmd.Parameters.AddWithValue("id", MigrationId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the copy which this run made and couldn't finish. Nobody has opened it, everything in it is still in the shared
    /// database, and each try would leave another one on the host's disk. An earlier database was set aside before and stays.
    /// </summary>
    private static async Task TryDropUnfinishedCopyAsync(string targetConnStr, string targetDb, ILogger? logger)
    {
        try
        {
            var maintenance = new NpgsqlConnectionStringBuilder(targetConnStr) { Database = "postgres" };
            await using var conn = new NpgsqlConnection(maintenance.ConnectionString);
            await conn.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS {QuoteIdentifier(targetDb)};";
            cmd.CommandTimeout = 0;
            await cmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
            logger?.LogInformation("The unfinished copy '{TargetDb}' was deleted; the data is in the shared database as before.", targetDb);
        }
        catch (NpgsqlException ex)
        {
            logger?.LogWarning(ex, "The unfinished copy '{TargetDb}' couldn't be deleted; the next try sets it aside.", targetDb);
        }
    }

    /// <summary>Records the failure.</summary>
    /// <returns><c>true</c>, if it's recorded; <c>false</c>, if the move is recorded as completed after all or the database doesn't answer.</returns>
    private static async Task<bool> TryMarkFailedAsync(NpgsqlConnection conn, string errorMessage, bool preserveCopyCommitted = false)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE hnmo.hnmo_split_migration
                SET status = @status,
                    error_message = @error,
                    updated_at_utc = @now
                WHERE migration_id = @id AND status <> 'completed';
                """;
            cmd.Parameters.AddWithValue("status", preserveCopyCommitted ? StatusCopyCommitted : StatusFailed);
            cmd.Parameters.AddWithValue("error", errorMessage.Length > 4000 ? errorMessage[..4000] : errorMessage);
            cmd.Parameters.AddWithValue("now", DateTime.UtcNow);
            cmd.Parameters.AddWithValue("id", MigrationId);
            return await cmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false) > 0;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            // Best-effort status persistence; caller rethrows the original failure.
            return false;
        }
    }

    internal static async Task<string?> ReadLastAppliedMigrationAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;""";
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    internal static async Task<List<(string Schema, string Table)>> ListBaseTablesAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        CancellationToken cancellationToken)
    {
        var tables = new List<(string Schema, string Table)>();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT table_schema, table_name
            FROM information_schema.tables
            WHERE table_type = 'BASE TABLE'
              AND table_schema NOT IN ('pg_catalog', 'information_schema')
            ORDER BY table_schema, table_name;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tables.Add((reader.GetString(0), reader.GetString(1)));
        }

        return tables;
    }

    internal static async Task<List<(string Name, string UdtName, string DataType)>> GetCopyableColumnsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string schema,
        string table,
        CancellationToken cancellationToken)
    {
        var columns = new List<(string Name, string UdtName, string DataType)>();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT column_name, udt_name, data_type
            FROM information_schema.columns
            WHERE table_schema = @schema
              AND table_name = @table
              AND is_generated = 'NEVER'
            ORDER BY ordinal_position;
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.Parameters.AddWithValue("table", table);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return columns;
    }

    internal static async Task<long> CountRowsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string schema,
        string table,
        string? filterSql,
        CancellationToken cancellationToken)
    {
        var quotedTable = $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = 0;
        cmd.CommandText = filterSql is null
            ? $"SELECT COUNT(*) FROM {quotedTable};"
            : $"SELECT COUNT(*) FROM {quotedTable} {filterSql};";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static async Task<(decimal WCoinC, decimal WCoinP, decimal GoblinPoints)> SumAccountCoinsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = 0;
        cmd.CommandText = """
            SELECT COALESCE(SUM("WCoinC"::numeric), 0),
                   COALESCE(SUM("WCoinP"::numeric), 0),
                   COALESCE(SUM("GoblinPoints"::numeric), 0)
            FROM data."Account";
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return (reader.GetDecimal(0), reader.GetDecimal(1), reader.GetDecimal(2));
    }

    internal static async Task<bool> TableExistsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string schema,
        string table,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT to_regclass(@qualifiedName) IS NOT NULL;";
        cmd.Parameters.AddWithValue("qualifiedName", $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}");
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task<bool> HasAnyRowAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string schema,
        string table,
        CancellationToken cancellationToken)
    {
        var quotedTable = $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT EXISTS (SELECT 1 FROM {quotedTable});";
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    internal static async Task AcquireAdvisoryLockAsync(NpgsqlConnection conn, long key, CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 0;
        cmd.CommandText = "SELECT pg_advisory_lock(@key);";
        cmd.Parameters.AddWithValue("key", key);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task ReleaseAdvisoryLockAsync(NpgsqlConnection conn, long key)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT pg_advisory_unlock(@key);";
            cmd.Parameters.AddWithValue("key", key);
            await cmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (NpgsqlException)
        {
            // Closing the unpooled connection releases the session advisory lock automatically.
        }
    }

    internal static async Task<NpgsqlConnection?> TryOpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var conn = new NpgsqlConnection(connectionString);
        try
        {
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
            return conn;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await conn.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static async Task ExecuteNonQueryAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = 0;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static string ToUnpooledConnectionString(string connectionString)
        => new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;

    internal static string GetDatabaseName(string connectionString, string paramName)
    {
        var db = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (string.IsNullOrWhiteSpace(db))
        {
            throw new ArgumentException("Connection string must specify a database name.", paramName);
        }

        return db.Trim();
    }

    internal static string QuoteIdentifier(string identifier)
        => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private sealed record MigrationCheckRecord(
        string CheckName,
        bool Passed,
        string SourceValue,
        string TargetValue,
        string? Detail);
}

/// <summary>The database has tables of which it isn't known where their rows belong.</summary>
/// <param name="tables">The names of the tables.</param>
internal sealed class UnknownTableException(string tables) : InvalidOperationException($"This version doesn't know the tables {tables}.")
{
    /// <summary>Gets the names of the tables.</summary>
    public string Tables { get; } = tables;
}
