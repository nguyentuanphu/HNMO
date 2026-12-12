// <copyright file="AdminAuditChainMonitor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.Logging;

/// <summary>
/// K3: verifies the admin audit hash chain for the dashboard at most once per <see cref="MaxAge"/> and shares the
/// result, so opening or refreshing the dashboard doesn't read the whole audit table every time. A broken chain is
/// logged as an error each time it is verified; a chain that couldn't be verified is logged as a warning.
/// </summary>
/// <param name="audit">The audit store.</param>
/// <param name="logger">The logger.</param>
/// <param name="time">The clock.</param>
public sealed class AdminAuditChainMonitor(IAdminAuditRepository audit, ILogger<AdminAuditChainMonitor> logger, TimeProvider time)
{
    /// <summary>How long a verification result is reused by default.</summary>
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile Snapshot? _last;

    /// <summary>Gets or sets how long a verification result is reused.</summary>
    public TimeSpan MaxAge { get; set; } = DefaultMaxAge;

    /// <summary>
    /// Returns the last verification result while it is younger than <see cref="MaxAge"/>, otherwise verifies the chain
    /// again (one caller at a time; callers waiting meanwhile get the fresh result).
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The chain status; <see cref="AdminAuditChainStatus.Unknown"/> when it couldn't be verified.</returns>
    public async ValueTask<AdminAuditChainStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (this.TryGetFresh(out var cached))
        {
            return cached;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.TryGetFresh(out cached))
            {
                return cached;
            }

            AdminAuditChainStatus status;
            try
            {
                status = await audit.VerifyChainAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The admin audit hash chain could not be verified; its state is unknown.");
                status = AdminAuditChainStatus.Unknown;
            }

            if (status.IsBroken)
            {
                logger.LogError(
                    "The admin audit hash chain is broken at entry {EntryId} after {CheckedCount} valid entries. The audit table may have been changed directly in the database.",
                    status.FirstBrokenEntryId,
                    status.CheckedCount);
            }

            this._last = new Snapshot(status, time.GetUtcNow());
            return status;
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>Forgets the cached result, so the next call verifies again.</summary>
    public void Invalidate()
    {
        this._last = null;
    }

    private bool TryGetFresh(out AdminAuditChainStatus status)
    {
        var last = this._last;
        if (last is not null && time.GetUtcNow() - last.At < this.MaxAge)
        {
            status = last.Status;
            return true;
        }

        status = null!;
        return false;
    }

    private sealed record Snapshot(AdminAuditChainStatus Status, DateTimeOffset At);
}
