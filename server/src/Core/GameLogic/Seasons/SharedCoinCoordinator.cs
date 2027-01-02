// <copyright file="SharedCoinCoordinator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Coordinates two-phase saves and crash recovery between the canonical shared-coin database and the realm database.</summary>
public static class SharedCoinCoordinator
{
    private const string OperationKind = "SharedCoins";

    private static readonly ConditionalWeakTable<Account, BaselineHolder> Baselines = new();

    /// <summary>Gets the default interval for periodic shared-coin recovery passes.</summary>
    public static TimeSpan DefaultRecoveryInterval { get; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets an optional callback triggered immediately after an indeterminate outcome releases its operation lock.</summary>
    public static Func<ICoordinatedSharedCoinStore, IPersistenceContextProvider, string, ILogger, Task>? IndeterminateRecoveryTrigger { get; set; }

    /// <summary>Records the initial synced coin baseline for an account if none has been recorded yet.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The recorded baseline balances.</returns>
    public static CoinBalances EnsureBaseline(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var holder = Baselines.GetValue(account, static acc => new(CoinBalances.Of(acc)));
        lock (holder)
        {
            return holder.Value;
        }
    }

    /// <summary>Gets the recorded synced coin baseline for an account without creating one from its current balance.</summary>
    /// <param name="account">The account.</param>
    /// <param name="balances">The recorded baseline balances when present.</param>
    /// <returns><c>true</c> if a baseline has already been recorded for <paramref name="account"/>; otherwise <c>false</c>.</returns>
    public static bool TryGetBaseline(Account account, out CoinBalances balances)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (Baselines.TryGetValue(account, out var holder))
        {
            lock (holder)
            {
                balances = holder.Value;
                return true;
            }
        }

        balances = default;
        return false;
    }

    /// <summary>Sets the synced coin baseline for an account to the specified balances.</summary>
    /// <param name="account">The account.</param>
    /// <param name="balances">The known synchronized coin balances.</param>
    public static void SetBaseline(Account account, CoinBalances balances)
    {
        ArgumentNullException.ThrowIfNull(account);
        var holder = Baselines.GetOrAdd(account, static (_, b) => new(b), balances);
        lock (holder)
        {
            holder.Value = balances;
        }
    }

    /// <summary>Saves a player locally together with any changed shared coins using two-phase commit coordination.</summary>
    /// <param name="store">The coordinated shared-coin store.</param>
    /// <param name="player">The player being saved.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The two-phase commit result.</returns>
    public static ValueTask<SharedCoinCommitResult> SaveWithCoordinatedCoinsAsync(
        ICoordinatedSharedCoinStore store,
        Player player,
        CancellationToken cancellationToken = default)
        => SaveWithCoordinatedCoinsAsync(store, player, realmId: null, cancellationToken);

    /// <summary>Saves a player locally together with any changed shared coins for a specific realm using two-phase commit coordination.</summary>
    /// <param name="store">The coordinated shared-coin store.</param>
    /// <param name="player">The player being saved.</param>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The two-phase commit result.</returns>
    public static ValueTask<SharedCoinCommitResult> SaveWithCoordinatedCoinsAsync(
        ICoordinatedSharedCoinStore store,
        Player player,
        string? realmId,
        CancellationToken cancellationToken = default)
        => SaveWithCoordinatedCoinsAsync(store, player, realmId, assetOperation: null, cancellationToken);

    /// <summary>Saves the player's local progress and coordinates any shared-coin delta using a caller-supplied <see cref="AssetOperationRequest"/> receipt.</summary>
    /// <param name="store">The coordinated shared account store.</param>
    /// <param name="player">The player being saved.</param>
    /// <param name="realmId">The realm/season identifier.</param>
    /// <param name="assetOperation">Optional caller-supplied asset operation receipt (used by Market/Auction so receipts and coin coordination stay in one commit).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The two-phase commit result.</returns>
    public static async ValueTask<SharedCoinCommitResult> SaveWithCoordinatedCoinsAsync(
        ICoordinatedSharedCoinStore store,
        Player player,
        string? realmId,
        AssetOperationRequest? assetOperation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(player);

        if (player.SavesDisabled)
        {
            return new(SharedCoinCommitOutcome.Refused, false);
        }

        if (player.Account is not { IsBot: false, IsTemplate: false, LoginName.Length: > 0 } account || player.IsTemplatePlayer)
        {
            if (assetOperation is not null)
            {
                var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(assetOperation, cancellationToken).ConfigureAwait(false);
                return MapAssetOnlyResult(status);
            }

            var localOnlySaved = await player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new(SharedCoinCommitOutcome.NoCoinChange, localOnlySaved);
        }

        var baseline = EnsureBaseline(account);
        var current = CoinBalances.Of(account);
        var delta = current - baseline;
        if (delta.IsZero)
        {
            if (assetOperation is not null)
            {
                var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(assetOperation, cancellationToken).ConfigureAwait(false);
                return MapAssetOnlyResult(status);
            }

            var saved = await player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new(SharedCoinCommitOutcome.NoCoinChange, saved);
        }

        var resolvedRealm = SharedCoinRealm.Resolve(realmId);
        var operationId = assetOperation?.OperationId ?? GuidV7.NewGuid();
        var gid = SharedCoinGid.Create(operationId, resolvedRealm);
        var operationLockKey = SharedCoinGid.OperationLockKey(gid);

        PreparedCoinTransaction? prepared;
        try
        {
            prepared = await store.BeginPreparedCoinChangeAsync(account.LoginName, delta, gid, operationLockKey, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Shared-store failure before prepare refuses cleanly without local commit.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            player.Logger.LogError(exception, "Shared coin prepare failed for {Login} ({Gid}).", account.LoginName, gid);
            return new(SharedCoinCommitOutcome.Refused, false, gid);
        }

        if (prepared is null)
        {
            return new(SharedCoinCommitOutcome.Refused, false, gid);
        }

        var triggerRecovery = false;
        SharedCoinCommitResult commitResult;
        try
        {
            await using (prepared.ConfigureAwait(false))
            {
                var accountId = account.GetId();
                var request = assetOperation ?? new AssetOperationRequest
                {
                    OperationId = operationId,
                    AccountId = accountId,
                    Kind = OperationKind,
                    PayloadHash = ComputePayloadHash(gid, accountId, delta),
                    Source = resolvedRealm,
                    Detail = string.Create(CultureInfo.InvariantCulture, $"WCoinC={delta.WCoinC};WCoinP={delta.WCoinP};GoblinPoints={delta.GoblinPoints}"),
                };

                AssetCommitStatus localStatus;
                try
                {
                    localStatus = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (player.PersistenceContext.LastSaveFailedBeforeCommit
                        && await TryRollbackPreparedAsync(store, gid, player.Logger).ConfigureAwait(false))
                    {
                        player.Logger.LogWarning("Local save was cancelled before commit for shared coin operation {Gid}; rolled back prepared transaction.", gid);
                        throw;
                    }

                    // Leave prepared (or rollback failed) so recovery checks whether the local commit succeeded.
                    PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                    player.BlockSaves();
                    triggerRecovery = true;
                    throw;
                }
                catch (PersistenceConflictException exception)
                {
                    player.Logger.LogError(exception, "Local save conflicted during shared coin operation {Gid}.", gid);
                    if (!await TryRollbackPreparedAsync(store, gid, player.Logger).ConfigureAwait(false))
                    {
                        player.Logger.LogError("Rollback failed after local conflict for {Gid}; treating outcome as indeterminate and blocking saves.", gid);
                        PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                        player.BlockSaves();
                        triggerRecovery = true;
                        commitResult = new(SharedCoinCommitOutcome.Indeterminate, false, gid);
                        goto ExitPrepared;
                    }

                    return new(SharedCoinCommitOutcome.Refused, false, gid);
                }
#pragma warning disable CA1031 // Local outcome is unknown unless confirmed pre-commit and rollback succeeds; recovery decides via AssetOperation receipt.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    if (player.PersistenceContext.LastSaveFailedBeforeCommit)
                    {
                        if (await TryRollbackPreparedAsync(store, gid, player.Logger).ConfigureAwait(false))
                        {
                            player.Logger.LogWarning(exception, "Local save failed before commit for shared coin operation {Gid}; rolled back prepared transaction and keeping player online.", gid);
                            return new(SharedCoinCommitOutcome.Refused, false, gid);
                        }

                        player.Logger.LogError(exception, "Local save failed before commit but rollback failed for {Gid}; treating outcome as indeterminate and blocking saves.", gid);
                    }
                    else
                    {
                        player.Logger.LogError(exception, "Local save outcome is uncertain for shared coin operation {Gid}; leaving prepared for recovery.", gid);
                    }

                    PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                    player.BlockSaves();
                    triggerRecovery = true;
                    commitResult = new(SharedCoinCommitOutcome.Indeterminate, false, gid);
                    goto ExitPrepared;
                }

                switch (localStatus)
                {
                    case AssetCommitStatus.Committed:
                        try
                        {
                            await store.CommitPreparedAsync(gid, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                            player.BlockSaves();
                            triggerRecovery = true;
                            throw;
                        }
#pragma warning disable CA1031 // Local AssetOperation already committed; keep prepared so recovery commits it.
                        catch (Exception exception)
#pragma warning restore CA1031
                        {
                            player.Logger.LogError(exception, "Canonical commit failed after local commit for {Gid}; blocking saves for recovery.", gid);
                            PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                            player.BlockSaves();
                            triggerRecovery = true;
                            commitResult = new(SharedCoinCommitOutcome.Indeterminate, false, gid);
                            break;
                        }

                        SetBaseline(account, CoinBalances.Of(account));
                        commitResult = new(SharedCoinCommitOutcome.Committed, true, gid);
                        break;

                    case AssetCommitStatus.AlreadyCommitted:
                        player.PersistenceContext.AcceptChangesOfCommittedOperation();
                        await TryRollbackPreparedAsync(store, gid, player.Logger).ConfigureAwait(false);
                        SetBaseline(account, CoinBalances.Of(account));
                        commitResult = new(SharedCoinCommitOutcome.AlreadyCommitted, true, gid);
                        break;

                    default:
                        if (!await TryRollbackPreparedAsync(store, gid, player.Logger).ConfigureAwait(false))
                        {
                            player.Logger.LogError("Rollback failed after refused local save for {Gid}; treating outcome as indeterminate and blocking saves.", gid);
                            PendingCoinSaveGuard.RecordPending(account.LoginName, resolvedRealm, gid, player.GameContext.Clock.UtcNow);
                            player.BlockSaves();
                            triggerRecovery = true;
                            commitResult = new(SharedCoinCommitOutcome.Indeterminate, false, gid);
                            break;
                        }

                        commitResult = new(SharedCoinCommitOutcome.Refused, false, gid);
                        break;
                }

            ExitPrepared:
                ;
            }
        }
        finally
        {
            if (triggerRecovery)
            {
                TriggerImmediateRecovery(store, player.GameContext.PersistenceContextProvider, resolvedRealm, player.Logger);
            }
        }

        return commitResult;
    }

    /// <summary>Recovers dangling prepared shared-coin transactions for a realm by checking local <c>AssetOperation</c> receipts.</summary>
    /// <param name="store">The coordinated shared-coin store.</param>
    /// <param name="persistenceContextProvider">The local realm persistence context provider.</param>
    /// <param name="realmId">An optional explicit realm identifier.</param>
    /// <param name="logger">An optional logger for diagnostics.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The recovery report.</returns>
    public static async ValueTask<SharedCoinRecoveryReport> RecoverAsync(
        ICoordinatedSharedCoinStore store,
        IPersistenceContextProvider persistenceContextProvider,
        string? realmId = null,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(persistenceContextProvider);

        var resolvedRealm = SharedCoinRealm.Resolve(realmId);
        await using var recoveryLock = await store.TryAcquireRecoveryLockAsync(resolvedRealm, cancellationToken).ConfigureAwait(false);
        if (recoveryLock is null)
        {
            return new(false, 0, 0, 0, 0, 0);
        }

        var prepared = await store.ListPreparedTransactionsAsync(resolvedRealm, cancellationToken).ConfigureAwait(false);
        var committed = 0;
        var rolledBack = 0;
        var skippedActive = 0;
        var indeterminate = 0;
        var unresolved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var gid in prepared)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!SharedCoinGid.TryParse(gid, out var txRealm, out var operationId)
                || !string.Equals(txRealm, resolvedRealm, StringComparison.Ordinal))
            {
                logger?.LogWarning("Ignoring prepared transaction {Gid} that does not match realm {Realm}.", gid, resolvedRealm);
                skippedActive++;
                unresolved.Add(gid);
                continue;
            }

            await using var operationLock = await store.TryLockOperationAsync(SharedCoinGid.OperationLockKey(gid), cancellationToken).ConfigureAwait(false);
            if (operationLock is null)
            {
                skippedActive++;
                unresolved.Add(gid);
                continue;
            }

            AssetOperationSummary? receipt;
            try
            {
                using var playerContext = persistenceContextProvider.CreateNewPlayerContext(new());
                receipt = await playerContext.GetAssetOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Local DB error leaves outcome unknown; keep prepared until next recovery pass.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger?.LogWarning(exception, "Could not inspect local operation {OperationId} for {Gid}; leaving prepared.", operationId, gid);
                indeterminate++;
                unresolved.Add(gid);
                continue;
            }

            try
            {
                if (receipt is not null)
                {
                    await store.CommitPreparedAsync(gid, cancellationToken).ConfigureAwait(false);
                    committed++;
                }
                else
                {
                    await store.RollbackPreparedAsync(gid, cancellationToken).ConfigureAwait(false);
                    rolledBack++;
                }

                PendingCoinSaveGuard.ClearByGid(gid);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Keep other prepared entries progressing if settlement of one fails.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger?.LogError(exception, "Failed to settle prepared shared-coin transaction {Gid}; leaving prepared.", gid);
                indeterminate++;
                unresolved.Add(gid);
            }
        }

        PendingCoinSaveGuard.ClearRealmResolved(resolvedRealm, unresolved);

        IReadOnlyList<string> otherRealmPrepared = [];
        try
        {
            otherRealmPrepared = await store.ListOtherRealmPreparedTransactionsAsync(resolvedRealm, cancellationToken).ConfigureAwait(false);
            if (otherRealmPrepared.Count > 0)
            {
                logger?.LogWarning(
                    "Detected {Count} open prepared shared-coin transaction(s) belonging to other realm(s); leaving them untouched: {Gids}",
                    otherRealmPrepared.Count,
                    string.Join(", ", otherRealmPrepared));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Visibility check for other realms must not fail recovery of this realm.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger?.LogWarning(exception, "Could not inspect open prepared transactions of other realms while recovering {Realm}.", resolvedRealm);
        }

        try
        {
            var removedExpired = await store.CleanupExpiredCrossSeasonSessionsAsync(DateTime.UtcNow - ActiveCrossSeasonSession.DefaultLeaseDuration, cancellationToken).ConfigureAwait(false);
            if (removedExpired > 0)
            {
                logger?.LogInformation("Cleaned up {Count} expired cross-season session mark(s).", removedExpired);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Session cleanup failure must not block coin recovery.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger?.LogWarning(exception, "Could not clean up expired cross-season session marks.");
        }

        var report = new SharedCoinRecoveryReport(true, prepared.Count, committed, rolledBack, skippedActive, indeterminate, otherRealmPrepared.Count);
        SharedCoinRecoveryStatus.Record(resolvedRealm, report, DateTime.UtcNow);
        return report;
    }

    /// <summary>Periodically runs <see cref="RecoverAsync"/> on the supplied interval until <paramref name="cancellationToken"/> is cancelled.</summary>
    /// <param name="store">The coordinated shared-coin store.</param>
    /// <param name="persistenceContextProvider">The local realm persistence context provider.</param>
    /// <param name="realmId">The realm identifier.</param>
    /// <param name="interval">The delay between recovery passes.</param>
    /// <param name="logger">An optional logger for diagnostics.</param>
    /// <param name="cancellationToken">The cancellation token stopping the loop.</param>
    /// <returns>The task.</returns>
    public static async Task RunPeriodicRecoveryAsync(
        ICoordinatedSharedCoinStore store,
        IPersistenceContextProvider persistenceContextProvider,
        string? realmId,
        TimeSpan interval,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(persistenceContextProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        var resolvedRealm = SharedCoinRealm.Resolve(realmId);
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    var report = await RecoverAsync(store, persistenceContextProvider, resolvedRealm, logger, cancellationToken).ConfigureAwait(false);
                    if (report.LockAcquired && (report.FoundCount > 0 || report.OtherRealmFoundCount > 0))
                    {
                        logger?.LogInformation(
                            "Periodic shared-coin recovery for {Realm}: found {Found}, committed {Committed}, rolled back {RolledBack}, skipped active {Skipped}, indeterminate {Indeterminate}, other realms {OtherRealms}.",
                            resolvedRealm,
                            report.FoundCount,
                            report.CommittedCount,
                            report.RolledBackCount,
                            report.SkippedActiveCount,
                            report.IndeterminateCount,
                            report.OtherRealmFoundCount);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
#pragma warning disable CA1031 // Keep the periodic loop alive across transient DB failures.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    logger?.LogError(exception, "Periodic shared-coin recovery pass failed for {Realm}.", resolvedRealm);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static void TriggerImmediateRecovery(
        ICoordinatedSharedCoinStore store,
        IPersistenceContextProvider persistenceContextProvider,
        string realmId,
        ILogger logger)
    {
        if (IndeterminateRecoveryTrigger is { } trigger)
        {
            try
            {
                _ = trigger(store, persistenceContextProvider, realmId, logger);
            }
#pragma warning disable CA1031 // Custom trigger failure must not replace the indeterminate outcome.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "Immediate shared-coin recovery trigger failed for {Realm}.", realmId);
            }

            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await RecoverAsync(store, persistenceContextProvider, realmId, logger, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Background recovery failure is logged and retried periodically.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                logger.LogWarning(exception, "Immediate shared-coin recovery failed for {Realm}; periodic recovery will retry.", realmId);
            }
        });
    }

    private static async ValueTask<bool> TryRollbackPreparedAsync(
        ICoordinatedSharedCoinStore store,
        string gid,
        ILogger logger)
    {
        try
        {
            await store.RollbackPreparedAsync(gid, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // Caller treats a failed rollback as indeterminate and triggers recovery.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            logger.LogError(exception, "Failed to roll back prepared shared coin transaction {Gid}.", gid);
            return false;
        }
    }

    private static SharedCoinCommitResult MapAssetOnlyResult(AssetCommitStatus status) => status switch
    {
        AssetCommitStatus.Committed => new(SharedCoinCommitOutcome.NoCoinChange, true),
        AssetCommitStatus.AlreadyCommitted => new(SharedCoinCommitOutcome.AlreadyCommitted, true),
        _ => new(SharedCoinCommitOutcome.NoCoinChange, false),
    };

    private static string ComputePayloadHash(string gid, Guid accountId, CoinBalances delta)
    {
        var payload = string.Create(CultureInfo.InvariantCulture, $"{gid}|{accountId:N}|{delta.WCoinC}|{delta.WCoinP}|{delta.GoblinPoints}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private sealed class BaselineHolder(CoinBalances value)
    {
        public CoinBalances Value { get; set; } = value;
    }
}
