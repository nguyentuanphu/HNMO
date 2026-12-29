// <copyright file="CashShopCoinGrantGuardHelper.cs" company="HNMO">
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

/// <summary>Guards cross-season CashShopCoinGrant application with a conditional UPDATE checking <c>"AppliedAt" IS NULL</c>.</summary>
internal static class CashShopCoinGrantGuardHelper
{
    /// <summary>Parameterized PostgreSQL statement conditionally marking a pending grant row as applied.</summary>
    internal const string ConditionalMarkAppliedSql =
        """
        UPDATE data."CashShopCoinGrant"
        SET "AppliedAt" = @appliedAt
        WHERE "Id" = @id AND "AppliedAt" IS NULL
        """;

    private const string AppliedAtProperty = nameof(Stored.CashShopCoinGrant.AppliedAt);

    /// <summary>Extracts pending <c>null -> non-null</c> <see cref="Stored.CashShopCoinGrant.AppliedAt"/> transitions and clears their EF modified flags so an unconditional update is never emitted.</summary>
    /// <param name="changeTracker">The EF Core change tracker.</param>
    /// <returns>Pending grant marks to apply conditionally via SQL.</returns>
    internal static List<PendingGrantMark> CollectAndDetachAppliedGrants(ChangeTracker changeTracker)
    {
        var result = new List<PendingGrantMark>();
        foreach (var entry in changeTracker.Entries<Stored.CashShopCoinGrant>())
        {
            if (entry.State != EntityState.Modified)
            {
                continue;
            }

            var appliedAtProp = entry.Property(AppliedAtProperty);
            if (!appliedAtProp.IsModified)
            {
                continue;
            }

            if (appliedAtProp.OriginalValue is null && appliedAtProp.CurrentValue is DateTime appliedAt)
            {
                appliedAtProp.IsModified = false;
                result.Add(new PendingGrantMark(entry, entry.Entity.Id, appliedAt.ToUniversalTime()));
            }
        }

        return result;
    }

    /// <summary>Executes conditional mark-applied SQL for every pending grant inside <paramref name="transaction"/>, throwing <see cref="PersistenceConflictException"/> if any row was already applied.</summary>
    /// <param name="dbContext">The EF Core database context.</param>
    /// <param name="pending">Pending marks extracted by <see cref="CollectAndDetachAppliedGrants"/>.</param>
    /// <param name="transaction">Active relational transaction.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    internal static async Task ExecuteMarksAsync(
        DbContext dbContext,
        IReadOnlyList<PendingGrantMark> pending,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        var dbTransaction = transaction.GetDbTransaction();

        foreach (var item in pending)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = dbTransaction;
            command.CommandText = ConditionalMarkAppliedSql;
            AddParameter(command, "appliedAt", DbType.DateTime, item.AppliedAtUtc);
            AddParameter(command, "id", DbType.Guid, item.GrantId);

            var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected != 1)
            {
                throw new PersistenceConflictException(
                    $"Coin grant {item.GrantId} was already applied by another realm (rows affected: {affected}).");
            }
        }
    }

    /// <summary>Marks tracked grants clean at their committed timestamp.</summary>
    /// <param name="pending">Pending marks whose conditional updates committed.</param>
    internal static void ApplyCommitted(IReadOnlyList<PendingGrantMark> pending)
    {
        foreach (var item in pending)
        {
            var property = item.Entry.Property(AppliedAtProperty);
            property.OriginalValue = item.AppliedAtUtc;
            property.CurrentValue = item.AppliedAtUtc;
            property.IsModified = false;
        }
    }

    /// <summary>Restores pre-save <c>null -> appliedAt</c> modified state when a save fails or rolls back.</summary>
    /// <param name="pending">Pending marks whose flags were cleared before saving.</param>
    internal static void RestoreModifiedState(IReadOnlyList<PendingGrantMark> pending)
    {
        foreach (var item in pending)
        {
            var property = item.Entry.Property(AppliedAtProperty);
            property.OriginalValue = null;
            property.CurrentValue = item.AppliedAtUtc;
            property.IsModified = true;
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

    /// <summary>Snapshot of a pending conditional grant mark.</summary>
    internal sealed record PendingGrantMark(EntityEntry Entry, Guid GrantId, DateTime AppliedAtUtc);

    /// <summary>Holds pending grant marks until the owning transaction commits or rolls back.</summary>
    internal sealed class PendingGrantMarkBatch(IReadOnlyList<PendingGrantMark> pending)
    {
        private bool _settled;

        /// <summary>Marks grants clean after the owning transaction has committed.</summary>
        internal void Commit()
        {
            if (this._settled)
            {
                return;
            }

            this._settled = true;
            ApplyCommitted(pending);
        }

        /// <summary>Restores pre-save dirty flags after a non-commit exit.</summary>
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
