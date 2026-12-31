// <copyright file="AssetOperationCommitter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Persistence;

/// <summary>
/// Commits the asset operations of a player (<see cref="IPlayerContext.SaveChangesWithAssetOperationAsync"/>) and
/// settles a commit whose answer was lost by reading its receipt with a context of its own.
/// </summary>
public static class AssetOperationCommitter
{
    private const int OutcomeReadAttempts = 6;

    /// <summary>How often the Zen of a handover is compared exactly with the database, and the pause between.</summary>
    private const int MoneyReadAttempts = 4;

    private static readonly TimeSpan MoneyReadDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>The accounts with an operation whose outcome couldn't be read (the database was unreachable), and since when.</summary>
    private static readonly ConcurrentDictionary<Guid, UncertainEntry> UncertainOperations = new();

    private static long _nextGeneration;

    /// <summary>Gets or sets the clock used for expiry checks (tests inject a deterministic clock).</summary>
    internal static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Optional test hook invoked between reading and removing in <see cref="ClearUncertain"/>.</summary>
    internal static Action? BeforeClearUncertainRemoveForTests { get; set; }

    /// <summary>Optional test hook invoked between reading an expired entry and removing it in <see cref="IsUncertain(Guid, ILogger?)"/>.</summary>
    internal static Action? BeforeExpiredRemoveForTests { get; set; }

    /// <summary>Gets or sets the delay between reads of a lost outcome (tests make it short).</summary>
    internal static TimeSpan OutcomeReadDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets or sets how long an uncertain account waits at most (SF-a): its player is disconnected without a save, so the
    /// wait only covers a relog which doesn't go through a login (it is cleared there too).
    /// </summary>
    internal static TimeSpan UncertainLimit { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A short, stable hash of what an operation does; another payload under the same id is a conflict.</summary>
    /// <param name="payload">The payload text.</param>
    /// <returns>The hash.</returns>
    public static string PayloadHash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    /// <summary>Gets a value indicating whether an operation of the account has an outcome nobody could read yet.</summary>
    /// <param name="accountId">The account.</param>
    /// <returns><c>true</c> while the account's asset operations must wait.</returns>
    public static bool IsUncertain(Guid accountId) => IsUncertain(accountId, null);

    /// <summary>Gets a value indicating whether an operation of the account has an outcome nobody could read yet.</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="logger">Logs the end of a wait which ran out of time; <c>null</c> logs nothing.</param>
    /// <returns><c>true</c> while the account's asset operations must wait.</returns>
    public static bool IsUncertain(Guid accountId, ILogger? logger)
    {
        while (UncertainOperations.TryGetValue(accountId, out var open))
        {
            if (UtcNow() - open.SinceUtc < UncertainLimit)
            {
                return true;
            }

            BeforeExpiredRemoveForTests?.Invoke();
            if (UncertainOperations.TryRemove(new KeyValuePair<Guid, UncertainEntry>(accountId, open)))
            {
                logger?.LogError("Asset operation {Operation} of account {Account}: its outcome was still unknown after {Limit}; the account's asset operations go on (the receipts guard every give). Check the operation in the admin asset log.", open.OperationId, accountId, UncertainLimit);
                return false;
            }
        }

        return false;
    }

    /// <summary>Marks an account as waiting for an unknown outcome since the given time, without a player (tests).</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="operationId">The operation.</param>
    /// <param name="sinceUtc">Since when.</param>
    internal static void SetUncertainForTests(Guid accountId, Guid operationId, DateTime sinceUtc)
        => UncertainOperations[accountId] = new UncertainEntry(operationId, sinceUtc, Interlocked.Increment(ref _nextGeneration));

    /// <summary>Lifts the wait of an account at a login: its character is loaded fresh from the database (SF-a).</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="logger">The logger.</param>
    public static void ClearUncertainAtLogin(Guid accountId, ILogger logger)
    {
        if (UncertainOperations.TryRemove(accountId, out var open))
        {
            logger.LogWarning("Asset operation {Operation} of account {Account}: its outcome was unknown; the account logged in again and loads from the database, so its asset operations go on.", open.OperationId, accountId);
        }
    }

    /// <summary>Gets a value indicating whether an operation belongs to escrow or the item market (SF-b).</summary>
    /// <param name="request">The operation.</param>
    /// <returns><c>true</c> for escrow and market operations.</returns>
    internal static bool IsEscrowOrMarket(AssetOperationRequest request)
        => string.Equals(request.Source, "escrow", StringComparison.Ordinal)
            || request.Kind.StartsWith("escrow", StringComparison.Ordinal)
            || request.Kind.StartsWith("market", StringComparison.Ordinal)
            || request.Kind.StartsWith("auction", StringComparison.Ordinal);

    /// <summary>
    /// K3 SF-4 (round 9): an operation's outcome is lost. The account's asset operations wait, and the player is
    /// disconnected without a save (<see cref="Player.DisconnectWithoutSave"/>), so its context, which may hold goods that
    /// aren't in the database, is never written. Used by <see cref="CommitAsync"/> and by callers whose commit was
    /// replaced (tests).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="request">The operation.</param>
    public static void MarkOutcomeLost(Player player, AssetOperationRequest request)
    {
        var now = UtcNow();
        while (true)
        {
            if (UncertainOperations.TryGetValue(request.AccountId, out var existing))
            {
                if (now - existing.SinceUtc < UncertainLimit)
                {
                    // Preserve the active uncertain operation ID so a later call cannot overwrite it
                    // or clear protection prematurely when an unrelated disconnect completes.
                    player.DisconnectWithoutSave(request.AccountId, request.OperationId);
                    return;
                }

                if (UncertainOperations.TryRemove(new KeyValuePair<Guid, UncertainEntry>(request.AccountId, existing)))
                {
                    player.Logger.LogError("Asset operation {Operation} of account {Account}: its outcome was still unknown after {Limit}; replacing with lost operation {NewOperation}.", existing.OperationId, request.AccountId, UncertainLimit, request.OperationId);
                }

                continue;
            }

            var entry = new UncertainEntry(request.OperationId, now, Interlocked.Increment(ref _nextGeneration));
            if (UncertainOperations.TryAdd(request.AccountId, entry))
            {
                player.DisconnectWithoutSave(request.AccountId, request.OperationId);
                return;
            }
        }
    }

    /// <summary>
    /// Reads the receipt of an operation with a context of its own (never the player's, which may be the suspect one).
    /// </summary>
    /// <param name="player">The player (for the database and the log).</param>
    /// <param name="operationId">The operation.</param>
    /// <returns><c>Read</c> is <c>false</c> when the database couldn't tell; otherwise the receipt, or <c>null</c> when the operation wasn't committed.</returns>
    public static async ValueTask<(bool Read, DataModel.Entities.AssetOperation? Receipt)> TryReadReceiptAsync(Player player, Guid operationId)
    {
        try
        {
            using var check = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
            return (true, await check.GetAssetOperationAsync(operationId).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Asset operation {Operation}: the receipt couldn't be read.", operationId);
            return (false, null);
        }
    }

    /// <summary>Lifts the wait of an account once the outcome of its uncertain operation is known.</summary>
    /// <param name="accountId">The account.</param>
    /// <param name="operationId">The operation whose outcome is known.</param>
    public static void ClearUncertain(Guid accountId, Guid operationId)
    {
        if (!UncertainOperations.TryGetValue(accountId, out var open) || open.OperationId != operationId)
        {
            return;
        }

        BeforeClearUncertainRemoveForTests?.Invoke();
        UncertainOperations.TryRemove(new KeyValuePair<Guid, UncertainEntry>(accountId, open));
    }

    /// <summary>
    /// Commits an asset operation with the player's other changes. When the commit fails or its answer is lost, the
    /// outcome is read with a context of its own; while the database can't tell, it is asked again for a while, and then
    /// the account's asset operations wait (<see cref="IsUncertain"/>).
    /// </summary>
    /// <param name="player">The player; the caller holds its persistence lock.</param>
    /// <param name="request">The operation.</param>
    /// <param name="before">A hook right before the commit (tests), or <c>null</c>.</param>
    /// <param name="after">A hook right after the commit (tests), or <c>null</c>.</param>
    /// <returns>The outcome; <c>null</c> when it couldn't be read (the caller leaves everything as it is).</returns>
    public static async ValueTask<AssetCommitStatus?> CommitAsync(
        Player player,
        AssetOperationRequest request,
        Func<AssetOperationRequest, ValueTask>? before = null,
        Func<AssetOperationRequest, ValueTask>? after = null)
    {
        // SF-4 (round 9): the central gate. While an outcome of the account is unknown, or this player's context is never
        // to be written again, nothing is committed: a commit would write the context's suspect goods with no receipt.
        if (player.SavesDisabled || IsUncertain(request.AccountId, player.Logger))
        {
            player.Logger.LogWarning("Asset operation {Operation} of {Player} is refused: an earlier outcome of the account is unknown.", request.OperationId, player.Name);
            return AssetCommitStatus.Refused;
        }

        if (before is not null)
        {
            await before(request).ConfigureAwait(false);
        }

        try
        {
            var status = await player.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            if (after is not null)
            {
                await after(request).ConfigureAwait(false);
            }

            return status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Asset operation {Operation} of {Player}: the commit failed or lost its answer; reading the outcome.", request.OperationId, player.Name);
        }

        for (var attempt = 0; attempt < OutcomeReadAttempts; attempt++)
        {
            try
            {
                using var check = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                if (await check.GetAssetOperationAsync(request.OperationId).ConfigureAwait(false) is not { } receipt)
                {
                    return AssetCommitStatus.Refused;
                }

                if (receipt.PayloadHash != request.PayloadHash)
                {
                    return AssetCommitStatus.Conflict;
                }

                // It went through: the changes are in the database, so they must not be written again.
                if (IsEscrowOrMarket(request))
                {
                    // SF-b (round 9): escrow and market don't keep a context whose commit lost its answer; the player is
                    // disconnected without a save and the next login loads what the commit wrote.
                    player.Logger.LogWarning("Asset operation {Operation} of {Player} went through after its answer was lost; the player is disconnected without a save.", request.OperationId, player.Name);
                    player.DisconnectWithoutSave(request.AccountId, request.OperationId);
                    return AssetCommitStatus.Committed;
                }

                player.PersistenceContext.AcceptChangesOfCommittedOperation();
                return AssetCommitStatus.Committed;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger.LogWarning(ex, "Asset operation {Operation}: the outcome couldn't be read (attempt {Attempt}).", request.OperationId, attempt + 1);
                await Task.Delay(OutcomeReadDelay * (attempt + 1)).ConfigureAwait(false);
            }
        }

        player.Logger.LogError("Asset operation {Operation} of {Player}: the outcome is unknown; the account's asset operations wait and the player is disconnected without a save.", request.OperationId, player.Name);
        MarkOutcomeLost(player, request);
        return null;
    }

    /// <summary>
    /// Commits what two players hand over to each other (a trade, a personal store sale) with its receipt. When the answer
    /// of the commit is lost, the outcome is read with a context of its own, so what is in the database isn't taken back
    /// in memory. When it can't be read, both players are disconnected without a save: the next login loads what is true.
    /// </summary>
    /// <param name="player">The player whose account gets the receipt.</param>
    /// <param name="partner">The other player.</param>
    /// <param name="context">The context which tracks the items.</param>
    /// <param name="request">The operation.</param>
    /// <param name="money">The Zen changes of both.</param>
    /// <returns><c>true</c>, if it's committed; otherwise, the caller takes it back in memory.</returns>
    internal static async ValueTask<bool> CommitHandoverAsync(Player player, Player? partner, IAtomicTradeContext context, AssetOperationRequest request, IReadOnlyList<MoneyHandover> money)
    {
        try
        {
            // The Zen in the database must be the one which the players' contexts know. A save of one of them may be on its
            // way, then it's read again. When it still differs, somebody else changed the database; then the difference counts.
            var status = AssetCommitStatus.Refused;
            for (var attempt = money.Count > 0 ? 0 : MoneyReadAttempts; attempt <= MoneyReadAttempts && status == AssetCommitStatus.Refused; attempt++)
            {
                if (attempt is > 0 and < MoneyReadAttempts)
                {
                    await Task.Delay(MoneyReadDelay).ConfigureAwait(false);
                }

                var changes = new List<TradeMoneyDelta>(money.Count);
                foreach (var handover in money)
                {
                    changes.Add(await handover.ReadChangeAsync(isExact: attempt < MoneyReadAttempts).ConfigureAwait(false));
                }

                status = await context.SaveTradeWithAssetOperationAsync(request, changes).ConfigureAwait(false);
            }

            if (status == AssetCommitStatus.Committed)
            {
                await ConfirmMoneyAsync(player, request, money).ConfigureAwait(false);
                return true;
            }

            if (status == AssetCommitStatus.AlreadyCommitted)
            {
                return true;
            }

            player.Logger.LogWarning("The {Kind} {Operation} of {Player} and {Partner} wasn't written ({Status}).", request.Kind, request.OperationId, player.Name, partner?.Name, status);
            return false;
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogError(ex, "The {Kind} {Operation} of {Player} and {Partner} was rejected by the database.", request.Kind, request.OperationId, player.Name, partner?.Name);
            return false;
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "The {Kind} {Operation} of {Player} and {Partner} failed or lost its answer; reading the outcome.", request.Kind, request.OperationId, player.Name, partner?.Name);
        }

        for (var attempt = 0; attempt < OutcomeReadAttempts; attempt++)
        {
            var (isRead, receipt) = await TryReadReceiptAsync(player, request.OperationId).ConfigureAwait(false);
            if (isRead)
            {
                if (receipt?.PayloadHash != request.PayloadHash)
                {
                    return false;
                }

                await ConfirmMoneyAsync(player, request, money).ConfigureAwait(false);
                return true;
            }

            await Task.Delay(OutcomeReadDelay * (attempt + 1)).ConfigureAwait(false);
        }

        player.Logger.LogError("The outcome of the {Kind} {Operation} of {Player} and {Partner} is unknown; both are disconnected without a save.", request.Kind, request.OperationId, player.Name, partner?.Name);
        MarkOutcomeLost(player, request);
        if (partner?.Account is { } partnerAccount)
        {
            MarkOutcomeLost(partner, request with { AccountId = partnerAccount.GetId() });
        }

        return false;
    }

    private static async ValueTask ConfirmMoneyAsync(Player player, AssetOperationRequest request, IReadOnlyList<MoneyHandover> money)
    {
        foreach (var handover in money)
        {
            try
            {
                await handover.ConfirmAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // It is committed: a failure here must not take it back in the game.
                player.Logger.LogError(ex, "The {Kind} {Operation} is written, but the context of a player doesn't know its Zen.", request.Kind, request.OperationId);
            }
        }
    }

    private readonly record struct UncertainEntry(Guid OperationId, DateTime SinceUtc, long Generation);
}
