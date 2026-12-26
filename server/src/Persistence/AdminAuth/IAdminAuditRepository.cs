// <copyright file="IAdminAuditRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Threading;

/// <summary>Stores audit attempts before execution and records their outcomes separately.</summary>
public interface IAdminAuditRepository
{
    /// <summary>The lock of <see cref="ReserveAsync"/> for repositories without a database lock.</summary>
    private static readonly SemaphoreSlim ReservationLock = new(1, 1);

    /// <summary>Persists an attempt. Failure must prevent the action from running.</summary>
    /// <param name="entry">The sanitized attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Records the outcome of a previously persisted attempt.</summary>
    /// <param name="id">The attempt identifier.</param>
    /// <param name="outcome">The safe outcome.</param>
    /// <param name="resultJson">The sanitized result projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default);

    /// <summary>Reads one durable audit record by identifier.</summary>
    /// <param name="id">The audit identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The record, or null when absent.</returns>
    ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Reads a bounded page ordered newest first.</summary>
    /// <param name="offset">The number of records to skip.</param>
    /// <param name="limit">The maximum number of records.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The records and matching total.</returns>
    ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads every succeeded entry of one admin since <paramref name="sinceUtc"/> for the given operations (K3 daily
    /// gift limits). Unlike a page of <see cref="ReadAsync"/>, it never stops early, so no earlier grant of the day is missed.
    /// </summary>
    /// <param name="principalId">The admin's stable id.</param>
    /// <param name="principalName">The admin's login name.</param>
    /// <param name="sinceUtc">The start of the period, in UTC.</param>
    /// <param name="operations">The operation names to include.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entries.</returns>
    async ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(string principalId, string principalName, DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
    {
        var result = new List<AdminAuditEntry>();
        for (var offset = 0; ; offset += 100)
        {
            var (items, _) = await this.ReadAsync(offset, 100, cancellationToken).ConfigureAwait(false);
            foreach (var entry in items)
            {
                if (entry.StartedAt >= sinceUtc
                    && entry.Outcome == "Succeeded"
                    && operations.Contains(entry.Operation)
                    && (entry.PrincipalId == principalId || entry.PrincipalName == principalName))
                {
                    result.Add(entry);
                }
            }

            if (items.Count < 100 || items[^1].StartedAt < sinceUtc)
            {
                return result;
            }
        }
    }

    /// <summary>
    /// Reads every succeeded or pending entry of every admin since <paramref name="sinceUtc"/> for the given operations
    /// (K4 weekly gift summary). Never stops early.
    /// </summary>
    /// <param name="sinceUtc">The start of the period, in UTC.</param>
    /// <param name="operations">The operation names to include.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entries.</returns>
    async ValueTask<IReadOnlyList<AdminAuditEntry>> ReadForSummarySinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
    {
        var result = new List<AdminAuditEntry>();
        for (var offset = 0; ; offset += 100)
        {
            var (items, _) = await this.ReadAsync(offset, 100, cancellationToken).ConfigureAwait(false);
            foreach (var entry in items)
            {
                if (entry.StartedAt >= sinceUtc && (entry.Outcome == "Succeeded" || entry.Outcome == "Pending") && operations.Contains(entry.Operation))
                {
                    result.Add(entry);
                }
            }

            if (items.Count < 100 || items[^1].StartedAt < sinceUtc)
            {
                return result;
            }
        }
    }

    /// <summary>
    /// Reads every succeeded entry of every admin since <paramref name="sinceUtc"/> for the given operations (K4 weekly
    /// gift summary). Never stops early.
    /// </summary>
    /// <param name="sinceUtc">The start of the period, in UTC.</param>
    /// <param name="operations">The operation names to include.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entries.</returns>
    async ValueTask<IReadOnlyList<AdminAuditEntry>> ReadSucceededSinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> operations, CancellationToken cancellationToken = default)
    {
        var result = new List<AdminAuditEntry>();
        for (var offset = 0; ; offset += 100)
        {
            var (items, _) = await this.ReadAsync(offset, 100, cancellationToken).ConfigureAwait(false);
            foreach (var entry in items)
            {
                if (entry.StartedAt >= sinceUtc && entry.Outcome == "Succeeded" && operations.Contains(entry.Operation))
                {
                    result.Add(entry);
                }
            }

            if (items.Count < 100 || items[^1].StartedAt < sinceUtc)
            {
                return result;
            }
        }
    }

    /// <summary>
    /// K3 daily gift limits: reads the admin's succeeded entries of <paramref name="operations"/> since
    /// <paramref name="sinceUtc"/>, asks <paramref name="check"/> whether one more gift fits, and when it does, writes
    /// <paramref name="reservation"/>, all under one lock. So parallel gifts are counted one after another and can't all
    /// pass the same check.
    /// </summary>
    /// <param name="principalId">The admin's stable id.</param>
    /// <param name="principalName">The admin's login name.</param>
    /// <param name="sinceUtc">The start of the day, in UTC.</param>
    /// <param name="operations">The operations whose entries count.</param>
    /// <param name="check">Returns the refusal for the entries read, or <see langword="null"/> when the gift fits.</param>
    /// <param name="reservation">The entry written when the gift fits (one of <paramref name="operations"/>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The refusal, or <see langword="null"/> when the reservation was written.</returns>
    async ValueTask<string?> ReserveAsync(
        string principalId,
        string principalName,
        DateTime sinceUtc,
        IReadOnlyCollection<string> operations,
        Func<IReadOnlyList<AdminAuditEntry>, string?> check,
        AdminAuditEntry reservation,
        CancellationToken cancellationToken = default)
    {
        // Without a database of its own (tests, the in-memory demo): one process, one lock.
        await ReservationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await this.ReadSucceededSinceAsync(principalId, principalName, sinceUtc, operations, cancellationToken).ConfigureAwait(false);
            if (check(entries) is { } refusal)
            {
                return refusal;
            }

            await this.AddAsync(reservation, cancellationToken).ConfigureAwait(false);
            return null;
        }
        finally
        {
            ReservationLock.Release();
        }
    }

    /// <summary>Verifies the append-only hash chain across stored audit entries (K3).</summary>
    /// <remarks>
    /// A store without a hash chain (tests, the in-memory demo, an unconfigured host) keeps this default, which says
    /// <see cref="AdminAuditChainStatus.Unknown"/>: never valid, because nothing was checked.
    /// </remarks>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The verification status.</returns>
    ValueTask<AdminAuditChainStatus> VerifyChainAsync(CancellationToken cancellationToken = default)
        => ValueTask.FromResult(AdminAuditChainStatus.Unknown);
}
