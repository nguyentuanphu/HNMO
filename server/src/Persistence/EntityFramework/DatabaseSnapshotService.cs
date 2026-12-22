// <copyright file="DatabaseSnapshotService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Implementation of the <see cref="IDatabaseSnapshotService"/> which uses the COPY command of postgres.
/// Each table is written into its own entry of a zip archive, in the binary format of postgres.
/// The archive also contains a manifest with the applied database migrations, so that a snapshot of
/// an older server can be restored: its schema is created first, and the migrations which came
/// afterwards are applied to the restored data.
/// </summary>
public class DatabaseSnapshotService : IDatabaseSnapshotService
{
    /// <summary>
    /// The name of the archive entry which describes the snapshot.
    /// </summary>
    private const string ManifestEntryName = "manifest.json";

    /// <summary>
    /// The version of the snapshot format. It's increased when the layout of the archive changes.
    /// </summary>
    private const int CurrentFormatVersion = 2;

    internal const string ResetIdentitySequencesSql = """
        DO $$
        DECLARE
            seq text;
            max_id bigint;
        BEGIN
            seq := pg_get_serial_sequence('hnmo.chat_log', 'id');
            IF seq IS NOT NULL THEN
                SELECT MAX(id) INTO max_id FROM hnmo.chat_log;
                IF max_id IS NULL THEN
                    PERFORM setval(seq, 1, false);
                ELSE
                    PERFORM setval(seq, max_id, true);
                END IF;
            END IF;

            seq := pg_get_serial_sequence('hnmo.item_trace_event', 'id');
            IF seq IS NOT NULL THEN
                EXECUTE 'SELECT MAX(id)::bigint FROM hnmo.item_trace_event' INTO max_id;
                IF max_id IS NULL THEN
                    PERFORM setval(seq, 1, false);
                ELSE
                    PERFORM setval(seq, max_id, true);
                END IF;
            END IF;

            seq := pg_get_serial_sequence('data."HnmoCrossWhisper"', 'Id');
            IF seq IS NOT NULL THEN
                EXECUTE 'SELECT MAX("Id")::bigint FROM data."HnmoCrossWhisper"' INTO max_id;
                IF max_id IS NULL THEN
                    PERFORM setval(seq, 1, false);
                ELSE
                    PERFORM setval(seq, max_id, true);
                END IF;
            END IF;
        END
        $$;
        """;

    private const string TableEntryExtension = ".bin";

    private static readonly string[] IncludedSchemas =
    [
        SchemaNames.Configuration,
        SchemaNames.AccountData,
        SchemaNames.Guild,
        SchemaNames.Friend,
        SchemaNames.AdminPanel,
        SchemaNames.Hnmo,
    ];

    private readonly string? _connectionStringOverride;
    private readonly ILogger? _logger;
    private readonly Func<NpgsqlConnection, string, CancellationToken, Task>? _dropOldDatabaseAsync;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseSnapshotService"/> class.
    /// </summary>
    /// <param name="logger">Optional logger for restore and cleanup diagnostics.</param>
    public DatabaseSnapshotService(ILogger<DatabaseSnapshotService>? logger = null)
        : this(null, logger, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseSnapshotService"/> class targeting an explicit connection string.
    /// </summary>
    /// <param name="connectionStringOverride">Optional PostgreSQL connection string override.</param>
    /// <param name="logger">Optional logger for restore and cleanup diagnostics.</param>
    /// <param name="dropOldDatabaseAsync">Optional test seam for dropping the <c>_old_</c> backup database after swap.</param>
    internal DatabaseSnapshotService(
        string? connectionStringOverride,
        ILogger? logger = null,
        Func<NpgsqlConnection, string, CancellationToken, Task>? dropOldDatabaseAsync = null)
    {
        this._connectionStringOverride = connectionStringOverride;
        this._logger = logger;
        this._dropOldDatabaseAsync = dropOldDatabaseAsync;
    }

    /// <summary>
    /// Gets the combined runtime DDL executed before loading snapshot data so all non-EF tables exist.
    /// </summary>
    internal static string RuntimeSchemaSql => string.Join(
        Environment.NewLine,
        PostgresBootstrap.SharedSchemaSql,
        PostgresItemTraceStore.SchemaSql,
        AdminRbacMigration.SchemaSql,
        PostgresGiftItemStore.EnsureTableSql,
        PostgresGmCommandLogStore.EnsureTableSql,
        PostgresArenaShared.SchemaSql);

    /// <inheritdoc />
    public async Task CreateSnapshotAsync(Stream outputStream, CancellationToken cancellationToken = default)
    {
        await using var connection = await this.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true);

        var tables = await GetTableNamesAsync(connection, cancellationToken).ConfigureAwait(false);
        var manifest = new SnapshotManifest(
            CurrentFormatVersion,
            DateTime.UtcNow,
            await this.GetAppliedMigrationsAsync<EntityDataContext>(cancellationToken).ConfigureAwait(false),
            await this.GetAppliedMigrationsAsync<AdminPanelContext>(cancellationToken).ConfigureAwait(false),
            tables.Select(table => table.ToString()).ToArray());

        var manifestEntry = archive.CreateEntry(ManifestEntryName);
        await using (var manifestStream = manifestEntry.Open())
        {
            await JsonSerializer.SerializeAsync(manifestStream, manifest, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.CreateEntry($"{table}{TableEntryExtension}");
            await using var entryStream = entry.Open();
            await using var copyStream = await connection
                .BeginRawBinaryCopyAsync($"COPY {table.ToQuotedString()} TO STDOUT (FORMAT BINARY)", cancellationToken)
                .ConfigureAwait(false);
            await copyStream.CopyToAsync(entryStream, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<string?> GetRestoreBlockingReasonAsync(Stream inputStream, CancellationToken cancellationToken = default)
    {
        var previousPosition = inputStream.Position;
        try
        {
            using var archive = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
            if (await ReadManifestAsync(archive, cancellationToken).ConfigureAwait(false) is not { } manifest)
            {
                return "The selected file is no database snapshot.";
            }

            if (manifest.FormatVersion != CurrentFormatVersion)
            {
                return $"The snapshot was created in format version {manifest.FormatVersion}, but this server expects version {CurrentFormatVersion}.";
            }

            return this.GetIncompatibilityReason<EntityDataContext>(manifest.Migrations, "game database")
                   ?? this.GetIncompatibilityReason<AdminPanelContext>(manifest.AdminPanelMigrations, "admin panel database");
        }
        catch (InvalidDataException)
        {
            return "The selected file is no zip archive.";
        }
        finally
        {
            inputStream.Position = previousPosition;
        }
    }

    /// <inheritdoc />
    public async Task RestoreSnapshotAsync(Stream inputStream, CancellationToken cancellationToken = default)
    {
        using var archive = new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
        var manifest = await ReadManifestAsync(archive, cancellationToken).ConfigureAwait(false)
                       ?? throw new ArgumentException($"The archive doesn't contain a {ManifestEntryName}, so it's no database snapshot.", nameof(inputStream));

        if (manifest.FormatVersion != CurrentFormatVersion)
        {
            throw new InvalidOperationException(
                $"The snapshot was created in format version {manifest.FormatVersion}, but this server expects version {CurrentFormatVersion}.");
        }

        if ((this.GetIncompatibilityReason<EntityDataContext>(manifest.Migrations, "game database")
             ?? this.GetIncompatibilityReason<AdminPanelContext>(manifest.AdminPanelMigrations, "admin panel database")) is { } incompatibility)
        {
            throw new InvalidOperationException(incompatibility);
        }

        ValidateArchiveEntries(archive, manifest.Tables);

        var targetConnectionString = await this.GetTargetConnectionStringAsync(cancellationToken).ConfigureAwait(false);
        var targetBuilder = new NpgsqlConnectionStringBuilder(targetConnectionString);
        var targetDatabase = targetBuilder.Database;
        if (string.IsNullOrWhiteSpace(targetDatabase))
        {
            throw new InvalidOperationException("The target connection string does not specify a database name.");
        }

        var maintenanceConnectionString = new NpgsqlConnectionStringBuilder(targetConnectionString)
        {
            Database = "postgres",
        }.ConnectionString;

        var prefix = PostgresBootstrap.GetSnapshotPrefix(targetDatabase);
        var stagingDatabase = $"{prefix}_rst_{Guid.NewGuid():N}";
        var stagingConnectionString = new NpgsqlConnectionStringBuilder(targetConnectionString)
        {
            Database = stagingDatabase,
        }.ConnectionString;

        // Build, validate, and populate a temporary staging database before touching the live target database.
        await ExecuteMaintenanceSqlAsync(
            maintenanceConnectionString,
            $"CREATE DATABASE {QuoteIdentifier(stagingDatabase)}",
            cancellationToken).ConfigureAwait(false);

        try
        {
            // The data of the snapshot fits to the database schema of the moment when it was created,
            // so we build exactly that schema first. Afterwards, the migrations which came later are
            // applied to the restored data, like it would happen for a running server.
            await this.MigrateToSnapshotStateAsync<EntityDataContext>(manifest.Migrations, stagingConnectionString, cancellationToken).ConfigureAwait(false);
            await this.MigrateToSnapshotStateAsync<AdminPanelContext>(manifest.AdminPanelMigrations, stagingConnectionString, cancellationToken).ConfigureAwait(false);

            await using (var stagingConnection = new NpgsqlConnection(stagingConnectionString))
            {
                await stagingConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
                PostgresBootstrap.InvalidateSharedSchemaCache(stagingConnectionString);
                await EnsureRuntimeTablesAsync(stagingConnection, cancellationToken).ConfigureAwait(false);

                var existingTables = (await GetTableNamesAsync(stagingConnection, cancellationToken).ConfigureAwait(false))
                    .Select(table => table.ToString())
                    .ToHashSet(StringComparer.Ordinal);
                if (manifest.Tables.FirstOrDefault(table => !existingTables.Contains(table)) is { } missingTable)
                {
                    throw new InvalidOperationException($"The table '{missingTable}' of the snapshot doesn't exist in the created database. The snapshot can't be restored.");
                }

                await using var transaction = await stagingConnection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

                // The tables reference each other in circles, so we can't insert them in a dependency order.
                // Like pg_restore, we disable the foreign key checks for this transaction instead.
                await DisableForeignKeyChecksAsync(stagingConnection, cancellationToken).ConfigureAwait(false);

                foreach (var tableName in manifest.Tables)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entry = archive.GetEntry($"{tableName}{TableEntryExtension}")
                                ?? throw new InvalidOperationException($"The archive doesn't contain the data of table '{tableName}', which is listed in its manifest.");

                    var table = TableName.Parse(tableName);
                    await using var entryStream = entry.Open();
                    await using var copyStream = await stagingConnection
                        .BeginRawBinaryCopyAsync($"COPY {table.ToQuotedString()} FROM STDIN (FORMAT BINARY)", cancellationToken)
                        .ConfigureAwait(false);
                    await entryStream.CopyToAsync(copyStream, cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                await ResetIdentitySequencesAsync(stagingConnection, cancellationToken).ConfigureAwait(false);
            }

            // Bring the restored data to the current state of this server before swapping.
            await this.MigrateToAsync<EntityDataContext>(null, stagingConnectionString, cancellationToken).ConfigureAwait(false);
            await this.MigrateToAsync<AdminPanelContext>(null, stagingConnectionString, cancellationToken).ConfigureAwait(false);

            await this.SwapDatabasesAsync(maintenanceConnectionString, stagingDatabase, targetDatabase, cancellationToken).ConfigureAwait(false);
            PostgresBootstrap.InvalidateSharedSchemaCache(targetConnectionString);
        }
        catch
        {
            await DropDatabaseIfExistsAsync(maintenanceConnectionString, stagingDatabase).ConfigureAwait(false);
            throw;
        }
    }

    private static void ValidateArchiveEntries(ZipArchive archive, string[] tables)
    {
        foreach (var tableName in tables)
        {
            _ = TableName.Parse(tableName);
            if (archive.GetEntry($"{tableName}{TableEntryExtension}") is null)
            {
                throw new InvalidOperationException($"The archive doesn't contain the data of table '{tableName}', which is listed in its manifest.");
            }
        }
    }

    /// <summary>
    /// Determines why a snapshot with the given migrations can't be restored by this server.
    /// The snapshot may be older than this server - the migrations which came later are applied
    /// to the restored data then. It can't be newer, because we don't know its schema.
    /// </summary>
    /// <typeparam name="TContext">The type of the database context.</typeparam>
    /// <param name="snapshotMigrations">The migrations which were applied when the snapshot was created.</param>
    /// <param name="databaseName">The name of the database, for the message.</param>
    /// <returns>The reason why it can't be restored; <c>null</c>, if it can be restored.</returns>
    private string? GetIncompatibilityReason<TContext>(string[] snapshotMigrations, string databaseName)
        where TContext : DbContext, new()
    {
        using var context = this.CreateContext<TContext>();
        var knownMigrations = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var unknownMigrations = snapshotMigrations.Where(migration => !knownMigrations.Contains(migration)).ToList();
        if (unknownMigrations.Count > 0)
        {
            return $"The snapshot of the {databaseName} was created by a newer or different version of the server: "
                   + $"it contains the unknown database migration '{unknownMigrations[0]}'. "
                   + "Please use the data backup (json) to transfer the data.";
        }

        return null;
    }

    private async Task MigrateToSnapshotStateAsync<TContext>(string[] snapshotMigrations, string connectionString, CancellationToken cancellationToken)
        where TContext : DbContext, new()
    {
        if (snapshotMigrations.Length == 0)
        {
            // This database didn't exist when the snapshot was created; it's created below, when
            // the remaining migrations are applied.
            return;
        }

        await using var context = this.CreateContext<TContext>(connectionString);

        // The migrations are applied in the order of their identifier. When a migration was added
        // later with an earlier identifier - which happens when branches are merged - it's applied
        // here, too. That's not a problem as long as it doesn't change a table of the snapshot;
        // otherwise the copy of that table fails, and the restore is rolled back.
        var target = context.Database.GetMigrations().Last(snapshotMigrations.Contains);
        await this.MigrateToAsync<TContext>(target, connectionString, cancellationToken).ConfigureAwait(false);
    }

    private async Task MigrateToAsync<TContext>(string? targetMigration, string connectionString, CancellationToken cancellationToken)
        where TContext : DbContext, new()
    {
        await using var context = this.CreateContext<TContext>(connectionString);
        if (targetMigration is null && !context.Database.GetMigrations().Any())
        {
            return;
        }

        await context.Database.GetService<IMigrator>()
            .MigrateAsync(targetMigration, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task EnsureRuntimeTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = RuntimeSchemaSql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task SwapDatabasesAsync(
        string maintenanceConnectionString,
        string stagingDatabase,
        string targetDatabase,
        CancellationToken cancellationToken)
    {
        NpgsqlConnection.ClearAllPools();

        await using var connection = new NpgsqlConnection(maintenanceConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var targetExists = await DatabaseExistsAsync(connection, targetDatabase, cancellationToken).ConfigureAwait(false);
        if (!targetExists)
        {
            await SetAllowConnectionsAsync(connection, stagingDatabase, allow: false, cancellationToken).ConfigureAwait(false);
            await TerminateConnectionsAsync(connection, stagingDatabase, cancellationToken).ConfigureAwait(false);
            await ExecuteSqlAsync(
                connection,
                $"ALTER DATABASE {QuoteIdentifier(stagingDatabase)} RENAME TO {QuoteIdentifier(targetDatabase)}",
                cancellationToken).ConfigureAwait(false);
            await SetAllowConnectionsAsync(connection, targetDatabase, allow: true, CancellationToken.None).ConfigureAwait(false);
            await PostgresBootstrap.CleanupStaleSnapshotDatabasesAsync(
                maintenanceConnectionString,
                targetDatabase,
                this._logger,
                excludeDatabase: null,
                CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var prefix = PostgresBootstrap.GetSnapshotPrefix(targetDatabase);
        var backupDatabase = $"{prefix}_old_{Guid.NewGuid():N}";

        await SetAllowConnectionsAsync(connection, stagingDatabase, allow: false, cancellationToken).ConfigureAwait(false);
        try
        {
            await SetAllowConnectionsAsync(connection, targetDatabase, allow: false, cancellationToken).ConfigureAwait(false);
            await TerminateConnectionsAsync(connection, stagingDatabase, cancellationToken).ConfigureAwait(false);
            await TerminateConnectionsAsync(connection, targetDatabase, cancellationToken).ConfigureAwait(false);

            await ExecuteSqlAsync(
                connection,
                $"ALTER DATABASE {QuoteIdentifier(targetDatabase)} RENAME TO {QuoteIdentifier(backupDatabase)}",
                cancellationToken).ConfigureAwait(false);

            try
            {
                await ExecuteSqlAsync(
                    connection,
                    $"ALTER DATABASE {QuoteIdentifier(stagingDatabase)} RENAME TO {QuoteIdentifier(targetDatabase)}",
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await ExecuteSqlAsync(
                    connection,
                    $"ALTER DATABASE {QuoteIdentifier(backupDatabase)} RENAME TO {QuoteIdentifier(targetDatabase)}",
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            await SetAllowConnectionsAsync(connection, targetDatabase, allow: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            if (await DatabaseExistsAsync(connection, targetDatabase, CancellationToken.None).ConfigureAwait(false))
            {
                await SetAllowConnectionsAsync(connection, targetDatabase, allow: true, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }

        // The swap is now committed: targetDatabase is the restored database.
        // Dropping the _old_ copy must never fail or abort the restore.
        await this.TryDropBackupDatabaseAfterSwapAsync(connection, targetDatabase, backupDatabase).ConfigureAwait(false);

        await PostgresBootstrap.CleanupStaleSnapshotDatabasesAsync(
            maintenanceConnectionString,
            targetDatabase,
            this._logger,
            excludeDatabase: backupDatabase,
            CancellationToken.None).ConfigureAwait(false);
    }

    private async Task TryDropBackupDatabaseAfterSwapAsync(
        NpgsqlConnection connection,
        string targetDatabase,
        string backupDatabase)
    {
        try
        {
            if (this._dropOldDatabaseAsync is not null)
            {
                await this._dropOldDatabaseAsync(connection, backupDatabase, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await TerminateConnectionsAsync(connection, backupDatabase, CancellationToken.None).ConfigureAwait(false);
                await ExecuteSqlAsync(
                    connection,
                    $"DROP DATABASE IF EXISTS {QuoteIdentifier(backupDatabase)}",
                    CancellationToken.None).ConfigureAwait(false);
            }

            DatabaseRecoveryHealth.ClearPendingOldDatabaseCleanup(backupDatabase);
        }
        catch (Exception ex)
        {
            this._logger?.LogWarning(
                ex,
                "Snapshot restore for database '{TargetDatabase}' succeeded, but dropping old database copy '{BackupDatabase}' failed and will be retried on startup or next cleanup. (Khôi phục snapshot cho cơ sở dữ liệu '{TargetDatabaseVi}' đã thành công, nhưng việc xóa bản sao cũ '{BackupDatabaseVi}' thất bại và sẽ được thử lại khi khởi động hoặc dọn dẹp lần sau.)",
                targetDatabase,
                backupDatabase,
                targetDatabase,
                backupDatabase);
            DatabaseRecoveryHealth.RecordPendingOldDatabaseCleanup(targetDatabase, backupDatabase, ex.Message);
        }
    }

    private static async Task DropDatabaseIfExistsAsync(string maintenanceConnectionString, string databaseName)
    {
        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(maintenanceConnectionString);
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            await TerminateConnectionsAsync(connection, databaseName, CancellationToken.None).ConfigureAwait(false);
            await ExecuteSqlAsync(connection, $"DROP DATABASE IF EXISTS {QuoteIdentifier(databaseName)}", CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup of the temporary staging database.
        }
    }

    private static async Task ExecuteMaintenanceSqlAsync(string maintenanceConnectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(maintenanceConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteSqlAsync(connection, sql, cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteSqlAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> DatabaseExistsAsync(NpgsqlConnection connection, string databaseName, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM pg_database WHERE datname = @name";
        command.Parameters.AddWithValue("name", databaseName);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private static async Task TerminateConnectionsAsync(NpgsqlConnection connection, string databaseName, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @name AND pid <> pg_backend_pid()";
        command.Parameters.AddWithValue("name", databaseName);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Task SetAllowConnectionsAsync(NpgsqlConnection connection, string databaseName, bool allow, CancellationToken cancellationToken)
        => ExecuteSqlAsync(
            connection,
            $"ALTER DATABASE {QuoteIdentifier(databaseName)} WITH ALLOW_CONNECTIONS {(allow ? "true" : "false")}",
            cancellationToken);

    private static string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static async Task ResetIdentitySequencesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = ResetIdentitySequencesSql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> GetTargetConnectionStringAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(this._connectionStringOverride))
        {
            return this._connectionStringOverride;
        }

        await using var context = new EntityDataContext();
        return context.Database.GetConnectionString()
               ?? throw new InvalidOperationException("No PostgreSQL connection string is configured for EntityDataContext.");
    }

    private async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var connectionString = await this.GetTargetConnectionStringAsync(cancellationToken).ConfigureAwait(false);
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private DbContext CreateContext<TContext>(string? connectionString = null)
        where TContext : DbContext, new()
    {
        var effective = connectionString ?? this._connectionStringOverride;
        if (string.IsNullOrWhiteSpace(effective))
        {
            return new TContext();
        }

        if (typeof(TContext) == typeof(EntityDataContext))
        {
            return new EntityDataContext { ConnectionStringOverride = effective };
        }

        if (typeof(TContext) == typeof(AdminPanelContext))
        {
            return new AdminPanelContext { ConnectionStringOverride = effective };
        }

        return new TContext();
    }

    private static async Task DisableForeignKeyChecksAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SET LOCAL session_replication_role = replica";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            throw new InvalidOperationException(
                "The database user needs superuser rights to restore a snapshot, because the foreign key checks "
                + "have to be disabled while the data is inserted. Please use the data backup (json) instead.",
                exception);
        }
    }

    private static async ValueTask<SnapshotManifest?> ReadManifestAsync(ZipArchive archive, CancellationToken cancellationToken)
    {
        if (archive.GetEntry(ManifestEntryName) is not { } entry)
        {
            return null;
        }

        await using var stream = entry.Open();
        return await JsonSerializer.DeserializeAsync<SnapshotManifest>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<System.Collections.Generic.List<TableName>> GetTableNamesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        // The migration history is not part of the snapshot - the re-created database brings its own.
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT table_schema, table_name
            FROM information_schema.tables
            WHERE table_schema = ANY(@schemas)
              AND table_type = 'BASE TABLE'
              AND table_name <> '__EFMigrationsHistory'
            ORDER BY table_schema, table_name
            """;
        command.Parameters.AddWithValue("schemas", IncludedSchemas);

        var result = new System.Collections.Generic.List<TableName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new TableName(reader.GetString(0), reader.GetString(1)));
        }

        return result;
    }

    private async ValueTask<string[]> GetAppliedMigrationsAsync<TContext>(CancellationToken cancellationToken)
        where TContext : DbContext, new()
    {
        try
        {
            await using var context = this.CreateContext<TContext>();
            var applied = await context.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);

            // We keep the order in which they are defined, so that we can determine the last one.
            var knownMigrations = context.Database.GetMigrations().ToList();
            return knownMigrations.Where(applied.Contains).ToArray();
        }
        catch (PostgresException)
        {
            // The database of this context doesn't exist yet.
            return [];
        }
    }

    /// <summary>
    /// The description of a snapshot, so that we can check if it fits to the current database.
    /// </summary>
    /// <param name="FormatVersion">The version of the snapshot format.</param>
    /// <param name="CreatedAt">The point in time when the snapshot was created.</param>
    /// <param name="Migrations">The migrations of the game database which were applied when the snapshot was created.</param>
    /// <param name="AdminPanelMigrations">The migrations of the admin panel database which were applied when the snapshot was created.</param>
    /// <param name="Tables">The names of the tables which are contained in the snapshot.</param>
    private sealed record SnapshotManifest(int FormatVersion, DateTime CreatedAt, string[] Migrations, string[] AdminPanelMigrations, string[] Tables);

    /// <summary>
    /// The name of a table of the database.
    /// </summary>
    /// <param name="Schema">The name of the schema.</param>
    /// <param name="Name">The name of the table.</param>
    private sealed record TableName(string Schema, string Name)
    {
        /// <summary>
        /// Parses a table name of the format "schema.table".
        /// </summary>
        /// <param name="value">The value which should be parsed.</param>
        /// <returns>The parsed table name.</returns>
        public static TableName Parse(string value)
        {
            var separatorIndex = value.IndexOf('.', StringComparison.Ordinal);
            return separatorIndex < 0
                ? throw new ArgumentException($"'{value}' is no valid table name.", nameof(value))
                : new TableName(value[..separatorIndex], value[(separatorIndex + 1)..]);
        }

        /// <inheritdoc />
        public override string ToString() => $"{this.Schema}.{this.Name}";

        /// <summary>
        /// Gets the quoted name which can be used in a sql statement.
        /// </summary>
        /// <returns>The quoted name.</returns>
        public string ToQuotedString() => $"{Quote(this.Schema)}.{Quote(this.Name)}";

        private static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}
