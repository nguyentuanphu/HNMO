// <copyright file="SharedCoinLeftoverRecovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>
/// Settles coin changes that a season left open in the shared database (it stopped between <c>PREPARE TRANSACTION</c>
/// and <c>COMMIT PREPARED</c>). The receipt in the season's own database decides; without a certain answer the change
/// stays open. For its own season a program settles what it left itself; for the other seasons only those which don't run.
/// </summary>
/// <param name="sharedConnectionString">The connection string of the shared database.</param>
/// <param name="ownRealm">The season this program runs; <c>null</c> to settle for all seasons which don't run.</param>
/// <param name="ownSeasonConnectionString">The connection string of the own season's database, with <paramref name="ownRealm"/>.</param>
/// <param name="logger">The logger.</param>
/// <param name="resolveSharedConnectionString">Optional resolver returning the current shared connection string.</param>
/// <param name="resolveOwnSeasonConnectionString">Optional resolver returning the current own season connection string.</param>
public sealed class SharedCoinLeftoverRecovery(
    string sharedConnectionString,
    string? ownRealm,
    string? ownSeasonConnectionString,
    ILogger logger,
    Func<string>? resolveSharedConnectionString = null,
    Func<string?>? resolveOwnSeasonConnectionString = null)
{
    /// <summary>
    /// The longest time one season is held. A starting season waits longer than that for its running mark
    /// (<see cref="SharedCoinRealmPresence"/>), so it isn't disturbed.
    /// </summary>
    internal static readonly TimeSpan RealmLimit = TimeSpan.FromSeconds(10);

    private string Shared => Direct(resolveSharedConnectionString?.Invoke() ?? sharedConnectionString);

    /// <summary>Runs one pass.</summary>
    /// <param name="minimumAge">Younger coin changes are left alone; they are most likely still being worked on.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was done.</returns>
    public async Task<SharedCoinLeftoverReport> ResolveAsync(TimeSpan minimumAge, CancellationToken cancellationToken)
    {
        var report = (Committed: new List<string>(), RolledBack: new List<string>(), KeptPending: new List<string>(), Skipped: new List<string>());
        foreach (var season in (await this.ListAsync(minimumAge, cancellationToken).ConfigureAwait(false)).GroupBy(leftover => leftover.Realm, StringComparer.Ordinal))
        {
            if (ownRealm is null || string.Equals(season.Key, ownRealm, StringComparison.Ordinal))
            {
                var settleable = new List<(string Gid, string Realm, Guid OperationId, string Owner)>();
                foreach (var leftover in season)
                {
                    if (!leftover.CanSettle)
                    {
                        logger.LogDebug(
                            "Shared coins ({Realm}): prepared change {Gid} belongs to login {Owner} and cannot be settled by current login; leaving it for its owner or bridge.",
                            season.Key,
                            leftover.Gid,
                            leftover.Owner);
                        report.Skipped.Add(leftover.Gid);
                    }
                    else
                    {
                        settleable.Add((leftover.Gid, leftover.Realm, leftover.OperationId, leftover.Owner));
                    }
                }

                if (settleable.Count > 0)
                {
                    await this.ResolveSeasonAsync(season.Key, settleable, report, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return new SharedCoinLeftoverReport(report.Committed, report.RolledBack, report.KeptPending, report.Skipped);
    }

    /// <summary>Gets a connection string without a pool: closing the connection frees its locks at once.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The connection string of a single short connection.</returns>
    internal static string Direct(string connectionString)
        => new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, Timeout = 5, CommandTimeout = 5 }.ConnectionString;

    private static async Task<bool> TryLockAsync(NpgsqlConnection connection, long key, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
        command.Parameters.AddWithValue("key", key);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private static async Task FinishAsync(NpgsqlConnection connection, string gid, bool commit, CancellationToken cancellationToken)
    {
        try
        {
            // The identifier was checked by SharedCoinGid.TryParse: letters, digits, '-', '_' and ':' only.
            await using var command = new NpgsqlCommand($"{(commit ? "COMMIT" : "ROLLBACK")} PREPARED '{gid}'", connection);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedObject)
        {
            // Somebody else settled it already.
        }
    }

    private async Task<List<(string Gid, string Realm, Guid OperationId, string Owner, bool CanSettle)>> ListAsync(TimeSpan minimumAge, CancellationToken cancellationToken)
    {
        var result = new List<(string Gid, string Realm, Guid OperationId, string Owner, bool CanSettle)>();
        await using var connection = new NpgsqlConnection(this.Shared);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT gid,
                   owner::text,
                   (owner = current_user OR EXISTS (SELECT 1 FROM pg_roles r WHERE r.rolname = current_user AND r.rolsuper)) AS can_settle
            FROM pg_prepared_xacts
            WHERE database = current_database() AND gid LIKE 'hnmo:%' AND prepared <= clock_timestamp() - @age
            ORDER BY prepared;
            """,
            connection);
        command.Parameters.AddWithValue("age", minimumAge);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var gid = reader.GetString(0);
            var owner = reader.GetString(1);
            var canSettle = reader.GetBoolean(2);
            if (SharedCoinGid.TryParse(gid, out var realm, out var operationId))
            {
                result.Add((gid, realm, operationId, owner, canSettle));
            }
        }

        return result;
    }

    private async Task ResolveSeasonAsync(
        string realm,
        IReadOnlyCollection<(string Gid, string Realm, Guid OperationId, string Owner)> leftovers,
        (List<string> Committed, List<string> RolledBack, List<string> KeptPending, List<string> Skipped) report,
        CancellationToken cancellationToken)
    {
        var seasonConnectionString = this.SeasonConnectionString(realm);
        if (seasonConnectionString is null)
        {
            report.KeptPending.AddRange(leftovers.Select(leftover => leftover.Gid));
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(RealmLimit);

        // All locks and the decision itself use this one connection: if it breaks, the locks are gone, but then nothing
        // can be decided any more either.
        await using var shared = new NpgsqlConnection(this.Shared);
        await shared.OpenAsync(limit.Token).ConfigureAwait(false);
        if ((ownRealm is null && !await TryLockAsync(shared, SharedCoinGid.RunningLockKey(realm), limit.Token).ConfigureAwait(false))
            || !await TryLockAsync(shared, SharedCoinGid.RecoveryLockKey(realm), limit.Token).ConfigureAwait(false))
        {
            report.Skipped.AddRange(leftovers.Select(leftover => leftover.Gid));
            return;
        }

        foreach (var (gid, _, operationId, _) in leftovers)
        {
            if (limit.IsCancellationRequested)
            {
                report.KeptPending.Add(gid);
                continue;
            }

            if (ActiveSharedCoinOperations.IsActive(gid)
                || !await TryLockAsync(shared, SharedCoinGid.OperationLockKey(gid), limit.Token).ConfigureAwait(false))
            {
                report.Skipped.Add(gid);
                continue;
            }

            bool hasReceipt;
            try
            {
                hasReceipt = await SettledAssetOperationProbe.HasReceiptAsync(seasonConnectionString, operationId, limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Shared coins ({Realm}): the outcome of {Gid} can't be read; it stays open.", realm, gid);
                report.KeptPending.Add(gid);
                continue;
            }

            await FinishAsync(shared, gid, hasReceipt, cancellationToken).ConfigureAwait(false);
            (hasReceipt ? report.Committed : report.RolledBack).Add(gid);
        }
    }

    private string? SeasonConnectionString(string realm)
    {
        if (ownRealm is not null)
        {
            var currentOwn = resolveOwnSeasonConnectionString?.Invoke() ?? ownSeasonConnectionString;
            return currentOwn is null ? null : Direct(currentOwn);
        }

        if (!HnmoSeasonInstance.IsKnown(realm))
        {
            return null;
        }

        // Coin changes across two databases exist only for a season with a database of its own.
        var builder = new NpgsqlConnectionStringBuilder(this.Shared);
        builder.Database = HnmoSeasonInstance.DatabaseNameFor(realm, builder.Database ?? string.Empty, splitSeasonSix: true);
        return builder.ConnectionString;
    }
}
