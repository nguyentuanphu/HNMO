// <copyright file="LiveConfigReloadService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces.LiveReload;
using Microsoft.Extensions.Logging;

/// <summary>
/// Coordinates atomic off-loop configuration hot-reloads with fail-closed validation,
/// monotonic revision coalescing, Classic 0.97d purity enforcement, and pending-restart tracking.
/// </summary>
public sealed class LiveConfigReloadService : ILiveConfigReloadService
{
    /// <summary>Localized English fail-closed error message.</summary>
    public const string DefaultFailureMessageEn = "Saved, but live apply failed — previous settings remain active.";

    /// <summary>Localized Vietnamese fail-closed error message.</summary>
    public const string DefaultFailureMessageVi = "Đã lưu, nhưng áp dụng trực tiếp thất bại — cấu hình cũ vẫn đang chạy.";

    private const int MaxAuditEntries = 256;

    private readonly IReadOnlyDictionary<LiveReloadDomain, ILiveConfigDomainHook> _hooks;
    private readonly ILogger<LiveConfigReloadService>? _logger;
    private readonly Action<LiveReloadAuditEntry>? _auditCallback;
    private readonly ConcurrentDictionary<(string RealmKey, LiveReloadDomain Domain), DomainReloadSlot> _slots = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<RestartRequiredDomain, byte>> _pendingRestarts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<LiveReloadAuditEntry> _auditTrail = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LiveConfigReloadService"/> class.
    /// </summary>
    /// <param name="hooks">The registered domain reload hooks.</param>
    /// <param name="logger">Optional structured logger.</param>
    /// <param name="auditCallback">Optional external audit trail callback.</param>
    public LiveConfigReloadService(
        IEnumerable<ILiveConfigDomainHook> hooks,
        ILogger<LiveConfigReloadService>? logger = null,
        Action<LiveReloadAuditEntry>? auditCallback = null)
    {
        ArgumentNullException.ThrowIfNull(hooks);

        this._hooks = hooks.ToDictionary(static h => h.Domain);
        this._logger = logger;
        this._auditCallback = auditCallback;
    }

    /// <summary>
    /// Returns whether Classic 0.97d rules apply to <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <returns><c>true</c> if Classic 0.97d purity rules must be enforced.</returns>
    public static bool IsClassicTarget(string? realmKey) =>
        ClassicRules.Active || string.Equals(realmKey?.Trim(), "classic", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public async ValueTask<LiveReloadResult> ReloadAsync(
        string realmKey,
        LiveReloadDomain domain,
        string actorName,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = NormalizeKey(realmKey);
        var normalizedActor = string.IsNullOrWhiteSpace(actorName) ? "system" : actorName.Trim();
        var stopwatch = Stopwatch.StartNew();

        if (!this._hooks.TryGetValue(domain, out var hook))
        {
            stopwatch.Stop();
            var elapsedMs = (int)stopwatch.ElapsedMilliseconds;
            var currentRev = this._slots.TryGetValue((normalizedKey, domain), out var existingSlot)
                ? Volatile.Read(ref existingSlot.AppliedRevision)
                : 0L;
            const string missingCode = "LIVE_RELOAD_HOOK_MISSING";

            this._logger?.LogWarning(
                "Live reload failed for {RealmKey}/{Domain}: no hook registered.",
                normalizedKey,
                domain);

            this.RecordAudit(new LiveReloadAuditEntry(
                normalizedActor,
                normalizedKey,
                domain,
                currentRev,
                elapsedMs,
                false,
                missingCode,
                DateTimeOffset.UtcNow));

            return new LiveReloadResult(
                false,
                domain,
                currentRev,
                elapsedMs,
                missingCode,
                DefaultFailureMessageEn,
                DefaultFailureMessageVi);
        }

        var slot = this._slots.GetOrAdd((normalizedKey, domain), static _ => new DomainReloadSlot());
        var assignedRevision = Interlocked.Increment(ref slot.LatestIssuedRevision);

        await slot.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var currentApplied = Volatile.Read(ref slot.AppliedRevision);
            if (currentApplied >= assignedRevision)
            {
                stopwatch.Stop();
                var coalescedElapsed = (int)stopwatch.ElapsedMilliseconds;
                this.RecordAudit(new LiveReloadAuditEntry(
                    normalizedActor,
                    normalizedKey,
                    domain,
                    currentApplied,
                    coalescedElapsed,
                    true,
                    null,
                    DateTimeOffset.UtcNow));

                return new LiveReloadResult(
                    true,
                    domain,
                    currentApplied,
                    coalescedElapsed,
                    null,
                    null,
                    null);
            }

            await hook.ApplyAsync(normalizedKey, assignedRevision, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref slot.AppliedRevision, assignedRevision);

            stopwatch.Stop();
            var elapsedMs = (int)stopwatch.ElapsedMilliseconds;

            this._logger?.LogInformation(
                "Live reload succeeded for {RealmKey}/{Domain} at revision {Revision} in {ElapsedMs} ms by {Actor}.",
                normalizedKey,
                domain,
                assignedRevision,
                elapsedMs,
                normalizedActor);

            this.RecordAudit(new LiveReloadAuditEntry(
                normalizedActor,
                normalizedKey,
                domain,
                assignedRevision,
                elapsedMs,
                true,
                null,
                DateTimeOffset.UtcNow));

            return new LiveReloadResult(
                true,
                domain,
                assignedRevision,
                elapsedMs,
                null,
                null,
                null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            var elapsedMs = (int)stopwatch.ElapsedMilliseconds;
            var preservedRevision = Volatile.Read(ref slot.AppliedRevision);
            var errorCode = ex is InvalidOperationException ? "LIVE_RELOAD_VALIDATION_FAILED" : "LIVE_RELOAD_APPLY_FAILED";

            this._logger?.LogError(
                ex,
                "Live reload failed for {RealmKey}/{Domain} (attempted revision {AttemptedRevision}); previous revision {PreservedRevision} remains active.",
                normalizedKey,
                domain,
                assignedRevision,
                preservedRevision);

            this.RecordAudit(new LiveReloadAuditEntry(
                normalizedActor,
                normalizedKey,
                domain,
                preservedRevision,
                elapsedMs,
                false,
                errorCode,
                DateTimeOffset.UtcNow));

            return new LiveReloadResult(
                false,
                domain,
                preservedRevision,
                elapsedMs,
                errorCode,
                DefaultFailureMessageEn,
                DefaultFailureMessageVi);
        }
        finally
        {
            slot.Gate.Release();
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<RestartRequiredDomain> GetPendingRestartDomains(string realmKey)
    {
        var normalizedKey = NormalizeKey(realmKey);
        if (!this._pendingRestarts.TryGetValue(normalizedKey, out var domains) || domains.IsEmpty)
        {
            return Array.Empty<RestartRequiredDomain>();
        }

        return domains.Keys.OrderBy(static d => (byte)d).ToArray();
    }

    /// <inheritdoc />
    public void MarkRestartRequired(string realmKey, RestartRequiredDomain domain)
    {
        var normalizedKey = NormalizeKey(realmKey);
        var domains = this._pendingRestarts.GetOrAdd(normalizedKey, static _ => new ConcurrentDictionary<RestartRequiredDomain, byte>());
        domains.TryAdd(domain, 0);
    }

    /// <inheritdoc />
    public void ClearPendingRestarts(string realmKey)
    {
        var normalizedKey = NormalizeKey(realmKey);
        this._pendingRestarts.TryRemove(normalizedKey, out _);
    }

    /// <summary>
    /// Returns a snapshot of recent audit entries recorded by this service.
    /// </summary>
    /// <returns>The recorded <see cref="LiveReloadAuditEntry"/> items.</returns>
    public IReadOnlyList<LiveReloadAuditEntry> GetRecentAuditEntries() => this._auditTrail.ToArray();

    private static string NormalizeKey(string? realmKey) =>
        string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();

    private void RecordAudit(LiveReloadAuditEntry entry)
    {
        this._auditTrail.Enqueue(entry);
        while (this._auditTrail.Count > MaxAuditEntries && this._auditTrail.TryDequeue(out _))
        {
        }

        this._auditCallback?.Invoke(entry);
    }

    private sealed class DomainReloadSlot
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public long LatestIssuedRevision;

        public long AppliedRevision;
    }
}
