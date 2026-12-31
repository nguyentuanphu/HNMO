// <copyright file="GuildWarPendingVictoryStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Persists pending guild war and battle soccer victories via <see cref="IHnmoStateStore"/> and retries them safely using their original match IDs.</summary>
public sealed class GuildWarPendingVictoryStore
{
    /// <summary>Section key inside <see cref="IHnmoStateStore"/>.</summary>
    public const string SectionKey = "guildWarPendingVictories";

    /// <summary>Default interval between periodic background retries of pending victories.</summary>
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(30);

    private static readonly ConditionalWeakTable<IGuildServer, ConcurrentDictionary<Guid, PendingGuildWarVictory>> PendingQueues = new();
    private static readonly ConditionalWeakTable<IGuildServer, GuildWarPendingVictoryStore> ConfiguredStores = new();

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;

    /// <summary>Initializes a new instance of the <see cref="GuildWarPendingVictoryStore"/> class.</summary>
    /// <param name="stateStore">The persistent state store.</param>
    /// <param name="fileName">The state file name.</param>
    public GuildWarPendingVictoryStore(IHnmoStateStore stateStore, string fileName = HnmoSaveFolder.DefaultStateFileName)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        this._stateStore = stateStore;
        this._fileName = fileName;
    }

    /// <summary>Binds <paramref name="store"/> to <paramref name="guildServer"/> and loads any persisted pending victories into memory.</summary>
    /// <param name="guildServer">The guild server instance.</param>
    /// <param name="store">The persistent pending victory store.</param>
    /// <param name="logger">Optional logger for read warnings.</param>
    public static void ConfigureFor(IGuildServer guildServer, GuildWarPendingVictoryStore store, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(guildServer);
        ArgumentNullException.ThrowIfNull(store);
        ConfiguredStores.AddOrUpdate(guildServer, store);
        LoadIntoQueue(guildServer, store, logger);
    }

    /// <summary>Gets the count of queued guild war or battle soccer victories awaiting retry for <paramref name="guildServer"/>.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <returns>The number of pending victory entries.</returns>
    public static int GetPendingCount(IGuildServer guildServer)
    {
        ArgumentNullException.ThrowIfNull(guildServer);
        return PendingQueues.TryGetValue(guildServer, out var queue) ? queue.Count : 0;
    }

    /// <summary>Queues a failed victory in memory and persists it when a store is configured for <paramref name="guildServer"/>.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="pending">The pending victory snapshot.</param>
    /// <param name="logger">Optional logger for persistence warnings.</param>
    public static void EnqueuePending(IGuildServer guildServer, PendingGuildWarVictory pending, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(guildServer);
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.OperationId == Guid.Empty || pending.Amount <= 0)
        {
            return;
        }

        PendingQueues.GetOrCreateValue(guildServer)[pending.OperationId] = pending;
        if (ConfiguredStores.TryGetValue(guildServer, out var store))
        {
            try
            {
                store.Upsert(pending);
            }
#pragma warning disable CA1031 // Keep the pending entry in memory for retry even if persisting to the state store fails transiently.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger?.LogWarning(ex, "Could not persist pending guild war victory for guild {GuildId} (match {MatchId}); keeping in memory for retry.", pending.GuildId, pending.OperationId);
            }
        }
    }

    /// <summary>Removes a confirmed victory from memory and from the configured persistent store.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="operationId">The confirmed match operation identifier.</param>
    /// <param name="logger">Optional logger for persistence warnings.</param>
    public static void RemovePending(IGuildServer guildServer, Guid operationId, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(guildServer);
        if (PendingQueues.TryGetValue(guildServer, out var queue))
        {
            _ = queue.TryRemove(operationId, out _);
        }

        if (ConfiguredStores.TryGetValue(guildServer, out var store))
        {
            RemoveFromStore(store, operationId, logger);
        }
    }

    /// <summary>Retries all queued and persisted guild war and battle soccer victories for <paramref name="guildServer"/> using their original match identifiers.</summary>
    /// <param name="guildServer">The guild server.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The number of pending victory entries confirmed and removed.</returns>
    public static async ValueTask<int> FlushPendingAsync(IGuildServer guildServer, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(guildServer);
        ArgumentNullException.ThrowIfNull(logger);

        GuildWarPendingVictoryStore? store = null;
        if (ConfiguredStores.TryGetValue(guildServer, out store))
        {
            LoadIntoQueue(guildServer, store, logger);
        }

        if (!PendingQueues.TryGetValue(guildServer, out var queue) || queue.IsEmpty)
        {
            return 0;
        }

        var flushed = 0;
        foreach (var (_, pending) in queue.ToArray())
        {
            try
            {
                await TrySaveVictoryAsync(guildServer, pending).ConfigureAwait(false);
                if (queue.TryRemove(pending.OperationId, out _))
                {
                    flushed++;
                }

                if (store is not null)
                {
                    RemoveFromStore(store, pending.OperationId, logger);
                }
            }
#pragma warning disable CA1031 // Failed retry entries must remain queued and persisted for a subsequent retry.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogWarning(ex, "Pending guild war victory retry failed for guild {GuildId} (match {MatchId}); keeping queued.", pending.GuildId, pending.OperationId);
            }
        }

        return flushed;
    }

    /// <summary>Reads all persisted pending victories from the backing <see cref="IHnmoStateStore"/>.</summary>
    /// <returns>The persisted pending victories.</returns>
    public List<PendingGuildWarVictory> ReadAll()
    {
        var loaded = this._stateStore.Read<List<PendingGuildWarVictory>>(this._fileName, SectionKey);
        if (loaded is null || loaded.Count == 0)
        {
            return [];
        }

        return loaded.Where(x => x is not null && x.OperationId != Guid.Empty && x.Amount > 0).ToList();
    }

    /// <summary>Inserts or replaces a pending victory entry atomically in the backing <see cref="IHnmoStateStore"/>.</summary>
    /// <param name="pending">The pending victory snapshot.</param>
    public void Upsert(PendingGuildWarVictory pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.OperationId == Guid.Empty || pending.Amount <= 0)
        {
            return;
        }

        _ = this._stateStore.Update<List<PendingGuildWarVictory>>(this._fileName, SectionKey, current =>
        {
            var next = current is null ? [] : current.Where(x => x is not null && x.OperationId != pending.OperationId).ToList();
            next.Add(new PendingGuildWarVictory
            {
                OperationId = pending.OperationId,
                GuildId = pending.GuildId,
                Amount = pending.Amount,
                RecordedUtc = pending.RecordedUtc.ToUniversalTime(),
            });
            return next;
        });
    }

    /// <summary>Removes a confirmed pending victory entry atomically from the backing <see cref="IHnmoStateStore"/>.</summary>
    /// <param name="operationId">The confirmed match operation identifier.</param>
    public void Remove(Guid operationId)
    {
        if (operationId == Guid.Empty)
        {
            return;
        }

        _ = this._stateStore.Update<List<PendingGuildWarVictory>>(this._fileName, SectionKey, current =>
            current is null ? [] : current.Where(x => x is not null && x.OperationId != operationId).ToList());
    }

    private static ValueTask TrySaveVictoryAsync(IGuildServer guildServer, PendingGuildWarVictory pending)
        => guildServer is IIdempotentGuildScoreServer idempotent
            ? idempotent.IncreaseGuildScoreAsync(pending.GuildId, pending.Amount, pending.OperationId)
            : guildServer.IncreaseGuildScoreAsync(pending.GuildId, pending.Amount);

    private static void LoadIntoQueue(IGuildServer guildServer, GuildWarPendingVictoryStore store, ILogger? logger)
    {
        try
        {
            var loaded = store.ReadAll();
            if (loaded.Count == 0)
            {
                return;
            }

            var queue = PendingQueues.GetOrCreateValue(guildServer);
            foreach (var entry in loaded)
            {
                _ = queue.TryAdd(entry.OperationId, entry);
            }
        }
#pragma warning disable CA1031 // Do not fail startup or periodic retry on a transient state-store read error.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger?.LogWarning(ex, "Could not load persisted pending guild war victories from state store.");
        }
    }

    private static void RemoveFromStore(GuildWarPendingVictoryStore store, Guid operationId, ILogger? logger)
    {
        try
        {
            store.Remove(operationId);
        }
#pragma warning disable CA1031 // If removal fails after an idempotent save, a later replay still uses the same OperationId.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger?.LogWarning(ex, "Could not remove confirmed pending guild war victory (match {MatchId}) from state store; idempotent replay remains safe.", operationId);
        }
    }
}
