// <copyright file="DatabaseSnapshotService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Implementation of the <see cref="IDatabaseSnapshotService"/> which uses the COPY command of postgres.
/// Each table is written into its own entry of a zip archive, in the binary format of postgres.
/// Format version 3 records per-table SHA-256 checksums verified before restore, supports external-key
/// AES-256-GCM encryption via <see cref="BackupCrypto"/>, and restores into a temporary <c>_rst_</c> database before
/// swapping it into place (never dropping the live database first). A swap which was interrupted at any point is
/// finished or undone by <see cref="PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync"/>.
/// </summary>
public class DatabaseSnapshotService : IDatabaseSnapshotService
{
    /// <summary>
    /// The name of the archive entry which describes the snapshot.
    /// </summary>
    private const string ManifestEntryName = "manifest.json";

    /// <summary>Legacy snapshot format without SHA-256 checksums (still accepted for backward compatibility).</summary>
    private const int LegacyFormatVersion = 2;

    /// <summary>
    /// The current version of the snapshot format (includes per-table SHA-256 checksums).
    /// </summary>
    private const int CurrentFormatVersion = 3;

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
    private const long MaxManifestBytes = 4 * 1024 * 1024;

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
    private readonly Func<SnapshotSwapStep, Task>? _onSwapStepAsync;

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
    /// <param name="onSwapStepAsync">Optional test seam which is awaited after each step of the swap, to interrupt it there.</param>
    internal DatabaseSnapshotService(
        string? connectionStringOverride,
        ILogger? logger = null,
        Func<NpgsqlConnection, string, CancellationToken, Task>? dropOldDatabaseAsync = null,
        Func<SnapshotSwapStep, Task>? onSwapStepAsync = null)
    {
        this._connectionStringOverride = connectionStringOverride;
        this._logger = logger;
        this._dropOldDatabaseAsync = dropOldDatabaseAsync;
        this._onSwapStepAsync = onSwapStepAsync;
    }

    /// <summary>The steps of the database swap after which a crash leaves a different state behind.</summary>
    internal enum SnapshotSwapStep
    {
        /// <summary>The live database refuses new connections, but still has its name.</summary>
        LiveConnectionsDisabled,

        /// <summary>The live database was renamed to its <c>_old_</c> name; no live database exists.</summary>
        LiveRenamed,

        /// <summary>The restored database is the live database; the <c>_old_</c> copy still exists.</summary>
        RestoredPromoted,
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
        PostgresItemAuctionStore.SchemaSql,
        PostgresSharedLoginTicketStore.CreateTable,
        PostgresArenaShared.SchemaSql,
        PostgresMissedWelcomeCoins.SchemaSql);

    /// <inheritdoc />
    public Task CreateSnapshotAsync(Stream outputStream, CancellationToken cancellationToken = default) =>
        this.CreateSnapshotAsync(outputStream, encryptionKey: null, allowUnencrypted: false, cancellationToken);

    /// <summary>
    /// Creates a database snapshot with format 3 per-table SHA-256 checksums and AES-256-GCM encryption
    /// using <paramref name="encryptionKey"/> (or resolving/creating the external key via <see cref="BackupCrypto.ResolveOrCreateKey"/>).
    /// </summary>
    /// <param name="outputStream">Target output stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key (never stored inside the archive).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task CreateSnapshotAsync(Stream outputStream, byte[]? encryptionKey, CancellationToken cancellationToken = default) =>
        this.CreateSnapshotAsync(outputStream, encryptionKey, allowUnencrypted: false, cancellationToken);

    /// <summary>
    /// Creates a database snapshot with format 3 per-table SHA-256 checksums and AES-256-GCM encryption.
    /// Passing <paramref name="allowUnencrypted"/> as <see langword="true"/> (with <paramref name="encryptionKey"/> set to
    /// <see langword="null"/>) explicitly writes an unencrypted snapshot (intended only for tests or explicit plaintext exports).
    /// </summary>
    /// <param name="outputStream">Target output stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key (never stored inside the archive).</param>
    /// <param name="allowUnencrypted">Explicit opt-out permitting plaintext output when <paramref name="encryptionKey"/> is <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task CreateSnapshotAsync(Stream outputStream, byte[]? encryptionKey, bool allowUnencrypted, CancellationToken cancellationToken = default)
    {
        var effectiveKey = encryptionKey is not null
            ? (byte[])encryptionKey.Clone()
            : (allowUnencrypted ? null : BackupCrypto.ResolveOrCreateKey());
        byte[]? plaintext = null;
        byte[]? encrypted = null;
        try
        {
            if (effectiveKey is not null)
            {
                using var memory = new MemoryStream();
                try
                {
                    await this.WriteSnapshotArchiveAsync(memory, cancellationToken).ConfigureAwait(false);
                    plaintext = memory.ToArray();
                    encrypted = BackupCrypto.Encrypt(plaintext, effectiveKey, BackupCrypto.DatabaseSnapshotContext);
                    await outputStream.WriteAsync(encrypted, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (memory.TryGetBuffer(out var seg) && seg.Array is not null)
                    {
                        CryptographicOperations.ZeroMemory(seg.Array.AsSpan(seg.Offset, seg.Count));
                    }
                }
            }
            else
            {
                await this.WriteSnapshotArchiveAsync(outputStream, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            if (encrypted is not null)
            {
                CryptographicOperations.ZeroMemory(encrypted);
            }

            if (effectiveKey is not null)
            {
                CryptographicOperations.ZeroMemory(effectiveKey);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<string?> GetRestoreBlockingReasonAsync(Stream inputStream, CancellationToken cancellationToken = default) =>
        this.GetRestoreBlockingReasonAsync(inputStream, encryptionKey: null, allowLegacyUnverified: false, cancellationToken);

    /// <summary>Checks whether a snapshot stream can be restored, decrypting with an optional explicit external key.</summary>
    /// <param name="inputStream">Seekable snapshot stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A blocking reason, or <see langword="null"/> if valid and compatible.</returns>
    public ValueTask<string?> GetRestoreBlockingReasonAsync(Stream inputStream, byte[]? encryptionKey, CancellationToken cancellationToken = default) =>
        this.GetRestoreBlockingReasonAsync(inputStream, encryptionKey, allowLegacyUnverified: false, cancellationToken);

    /// <summary>Checks whether a snapshot stream can be restored, decrypting with an optional explicit external key and optional legacy opt-in.</summary>
    /// <param name="inputStream">Seekable snapshot stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits legacy format 2 snapshots lacking SHA-256 checksums.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A blocking reason, or <see langword="null"/> if valid and compatible.</returns>
    public async ValueTask<string?> GetRestoreBlockingReasonAsync(Stream inputStream, byte[]? encryptionKey, bool allowLegacyUnverified, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputStream);
        if (!inputStream.CanSeek)
        {
            throw new ArgumentException("Snapshot stream must be seekable to detect encryption.", nameof(inputStream));
        }

        var previousPosition = inputStream.Position;
        try
        {
            using var archive = OpenSnapshotArchive(inputStream, encryptionKey, out var openError);
            if (archive is null)
            {
                return openError ?? "The selected file is no zip archive.";
            }

            if (await ReadManifestAsync(archive, cancellationToken).ConfigureAwait(false) is not { } manifest)
            {
                return "The selected file is no database snapshot.";
            }

            if (manifest.FormatVersion is not (CurrentFormatVersion or LegacyFormatVersion))
            {
                return $"The snapshot was created in format version {manifest.FormatVersion}, but this server expects version {CurrentFormatVersion} (or legacy {LegacyFormatVersion}).";
            }

            if (await VerifyTableChecksumsAsync(archive, manifest, allowLegacyUnverified, cancellationToken).ConfigureAwait(false) is { } checksumError)
            {
                return checksumError;
            }

            return this.GetIncompatibilityReason<EntityDataContext>(manifest.Migrations, "game database")
                   ?? this.GetIncompatibilityReason<AdminPanelContext>(manifest.AdminPanelMigrations, "admin panel database");
        }
        catch (InvalidDataException ex)
        {
            return ex.Message.Length > 0 ? ex.Message : "The selected file is no zip archive.";
        }
        finally
        {
            inputStream.Position = previousPosition;
        }
    }

    /// <inheritdoc />
    public Task RestoreSnapshotAsync(Stream inputStream, CancellationToken cancellationToken = default) =>
        this.RestoreSnapshotAsync(inputStream, encryptionKey: null, allowLegacyUnverified: false, cancellationToken);

    /// <summary>
    /// Restores a snapshot (format 3, optionally AES-256-GCM encrypted) into a temporary
    /// database, verifies checksums, schema, and data, and atomically swaps it into place without dropping
    /// the live database first.
    /// </summary>
    /// <param name="inputStream">Seekable snapshot input stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte external key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task RestoreSnapshotAsync(Stream inputStream, byte[]? encryptionKey, CancellationToken cancellationToken = default) =>
        this.RestoreSnapshotAsync(inputStream, encryptionKey, allowLegacyUnverified: false, cancellationToken);

    /// <summary>
    /// Restores a snapshot (format 3, or legacy format 2 only when <paramref name="allowLegacyUnverified"/> is <see langword="true"/>)
    /// into a temporary database, verifies checksums, schema, and data, and atomically swaps it into place without dropping
    /// the live database first.
    /// </summary>
    /// <param name="inputStream">Seekable snapshot input stream.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte external key.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits legacy format 2 snapshots lacking SHA-256 checksums.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task RestoreSnapshotAsync(Stream inputStream, byte[]? encryptionKey, bool allowLegacyUnverified, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputStream);
        if (!inputStream.CanSeek)
        {
            throw new ArgumentException("Snapshot stream must be seekable to detect encryption.", nameof(inputStream));
        }

        using var archive = OpenSnapshotArchive(inputStream, encryptionKey, out var openError)
            ?? throw new InvalidOperationException(openError ?? "The snapshot archive could not be opened.");
        var manifest = await ReadManifestAsync(archive, cancellationToken).ConfigureAwait(false)
                       ?? throw new ArgumentException($"The archive doesn't contain a {ManifestEntryName}, so it's no database snapshot.", nameof(inputStream));

        if (manifest.FormatVersion is not (CurrentFormatVersion or LegacyFormatVersion))
        {
            throw new InvalidOperationException(
                $"The snapshot was created in format version {manifest.FormatVersion}, but this server expects version {CurrentFormatVersion} (or legacy {LegacyFormatVersion}).");
        }

        if (await VerifyTableChecksumsAsync(archive, manifest, allowLegacyUnverified, cancellationToken).ConfigureAwait(false) is { } checksumError)
        {
            throw new InvalidDataException(checksumError);
        }

        if ((this.GetIncompatibilityReason<EntityDataContext>(manifest.Migrations, "game database")
             ?? this.GetIncompatibilityReason<AdminPanelContext>(manifest.AdminPanelMigrations, "admin panel database")) is { } incompatibility)
        {
            throw new InvalidOperationException(incompatibility);
        }

        var liveConnectionString = this.GetTargetConnectionString();
        var liveDatabase = new NpgsqlConnectionStringBuilder(liveConnectionString).Database;
        var (stagingDatabase, backupDatabase) = PostgresBootstrap.CreateSnapshotCopyNames(liveDatabase);
        var maintenanceConnectionString = DatabaseMigrationLockKey.BuildMaintenanceLockConnectionString(liveConnectionString);
        var stagingConnectionString = new NpgsqlConnectionStringBuilder(liveConnectionString)
        {
            Database = stagingDatabase,
            Pooling = false,
        }.ConnectionString;

        // An earlier swap might have been interrupted: put its data back before the live database is replaced again.
        await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(liveConnectionString, this._logger, cancellationToken).ConfigureAwait(false);

        // Build, validate, and populate a temporary staging database before touching the live target database.
        await ExecuteMaintenanceSqlAsync(maintenanceConnectionString, $"CREATE DATABASE {PostgresBootstrap.QuoteIdentifier(stagingDatabase)}", cancellationToken).ConfigureAwait(false);

        var swapStarted = false;
        try
        {
            // While this connection is open, the cleanup of another server process doesn't take the staging database for a leftover.
            await using var stagingGuard = new NpgsqlConnection(stagingConnectionString);
            await stagingGuard.OpenAsync(cancellationToken).ConfigureAwait(false);

            await this.PopulateStagingDatabaseAsync(archive, manifest, stagingConnectionString, cancellationToken).ConfigureAwait(false);

            await DatabaseMigrationLockKey.WithLockAsync(
                liveConnectionString,
                DatabaseMigrationLockKey.MigrationPurpose,
                async connection =>
                {
                    // From here on, the swap is either finished or undone, but not cancelled halfway.
                    cancellationToken.ThrowIfCancellationRequested();
                    swapStarted = true;
                    await this.SwapDatabasesAsync(connection, maintenanceConnectionString, stagingDatabase, liveDatabase!, backupDatabase).ConfigureAwait(false);
                },
                cancellationToken,
                lockConnectionString: maintenanceConnectionString).ConfigureAwait(false);
            PostgresBootstrap.InvalidateSharedSchemaCache(liveConnectionString);
        }
        catch (Exception restoreException)
        {
            if (swapStarted)
            {
                await this.UndoInterruptedSwapAsync(liveConnectionString, liveDatabase!, backupDatabase, restoreException).ConfigureAwait(false);
            }

            await DropStagingDatabaseAsync(maintenanceConnectionString, stagingDatabase, backupDatabase).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Builds the schema of the snapshot in the staging database, loads the data into it, and migrates it to the
    /// current state of this server. The live database isn't touched.
    /// </summary>
    private async Task PopulateStagingDatabaseAsync(ZipArchive archive, SnapshotManifest manifest, string stagingConnectionString, CancellationToken cancellationToken)
    {
        // The data of the snapshot fits to the database schema of the moment when it was created,
        // so we build exactly that schema first. Afterwards, the migrations which came later are
        // applied to the restored data, like it would happen for a running server.
        await this.MigrateToSnapshotStateAsync<EntityDataContext>(manifest.Migrations, stagingConnectionString, cancellationToken).ConfigureAwait(false);
        await this.MigrateToSnapshotStateAsync<AdminPanelContext>(manifest.AdminPanelMigrations, stagingConnectionString, cancellationToken).ConfigureAwait(false);

        await using (var stagingConnection = new NpgsqlConnection(stagingConnectionString))
        {
            await stagingConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await EnsureRuntimeTablesAsync(stagingConnection, cancellationToken).ConfigureAwait(false);
            await EnsureTablesExistAsync(stagingConnection, manifest, "created", cancellationToken).ConfigureAwait(false);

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

        // Bring the restored data to the current state of this server before swapping, and verify that the tables still exist.
        await this.MigrateToAsync<EntityDataContext>(null, stagingConnectionString, cancellationToken).ConfigureAwait(false);
        await this.MigrateToAsync<AdminPanelContext>(null, stagingConnectionString, cancellationToken).ConfigureAwait(false);

        await using var verifyConnection = new NpgsqlConnection(stagingConnectionString);
        await verifyConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await EnsureTablesExistAsync(verifyConnection, manifest, "migrated", cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureTablesExistAsync(NpgsqlConnection stagingConnection, SnapshotManifest manifest, string state, CancellationToken cancellationToken)
    {
        var existingTables = (await GetTableNamesAsync(stagingConnection, cancellationToken).ConfigureAwait(false))
            .Select(table => table.ToString())
            .ToHashSet(StringComparer.Ordinal);
        if (manifest.Tables.FirstOrDefault(table => !existingTables.Contains(table)) is { } missingTable)
        {
            throw new InvalidOperationException($"The table '{missingTable}' of the snapshot doesn't exist in the {state} temporary database. The live database was not modified.");
        }
    }

    private async Task WriteSnapshotArchiveAsync(Stream outputStream, CancellationToken cancellationToken)
    {
        await using var connection = await this.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true);

        var tables = await GetTableNamesAsync(connection, cancellationToken).ConfigureAwait(false);
        var checksums = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entryName = $"{table}{TableEntryExtension}";
            var entry = archive.CreateEntry(entryName);
            await using var entryStream = entry.Open();
            await using var copyStream = await connection
                .BeginRawBinaryCopyAsync($"COPY {table.ToQuotedString()} TO STDOUT (FORMAT BINARY)", cancellationToken)
                .ConfigureAwait(false);
            checksums[entryName] = await CopyAndHashSha256Async(copyStream, entryStream, cancellationToken).ConfigureAwait(false);
        }

        var manifest = new SnapshotManifest(
            CurrentFormatVersion,
            DateTime.UtcNow,
            await this.GetAppliedMigrationsAsync<EntityDataContext>(cancellationToken).ConfigureAwait(false),
            await this.GetAppliedMigrationsAsync<AdminPanelContext>(cancellationToken).ConfigureAwait(false),
            tables.Select(table => table.ToString()).ToArray(),
            checksums);

        var manifestEntry = archive.CreateEntry(ManifestEntryName);
        await using var manifestStream = manifestEntry.Open();
        await JsonSerializer.SerializeAsync(manifestStream, manifest, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static ZipArchive? OpenSnapshotArchive(Stream inputStream, byte[]? encryptionKey, out string? error)
    {
        error = null;
        if (!inputStream.CanSeek)
        {
            throw new ArgumentException("Snapshot stream must be seekable to detect encryption.", nameof(inputStream));
        }

        if (!BackupCrypto.IsEncryptedStream(inputStream))
        {
            return new ZipArchive(inputStream, ZipArchiveMode.Read, leaveOpen: true);
        }

        byte[]? effectiveKey;
        try
        {
            effectiveKey = encryptionKey is not null ? (byte[])encryptionKey.Clone() : BackupCrypto.TryResolveKey();
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return null;
        }

        if (effectiveKey is null)
        {
            error = $"The snapshot is encrypted, but no external backup key is configured ({BackupCrypto.KeyEnvironmentVariableName} or machine key file).";
            return null;
        }

        byte[]? envelope = null;
        byte[]? decrypted = null;
        try
        {
            using var buffer = new MemoryStream();
            try
            {
                inputStream.CopyTo(buffer);
                envelope = buffer.ToArray();
                decrypted = BackupCrypto.Decrypt(envelope, effectiveKey, BackupCrypto.DatabaseSnapshotContext);
                var decryptedStream = new ZeroingMemoryStream(decrypted);
                decrypted = null;
                try
                {
                    return new ZipArchive(decryptedStream, ZipArchiveMode.Read, leaveOpen: false);
                }
                catch
                {
                    decryptedStream.Dispose();
                    throw;
                }
            }
            finally
            {
                if (buffer.TryGetBuffer(out var seg) && seg.Array is not null)
                {
                    CryptographicOperations.ZeroMemory(seg.Array.AsSpan(seg.Offset, seg.Count));
                }
            }
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
        {
            error = "The encrypted snapshot could not be decrypted or failed authentication.";
            return null;
        }
        finally
        {
            if (envelope is not null)
            {
                CryptographicOperations.ZeroMemory(envelope);
            }

            if (decrypted is not null)
            {
                CryptographicOperations.ZeroMemory(decrypted);
            }

            CryptographicOperations.ZeroMemory(effectiveKey);
        }
    }

    private sealed class ZeroingMemoryStream(byte[] buffer) : MemoryStream(buffer, writable: false)
    {
        private byte[]? _buffer = buffer;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (this._buffer is { } buf)
            {
                CryptographicOperations.ZeroMemory(buf);
                this._buffer = null;
            }
        }
    }

    private static async ValueTask<string?> VerifyTableChecksumsAsync(ZipArchive archive, SnapshotManifest manifest, bool allowLegacyUnverified, CancellationToken cancellationToken)
    {
        if (manifest.FormatVersion == LegacyFormatVersion && manifest.TableSha256 is null)
        {
            return allowLegacyUnverified
                ? null
                : $"The snapshot uses legacy unverified format {LegacyFormatVersion} without required SHA-256 checksums.";
        }

        if (manifest.TableSha256 is null)
        {
            return $"The snapshot manifest (format {manifest.FormatVersion}) is missing required SHA-256 checksums.";
        }

        var entriesByName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.Equals(ManifestEntryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entriesByName.TryAdd(entry.FullName, entry))
            {
                return $"The snapshot archive contains duplicate entry '{entry.FullName}'.";
            }
        }

        var expectedByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entryName, expectedHex) in manifest.TableSha256)
        {
            if (!expectedByName.TryAdd(entryName, expectedHex))
            {
                return $"The snapshot manifest contains duplicate checksum entry '{entryName}'.";
            }
        }

        var seenTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coveredEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tableName in manifest.Tables)
        {
            if (!seenTables.Add(tableName))
            {
                return $"The snapshot manifest lists duplicate table '{tableName}'.";
            }

            var entryName = $"{tableName}{TableEntryExtension}";
            coveredEntries.Add(entryName);
            if (!expectedByName.TryGetValue(entryName, out var expectedHex) || string.IsNullOrWhiteSpace(expectedHex))
            {
                return $"The snapshot manifest is missing a SHA-256 checksum for table '{tableName}'.";
            }

            if (!entriesByName.TryGetValue(entryName, out var entry))
            {
                return $"The archive doesn't contain the data of table '{tableName}', which is listed in its manifest.";
            }

            byte[] expectedBytes;
            try
            {
                expectedBytes = Convert.FromHexString(expectedHex.Trim());
            }
            catch (FormatException)
            {
                return $"The snapshot checksum for table '{tableName}' is invalid.";
            }

            await using var entryStream = entry.Open();
            var actualHex = await ComputeSha256HexAsync(entryStream, cancellationToken).ConfigureAwait(false);
            var actualBytes = Convert.FromHexString(actualHex);
            if (expectedBytes.Length != 32 || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
            {
                return $"Snapshot integrity check failed: SHA-256 mismatch for table '{tableName}'.";
            }
        }

        foreach (var entryName in entriesByName.Keys)
        {
            if (!coveredEntries.Contains(entryName))
            {
                return entryName.EndsWith(TableEntryExtension, StringComparison.OrdinalIgnoreCase)
                    ? $"Snapshot integrity check failed: unhashed table entry '{entryName}' is not listed in the manifest."
                    : $"Snapshot integrity check failed: unexpected entry '{entryName}' is not listed in the manifest.";
            }
        }

        return null;
    }

    private static async Task<string> CopyAndHashSha256Async(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    private static async Task<string> ComputeSha256HexAsync(Stream source, CancellationToken cancellationToken)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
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

    /// <summary>
    /// Swaps the populated staging database into the place of the live database. The caller holds the migration lock on
    /// <paramref name="connection"/>. When it fails or the process dies at any step, the state which is left behind is
    /// resolved by <see cref="PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync"/>: the staging and the backup copy share
    /// their identifier, so as long as both exist, the backup copy is known to hold the data of the live database.
    /// </summary>
    private async Task SwapDatabasesAsync(
        NpgsqlConnection connection,
        string maintenanceConnectionString,
        string stagingDatabase,
        string targetDatabase,
        string backupDatabase)
    {
        var quotedTarget = PostgresBootstrap.QuoteIdentifier(targetDatabase);
        var quotedStaging = PostgresBootstrap.QuoteIdentifier(stagingDatabase);
        await TerminateConnectionsAsync(connection, stagingDatabase, CancellationToken.None).ConfigureAwait(false);

        var targetExists = await DatabaseExistsAsync(connection, targetDatabase, CancellationToken.None).ConfigureAwait(false);
        if (targetExists)
        {
            // New connections are refused before the existing ones are closed, so nobody reconnects before the rename.
            await ExecuteSqlAsync(connection, $"ALTER DATABASE {quotedTarget} WITH ALLOW_CONNECTIONS false", CancellationToken.None).ConfigureAwait(false);
            await this.ReportSwapStepAsync(SnapshotSwapStep.LiveConnectionsDisabled).ConfigureAwait(false);

            NpgsqlConnection.ClearAllPools();
            await TerminateConnectionsAsync(connection, targetDatabase, CancellationToken.None).ConfigureAwait(false);
            await ExecuteSqlAsync(connection, $"ALTER DATABASE {quotedTarget} RENAME TO {PostgresBootstrap.QuoteIdentifier(backupDatabase)}", CancellationToken.None).ConfigureAwait(false);
            await this.ReportSwapStepAsync(SnapshotSwapStep.LiveRenamed).ConfigureAwait(false);
        }

        // The staging database always accepts connections, so the restored database is usable as soon as it has its name.
        await ExecuteSqlAsync(connection, $"ALTER DATABASE {quotedStaging} RENAME TO {quotedTarget}", CancellationToken.None).ConfigureAwait(false);
        await this.ReportSwapStepAsync(SnapshotSwapStep.RestoredPromoted).ConfigureAwait(false);

        // The swap is now committed: targetDatabase is the restored database.
        // Dropping the _old_ copy must never fail or abort the restore.
        if (targetExists)
        {
            await this.TryDropBackupDatabaseAfterSwapAsync(connection, targetDatabase, backupDatabase).ConfigureAwait(false);
        }

        await PostgresBootstrap.CleanupStaleSnapshotDatabasesAsync(
            maintenanceConnectionString,
            targetDatabase,
            this._logger,
            excludeDatabase: backupDatabase,
            CancellationToken.None).ConfigureAwait(false);
    }

    private Task ReportSwapStepAsync(SnapshotSwapStep step) => this._onSwapStepAsync?.Invoke(step) ?? Task.CompletedTask;

    /// <summary>
    /// Undoes a swap which failed halfway, with the same recovery which runs at the start of the server. It uses a new
    /// connection and takes the lock again, because the failure might have been a lost connection.
    /// </summary>
    private async Task UndoInterruptedSwapAsync(string liveConnectionString, string liveDatabase, string backupDatabase, Exception restoreException)
    {
        try
        {
            await PostgresBootstrap.RecoverInterruptedSwapIfMissingAsync(liveConnectionString, this._logger, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception recoveryException)
        {
            throw new AggregateException(
                $"The snapshot could not be restored, and database '{liveDatabase}' could not be put back yet. No data was deleted: "
                + $"it is in '{liveDatabase}' or in its copy '{backupDatabase}', and the next server start puts it back automatically. / "
                + $"Không thể khôi phục snapshot và chưa thể đưa cơ sở dữ liệu '{liveDatabase}' trở lại. Không có dữ liệu nào bị xóa: "
                + $"dữ liệu nằm trong '{liveDatabase}' hoặc bản sao '{backupDatabase}', và lần khởi động máy chủ tiếp theo sẽ tự động đưa dữ liệu trở lại.",
                restoreException,
                recoveryException);
        }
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
                    $"DROP DATABASE IF EXISTS {PostgresBootstrap.QuoteIdentifier(backupDatabase)}",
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

    private static async Task DropStagingDatabaseAsync(string maintenanceConnectionString, string stagingDatabase, string backupDatabase)
    {
        try
        {
            await using var connection = new NpgsqlConnection(maintenanceConnectionString);
            await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
            if (await DatabaseExistsAsync(connection, backupDatabase, CancellationToken.None).ConfigureAwait(false))
            {
                // The swap is still half done. The pair of both copies tells the recovery where the live data is.
                return;
            }

            await TerminateConnectionsAsync(connection, stagingDatabase, CancellationToken.None).ConfigureAwait(false);
            await ExecuteSqlAsync(connection, $"DROP DATABASE IF EXISTS {PostgresBootstrap.QuoteIdentifier(stagingDatabase)}", CancellationToken.None).ConfigureAwait(false);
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

    private static async Task ResetIdentitySequencesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = ResetIdentitySequencesSql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private string GetTargetConnectionString()
    {
        if (!string.IsNullOrWhiteSpace(this._connectionStringOverride))
        {
            return this._connectionStringOverride;
        }

        // Creating the context also ensures that the connection settings are initialized.
        using var context = new EntityDataContext();
        return context.Database.GetConnectionString()
               ?? throw new InvalidOperationException("No PostgreSQL connection string is configured for EntityDataContext.");
    }

    private async Task<NpgsqlConnection> CreateConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(this.GetTargetConnectionString());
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
        var manifestEntries = archive.Entries
            .Where(e => e.FullName.Equals(ManifestEntryName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (manifestEntries.Count == 0)
        {
            return null;
        }

        if (manifestEntries.Count > 1)
        {
            throw new InvalidDataException($"Snapshot archive contains duplicate manifest entries for '{ManifestEntryName}'.");
        }

        var entry = manifestEntries[0];

        if (entry.Length > MaxManifestBytes)
        {
            throw new InvalidDataException($"Snapshot manifest '{ManifestEntryName}' exceeds the maximum allowed size of {MaxManifestBytes} bytes.");
        }

        await using var stream = entry.Open();
        using var bounded = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (bounded.Length + read > MaxManifestBytes)
            {
                throw new InvalidDataException($"Snapshot manifest '{ManifestEntryName}' exceeds the maximum allowed size of {MaxManifestBytes} bytes.");
            }

            await bounded.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        bounded.Position = 0;
        return await JsonSerializer.DeserializeAsync<SnapshotManifest>(bounded, cancellationToken: cancellationToken).ConfigureAwait(false);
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
    /// <param name="TableSha256">Optional lowercase hex SHA-256 checksums keyed by table entry name (format 3).</param>
    private sealed record SnapshotManifest(
        int FormatVersion,
        DateTime CreatedAt,
        string[] Migrations,
        string[] AdminPanelMigrations,
        string[] Tables,
        Dictionary<string, string>? TableSha256 = null);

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
