// <copyright file="AccountCoinDeltaHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Data;
using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Computes and applies atomic delta-only SQL updates for modified account coin balances.</summary>
internal static class AccountCoinDeltaHelper
{
    /// <summary>Parameterized PostgreSQL statement applying atomic coin deltas with negative and overflow guards.</summary>
    internal const string AtomicUpdateSql =
        """
        UPDATE data."Account"
        SET "WCoinC" = ("WCoinC"::bigint + @dWCoinC)::integer,
            "WCoinP" = ("WCoinP"::bigint + @dWCoinP)::integer,
            "GoblinPoints" = ("GoblinPoints"::bigint + @dGoblinPoints)::integer
        WHERE "Id" = @id
          AND "WCoinC"::bigint + @dWCoinC BETWEEN 0 AND 2147483647
          AND "WCoinP"::bigint + @dWCoinP BETWEEN 0 AND 2147483647
          AND "GoblinPoints"::bigint + @dGoblinPoints BETWEEN 0 AND 2147483647
        RETURNING "WCoinC", "WCoinP", "GoblinPoints"
        """;

    private const string WCoinCProperty = nameof(Stored.Account.WCoinC);
    private const string WCoinPProperty = nameof(Stored.Account.WCoinP);
    private const string GoblinPointsProperty = nameof(Stored.Account.GoblinPoints);

    /// <summary>Validates that applying <paramref name="delta"/> to <paramref name="current"/> stays within <c>[0, int.MaxValue]</c>.</summary>
    /// <param name="current">Current database coin balance.</param>
    /// <param name="delta">Relative delta to apply.</param>
    /// <param name="next">Resulting balance when valid.</param>
    /// <returns><c>true</c> if within bounds; otherwise <c>false</c>.</returns>
    internal static bool TryApplyDelta(int current, int delta, out int next)
    {
        var result = (long)current + delta;
        if (result < 0 || result > int.MaxValue)
        {
            next = current;
            return false;
        }

        next = (int)result;
        return true;
    }

    /// <summary>Computes a signed 32-bit delta between <paramref name="original"/> and <paramref name="current"/>.</summary>
    /// <param name="original">Original tracked balance.</param>
    /// <param name="current">Current tracked balance.</param>
    /// <returns>The relative delta (<c>current - original</c>).</returns>
    /// <exception cref="OverflowException">Thrown when the delta exceeds <c>int</c> range.</exception>
    internal static int ComputeDelta(int original, int current)
    {
        var delta = (long)current - original;
        if (delta < int.MinValue || delta > int.MaxValue)
        {
            throw new OverflowException($"Account coin delta {delta} exceeds Int32 bounds.");
        }

        return (int)delta;
    }

    /// <summary>Extracts non-zero coin deltas from modified tracked <see cref="Stored.Account"/> entries and clears their EF modified flags so totals are never overwritten.</summary>
    /// <param name="changeTracker">The EF Core change tracker.</param>
    /// <returns>Pending delta records to apply atomically via SQL.</returns>
    internal static List<PendingAccountCoinDelta> CollectAndDetachCoinProperties(ChangeTracker changeTracker)
    {
        var result = new List<PendingAccountCoinDelta>();
        foreach (var entry in changeTracker.Entries<Stored.Account>())
        {
            if (entry.State != EntityState.Modified)
            {
                continue;
            }

            var wcProp = entry.Property(WCoinCProperty);
            var wpProp = entry.Property(WCoinPProperty);
            var gpProp = entry.Property(GoblinPointsProperty);

            var wcModified = wcProp.IsModified;
            var wpModified = wpProp.IsModified;
            var gpModified = gpProp.IsModified;
            if (!wcModified && !wpModified && !gpModified)
            {
                continue;
            }

            var origWc = (int)wcProp.OriginalValue!;
            var currWc = (int)wcProp.CurrentValue!;
            var origWp = (int)wpProp.OriginalValue!;
            var currWp = (int)wpProp.CurrentValue!;
            var origGp = (int)gpProp.OriginalValue!;
            var currGp = (int)gpProp.CurrentValue!;

            var dWc = wcModified ? ComputeDelta(origWc, currWc) : 0;
            var dWp = wpModified ? ComputeDelta(origWp, currWp) : 0;
            var dGp = gpModified ? ComputeDelta(origGp, currGp) : 0;

            // Clear IsModified so EF Core never emits SET "WCoinC" = @total.
            wcProp.IsModified = false;
            wpProp.IsModified = false;
            gpProp.IsModified = false;

            var delta = new AccountCoinDelta(entry.Entity.Id, dWc, dWp, dGp);
            if (!delta.IsZero)
            {
                result.Add(new PendingAccountCoinDelta(
                    entry,
                    delta,
                    wcModified,
                    origWc,
                    currWc,
                    wpModified,
                    origWp,
                    currWp,
                    gpModified,
                    origGp,
                    currGp));
            }
        }

        return result;
    }

    /// <summary>Executes atomic delta-only SQL updates for all <paramref name="pending"/> entries inside <paramref name="transaction"/>.</summary>
    /// <param name="dbContext">The EF Core database context.</param>
    /// <param name="pending">Pending deltas extracted by <see cref="CollectAndDetachCoinProperties"/>.</param>
    /// <param name="transaction">Active relational transaction.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Authoritative returned balances per entry.</returns>
    internal static async Task<List<(PendingAccountCoinDelta Pending, int WCoinC, int WCoinP, int GoblinPoints)>> ExecuteDeltasAsync(
        DbContext dbContext,
        IReadOnlyList<PendingAccountCoinDelta> pending,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var updated = new List<(PendingAccountCoinDelta, int, int, int)>(pending.Count);
        var connection = dbContext.Database.GetDbConnection();
        var dbTransaction = transaction.GetDbTransaction();

        foreach (var item in pending)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = dbTransaction;
            command.CommandText = AtomicUpdateSql;
            AddParameter(command, "id", DbType.Guid, item.Delta.AccountId);
            AddParameter(command, "dWCoinC", DbType.Int32, item.Delta.DeltaWCoinC);
            AddParameter(command, "dWCoinP", DbType.Int32, item.Delta.DeltaWCoinP);
            AddParameter(command, "dGoblinPoints", DbType.Int32, item.Delta.DeltaGoblinPoints);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new PersistenceConflictException(
                    $"Atomic coin delta update rejected for account {item.Delta.AccountId} (missing row or balance out of bounds).");
            }

            updated.Add((item, reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
        }

        return updated;
    }

    /// <summary>Updates tracked original and current coin balances to match the authoritative row returned by the database.</summary>
    /// <param name="results">Returned balances from <see cref="ExecuteDeltasAsync"/>.</param>
    internal static void ApplyReturnedBalances(IReadOnlyList<(PendingAccountCoinDelta Pending, int WCoinC, int WCoinP, int GoblinPoints)> results)
    {
        foreach (var (item, wc, wp, gp) in results)
        {
            SetClean(item.Entry.Property(WCoinCProperty), wc);
            SetClean(item.Entry.Property(WCoinPProperty), wp);
            SetClean(item.Entry.Property(GoblinPointsProperty), gp);
        }
    }

    /// <summary>Restores pre-save coin property values and modified flags when a save fails or is retried.</summary>
    /// <param name="pending">Pending deltas whose flags were cleared before saving.</param>
    internal static void RestoreModifiedState(IReadOnlyList<PendingAccountCoinDelta> pending)
    {
        foreach (var item in pending)
        {
            RestoreProperty(item.Entry.Property(WCoinCProperty), item.WCoinCModified, item.OriginalWCoinC, item.CurrentWCoinC);
            RestoreProperty(item.Entry.Property(WCoinPProperty), item.WCoinPModified, item.OriginalWCoinP, item.CurrentWCoinP);
            RestoreProperty(item.Entry.Property(GoblinPointsProperty), item.GoblinPointsModified, item.OriginalGoblinPoints, item.CurrentGoblinPoints);
        }
    }

    private static void AddParameter(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static void SetClean(PropertyEntry property, int value)
    {
        property.OriginalValue = value;
        property.CurrentValue = value;
        property.IsModified = false;
    }

    private static void RestoreProperty(PropertyEntry property, bool wasModified, int originalValue, int currentValue)
    {
        property.OriginalValue = originalValue;
        property.CurrentValue = currentValue;
        property.IsModified = wasModified;
    }

    /// <summary>Snapshot of a pending coin delta together with original tracked property state for rollback/retry safety.</summary>
    internal sealed record PendingAccountCoinDelta(
        EntityEntry Entry,
        AccountCoinDelta Delta,
        bool WCoinCModified,
        int OriginalWCoinC,
        int CurrentWCoinC,
        bool WCoinPModified,
        int OriginalWCoinP,
        int CurrentWCoinP,
        bool GoblinPointsModified,
        int OriginalGoblinPoints,
        int CurrentGoblinPoints);

    /// <summary>Holds pending coin deltas and their returned DB balances until an outer transaction commits or rolls back.</summary>
    internal sealed class PendingCoinDeltaBatch(
        IReadOnlyList<PendingAccountCoinDelta> pending,
        IReadOnlyList<(PendingAccountCoinDelta Pending, int WCoinC, int WCoinP, int GoblinPoints)> returned)
    {
        private bool _settled;

        /// <summary>Gets a value indicating whether this batch has already been committed or restored.</summary>
        internal bool IsSettled => this._settled;

        /// <summary>Applies authoritative returned balances after the owning transaction has committed.</summary>
        internal void Commit()
        {
            if (this._settled)
            {
                return;
            }

            this._settled = true;
            ApplyReturnedBalances(returned);
        }

        /// <summary>Restores pre-save coin property values and dirty flags after a non-commit exit.</summary>
        internal void Restore()
        {
            if (this._settled)
            {
                return;
            }

            this._settled = true;
            RestoreModifiedState(pending);
        }
    }
}
