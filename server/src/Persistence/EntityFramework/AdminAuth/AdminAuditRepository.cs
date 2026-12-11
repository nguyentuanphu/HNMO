// <copyright file="AdminAuditRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>Stores audit history in the isolated admin schema.</summary>
/// <param name="users">The repository which owns admin schema migrations.</param>
public sealed class AdminAuditRepository(IAdminUserRepository users) : IAdminAuditRepository
{
    /// <inheritdoc />
    public async ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);
        if (!string.Equals(entry.Outcome, "Pending", StringComparison.Ordinal))
        {
            var prevHash = await GetLatestChainHashAsync(context, cancellationToken).ConfigureAwait(false);
            entry.PrevHash = prevHash;
            entry.EntryHash = AdminAuditHashChain.ComputeHash(entry, prevHash);
        }

        context.AdminAuditEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        await using var tx = await context.BeginSerializedMutationAsync(cancellationToken).ConfigureAwait(false);
        var entry = await context.AdminAuditEntries.SingleAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(entry.Outcome, "Pending", StringComparison.Ordinal) || !string.IsNullOrEmpty(entry.EntryHash))
        {
            throw new InvalidOperationException("Audit entries are append-only and cannot be modified after completion.");
        }

        entry.Outcome = outcome;
        entry.ResultJson = resultJson;
        entry.CompletedAt = DateTime.UtcNow;
        var prevHash = await GetLatestChainHashAsync(context, cancellationToken).ConfigureAwait(false);
        entry.PrevHash = prevHash;
        entry.EntryHash = AdminAuditHashChain.ComputeHash(entry, prevHash);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        return await context.AdminAuditEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
    {
        if (offset < 0 || limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        var query = context.AdminAuditEntries.AsNoTracking();
        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderByDescending(e => e.StartedAt).ThenByDescending(e => e.Id).Skip(offset).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
        return (items, total);
    }

    /// <inheritdoc />
    public async ValueTask<AdminAuditChainStatus> VerifyChainAsync(CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        var ordered = await context.AdminAuditEntries
            .AsNoTracking()
            .OrderBy(e => e.StartedAt)
            .ThenBy(e => e.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return AdminAuditHashChain.Verify(ordered);
    }

    private static async Task<string> GetLatestChainHashAsync(AdminPanelContext context, CancellationToken cancellationToken)
    {
        return await context.AdminAuditEntries
            .AsNoTracking()
            .Where(e => e.EntryHash != string.Empty)
            .OrderByDescending(e => e.StartedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => e.EntryHash)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false) ?? string.Empty;
    }

    private bool _columnsEnsured;

    private async ValueTask EnsureStorageAsync(CancellationToken cancellationToken)
    {
        if (!await users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Audit storage is unavailable; no action was executed.");
        }

        if (!this._columnsEnsured)
        {
            await using var context = new AdminPanelContext();
            if (context.Database.IsNpgsql())
            {
                await context.Database.ExecuteSqlRawAsync(
                    """
                    ALTER TABLE admin."AdminAuditEntry" ADD COLUMN IF NOT EXISTS "PrevHash" character varying(64) NOT NULL DEFAULT '';
                    ALTER TABLE admin."AdminAuditEntry" ADD COLUMN IF NOT EXISTS "EntryHash" character varying(64) NOT NULL DEFAULT '';
                    """,
                    cancellationToken).ConfigureAwait(false);
            }

            this._columnsEnsured = true;
        }
    }
}
