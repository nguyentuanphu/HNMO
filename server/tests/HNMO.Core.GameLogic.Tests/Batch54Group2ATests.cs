// <copyright file="Batch54Group2ATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #54 Group 2A (Items 8, 10, and 15).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54Group2ATests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Captures global registries before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        ItemTraceRegistry.ResetForTests();
    }

    /// <summary>Restores global registries after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        ItemTraceRegistry.ResetForTests();
    }

    /// <summary>
    /// Item 8: A shared account store without two-phase commit refuses coin changes without mutating either the shared
    /// store or the local database, while allowing non-coin progress saves when the coin delta is zero.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item8_NonCoordinatedSharedStoreRefusesCoinChangesWithoutMutatingStoreAsync()
    {
        var store = new NonCoordinatedSharedAccountStore();
        SharedAccountStore.Current = store;

        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        player.Account!.LoginName = "nocoord";
        player.Account.WCoinC = 100;
        SharedCoinCoordinator.SetBaseline(player.Account, new CoinBalances(100, 0, 0));

        // 1. Coin change must be refused with zero store or local save calls.
        player.Account.WCoinC = 250;
        var localSaves = 0;
        var changedResult = await SharedCoins.Instance.SaveAsync(player, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(changedResult, Is.False);
            Assert.That(localSaves, Is.Zero);
            Assert.That(store.SyncCalls, Is.Zero);
        });

        // 2. Non-coin progress save (delta == 0) is allowed without touching the shared store.
        player.Account.WCoinC = 100;
        var unchangedResult = await SharedCoins.Instance.SaveAsync(player, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(unchangedResult, Is.True);
            Assert.That(localSaves, Is.EqualTo(1));
            Assert.That(store.SyncCalls, Is.Zero);
        });
    }

    /// <summary>
    /// Item 10: Origin records staged in <see cref="FilePendingItemOriginOutbox"/> survive a failure or hard stop
    /// right after the item save and are replayed idempotently on the next <see cref="ItemTraceRegistry.FlushPendingOriginsAsync"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item10_FilePendingItemOriginOutboxSurvivesFailureAndReplaysOnRestartAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-item-origins-{Guid.NewGuid():N}.json");
        try
        {
            var origin = new ItemOriginRecord(
                Serial: Guid.NewGuid(),
                SourceKind: "cash_shop",
                SourceDetail: "pack-1",
                MapName: "Lorencia",
                MonsterName: null,
                AdminUser: null,
                GiftId: null,
                Reason: "purchase",
                OwnerAccount: "buyer",
                OwnerCharacter: "Hero",
                CreatedAtUtc: new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                Group: 12,
                Number: 15,
                Level: 0,
                ItemName: "Jewel of Chaos");

            var failingStore = new RecordingItemTraceStore { ShouldThrow = true };
            ItemTraceRegistry.Configure(failingStore);
            ItemTraceRegistry.ConfigureOutbox(new FilePendingItemOriginOutbox(tempFile));

            // 1. Stage before DB commit; confirmed non-commit discards staged batch cleanly.
            var discardedId = await ItemTraceRegistry.StagePendingOriginsAsync([origin], CancellationToken.None).ConfigureAwait(false);
            Assert.That(discardedId, Is.Not.Null);
            await ItemTraceRegistry.DiscardPendingOriginsAsync(discardedId, CancellationToken.None).ConfigureAwait(false);
            var afterDiscard = await new FilePendingItemOriginOutbox(tempFile).ListPendingAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(afterDiscard, Is.Empty);

            // 2. Stage before DB commit; store fails after commit -> pending record survives on disk.
            var batchId = await ItemTraceRegistry.StagePendingOriginsAsync([origin], CancellationToken.None).ConfigureAwait(false);
            var written = await ItemTraceRegistry.CommitPendingOriginsAsync(batchId, [origin], CancellationToken.None).ConfigureAwait(false);
            Assert.That(written, Is.False);
            Assert.That(File.Exists(tempFile), Is.True);

            // 3. Simulate restart with brand-new outbox instance and healthy store.
            ItemTraceRegistry.ResetForTests();
            var healthyStore = new RecordingItemTraceStore();
            var restartedOutbox = new FilePendingItemOriginOutbox(tempFile);
            ItemTraceRegistry.Configure(healthyStore);
            ItemTraceRegistry.ConfigureOutbox(restartedOutbox);

            var flushed = await ItemTraceRegistry.FlushPendingOriginsAsync(CancellationToken.None).ConfigureAwait(false);
            var remaining = await restartedOutbox.ListPendingAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(flushed, Is.EqualTo(1));
                Assert.That(healthyStore.Written, Has.Count.EqualTo(1));
                Assert.That(healthyStore.Written[0].Serial, Is.EqualTo(origin.Serial));
                Assert.That(remaining, Is.Empty);
            });
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Item 15: <see cref="MarketPlugIn.PayAccessAsync"/> awaits <c>SaveProgressAsync</c> without blocking the calling thread
    /// and writes the state store only after the asynchronous save completes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item15_MarketPayAccessAwaitsSaveWithoutBlockingAsync()
    {
        var saveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = new PlayerWorld();
        world.PersistenceContextProvider = PendingSaveProvider.Create(() => new ValueTask<bool>(saveTcs.Task));

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Account!.LoginName = "mktasync";
        player.Account.WCoinC = 500;

        var stateStore = new MemoryStateStore();
        var plugIn = new MarketPlugIn
        {
            StateStore = stateStore,
            Configuration = new MarketConfiguration
            {
                FileName = "market-async.json",
                AccessFee = 100,
                AccessFeeCoinType = CashShopCoinType.WCoinC,
            },
        };

        var op = plugIn.PayAccessAsync(player, isBuyer: false).AsTask();
        Assert.Multiple(() =>
        {
            Assert.That(op.IsCompleted, Is.False, "PayAccessAsync must yield without blocking on pending SaveProgressAsync.");
            Assert.That(stateStore.Read<MarketPlugIn.MarketState>("market-async.json", "itemMarket"), Is.Null);
        });

        saveTcs.SetResult(true);
        var (ok, error) = await op.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(error, Is.Empty);
            Assert.That(stateStore.Read<MarketPlugIn.MarketState>("market-async.json", "itemMarket")!.SellerAccessPaid, Does.Contain("mktasync"));
        });
    }

    /// <summary>
    /// Item 15: <see cref="JewelBankPlugIn.DepositAsync"/> awaits <c>SaveProgressAsync</c> without blocking the calling thread
    /// and credits the bank state store only after the asynchronous save completes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item15_JewelBankDepositAwaitsSaveWithoutBlockingAsync()
    {
        var saveTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = new PlayerWorld();
        world.PersistenceContextProvider = PendingSaveProvider.Create(() => new ValueTask<bool>(saveTcs.Task));

        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Durability = 1, Width = 1, Height = 1 };
        world.Configuration.Items.Add(blessDef);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        player.Account!.LoginName = "bankasync";
        Assert.That(await player.Inventory!.AddItemAsync(12, new Model.Item { Id = Guid.NewGuid(), Definition = blessDef, Durability = 1 }).ConfigureAwait(false), Is.True);

        var stateStore = new MemoryStateStore();
        var plugIn = new JewelBankPlugIn
        {
            StateStore = stateStore,
            Configuration = new JewelBankConfiguration
            {
                FileName = "bank-async.json",
                SafeZoneOnly = false,
                Jewels = [new JewelBankEntry { Key = "bless", Group = 14, Number = 13, Enabled = true, MaxCapacity = 100 }],
            },
        };

        var op = plugIn.DepositAsync(player, "bless", 1, bound: false).AsTask();
        Assert.Multiple(() =>
        {
            Assert.That(op.IsCompleted, Is.False, "DepositAsync must yield without blocking on pending SaveProgressAsync.");
            Assert.That(plugIn.GetBalance("bankasync", "bless"), Is.Zero);
        });

        saveTcs.SetResult(true);
        var (ok, error) = await op.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(error, Is.Empty);
            Assert.That(plugIn.GetBalance("bankasync", "bless"), Is.EqualTo(1));
        });
    }

    private sealed class NonCoordinatedSharedAccountStore : ISharedAccountStore
    {
        public int SyncCalls { get; private set; }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => new((SharedAccount?)null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            this.SyncCalls++;
            return new(change);
        }
    }

    private sealed class RecordingItemTraceStore : IItemTraceStore
    {
        public bool ShouldThrow { get; set; }

        public List<ItemOriginRecord> Written { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            if (this.ShouldThrow)
            {
                throw new IOException("Simulated origin store failure.");
            }

            this.Written.AddRange(origins);
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken)
            => Task.FromResult(this.Written.FirstOrDefault(x => x.Serial == serial));

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}::{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            var current = this._sections.TryGetValue(key, out var existing) ? existing as T : null;
            var next = update(current);
            this._sections[key] = next;
            return next;
        }
    }

    private class PendingSaveProvider : DispatchProxy
    {
        private InMemoryPersistenceContextProvider _inner = null!;
        private Func<ValueTask<bool>> _onSave = null!;

        public static IPersistenceContextProvider Create(Func<ValueTask<bool>> onSave)
        {
            var proxy = Create<IPersistenceContextProvider, PendingSaveProvider>();
            var instance = (PendingSaveProvider)(object)proxy;
            instance._inner = new InMemoryPersistenceContextProvider();
            instance._onSave = onSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
            {
                var innerCtx = (IPlayerContext)targetMethod.Invoke(this._inner, args)!;
                return PendingSavePlayerContext.Wrap(innerCtx, this._onSave);
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }

    private class PendingSavePlayerContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<ValueTask<bool>> _onSave = null!;

        public static IPlayerContext Wrap(IPlayerContext inner, Func<ValueTask<bool>> onSave)
        {
            var proxy = Create<IPlayerContext, PendingSavePlayerContext>();
            var instance = (PendingSavePlayerContext)(object)proxy;
            instance._inner = inner;
            instance._onSave = onSave;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync))
            {
                return this._onSave();
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
