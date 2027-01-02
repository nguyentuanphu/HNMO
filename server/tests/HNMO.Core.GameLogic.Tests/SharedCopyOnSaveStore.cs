// <copyright file="SharedCopyOnSaveStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Shared commit-only, copy-on-save / copy-on-load test persistence store.
/// Isolated contexts never share live entity instances, uncommitted mutations are discarded on reload,
/// saves can fail cleanly on demand without committing partial changes, and <see cref="CommitGate"/>
/// pauses single or pair saves for forced-overlap race tests.
/// </summary>
internal sealed class SharedCopyOnSaveStore
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, CharacterSnapshot> _committedSnapshots = [];
    private readonly Dictionary<Guid, GuildMemberStatus?> _guildStatuses = [];
    private readonly Dictionary<Guid, VaultSnapshot> _vaults = [];
    private readonly HashSet<uint> _activeGuilds = [];
    private readonly ConcurrentDictionary<IPlayerContext, ContextState> _contextStates = new();
    private readonly InMemoryPersistenceContextProvider _fallback = new();
    private CommitGate? _nextSaveGate;
    private CommitGate? _nextTradeGate;
    private CommitGate? _commitGate;
    private int _completedSaves;
    private int _completedTrades;
    private int _writeCount;
    private int _failNextSave;
    private Func<IReadOnlyCollection<Guid>, bool>? _failSavePredicate;
    private TimeSpan? _gateTimeout;

    /// <summary>
    /// Initializes a new instance of the <see cref="SharedCopyOnSaveStore"/> class.
    /// </summary>
    /// <param name="gateTimeout">Optional timeout applied when waiting on a <see cref="CommitGate"/>.</param>
    public SharedCopyOnSaveStore(TimeSpan? gateTimeout = null)
    {
        this._gateTimeout = gateTimeout;
        this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
        {
            if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var configuration = args is [GameConfiguration gc] ? gc : null;
                return this.CreateIsolatedContextProxy(configuration);
            }

            return method.Invoke(this._fallback, args);
        });
    }

    /// <summary>
    /// Gets the persistence context provider backed by this store.
    /// </summary>
    public IPersistenceContextProvider Provider { get; }

    /// <summary>
    /// Gets the number of single-context saves that committed.
    /// </summary>
    public int CompletedSaves => Volatile.Read(ref this._completedSaves);

    /// <summary>
    /// Gets the number of atomic pair saves (trades) that committed.
    /// </summary>
    public int CompletedTrades => Volatile.Read(ref this._completedTrades);

    /// <summary>
    /// Gets the total number of committed write operations.
    /// </summary>
    public int WriteCount => Volatile.Read(ref this._writeCount);

    /// <summary>
    /// Gets the number of committed characters currently stored.
    /// </summary>
    public int CommittedCharacterCount
    {
        get
        {
            lock (this._sync)
            {
                return this._committedSnapshots.Count;
            }
        }
    }

    /// <summary>
    /// Gets or sets an optional predicate that returns <c>true</c> to fail a save attempt
    /// for the specified character IDs without committing partial changes.
    /// </summary>
    public Func<IReadOnlyCollection<Guid>, bool>? FailSavePredicate
    {
        get => Volatile.Read(ref this._failSavePredicate);
        set => Volatile.Write(ref this._failSavePredicate, value);
    }

    /// <summary>
    /// Causes the next single or pair save attempt to return <c>false</c> cleanly without committing.
    /// </summary>
    public void FailNextSave() => Interlocked.Exchange(ref this._failNextSave, 1);

    /// <summary>
    /// Arms a one-shot <see cref="CommitGate"/> for the next single-context save.
    /// </summary>
    /// <returns>The armed gate.</returns>
    public CommitGate ArmNextSaveGate()
    {
        var gate = new CommitGate();
        Interlocked.Exchange(ref this._nextSaveGate, gate);
        return gate;
    }

    /// <summary>
    /// Arms a one-shot <see cref="CommitGate"/> for the next atomic pair save.
    /// </summary>
    /// <returns>The armed gate.</returns>
    public CommitGate ArmNextTradeGate()
    {
        var gate = new CommitGate();
        Interlocked.Exchange(ref this._nextTradeGate, gate);
        return gate;
    }

    /// <summary>
    /// Arms a one-shot <see cref="CommitGate"/> for whichever single or pair save arrives next.
    /// </summary>
    /// <returns>The armed gate.</returns>
    public CommitGate ArmCommitGate()
    {
        var gate = new CommitGate();
        Interlocked.Exchange(ref this._commitGate, gate);
        return gate;
    }

    /// <summary>
    /// Seeds a committed snapshot of <paramref name="character"/>.
    /// </summary>
    /// <param name="character">The character to snapshot and store.</param>
    public void SeedCharacter(Model.Character character)
    {
        lock (this._sync)
        {
            this._committedSnapshots[character.Id] = CaptureSnapshot(character);
        }
    }

    /// <summary>
    /// Seeds a committed snapshot of <paramref name="character"/> along with its guild membership status.
    /// </summary>
    /// <param name="character">The character to snapshot and store.</param>
    /// <param name="guildStatus">The committed guild membership status.</param>
    public void SeedCharacter(Model.Character character, GuildMemberStatus? guildStatus)
    {
        lock (this._sync)
        {
            this._committedSnapshots[character.Id] = CaptureSnapshot(character);
            this._guildStatuses[character.Id] = guildStatus;
        }
    }

    /// <summary>
    /// Seeds a committed shared vault snapshot.
    /// </summary>
    /// <param name="vaultId">The vault identifier.</param>
    /// <param name="money">The Zen stored in the vault.</param>
    /// <param name="serials">The item serials stored in the vault.</param>
    public void SeedVault(Guid vaultId, int money, IEnumerable<Guid> serials)
    {
        lock (this._sync)
        {
            this._vaults[vaultId] = new VaultSnapshot(vaultId, money, serials.ToImmutableArray());
        }
    }

    /// <summary>
    /// Gets a copy of all committed shared vault snapshots.
    /// </summary>
    /// <returns>The committed vault snapshots keyed by vault ID.</returns>
    public IReadOnlyDictionary<Guid, VaultSnapshot> GetVaults()
    {
        lock (this._sync)
        {
            return this._vaults.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
        }
    }

    /// <summary>
    /// Marks a guild as active or deleted in the backing store.
    /// </summary>
    /// <param name="guildId">The guild identifier.</param>
    /// <param name="isActive"><c>true</c> if the guild exists; <c>false</c> if deleted.</param>
    public void SetGuildActive(uint guildId, bool isActive)
    {
        lock (this._sync)
        {
            if (isActive)
            {
                this._activeGuilds.Add(guildId);
            }
            else
            {
                this._activeGuilds.Remove(guildId);
            }
        }
    }

    /// <summary>
    /// Returns whether a guild is currently active in the backing store.
    /// </summary>
    /// <param name="guildId">The guild identifier.</param>
    /// <returns><c>true</c> if active; otherwise <c>false</c>.</returns>
    public bool IsGuildActive(uint guildId)
    {
        lock (this._sync)
        {
            return this._activeGuilds.Contains(guildId);
        }
    }

    /// <summary>
    /// Gets a snapshot array of all currently active guild IDs.
    /// </summary>
    /// <returns>The active guild identifiers.</returns>
    public IReadOnlyCollection<uint> GetActiveGuildIds()
    {
        lock (this._sync)
        {
            return this._activeGuilds.ToArray();
        }
    }

    /// <summary>
    /// Gets the committed guild status for a character, if any.
    /// </summary>
    /// <param name="characterId">The character identifier.</param>
    /// <returns>The committed guild status or <c>null</c>.</returns>
    public GuildMemberStatus? GetCommittedGuildStatus(Guid characterId)
    {
        lock (this._sync)
        {
            return this._guildStatuses.TryGetValue(characterId, out var status) ? status : null;
        }
    }

    /// <summary>
    /// Commits an updated guild membership status for a character and increments <see cref="WriteCount"/>.
    /// </summary>
    /// <param name="characterId">The character identifier.</param>
    /// <param name="status">The new guild membership status.</param>
    public void SetCommittedGuildStatus(Guid characterId, GuildMemberStatus? status)
    {
        lock (this._sync)
        {
            this._guildStatuses[characterId] = status;
            this._writeCount++;
        }
    }

    /// <summary>
    /// Gets the committed snapshot for a character, if present.
    /// </summary>
    /// <param name="characterId">The character identifier.</param>
    /// <returns>The committed snapshot or <c>null</c>.</returns>
    public CharacterSnapshot? GetCommittedSnapshot(Guid characterId)
    {
        lock (this._sync)
        {
            return this._committedSnapshots.TryGetValue(characterId, out var snapshot) ? snapshot : null;
        }
    }

    /// <summary>
    /// Materializes a brand-new detached <see cref="Model.Character"/> graph from the committed snapshot.
    /// </summary>
    /// <param name="characterId">The character identifier.</param>
    /// <param name="configuration">The target game configuration.</param>
    /// <returns>A freshly allocated character instance.</returns>
    public Model.Character LoadCharacter(Guid characterId, Model.GameConfiguration configuration)
    {
        CharacterSnapshot snapshot;
        lock (this._sync)
        {
            if (!this._committedSnapshots.TryGetValue(characterId, out snapshot!))
            {
                throw new InvalidOperationException($"Character {characterId} does not exist in SharedCopyOnSaveStore.");
            }
        }

        return MaterializeCharacter(snapshot, configuration);
    }

    /// <summary>
    /// Associates a player's currently selected character with its isolated persistence context state.
    /// </summary>
    /// <param name="player">The player to track.</param>
    public void WatchPlayer(Player player)
    {
        if (GetPersistenceContext(player) is not { } ctx || player.SelectedCharacter is not Model.Character character)
        {
            return;
        }

        if (this._contextStates.TryGetValue(ctx, out var state))
        {
            state.Track(character);
        }
    }

    /// <summary>
    /// Clears all tracked context-to-character associations.
    /// </summary>
    public void ClearWatched() => this._contextStates.Clear();

    /// <summary>
    /// Atomically commits all tracked characters from two contexts as a single all-or-nothing pair save.
    /// </summary>
    /// <param name="first">The first player context.</param>
    /// <param name="second">The second context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the pair save committed; otherwise <c>false</c>.</returns>
    public ValueTask<bool> SavePair(IPlayerContext first, IContext second, CancellationToken cancellationToken = default)
    {
        if (!this._contextStates.TryGetValue(first, out var firstState))
        {
            throw new InvalidOperationException("First context is not tracked by this SharedCopyOnSaveStore.");
        }

        return this.SavePairAsync(firstState, second, cancellationToken);
    }

    private static CharacterSnapshot CaptureSnapshot(Model.Character character)
    {
        var inventory = character.Inventory ?? throw new InvalidOperationException($"Character {character.Name} has no inventory.");
        var items = inventory.Items
            .Select(i =>
            {
                var modelItem = (Model.Item)i;
                var definition = modelItem.Definition ?? throw new InvalidOperationException($"Item {modelItem.Id} has no definition.");
                var definitionId = (definition as Model.ItemDefinition)?.Id ?? Guid.Empty;
                return new ItemSnapshot(
                    modelItem.Id,
                    modelItem.Serial,
                    modelItem.ItemSlot,
                    modelItem.Durability,
                    definitionId,
                    definition,
                    modelItem.StorePrice);
            })
            .ToImmutableArray();

        var attributes = character.Attributes
            .Where(a => a.Definition is not null)
            .Select(a => new AttributeSnapshot(a.Definition!, a.Value))
            .ToImmutableArray();

        return new CharacterSnapshot(
            character.Id,
            character.Name,
            character.CharacterClass!,
            character.CurrentMap!,
            character.PositionX,
            character.PositionY,
            ((Model.ItemStorage)inventory).Id,
            inventory.Money,
            character.LevelUpPoints,
            items,
            attributes,
            character.IsStoreOpened,
            character.StoreName);
    }

    private static Model.Character MaterializeCharacter(CharacterSnapshot snapshot, GameConfiguration? configuration)
    {
        var inventory = new Model.ItemStorage
        {
            Id = snapshot.InventoryId,
            Money = snapshot.Money,
        };

        foreach (var itemSnapshot in snapshot.Items)
        {
            var definition = configuration?.Items.FirstOrDefault(d => (d as Model.ItemDefinition)?.Id == itemSnapshot.DefinitionId)
                ?? itemSnapshot.Definition;

            inventory.Items.Add(new Model.Item
            {
                Id = itemSnapshot.Id,
                Serial = itemSnapshot.Serial,
                ItemSlot = itemSnapshot.ItemSlot,
                Durability = itemSnapshot.Durability,
                Definition = definition,
                StorePrice = itemSnapshot.StorePrice,
            });
        }

        var character = new Model.Character
        {
            Id = snapshot.Id,
            Name = snapshot.Name,
            CharacterClass = snapshot.CharacterClass,
            CurrentMap = snapshot.CurrentMap,
            PositionX = snapshot.PositionX,
            PositionY = snapshot.PositionY,
            Inventory = inventory,
            LevelUpPoints = snapshot.LevelUpPoints,
            IsStoreOpened = snapshot.IsStoreOpened,
            StoreName = snapshot.StoreName,
        };

        foreach (var attributeSnapshot in snapshot.Attributes)
        {
            character.Attributes.Add(new Model.StatAttribute(attributeSnapshot.Definition, attributeSnapshot.Value)
            {
                Id = Guid.NewGuid(),
            });
        }

        return character;
    }

    private static IPlayerContext? GetPersistenceContext(Player player)
    {
        var persistenceField = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic);
        if (persistenceField?.GetValue(player) is not { } persistence)
        {
            return null;
        }

        var contextProp = persistence.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        return contextProp?.GetValue(persistence) as IPlayerContext;
    }

    private CommitGate? ConsumeSaveGate()
        => Interlocked.Exchange(ref this._nextSaveGate, null)
           ?? Interlocked.Exchange(ref this._commitGate, null);

    private CommitGate? ConsumeTradeGate()
        => Interlocked.Exchange(ref this._nextTradeGate, null)
           ?? Interlocked.Exchange(ref this._commitGate, null);

    private bool ShouldFailSave(IReadOnlyCollection<Guid> characterIds)
    {
        if (Interlocked.Exchange(ref this._failNextSave, 0) != 0)
        {
            return true;
        }

        var predicate = Volatile.Read(ref this._failSavePredicate);
        return predicate is not null && predicate(characterIds);
    }

    private IPlayerContext CreateIsolatedContextProxy(GameConfiguration? configuration)
    {
        var isolatedProvider = new InMemoryPersistenceContextProvider();
        var innerCtx = isolatedProvider.CreateNewPlayerContext(configuration ?? new Model.GameConfiguration { Id = Guid.NewGuid() });
        var state = new ContextState(configuration);

        IPlayerContext? proxy = null;
        proxy = ProxyFactory.Create<IPlayerContext>((m, a) =>
        {
            if (m.Name == nameof(IContext.Attach) && a is [object item])
            {
                if (item is Model.Character attachedCharacter)
                {
                    state.Track(attachedCharacter);
                }

                return m.Invoke(innerCtx, a);
            }

            if (m.Name == nameof(IContext.SaveChangesAsync) && a is [CancellationToken saveCt])
            {
                return this.SaveSingleAsync(state, innerCtx, saveCt);
            }

            if (m.Name == nameof(IContext.SavePairAtomicallyAsync) && a is [IContext other, CancellationToken pairCt])
            {
                return this.SavePairAsync(state, other, pairCt);
            }

            if (m.Name == nameof(IContext.GetByIdAsync)
                && m.IsGenericMethod
                && m.GetGenericArguments()[0] == typeof(Model.Character)
                && a is [Guid id, CancellationToken _])
            {
                return this.GetCharacterByIdAsync(state, id);
            }

            return m.Invoke(innerCtx, a);
        });

        this._contextStates[proxy] = state;
        return proxy;
    }

    private ValueTask<Model.Character?> GetCharacterByIdAsync(ContextState state, Guid id)
    {
        CharacterSnapshot? snapshot;
        lock (this._sync)
        {
            this._committedSnapshots.TryGetValue(id, out snapshot);
        }

        if (snapshot is null)
        {
            return ValueTask.FromResult<Model.Character?>(null);
        }

        var materialized = MaterializeCharacter(snapshot, state.Configuration);
        state.Track(materialized);
        return ValueTask.FromResult<Model.Character?>(materialized);
    }

    private async ValueTask<bool> SaveSingleAsync(ContextState state, IPlayerContext innerCtx, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        var tracked = state.SnapshotTracked();
        var heldIds = tracked.Select(c => c.Id).ToArray();
        if (this.ConsumeSaveGate() is { } gate)
        {
            gate.SetHeldCharacterIds(heldIds);
            if (!await gate.WaitBeforeCommitAsync(this._gateTimeout).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (this.ShouldFailSave(heldIds))
        {
            return false;
        }

        if (tracked.Count == 0)
        {
            return await innerCtx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var staged = tracked.Select(CaptureSnapshot).ToList();
        lock (this._sync)
        {
            foreach (var snapshot in staged)
            {
                this._committedSnapshots[snapshot.Id] = snapshot;
            }

            this._writeCount++;
        }

        Interlocked.Increment(ref this._completedSaves);
        return true;
    }

    private async ValueTask<bool> SavePairAsync(ContextState firstState, IContext other, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        var firstTracked = firstState.SnapshotTracked();
        var secondTracked = other is IPlayerContext otherPlayer && this._contextStates.TryGetValue(otherPlayer, out var secondState)
            ? secondState.SnapshotTracked()
            : [];

        var allTracked = firstTracked.Concat(secondTracked).ToList();
        var heldIds = allTracked.Select(c => c.Id).ToArray();
        if (this.ConsumeTradeGate() is { } gate)
        {
            gate.SetHeldCharacterIds(heldIds);
            if (!await gate.WaitBeforeCommitAsync(this._gateTimeout).ConfigureAwait(false))
            {
                return false;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (this.ShouldFailSave(heldIds))
        {
            return false;
        }

        // Capture and commit BOTH sides under a single lock so a pair save is strictly all-or-nothing.
        lock (this._sync)
        {
            var staged = new List<CharacterSnapshot>(allTracked.Count);
            foreach (var character in allTracked)
            {
                staged.Add(CaptureSnapshot(character));
            }

            foreach (var snapshot in staged)
            {
                this._committedSnapshots[snapshot.Id] = snapshot;
            }

            this._writeCount++;
        }

        Interlocked.Increment(ref this._completedTrades);
        return true;
    }

    /// <summary>
    /// Immutable snapshot of a stored item.
    /// </summary>
    /// <param name="Id">The item identifier.</param>
    /// <param name="Serial">The unique item serial, if assigned.</param>
    /// <param name="ItemSlot">The slot index within the storage.</param>
    /// <param name="Durability">The item durability.</param>
    /// <param name="DefinitionId">The item definition identifier.</param>
    /// <param name="Definition">The item definition instance.</param>
    /// <param name="StorePrice">The personal store price, if any.</param>
    internal sealed record ItemSnapshot(
        Guid Id,
        Guid? Serial,
        byte ItemSlot,
        double Durability,
        Guid DefinitionId,
        ItemDefinition Definition,
        int? StorePrice = null);

    /// <summary>
    /// Immutable snapshot of a stored character attribute.
    /// </summary>
    /// <param name="Definition">The attribute definition.</param>
    /// <param name="Value">The stored value.</param>
    internal sealed record AttributeSnapshot(AttributeDefinition Definition, float Value);

    /// <summary>
    /// Immutable snapshot of a committed character.
    /// </summary>
    /// <param name="Id">The character identifier.</param>
    /// <param name="Name">The character name.</param>
    /// <param name="CharacterClass">The character class.</param>
    /// <param name="CurrentMap">The current map definition.</param>
    /// <param name="PositionX">The X coordinate.</param>
    /// <param name="PositionY">The Y coordinate.</param>
    /// <param name="InventoryId">The inventory storage identifier.</param>
    /// <param name="Money">The committed inventory Zen.</param>
    /// <param name="LevelUpPoints">The committed level-up points.</param>
    /// <param name="Items">The committed inventory items.</param>
    /// <param name="Attributes">The committed character attributes.</param>
    /// <param name="IsStoreOpened">Whether the character's personal store was open.</param>
    /// <param name="StoreName">The character's personal store name, if any.</param>
    internal sealed record CharacterSnapshot(
        Guid Id,
        string Name,
        CharacterClass CharacterClass,
        GameMapDefinition CurrentMap,
        byte PositionX,
        byte PositionY,
        Guid InventoryId,
        int Money,
        int LevelUpPoints,
        ImmutableArray<ItemSnapshot> Items,
        ImmutableArray<AttributeSnapshot> Attributes,
        bool IsStoreOpened = false,
        string? StoreName = null);

    /// <summary>
    /// Immutable snapshot of a committed shared vault.
    /// </summary>
    /// <param name="Id">The vault identifier.</param>
    /// <param name="Money">The committed vault Zen.</param>
    /// <param name="Serials">The committed item serials.</param>
    internal sealed record VaultSnapshot(
        Guid Id,
        int Money,
        ImmutableArray<Guid> Serials);

    /// <summary>
    /// Synchronization gate that holds a single or pair save open before commit.
    /// </summary>
    internal sealed class CommitGate
    {
        private ImmutableArray<Guid> _heldCharacterIds = [];

        /// <summary>
        /// Gets the completion source signaled when a save enters this gate.
        /// </summary>
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the completion source signaled when a disconnect honestly collides with this held gate.
        /// </summary>
        public TaskCompletionSource<bool> DisconnectCollided { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets the completion source controlling whether the held save proceeds (<c>true</c>) or aborts (<c>false</c>).
        /// </summary>
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets a value indicating whether the gate has already been released.
        /// </summary>
        public bool IsReleased => this.Release.Task.IsCompleted;

        /// <summary>
        /// Gets the character IDs held inside this gate.
        /// </summary>
        public ImmutableArray<Guid> HeldCharacterIds => this._heldCharacterIds;

        /// <summary>
        /// Records the distinct character IDs currently held inside this gate.
        /// </summary>
        /// <param name="characterIds">The character IDs held by the save.</param>
        public void SetHeldCharacterIds(IEnumerable<Guid> characterIds)
            => this._heldCharacterIds = characterIds.Distinct().ToImmutableArray();

        /// <summary>
        /// Releases the gate and aborts the held save without committing.
        /// </summary>
        public void Abort() => this.Release.TrySetResult(false);

        /// <summary>
        /// Releases the gate and allows the held save to commit.
        /// </summary>
        public void AllowCommit() => this.Release.TrySetResult(true);

        /// <summary>
        /// Signals gate entry and waits until released (or until <paramref name="timeout"/> elapses).
        /// </summary>
        /// <param name="timeout">Optional maximum time to wait for release.</param>
        /// <returns><c>true</c> if released to commit; <c>false</c> if aborted or timed out.</returns>
        public async ValueTask<bool> WaitBeforeCommitAsync(TimeSpan? timeout = null)
        {
            this.Entered.TrySetResult(true);
            if (timeout is null)
            {
                return await this.Release.Task.ConfigureAwait(false);
            }

            var finished = await Task.WhenAny(this.Release.Task, Task.Delay(timeout.Value)).ConfigureAwait(false);
            return ReferenceEquals(finished, this.Release.Task) && await this.Release.Task.ConfigureAwait(false);
        }
    }

    private sealed class ContextState(GameConfiguration? configuration)
    {
        private readonly ConcurrentDictionary<Guid, Model.Character> _tracked = new();

        public GameConfiguration? Configuration { get; } = configuration;

        public void Track(Model.Character character) => this._tracked[character.Id] = character;

        public List<Model.Character> SnapshotTracked() => this._tracked.Values.ToList();
    }

    private class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
