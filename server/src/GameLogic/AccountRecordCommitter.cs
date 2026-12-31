// <copyright file="AccountRecordCommitter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// Changes a player (bag, Zen) and a record which a feature keeps outside of the player's data as one step: the player is
/// saved together with a note of what belongs into the record, then the record is written, then the note is closed. A stop
/// in between leaves an open note, which <see cref="FinishOpenAsync"/> completes at the next login or the next action.
/// </summary>
internal static class AccountRecordCommitter
{
    /// <summary>
    /// Writes the record of an operation. It may be called again for the same operation, and must not count it twice.
    /// </summary>
    /// <param name="operationId">The operation.</param>
    /// <param name="detail">What belongs into the record.</param>
    /// <returns><c>true</c>, if it changed the player itself (e.g. gave Zen back), so that this is saved with the closed note.</returns>
    internal delegate ValueTask<bool> RecordWriter(Guid operationId, string detail);

    /// <summary>Changes the player and the record.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">The kind of the operation.</param>
    /// <param name="change">Changes the player and returns what belongs into the record; <c>null</c>, if nothing was changed.</param>
    /// <param name="record">Writes the record.</param>
    /// <param name="closed">Called when the operation can't be repeated any more.</param>
    /// <returns><c>true</c>, if the change is saved; <c>false</c>, if it didn't take place.</returns>
    internal static ValueTask<bool> RunAsync(Player player, string kind, Func<ValueTask<string?>> change, RecordWriter record, Action<Guid>? closed = null)
        => player.RunPersistenceExclusiveAsync(() => RunLockedAsync(player, kind, change, record, closed));

    /// <summary>Writes the records of earlier operations which were stopped after the player was saved.</summary>
    /// <param name="player">The player.</param>
    /// <param name="kind">The kind of the operations.</param>
    /// <param name="record">Writes the record.</param>
    /// <param name="closed">Called when an operation can't be repeated any more.</param>
    /// <returns><c>true</c>, if none is open any more.</returns>
    internal static ValueTask<bool> FinishOpenAsync(Player player, string kind, RecordWriter record, Action<Guid>? closed = null)
        => player.RunPersistenceExclusiveAsync(() => FinishOpenLockedAsync(player, kind, record, closed));

    private static async ValueTask<bool> RunLockedAsync(Player player, string kind, Func<ValueTask<string?>> change, RecordWriter record, Action<Guid>? closed)
    {
        // What was done before is saved first. So a refused operation costs nothing but itself.
        if (player.Account is not { } account
            || !await FinishOpenLockedAsync(player, kind, record, closed).ConfigureAwait(false)
            || !await TrySaveAsync(player, kind).ConfigureAwait(false))
        {
            return false;
        }

        var accountId = account.GetId();
        var operationId = Guid.NewGuid();
        AssetCommitStatus? status;
        string? detail;
        try
        {
            detail = await change().ConfigureAwait(false);
            if (detail is null)
            {
                return false;
            }

            var request = new AssetOperationRequest(operationId, accountId, kind, AssetOperationCommitter.PayloadHash(detail), "game", detail, [], kind, 1);
            status = await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
        }
        catch
        {
            player.DisconnectWithoutSave(accountId, operationId);
            throw;
        }

        if (status != AssetCommitStatus.Committed)
        {
            // The player holds a change which isn't in the database: it is loaded again from there.
            player.DisconnectWithoutSave(accountId, operationId);
            return false;
        }

        await TryWriteAndCloseAsync(player, accountId, operationId, kind, detail, record, closed).ConfigureAwait(false);
        return true;
    }

    private static async ValueTask<bool> FinishOpenLockedAsync(Player player, string kind, RecordWriter record, Action<Guid>? closed)
    {
        if (player.Account is not { } account || player.SavesDisabled || AssetOperationCommitter.IsUncertain(account.GetId()))
        {
            return false;
        }

        IReadOnlyList<AssetOperation> open;
        try
        {
            open = await player.PersistenceContext.GetPendingAssetOperationsAsync(account.GetId()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "The open {Kind} operations of {Player} couldn't be read.", kind, player.Name);
            return false;
        }

        foreach (var row in open.Where(row => row.Kind == kind && row.Detail is not null))
        {
            if (!await TryWriteAndCloseAsync(player, account.GetId(), row.Id, kind, row.Detail!, record, closed).ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    private static async ValueTask<bool> TrySaveAsync(Player player, string kind)
    {
        try
        {
            return await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "{Kind} of {Player} is refused: the player can't be saved.", kind, player.Name);
            return false;
        }
    }

    private static async ValueTask<bool> TryWriteAndCloseAsync(Player player, Guid accountId, Guid operationId, string kind, string detail, RecordWriter record, Action<Guid>? closed)
    {
        try
        {
            var changedPlayer = await record(operationId, detail).ConfigureAwait(false);
            var payload = $"{kind}-closed|{operationId:N}";
            var request = new AssetOperationRequest(Guid.NewGuid(), accountId, $"{kind}-closed", AssetOperationCommitter.PayloadHash(payload), "game", null, [], DeliveredOperationId: operationId, DeliveredCount: 1);
            if (changedPlayer)
            {
                if (await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false) != AssetCommitStatus.Committed)
                {
                    player.DisconnectWithoutSave(accountId, operationId);
                    return false;
                }
            }
            else
            {
                using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                if (await context.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false) != AssetCommitStatus.Committed)
                {
                    return false;
                }
            }

            closed?.Invoke(operationId);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "{Kind} {Operation} of {Player}: the record couldn't be completed yet; the next action or login does it.", kind, operationId, player.Name);
            return false;
        }
    }
}
