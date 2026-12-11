// <copyright file="AdminAuditRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.EntityFrameworkCore;

/// <summary>Stores audit history in the isolated admin schema.</summary>
/// <remarks>
/// K3: final entries are sealed into the hash chain by <see cref="AdminPanelContext"/> when they are saved, and the
/// database refuses to change or delete a sealed entry (migration <c>AddAdminAuditHashChain</c>).
/// </remarks>
/// <param name="users">The repository which owns admin schema migrations.</param>
public sealed class AdminAuditRepository(IAdminUserRepository users) : IAdminAuditRepository
{
    /// <inheritdoc />
    public async ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        context.AdminAuditEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        var entry = await context.AdminAuditEntries.SingleAsync(e => e.Id == id, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(entry.Outcome, "Pending", StringComparison.Ordinal) || !string.IsNullOrEmpty(entry.EntryHash))
        {
            throw new InvalidOperationException("Audit entries are append-only and cannot be modified after completion.");
        }

        entry.Outcome = outcome;
        entry.ResultJson = resultJson;
        entry.CompletedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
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
    public async ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(string principalId, string principalName, DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        return await context.AdminAuditEntries.AsNoTracking()
            .Where(e => e.StartedAt >= sinceUtc
                && e.Outcome == "Succeeded"
                && operations.Contains(e.Operation)
                && (e.PrincipalId == principalId || e.PrincipalName == principalName))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<AdminAuditChainStatus> VerifyChainAsync(CancellationToken cancellationToken = default)
    {
        await this.EnsureStorageAsync(cancellationToken).ConfigureAwait(false);
        await using var context = new AdminPanelContext();
        var entries = await context.AdminAuditEntries
            .AsNoTracking()
            .Where(e => e.ChainSequence > 0 || e.EntryHash != string.Empty)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return AdminAuditHashChain.Verify(entries);
    }

    private async ValueTask EnsureStorageAsync(CancellationToken cancellationToken)
    {
        if (!await users.EnsureStorageAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Audit storage is unavailable; no action was executed.");
        }
    }
}
