// <copyright file="DatabaseSnapshotSwapPlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Abstraction over PostgreSQL maintenance operations used by <see cref="DatabaseSnapshotSwapPlan"/>
/// so temp-database restore, atomic swap, rollback, and cleanup order can be unit-tested without PostgreSQL.
/// </summary>
internal interface ISnapshotSwapExecutor
{
    /// <summary>Checks whether a database exists on the PostgreSQL server.</summary>
    Task<bool> DatabaseExistsAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Creates an empty database.</summary>
    Task CreateDatabaseAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Enables or disables new incoming connections to <paramref name="databaseName"/>.</summary>
    Task SetAllowConnectionsAsync(string databaseName, bool allowConnections, CancellationToken cancellationToken);

    /// <summary>Terminates active backend sessions connected to <paramref name="databaseName"/>.</summary>
    Task TerminateConnectionsAsync(string databaseName, CancellationToken cancellationToken);

    /// <summary>Renames <paramref name="fromDatabase"/> to <paramref name="toDatabase"/>.</summary>
    Task RenameDatabaseAsync(string fromDatabase, string toDatabase, CancellationToken cancellationToken);

    /// <summary>Drops a temporary database if it exists (never called for the live database).</summary>
    Task DropTempDatabaseIfExistsAsync(string tempDatabase, string liveDatabase, CancellationToken cancellationToken);
}

/// <summary>
/// Safe temp-database restore and rename-swap orchestrator that never drops the live database
/// before the restored database has been fully populated, migrated, and verified.
/// </summary>
internal static class DatabaseSnapshotSwapPlan
{
    /// <summary>PostgreSQL maintenance database that may never be targeted as a live swap database.</summary>
    public const string MaintenanceDatabase = "postgres";

    private const int MaxPostgresIdentifierLength = 63;

    /// <summary>Validates a PostgreSQL database name against a strict safe identifier pattern.</summary>
    /// <param name="databaseName">Database name to validate.</param>
    /// <returns>Trimmed validated database name.</returns>
    public static string ValidateDatabaseName(string databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name must not be empty.", nameof(databaseName));
        }

        if (databaseName.Length > MaxPostgresIdentifierLength)
        {
            throw new ArgumentException($"Database name '{databaseName}' exceeds PostgreSQL's {MaxPostgresIdentifierLength}-character limit.", nameof(databaseName));
        }

        if (!(char.IsAsciiLetter(databaseName[0]) || databaseName[0] == '_'))
        {
            throw new ArgumentException($"Database name '{databaseName}' must start with an ASCII letter or underscore.", nameof(databaseName));
        }

        for (var i = 1; i < databaseName.Length; i++)
        {
            var c = databaseName[i];
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-'))
            {
                throw new ArgumentException($"Database name '{databaseName}' contains disallowed character '{c}'.", nameof(databaseName));
            }
        }

        return databaseName;
    }

    /// <summary>Quotes a PostgreSQL identifier using double quotes with internal quotes escaped.</summary>
    /// <param name="identifier">Identifier to quote.</param>
    /// <returns>Safely quoted SQL identifier.</returns>
    public static string QuoteIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier) || identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("SQL identifier must be non-empty and must not contain NUL bytes.", nameof(identifier));
        }

        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    /// <summary>Builds bounded, collision-resistant temporary restore and previous database names (<= 63 chars each).</summary>
    /// <param name="liveDatabase">Validated live database name.</param>
    /// <param name="runId">Alphanumeric restore run identifier.</param>
    /// <returns>Distinct <c>(RestoreDatabase, PreviousDatabase)</c> names.</returns>
    public static (string RestoreDatabase, string PreviousDatabase) BuildTempDatabaseNames(string liveDatabase, string runId)
    {
        var validatedLive = ValidateDatabaseName(liveDatabase);
        var cleanRunId = SanitizeRunId(runId);

        const string restoreTag = "__restore_";
        const string prevTag = "__prev_";
        var maxSuffixLen = Math.Max(restoreTag.Length, prevTag.Length) + cleanRunId.Length;
        var maxPrefixLen = MaxPostgresIdentifierLength - maxSuffixLen;
        if (maxPrefixLen < 1)
        {
            throw new ArgumentException("Restore run ID is too long for PostgreSQL identifier limits.", nameof(runId));
        }

        string prefix;
        if (validatedLive.Length <= maxPrefixLen)
        {
            prefix = validatedLive;
        }
        else
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(validatedLive)))[..6];
            var keep = Math.Max(1, maxPrefixLen - hash.Length - 1);
            prefix = $"{validatedLive[..keep]}_{hash}";
        }

        var restoreDb = $"{prefix}{restoreTag}{cleanRunId}";
        var prevDb = $"{prefix}{prevTag}{cleanRunId}";
        if (string.Equals(restoreDb, validatedLive, StringComparison.OrdinalIgnoreCase)
            || string.Equals(prevDb, validatedLive, StringComparison.OrdinalIgnoreCase)
            || string.Equals(restoreDb, prevDb, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Generated temporary database names must be distinct from the live database.");
        }

        return (restoreDb, prevDb);
    }

    /// <summary>Builds a <c>CREATE DATABASE</c> SQL statement with quoted identifier.</summary>
    /// <param name="databaseName">Validated database name.</param>
    /// <returns>SQL statement.</returns>
    public static string BuildCreateDatabaseSql(string databaseName)
    {
        var valid = ValidateDatabaseName(databaseName);
        return $"CREATE DATABASE {QuoteIdentifier(valid)};";
    }

    /// <summary>Builds an <c>ALTER DATABASE ... ALLOW_CONNECTIONS ...</c> SQL statement with quoted identifier.</summary>
    /// <param name="databaseName">Validated database name.</param>
    /// <param name="allowConnections">Whether new connections should be permitted.</param>
    /// <returns>SQL statement.</returns>
    public static string BuildSetAllowConnectionsSql(string databaseName, bool allowConnections)
    {
        var valid = ValidateDatabaseName(databaseName);
        return $"ALTER DATABASE {QuoteIdentifier(valid)} WITH ALLOW_CONNECTIONS {(allowConnections ? "true" : "false")};";
    }

    /// <summary>Builds a parameterized SQL statement terminating sessions connected to <c>@db</c>.</summary>
    /// <returns>Parameterized SQL text.</returns>
    public static string BuildTerminateConnectionsSql()
    {
        return "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();";
    }

    /// <summary>Builds an <c>ALTER DATABASE ... RENAME TO ...</c> SQL statement with quoted identifiers.</summary>
    /// <param name="fromDatabase">Source database name.</param>
    /// <param name="toDatabase">Target database name.</param>
    /// <returns>SQL statement.</returns>
    public static string BuildRenameDatabaseSql(string fromDatabase, string toDatabase)
    {
        var validFrom = ValidateDatabaseName(fromDatabase);
        var validTo = ValidateDatabaseName(toDatabase);
        if (string.Equals(validFrom, validTo, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Source and destination database names must differ.");
        }

        return $"ALTER DATABASE {QuoteIdentifier(validFrom)} RENAME TO {QuoteIdentifier(validTo)};";
    }

    /// <summary>
    /// Builds a <c>DROP DATABASE IF EXISTS</c> statement while enforcing that the live database can never be dropped.
    /// </summary>
    /// <param name="tempDatabase">Temporary database to drop.</param>
    /// <param name="liveDatabase">Live database protected from dropping.</param>
    /// <returns>SQL statement.</returns>
    public static string BuildDropTempDatabaseSql(string tempDatabase, string liveDatabase)
    {
        var validTemp = ValidateDatabaseName(tempDatabase);
        var validLive = ValidateDatabaseName(liveDatabase);
        if (string.Equals(validTemp, validLive, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to drop live database '{validLive}'.");
        }

        return $"DROP DATABASE IF EXISTS {QuoteIdentifier(validTemp)};";
    }

    /// <summary>
    /// Executes the full temp-DB restore + swap sequence:
    /// <list type="number">
    ///   <item><description>Creates <c>restoreDb</c> and runs <paramref name="populateAndVerifyTempDbAsync"/> on it while live remains untouched.</description></item>
    ///   <item><description>On any failure before swap, terminates connections and drops <c>restoreDb</c>.</description></item>
    ///   <item><description>If live exists, terminates connections, renames live to <c>prevDb</c>, then renames <c>restoreDb</c> to live (rolling back <c>prevDb</c> to live on failure).</description></item>
    ///   <item><description>Only after <c>restoreDb</c> is promoted to live, terminates connections and drops <c>prevDb</c>.</description></item>
    /// </list>
    /// </summary>
    /// <param name="executor">Maintenance SQL executor.</param>
    /// <param name="liveDatabase">Live target database name.</param>
    /// <param name="runId">Unique run identifier.</param>
    /// <param name="populateAndVerifyTempDbAsync">Callback that migrates, restores, and verifies <c>restoreDb</c>.</param>
    /// <param name="acquireSwapLockAsync">Optional lock wrapper executed around the live database check and rename swap.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task ExecuteSwapAsync(
        ISnapshotSwapExecutor executor,
        string liveDatabase,
        string runId,
        Func<string, CancellationToken, Task> populateAndVerifyTempDbAsync,
        Func<Func<Task>, CancellationToken, Task>? acquireSwapLockAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(populateAndVerifyTempDbAsync);

        var validLive = ValidateDatabaseName(liveDatabase);
        if (string.Equals(validLive, MaintenanceDatabase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Refusing to swap maintenance database '{MaintenanceDatabase}'.");
        }

        var (restoreDb, prevDb) = BuildTempDatabaseNames(validLive, runId);
        var restoreCreated = false;
        var restorePromoted = false;

        try
        {
            await executor.CreateDatabaseAsync(restoreDb, cancellationToken).ConfigureAwait(false);
            restoreCreated = true;

            await populateAndVerifyTempDbAsync(restoreDb, cancellationToken).ConfigureAwait(false);

            async Task SwapAsync()
            {
                var liveExists = await executor.DatabaseExistsAsync(validLive, cancellationToken).ConfigureAwait(false);
                var liveConnectionsDisabled = false;
                var liveRenamed = false;
                try
                {
                    await executor.SetAllowConnectionsAsync(restoreDb, false, cancellationToken).ConfigureAwait(false);
                    await executor.TerminateConnectionsAsync(restoreDb, cancellationToken).ConfigureAwait(false);
                    if (liveExists)
                    {
                        await executor.SetAllowConnectionsAsync(validLive, false, cancellationToken).ConfigureAwait(false);
                        liveConnectionsDisabled = true;
                        await executor.TerminateConnectionsAsync(validLive, cancellationToken).ConfigureAwait(false);
                        await executor.RenameDatabaseAsync(validLive, prevDb, cancellationToken).ConfigureAwait(false);
                        liveRenamed = true;
                    }

                    await executor.RenameDatabaseAsync(restoreDb, validLive, cancellationToken).ConfigureAwait(false);
                    restorePromoted = true;
                    try
                    {
                        await executor.SetAllowConnectionsAsync(validLive, true, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        await executor.SetAllowConnectionsAsync(validLive, true, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (Exception originalEx)
                {
                    if (liveRenamed && !restorePromoted)
                    {
                        try
                        {
                            await executor.TerminateConnectionsAsync(prevDb, CancellationToken.None).ConfigureAwait(false);
                            await executor.RenameDatabaseAsync(prevDb, validLive, CancellationToken.None).ConfigureAwait(false);
                            await executor.SetAllowConnectionsAsync(validLive, true, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception rollbackEx)
                        {
                            throw new AggregateException(
                                $"Snapshot swap failed and automatic rollback of '{prevDb}' back to '{validLive}' also failed. Manual recovery is required for '{prevDb}'.",
                                originalEx,
                                rollbackEx);
                        }
                    }
                    else if (liveConnectionsDisabled && !liveRenamed)
                    {
                        try
                        {
                            await executor.SetAllowConnectionsAsync(validLive, true, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Preserve the original swap error.
                        }
                    }
                    else if (restorePromoted)
                    {
                        throw new InvalidOperationException(
                            $"Snapshot '{validLive}' was promoted, but re-enabling connections failed after retry. Manual recovery required: {BuildSetAllowConnectionsSql(validLive, true)}",
                            originalEx);
                    }

                    throw;
                }

                if (liveRenamed)
                {
                    await executor.TerminateConnectionsAsync(prevDb, CancellationToken.None).ConfigureAwait(false);
                    await executor.DropTempDatabaseIfExistsAsync(prevDb, validLive, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (acquireSwapLockAsync is not null)
            {
                await acquireSwapLockAsync(SwapAsync, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await SwapAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (restoreCreated && !restorePromoted)
            {
                try
                {
                    await executor.TerminateConnectionsAsync(restoreDb, CancellationToken.None).ConfigureAwait(false);
                    await executor.DropTempDatabaseIfExistsAsync(restoreDb, validLive, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Preserve the original failure that prevented promotion.
                }
            }
        }
    }

    private static string SanitizeRunId(string runId)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            throw new ArgumentException("Run ID must not be empty.", nameof(runId));
        }

        var trimmed = runId.Trim().ToLowerInvariant();
        if (trimmed.Length > 24)
        {
            throw new ArgumentException("Run ID must be at most 24 characters.", nameof(runId));
        }

        foreach (var c in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                throw new ArgumentException($"Run ID '{runId}' contains invalid character '{c}'.", nameof(runId));
            }
        }

        return trimmed;
    }
}
