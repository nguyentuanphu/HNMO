// <copyright file="WorldDataMove.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Moves the world data of Season 6.3 out of the shared database, or back, as one run of the server program which the
/// launcher starts while all games are closed. All expected obstacles are checked before anything is written.
/// </summary>
public static class WorldDataMove
{
    /// <summary>The argument which moves the data into Season 6.3's own database.</summary>
    public const string MoveArgument = "--move-world-data";

    /// <summary>The argument which brings the data back into the shared database.</summary>
    public const string MoveBackArgument = "--move-world-data-back";

    /// <summary>The start of the lines which the launcher reads.</summary>
    public const string LinePrefix = "HNMO-MOVE ";

    /// <summary>Space which stays free next to the copy.</summary>
    private const long SpareBytes = 256L * 1024 * 1024;

    /// <summary>Moves the data into Season 6.3's own database.</summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="realmConnectionString">The connection string of Season 6.3's own database.</param>
    /// <param name="saveDirectory">The package's <c>save</c> directory, or <c>null</c> to leave the files alone.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="progress">Receives the progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result. Errors don't throw.</returns>
    public static async Task<WorldDataMoveResult> MoveAsync(
        string sharedConnectionString,
        string realmConnectionString,
        string? saveDirectory,
        ILogger? logger = null,
        IProgress<SplitMigrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Checking, 0, 0));
            if (await FindObstacleAsync(sharedConnectionString, realmConnectionString, isWayBack: false, cancellationToken).ConfigureAwait(false) is { } obstacle)
            {
                return obstacle;
            }

            var result = await SplitSeasonSixMigrator.MigrateIfNeededAsync(
                new SplitSeasonSixMigrationOptions(
                    sharedConnectionString,
                    realmConnectionString,
                    SplitEnabled: true,
                    IsSeasonSixRealm: true,
                    SaveDirectory: saveDirectory,
                    Logger: logger,
                    StartOver: true,
                    Progress: progress),
                cancellationToken).ConfigureAwait(false);
            if (result.SkipReason == SplitSkipReason.NoLegacyWorld)
            {
                // Without the record, an older version would make a second, empty Season 6.3 in the shared database.
                await SplitSeasonSixMigrator.MarkNothingToMoveAsync(sharedConnectionString, realmConnectionString, cancellationToken).ConfigureAwait(false);
                return new WorldDataMoveResult(true, WorldDataMoveReason.NothingToMove);
            }

            return new WorldDataMoveResult(true, result.Outcome == SplitMigrationOutcome.Migrated ? WorldDataMoveReason.Moved : WorldDataMoveReason.AlreadyDone);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Season 6.3 couldn't be moved into its own database.");
            return Failed(ex, saveDirectory);
        }
    }

    /// <summary>Brings the data back into the shared database. No program may be connected to it.</summary>
    /// <param name="sharedConnectionString">The connection string of the shared database.</param>
    /// <param name="realmConnectionString">The connection string of Season 6.3's own database.</param>
    /// <param name="saveDirectory">The package's <c>save</c> directory, or <c>null</c> to leave the files alone.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="progress">Receives the progress.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result. Errors don't throw.</returns>
    public static async Task<WorldDataMoveResult> MoveBackAsync(
        string sharedConnectionString,
        string realmConnectionString,
        string? saveDirectory,
        ILogger? logger = null,
        IProgress<SplitMigrationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            progress?.Report(new SplitMigrationProgress(SplitMigrationStep.Checking, 0, 0));
            if (await FindObstacleAsync(sharedConnectionString, realmConnectionString, isWayBack: true, cancellationToken).ConfigureAwait(false) is { } obstacle)
            {
                return obstacle;
            }

            var result = await SplitSeasonSixReturn.ReturnAsync(sharedConnectionString, realmConnectionString, saveDirectory, logger, progress, cancellationToken).ConfigureAwait(false);
            return new WorldDataMoveResult(true, result.Returned ? WorldDataMoveReason.Moved : WorldDataMoveReason.AlreadyDone);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Season 6.3 couldn't be brought back into the shared database.");
            return Failed(ex, saveDirectory);
        }
    }

    /// <summary>Formats a line for the launcher.</summary>
    /// <param name="line">The content.</param>
    /// <returns>The line.</returns>
    public static string Format(WorldDataMoveLine line) => LinePrefix + JsonSerializer.Serialize(line, WorldDataMoveJsonContext.Default.WorldDataMoveLine);

    /// <summary>Gets the name of a step for the launcher; the obfuscated package renames the enum's own ones.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The name.</returns>
    public static string NameOf(SplitMigrationStep step)
        => step switch
        {
            SplitMigrationStep.Preparing => "preparing",
            SplitMigrationStep.Copying => "copying",
            SplitMigrationStep.Comparing => "comparing",
            SplitMigrationStep.Finishing => "finishing",
            _ => "checking",
        };

    /// <summary>Gets the space which is needed next to the existing databases.</summary>
    /// <param name="sharedBytes">The size of the shared database.</param>
    /// <param name="realmBytes">The size of Season 6.3's own database.</param>
    /// <param name="isWayBack">Whether the data is brought back.</param>
    /// <returns>The number of bytes.</returns>
    internal static long NeededBytes(long sharedBytes, long realmBytes, bool isWayBack)
        => SpareBytes + (isWayBack ? sharedBytes + (2 * realmBytes) : sharedBytes + (sharedBytes / 2));

    private static async Task<WorldDataMoveResult?> FindObstacleAsync(string shared, string realm, bool isWayBack, CancellationToken cancellationToken)
    {
        shared = SplitSeasonSixMigrator.ToUnpooledConnectionString(shared);
        var name = SplitSeasonSixMigrator.GetDatabaseName(shared, nameof(shared));
        if (await SplitSeasonSixMigrator.TryOpenAsync(shared, cancellationToken).ConfigureAwait(false) is not { } conn)
        {
            return null;
        }

        await using (conn.ConfigureAwait(false))
        {
            var isMoved = await SplitSeasonSixMigrator.ReadMarkerStatusAsync(conn, cancellationToken).ConfigureAwait(false) == SplitSeasonSixMigrator.StatusCompleted;
            if (isMoved != isWayBack)
            {
                return null;
            }

            // Without them the coins can't be taken in the season and in the shared database at once, so no season would start.
            if (!isWayBack && await ConnectionConfigurator.DetectPreparedTransactionsAsync(shared, cancellationToken).ConfigureAwait(false) == 0)
            {
                return new WorldDataMoveResult(false, WorldDataMoveReason.NoPreparedTransactions, "max_prepared_transactions = 0");
            }

            await using (var rights = conn.CreateCommand())
            {
                rights.CommandText = "SELECT rolsuper OR rolcreatedb FROM pg_roles WHERE rolname = current_user;";
                if (await rights.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
                {
                    return new WorldDataMoveResult(false, WorldDataMoveReason.NoRights, "CREATEDB");
                }
            }

            try
            {
                await SplitSeasonSixMigrator.EnsureReplicationRolePrivilegeAsync(conn, name, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                return new WorldDataMoveResult(false, WorldDataMoveReason.NoRights, ex.Message);
            }

            var realmName = SplitSeasonSixMigrator.GetDatabaseName(realm, nameof(realm));
            await using (var open = conn.CreateCommand())
            {
                open.CommandText = "SELECT count(*) FROM pg_prepared_xacts WHERE database IN (@shared, @realm);";
                open.Parameters.AddWithValue("shared", name);
                open.Parameters.AddWithValue("realm", realmName);
                if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long and > 0 and var count)
                {
                    return new WorldDataMoveResult(false, WorldDataMoveReason.OpenCoinTransfers, count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            return await FindFullDiskAsync(conn, name, realmName, isWayBack, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<WorldDataMoveResult?> FindFullDiskAsync(NpgsqlConnection conn, string sharedName, string realmName, bool isWayBack, CancellationToken cancellationToken)
    {
        string? directory;
        long shared;
        long realm;
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT current_setting('data_directory'), pg_database_size(@shared)::bigint,
                       COALESCE((SELECT pg_database_size(oid) FROM pg_database WHERE datname = @realm), 0)::bigint;
                """;
            cmd.Parameters.AddWithValue("shared", sharedName);
            cmd.Parameters.AddWithValue("realm", realmName);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            (directory, shared, realm) = (reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return null;
        }

        // On another computer, or in a container, the folder isn't here; PostgreSQL itself stops the copy when it's full there.
        if (!IsLocal(conn.Host) || !Directory.Exists(directory))
        {
            return null;
        }

        var needed = NeededBytes(shared, realm, isWayBack);
        var queryDir = HNMO.Interfaces.DiskSpaceHelper.ResolveDriveQueryDirectory(directory) ?? Path.GetFullPath(directory);
        var free = new DriveInfo(queryDir).AvailableFreeSpace;
        return free >= needed
            ? null
            : new WorldDataMoveResult(false, WorldDataMoveReason.DiskFull, NeededMegabytes: ToMegabytes(needed), FreeMegabytes: ToMegabytes(free));
    }

    private static bool IsLocal(string? host)
        => string.IsNullOrEmpty(host)
            || host.StartsWith('/')
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

    private static long ToMegabytes(long bytes) => (bytes + (1024 * 1024) - 1) / (1024 * 1024);

    internal static WorldDataMoveResult Failed(Exception ex, string? saveDirectory = null)
    {
        if (TryExtractFolderNoRights(ex, saveDirectory, out var relativeFolder))
        {
            return new(false, WorldDataMoveReason.FolderNoRights, relativeFolder);
        }

        return ex switch
        {
            ChangedTwiceException twice => new(false, WorldDataMoveReason.ChangedTwice, twice.Features),
            AccountPartnerException { IsMissing: true } account => new(false, WorldDataMoveReason.AccountWithoutPartner, account.LoginNames),
            AccountPartnerException account => new(false, WorldDataMoveReason.AccountWithTwoPartners, account.LoginNames),
            UnknownTableException table => new(false, WorldDataMoveReason.UnknownTable, table.Tables),
            PostgresException { SqlState: PostgresErrorCodes.DiskFull } => new(false, WorldDataMoveReason.DiskFull, ex.Message),
            PostgresException { SqlState: PostgresErrorCodes.ObjectInUse } => new(false, WorldDataMoveReason.InUse, ex.Message),
            PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege } => new(false, WorldDataMoveReason.NoRights, ex.Message),
            _ => new(false, WorldDataMoveReason.Failed, ex.Message),
        };
    }

    private static bool TryExtractFolderNoRights(Exception ex, string? saveDirectory, out string? relativeFolder)
    {
        UnauthorizedAccessException? denied = null;
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is UnauthorizedAccessException ua)
            {
                denied = ua;
                break;
            }
        }

        if (denied is null)
        {
            relativeFolder = null;
            return false;
        }

        relativeFolder = ResolveRelativeFolder(denied.Message, saveDirectory);
        return true;
    }

    private static string? ResolveRelativeFolder(string? message, string? saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return null;
        }

        var fullSave = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var saveName = Path.GetFileName(fullSave);
        if (string.IsNullOrWhiteSpace(saveName))
        {
            saveName = "save";
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return saveName;
        }

        var matchedPath = FindPathUnderRoot(message, fullSave);
        if (matchedPath is null)
        {
            var altRoot = saveDirectory.Replace('\\', '/').TrimEnd('/');
            matchedPath = FindPathUnderRoot(message.Replace('\\', '/'), altRoot);
            if (matchedPath is null)
            {
                return saveName;
            }

            fullSave = altRoot;
        }

        var relative = matchedPath.Length <= fullSave.Length
            ? string.Empty
            : matchedPath[fullSave.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/');
        if (string.IsNullOrWhiteSpace(relative))
        {
            return saveName;
        }

        var parts = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return saveName;
        }

        if (!Directory.Exists(matchedPath) && (File.Exists(matchedPath) || parts[^1].Contains('.', StringComparison.Ordinal)))
        {
            parts = parts[..^1];
        }

        return parts.Length == 0 ? saveName : $"{saveName}/{string.Join('/', parts)}";
    }

    private static string? FindPathUnderRoot(string message, string root)
    {
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var index = message.IndexOf(root, comparison);
        while (index >= 0)
        {
            var afterIndex = index + root.Length;
            if (afterIndex == message.Length || message[afterIndex] is '\\' or '/' or '\'' or '"' || char.IsWhiteSpace(message[afterIndex]))
            {
                var quote = index > 0 && message[index - 1] is '\'' or '"' ? message[index - 1] : '\0';
                var end = afterIndex;
                while (end < message.Length)
                {
                    var ch = message[end];
                    if (quote != '\0')
                    {
                        if (ch == quote)
                        {
                            break;
                        }
                    }
                    else if (ch is '\r' or '\n' or '\'' or '"')
                    {
                        break;
                    }

                    end++;
                }

                var candidate = message[index..end].TrimEnd('.', ',', ';', ' ');
                if (quote == '\0')
                {
                    const string IsDenied = " is denied";
                    var deniedPos = candidate.IndexOf(IsDenied, StringComparison.OrdinalIgnoreCase);
                    if (deniedPos >= 0)
                    {
                        candidate = candidate[..deniedPos].TrimEnd();
                    }
                }

                return candidate;
            }

            index = message.IndexOf(root, afterIndex, comparison);
        }

        return null;
    }
}

/// <summary>The result of <see cref="WorldDataMove"/>.</summary>
/// <param name="Ok">Whether the data is where it should be now.</param>
/// <param name="Reason">The reason, one of <see cref="WorldDataMoveReason"/>.</param>
/// <param name="Detail">A technical detail for the log.</param>
/// <param name="NeededMegabytes">The needed space, when there isn't enough.</param>
/// <param name="FreeMegabytes">The free space, when there isn't enough.</param>
public sealed record WorldDataMoveResult(bool Ok, string Reason, string? Detail = null, long? NeededMegabytes = null, long? FreeMegabytes = null);

/// <summary>A line of the program for the launcher: the progress, or at the end the result.</summary>
/// <param name="Step">The step (<see cref="WorldDataMove.NameOf"/>), or <c>null</c> in the last line.</param>
/// <param name="Done">The number of tables which are done.</param>
/// <param name="Total">The number of tables; 0 while it isn't known.</param>
/// <param name="Result">The result, only in the last line.</param>
public sealed record WorldDataMoveLine(string? Step, int Done, int Total, WorldDataMoveResult? Result = null);

/// <summary>The reasons of a <see cref="WorldDataMoveResult"/>.</summary>
public static class WorldDataMoveReason
{
    /// <summary>The data was moved, or brought back.</summary>
    public const string Moved = "moved";

    /// <summary>The data was there already.</summary>
    public const string AlreadyDone = "already-done";

    /// <summary>There is no Season 6.3 world yet; the mode can change without a copy.</summary>
    public const string NothingToMove = "nothing-to-move";

    /// <summary>There isn't enough space.</summary>
    public const string DiskFull = "disk-full";

    /// <summary>The database user may not create databases, or not copy without the checks of the references.</summary>
    public const string NoRights = "no-rights";

    /// <summary>HNMO may not write into a needed folder inside the server folder.</summary>
    public const string FolderNoRights = "folder-no-rights";

    /// <summary>Coins are on their way between two seasons. The next start of the games settles them.</summary>
    public const string OpenCoinTransfers = "open-coin-transfers";

    /// <summary>PostgreSQL's setting <c>max_prepared_transactions</c> is 0, which only happens when it isn't HNMO's own.</summary>
    public const string NoPreparedTransactions = "no-prepared-transactions";

    /// <summary>The Shared Host and Season 6.3 both changed the same data, so the way back would drop one of them.</summary>
    public const string ChangedTwice = "changed-twice";

    /// <summary>Season 6.3 has accounts which the shared database doesn't have, so their characters would have no owner.</summary>
    public const string AccountWithoutPartner = "account-without-partner";

    /// <summary>The shared account of a Season 6.3 account isn't clear, because a login name was changed or used again.</summary>
    public const string AccountWithTwoPartners = "account-with-two-partners";

    /// <summary>The database has a table of a kind this version doesn't know, so it can't say where its rows belong.</summary>
    public const string UnknownTable = "unknown-table";

    /// <summary>Another program uses the database.</summary>
    public const string InUse = "in-use";

    /// <summary>Another error; the detail names it.</summary>
    public const string Failed = "failed";
}

/// <summary>The JSON of <see cref="WorldDataMoveLine"/>, which keeps its names in the obfuscated package.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WorldDataMoveLine))]
public sealed partial class WorldDataMoveJsonContext : JsonSerializerContext;
