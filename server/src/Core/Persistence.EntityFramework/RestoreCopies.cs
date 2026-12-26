// <copyright file="RestoreCopies.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Knows the two copies of a database which a restore has: the one which it fills (<c>_rst_</c>), and the old database which it moves away (<c>_old_</c>).
/// Both have the same identifier. As long as both are there, the old one has the data which counts.
/// </summary>
/// <remarks>
/// A restore exchanges the databases under the lock of the update: the database refuses connections, they are closed, it's moved away,
/// the filled copy gets its name, and the old one is deleted. Whoever calls this class has to hold this lock.
/// </remarks>
internal static class RestoreCopies
{
    /// <summary>The maximum byte length of a database name in PostgreSQL.</summary>
    public const int MaximumNameBytes = 63;

    /// <summary>The comment of a copy which must not be deleted.</summary>
    public const string KeepComment = "hnmo:keep";

    private const string MaintenanceDatabase = "postgres";
    private const string OldPart = "_old_";
    private const string FilledPart = "_rst_";
    private const int IdLength = 32;
    private const int Attempts = 3;

    /// <summary>Determines whether a database name can be used as the target of a restore and its copies fit the byte limit.</summary>
    /// <param name="database">The database name.</param>
    /// <returns><c>true</c> if the name is valid for restores and its copy names stay within 63 UTF-8 bytes.</returns>
    public static bool IsValidTargetName([NotNullWhen(true)] string? database)
    {
        if (string.IsNullOrWhiteSpace(database) || database == MaintenanceDatabase || Encoding.UTF8.GetByteCount(database) > MaximumNameBytes)
        {
            return false;
        }

        return Encoding.UTF8.GetByteCount(FormatCopyName(database, FilledPart, Guid.Empty)) <= MaximumNameBytes
            && Encoding.UTF8.GetByteCount(FormatCopyName(database, OldPart, Guid.Empty)) <= MaximumNameBytes;
    }

    /// <summary>Gets the beginning of the names of all copies of a database.</summary>
    /// <param name="database">The name of the database.</param>
    /// <returns>The first characters of the name, and a part of its hash, so that similar names have different copies.</returns>
    public static string GetPrefix(string database)
    {
        var start = string.Concat(database.Take(17).Select(x => char.IsAsciiLetterOrDigit(x) ? x : '_'));
        return $"{(start.Length == 0 ? "db" : start)}_{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(database)))[..8]}";
    }

    /// <summary>Gets the name of the copy which a restore fills.</summary>
    /// <param name="database">The name of the database.</param>
    /// <param name="id">The identifier of the restore.</param>
    /// <returns>The name.</returns>
    public static string GetFilledName(string database, Guid id) => GetCopyName(database, FilledPart, id);

    /// <summary>Gets the name under which a restore moves the old database away.</summary>
    /// <param name="database">The name of the database.</param>
    /// <param name="id">The identifier of the restore.</param>
    /// <returns>The name.</returns>
    public static string GetOldName(string database, Guid id) => GetCopyName(database, OldPart, id);

    /// <summary>Takes the old database back, if a restore was interrupted.</summary>
    /// <param name="connectionString">The connection to the database, with the login of its owner.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="addNotice">Called when a recovery action should be shown in the admin panel.</param>
    /// <summary>Takes the old database back, if a restore was interrupted, and reports any leftover copies that remain.</summary>
    /// <param name="connectionString">The connection to the database, with the login of its owner.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="recordNotice">Called for each active notice; returns <c>true</c> if this start hasn't logged it yet.</param>
    /// <param name="pruneLeftoverNotices">Called with the names of copies currently in the server so notices for removed copies can be dropped.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InterruptedRestoreException">There is an old database, but it can't be taken back.</exception>
    public static async Task RecoverAsync(
        string connectionString,
        ILogger logger,
        CancellationToken cancellationToken,
        Func<InterruptedRestoreNotice, bool>? recordNotice = null,
        Action<string, IReadOnlySet<string>>? pruneLeftoverNotices = null)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (!IsValidTargetName(name))
        {
            return;
        }

        await using var connection = await OpenServerAsync(connectionString, cancellationToken).ConfigureAwait(false);
        for (var attempt = 1; ; attempt++)
        {
            var databases = await FindAsync(connection, name, cancellationToken).ConfigureAwait(false);
            var live = databases.Find(x => x.Name == name);
            var old = Choose(name, databases);
            try
            {
                if (live is { AcceptsConnections: false })
                {
                    await ExecuteAsync(connection, $"ALTER DATABASE {Quote(name)} WITH ALLOW_CONNECTIONS true", cancellationToken).ConfigureAwait(false);
                    var notice = new InterruptedRestoreNotice(
                        InterruptedRestoreNoticeKind.ConnectionsEnabledAgain,
                        name,
                        null,
                        DateTimeOffset.UtcNow,
                        $"An interrupted restore was undone: the database \"{name}\" accepts connections again.",
                        $"Đã hủy một lần khôi phục bị gián đoạn: cơ sở dữ liệu \"{name}\" nhận kết nối trở lại.");
                    if (recordNotice is null || recordNotice(notice))
                    {
                        logger.LogWarning(
                            "An interrupted restore was undone: the database {Database} accepts connections again. / Đã hủy một lần khôi phục bị gián đoạn: cơ sở dữ liệu {Database} nhận kết nối trở lại.",
                            name,
                            name);
                    }
                }

                if (live?.Comment == KeepComment)
                {
                    await ExecuteAsync(connection, $"COMMENT ON DATABASE {Quote(name)} IS NULL", cancellationToken).ConfigureAwait(false);
                }

                if (old is not null && (live is null || await IsEmptyAsync(connectionString, cancellationToken).ConfigureAwait(false)))
                {
                    await TakeBackAsync(connection, name, live is not null, old, databases, cancellationToken).ConfigureAwait(false);
                    var recoveredNotice = new InterruptedRestoreNotice(
                        InterruptedRestoreNoticeKind.OldDatabaseRecovered,
                        name,
                        old.Name,
                        DateTimeOffset.UtcNow,
                        $"An interrupted restore was undone: the database \"{name}\" was recovered from \"{old.Name}\" with the data from before the restore.",
                        $"Đã hủy một lần khôi phục bị gián đoạn: cơ sở dữ liệu \"{name}\" được lấy lại từ \"{old.Name}\" với dữ liệu trước khi khôi phục.");
                    if (recordNotice is null || recordNotice(recoveredNotice))
                    {
                        logger.LogWarning(
                            "An interrupted restore was undone: the database {Database} was {Copy}, and has the data from before the restore. / Đã hủy một lần khôi phục bị gián đoạn: cơ sở dữ liệu {Database} được lấy lại từ {Copy}, với dữ liệu trước khi khôi phục.",
                            name,
                            old.Name,
                            name,
                            old.Name);
                    }

                    databases = await FindAsync(connection, name, cancellationToken).ConfigureAwait(false);
                }

                RecordLeftoverNotices(name, databases, logger, recordNotice, pruneLeftoverNotices);
                return;
            }
            catch (PostgresException ex) when (attempt < Attempts && ex.SqlState is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
            {
                // Someone else changed the names meanwhile.
                logger.LogDebug(ex, "The databases are looked up again.");
            }
            catch (PostgresException ex) when (old is not null)
            {
                throw new InterruptedRestoreException(name, old.Name, ex);
            }
        }
    }

    /// <summary>Deletes the copies which a finished restore, or one which never began to exchange the databases, has left. Errors are only logged and noted.</summary>
    /// <param name="connectionString">The connection to the database, with the login of its owner. It must have its tables.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="recordNotice">Called when deleting a leftover copy fails; returns <c>true</c> if this start hasn't logged it yet.</param>
    /// <param name="clearCleanupNotice">Called when a leftover copy was deleted so any older notice for it can be removed.</param>
    /// <param name="pruneCleanupNotices">Called with the copies currently present so notices for copies that are already gone can be removed.</param>
    /// <returns>The task.</returns>
    public static async Task CleanUpAsync(
        string connectionString,
        ILogger logger,
        CancellationToken cancellationToken,
        Func<InterruptedRestoreNotice, bool>? recordNotice = null,
        Action<string, string>? clearCleanupNotice = null,
        Action<string, IReadOnlySet<string>>? pruneCleanupNotices = null)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (!IsValidTargetName(name))
        {
            return;
        }

        try
        {
            await using var connection = await OpenServerAsync(connectionString, cancellationToken).ConfigureAwait(false);
            var databases = await FindAsync(connection, name, cancellationToken).ConfigureAwait(false);
            pruneCleanupNotices?.Invoke(name, databases.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));
            foreach (var copy in databases.Where(x => x.Name != name && x.Comment != KeepComment && !HasPartner(name, x, databases) && (IsOld(name, x) || !x.IsUsed)))
            {
                try
                {
                    await ExecuteAsync(connection, $"DROP DATABASE {Quote(copy.Name)}", cancellationToken).ConfigureAwait(false);
                    clearCleanupNotice?.Invoke(name, copy.Name);
                    logger.LogInformation("The database {Copy}, which a restore of {Database} has left, was deleted.", copy.Name, name);
                }
                catch (PostgresException ex)
                {
                    var notice = new InterruptedRestoreNotice(
                        InterruptedRestoreNoticeKind.LeftoverCopy,
                        name,
                        copy.Name,
                        DateTimeOffset.UtcNow,
                        $"A copy left over from restoring \"{name}\" is still present: \"{copy.Name}\".",
                        $"Bản sao còn sót lại sau khi khôi phục \"{name}\" vẫn còn tồn tại: \"{copy.Name}\".");
                    if (recordNotice is null || recordNotice(notice))
                    {
                        logger.LogWarning(ex, "The database {Copy}, which a restore of {Database} has left, couldn't be deleted. The next start tries it again.", copy.Name, name);
                    }
                    else
                    {
                        logger.LogDebug(ex, "The database {Copy}, which a restore of {Database} has left, still couldn't be deleted.", copy.Name, name);
                    }
                }
            }
        }
        catch (NpgsqlException ex)
        {
            logger.LogWarning(ex, "The databases which a restore of {Database} may have left couldn't be looked up.", name);
        }
    }

    /// <summary>Chooses the old database which has the data: the one of an unfinished exchange, otherwise the newest one.</summary>
    internal static Entry? Choose(string name, List<Entry> databases)
    {
        // A database keeps its number when it gets another name, and later ones have higher numbers.
        var old = databases.Where(x => IsOld(name, x)).OrderByDescending(x => x.Number).ToList();
        return old.Find(x => HasPartner(name, x, databases)) ?? old.FirstOrDefault();
    }

    internal static bool IsOld(string name, Entry entry) => entry.Name.StartsWith(GetPrefix(name) + OldPart, StringComparison.Ordinal) && entry.Name != name;

    internal static bool IsFilled(string name, Entry entry) => entry.Name.StartsWith(GetPrefix(name) + FilledPart, StringComparison.Ordinal) && entry.Name != name;

    internal static bool HasPartner(string name, Entry entry, List<Entry> databases)
    {
        var expectedLength = GetPrefix(name).Length + OldPart.Length + IdLength;
        if (entry.Name.Length != expectedLength)
        {
            return false;
        }

        if (IsOld(name, entry))
        {
            return databases.Exists(x => x != entry && IsFilled(name, x) && x.Name.Length == entry.Name.Length && x.Name[^IdLength..] == entry.Name[^IdLength..]);
        }

        if (IsFilled(name, entry))
        {
            return databases.Exists(x => x != entry && IsOld(name, x) && x.Name.Length == entry.Name.Length && x.Name[^IdLength..] == entry.Name[^IdLength..]);
        }

        return false;
    }

    private static void RecordLeftoverNotices(
        string name,
        List<Entry> databases,
        ILogger logger,
        Func<InterruptedRestoreNotice, bool>? recordNotice,
        Action<string, IReadOnlySet<string>>? pruneLeftoverNotices)
    {
        pruneLeftoverNotices?.Invoke(name, databases.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));
        foreach (var copy in databases.Where(x => x.Name != name && !HasPartner(name, x, databases)))
        {
            var notice = new InterruptedRestoreNotice(
                InterruptedRestoreNoticeKind.LeftoverCopy,
                name,
                copy.Name,
                DateTimeOffset.UtcNow,
                $"A copy left over from restoring \"{name}\" is still present: \"{copy.Name}\".",
                $"Bản sao còn sót lại sau khi khôi phục \"{name}\" vẫn còn tồn tại: \"{copy.Name}\".");
            if (recordNotice is null || recordNotice(notice))
            {
                logger.LogWarning(
                    "A leftover copy {Copy} from restoring {Database} is still present. / Bản sao {Copy} còn sót lại sau khi khôi phục {Database} vẫn còn tồn tại.",
                    copy.Name,
                    name,
                    copy.Name,
                    name);
            }
        }
    }

    private static string FormatCopyName(string database, string part, Guid id) => $"{GetPrefix(database)}{part}{id:N}";

    private static string GetCopyName(string database, string part, Guid id)
    {
        EnsureValidTargetName(database);
        var name = FormatCopyName(database, part, id);
        if (Encoding.UTF8.GetByteCount(name) > MaximumNameBytes)
        {
            throw new ArgumentException($"The copy name exceeds {MaximumNameBytes} bytes.", nameof(database));
        }

        return name;
    }

    private static void EnsureValidTargetName(string? database)
    {
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("The database name is empty.", nameof(database));
        }

        if (database == MaintenanceDatabase)
        {
            throw new ArgumentException("The maintenance database cannot be restored.", nameof(database));
        }

        if (Encoding.UTF8.GetByteCount(database) > MaximumNameBytes)
        {
            throw new ArgumentException($"The database name exceeds {MaximumNameBytes} bytes.", nameof(database));
        }
    }

    private static async Task TakeBackAsync(NpgsqlConnection connection, string name, bool isInUse, Entry old, List<Entry> databases, CancellationToken cancellationToken)
    {
        if (!HasPartner(name, old, databases))
        {
            // Nobody knows for sure that the newest one is right. As soon as the database is there, the others would be deleted.
            foreach (var other in databases.Where(x => x != old && IsOld(name, x)))
            {
                await ExecuteAsync(connection, $"COMMENT ON DATABASE {Quote(other.Name)} IS '{KeepComment}'", cancellationToken).ConfigureAwait(false);
            }
        }

        if (isInUse)
        {
            await ExecuteAsync(connection, $"ALTER DATABASE {Quote(name)} RENAME TO {Quote(GetFilledName(name, Guid.NewGuid()))}", cancellationToken).ConfigureAwait(false);
        }

        // If the program ends between these steps, the next start does the rest.
        await ExecuteAsync(connection, $"ALTER DATABASE {Quote(old.Name)} RENAME TO {Quote(name)}", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, $"ALTER DATABASE {Quote(name)} WITH ALLOW_CONNECTIONS true", cancellationToken).ConfigureAwait(false);
        if (old.Comment == KeepComment)
        {
            await ExecuteAsync(connection, $"COMMENT ON DATABASE {Quote(name)} IS NULL", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<List<Entry>> FindAsync(NpgsqlConnection connection, string name, CancellationToken cancellationToken)
    {
        const string Query = """
            SELECT d.datname::text, d.oid::bigint, d.datallowconn, shobj_description(d.oid, 'pg_database'), EXISTS (SELECT 1 FROM pg_stat_activity a WHERE a.datid = d.oid)
            FROM pg_database d WHERE d.datname = $1 OR starts_with(d.datname::text, $2) OR starts_with(d.datname::text, $3)
            """;
        var (old, filled) = (GetPrefix(name) + OldPart, GetPrefix(name) + FilledPart);
        await using var command = new NpgsqlCommand(Query, connection);
        command.Parameters.Add(new() { Value = name });
        command.Parameters.Add(new() { Value = old });
        command.Parameters.Add(new() { Value = filled });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<Entry>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var found = reader.GetString(0);

            // Something else could have a similar name.
            if (found == name || (found.Length == old.Length + IdLength && found[^IdLength..].All(char.IsAsciiHexDigitLower)))
            {
                var comment = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3);
                result.Add(new(found, reader.GetInt64(1), reader.GetBoolean(2), comment, reader.GetBoolean(4)));
            }
        }

        return result;
    }

    /// <summary>Determines whether a database has no table. Someone could have made it because the name was free.</summary>
    private static async Task<bool> IsEmptyAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(connectionString, null, cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            "SELECT NOT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.relkind IN ('r', 'p') AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\\_%')",
            connection);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Connects to the server, but not to the database, because its name could change. Some hosts only open the database itself; there, no name can change.</summary>
    private static async Task<NpgsqlConnection> OpenServerAsync(string connectionString, CancellationToken cancellationToken)
    {
        try
        {
            return await OpenAsync(connectionString, MaintenanceDatabase, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InvalidCatalogName or PostgresErrorCodes.InsufficientPrivilege or PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return await OpenAsync(connectionString, null, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, string? database, CancellationToken cancellationToken)
    {
        // A connection which stays in a pool would keep the database from getting another name.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        builder.Database = database ?? builder.Database;
        var connection = new NpgsqlConnection(builder.ConnectionString);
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

    private static async Task ExecuteAsync(NpgsqlConnection connection, string text, CancellationToken cancellationToken)
    {
#pragma warning disable CA2100 // The names are quoted.
        await using var command = new NpgsqlCommand(text, connection) { CommandTimeout = 0 };
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Quote(string name) => $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    internal sealed record Entry(string Name, long Number, bool AcceptsConnections, string? Comment, bool IsUsed);
}
