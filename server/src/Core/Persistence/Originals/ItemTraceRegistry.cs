// <copyright file="ItemTraceRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Knows the store and durable pending outbox for the origins of items, replaying pending records after a restart or failure.</summary>
public static class ItemTraceRegistry
{
    /// <summary>Gets the store. Without one, pending origins remain in the outbox until a store is configured and flushed.</summary>
    public static IItemTraceStore? Store { get; private set; }

    /// <summary>Gets the durable outbox used to persist pending origin records across crashes.</summary>
    public static IPendingItemOriginOutbox? Outbox { get; private set; }

    /// <summary>Sets the store.</summary>
    /// <param name="store">The store.</param>
    /// <param name="loadImmediately">If set to <c>true</c>, the original loads the items of administrators at once.</param>
    public static void Configure(IItemTraceStore store, bool loadImmediately = true) => Store = store;

    /// <summary>Sets the durable pending outbox.</summary>
    /// <param name="outbox">The outbox implementation.</param>
    public static void ConfigureOutbox(IPendingItemOriginOutbox? outbox) => Outbox = outbox;

    /// <summary>Configures a file-backed durable outbox at <paramref name="filePath"/> and flushes pending batches when a store is already configured.</summary>
    /// <param name="filePath">Path to the durable pending item-origin outbox file.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of pending batches flushed.</returns>
    public static Task<int> ConfigureOutboxAndFlushAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ConfigureOutbox(new FilePendingItemOriginOutbox(filePath));
        return FlushPendingOriginsAsync(cancellationToken);
    }

    /// <summary>Stores the origins of new items directly in the configured store.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task RecordOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
        => Store?.WriteBatchAsync(origins, [], cancellationToken) ?? Task.CompletedTask;

    /// <summary>Stages origins durably in <see cref="Outbox"/> before committing items to the database.</summary>
    /// <param name="origins">The origins to stage.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The staged batch id, or <c>null</c> when nothing was staged.</returns>
    public static async Task<Guid?> StagePendingOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
    {
        if (origins.Count == 0 || Outbox is not { } outbox)
        {
            return null;
        }

        var batchId = GuidV7.NewGuid();
        await outbox.StageAsync(batchId, origins, cancellationToken).ConfigureAwait(false);
        return batchId;
    }

    /// <summary>Removes a staged batch after a confirmed non-commit.</summary>
    /// <param name="batchId">The staged batch identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task DiscardPendingOriginsAsync(Guid? batchId, CancellationToken cancellationToken)
        => batchId is { } id && Outbox is { } outbox
            ? outbox.RemoveAsync(id, cancellationToken)
            : Task.CompletedTask;

    /// <summary>
    /// Writes committed item origins to <see cref="Store"/> and removes the durable pending batch only after the store confirms the write.
    /// On failure, the batch stays in <see cref="Outbox"/> so <see cref="FlushPendingOriginsAsync"/> retries it on the next pass or startup.
    /// </summary>
    /// <param name="batchId">The staged batch identifier, if any.</param>
    /// <param name="origins">The origin records.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the store accepted the origins; <c>false</c> if left pending for later replay.</returns>
    public static async Task<bool> CommitPendingOriginsAsync(Guid? batchId, IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
    {
        if (origins.Count == 0)
        {
            await DiscardPendingOriginsAsync(batchId, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (Store is not { } store)
        {
            return false;
        }

        try
        {
            await store.WriteBatchAsync(origins, [], cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Leave the staged batch in the durable outbox so startup or a later flush retries it.
        catch
#pragma warning restore CA1031
        {
            return false;
        }

        await DiscardPendingOriginsAsync(batchId, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Replays all pending origin batches from <see cref="Outbox"/> into <see cref="Store"/>.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of origin batches successfully written and cleared.</returns>
    public static async Task<int> FlushPendingOriginsAsync(CancellationToken cancellationToken = default)
    {
        if (Outbox is not { } outbox || Store is not { } store)
        {
            return 0;
        }

        var pending = await outbox.ListPendingAsync(cancellationToken).ConfigureAwait(false);
        var flushed = 0;
        foreach (var (batchId, origins) in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (origins.Count > 0)
                {
                    await store.WriteBatchAsync(origins, [], cancellationToken).ConfigureAwait(false);
                }

                await outbox.RemoveAsync(batchId, cancellationToken).ConfigureAwait(false);
                flushed++;
            }
#pragma warning disable CA1031 // Keep failing batches in the outbox so subsequent flush attempts retry them.
            catch
#pragma warning restore CA1031
            {
            }
        }

        return flushed;
    }

    /// <summary>Forgets the store and outbox.</summary>
    public static void ResetForTests()
    {
        Store = null;
        Outbox = null;
    }
}
