// <copyright file="SharedCoinCoordinatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests two-phase shared-coin commits and recovery (COIN-05 and crash scenarios).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class SharedCoinCoordinatorTests : CashShopTestBase
{
    /// <summary>Sets a non-empty login name and coin baseline for coordinated coin tests.</summary>
    [SetUp]
    public void SetUpSharedAccount()
    {
        var account = this.Player.Account!;
        account.LoginName = "alice";
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) => Task.CompletedTask;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Clears any shared store after each test.</summary>
    [TearDown]
    public void ResetSharedStore()
    {
        SharedAccountStore.Current = null;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = null;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Commits valid changes, skips unchanged coin balances, and tracks subsequent deltas.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NormalPurchaseCommitsAndSubsequentNonCoinSaveSkipsPrepareAsync()
    {
        var store = new FakeCoordinatedStore();
        var account = this.Player.Account!;
        store.CanonicalCoins[account.LoginName] = new(1000, 1000, 1000);
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));
        SharedAccountStore.Current = store;

        this.Package(1, Product(10, this.Thing(), price: 100));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);

        Assert.That(this.Views.TakeLog().FirstOrDefault(x => x.StartsWith("buy", StringComparison.Ordinal)), Is.EqualTo("buy Success"));
        Assert.That(store.CanonicalCoins[account.LoginName], Is.EqualTo(new CoinBalances(900, 1000, 1000)));
        Assert.That(account.WCoinC, Is.EqualTo(900));
        Assert.That(store.BeginCalls, Is.EqualTo(1));
        Assert.That(store.CommittedGids, Has.Count.EqualTo(1));
        Assert.That(store.Prepared, Is.Empty);

        // Save without coin change must not create a second 2PC prepared transaction.
        Assert.That(await this.Player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(store.BeginCalls, Is.EqualTo(1));

        // Next coin spend prepares only the incremental delta (-50, not -150).
        this.Package(2, Product(20, this.Thing(), price: 50));
        await this.Actions.BuyAsync(this.Player, 2, 20, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().FirstOrDefault(x => x.StartsWith("buy", StringComparison.Ordinal)), Is.EqualTo("buy Success"));
        Assert.That(store.CanonicalCoins[account.LoginName], Is.EqualTo(new CoinBalances(850, 1000, 1000)));
        Assert.That(store.BeginCalls, Is.EqualTo(2));
    }

    /// <summary>Insufficient shared balance, local conflicts, and already-committed local operations follow COIN-05.</summary>
    /// <param name="scenario">The COIN-05 branch under test.</param>
    /// <returns>The task.</returns>
    [TestCase("null_prepare")]
    [TestCase("conflict")]
    [TestCase("conflict_exception")]
    [TestCase("already_committed")]
    public async Task DecisionTableFollowsCoin05Async(string scenario)
    {
        var store = new FakeCoordinatedStore();
        var contextProxy = CreateContextProxy(this.Player.PersistenceContext);
        contextProxy.Hook = scenario switch
        {
            "conflict" => (_, _) => ValueTask.FromResult(AssetCommitStatus.Conflict),
            "conflict_exception" => (_, _) => throw new PersistenceConflictException("conflict"),
            "already_committed" => (_, _) => ValueTask.FromResult(AssetCommitStatus.AlreadyCommitted),
            _ => null,
        };
        var account = this.Player.Account!;
        store.CanonicalCoins[account.LoginName] = scenario == "null_prepare"
            ? new(10, 1000, 1000)
            : new(1000, 1000, 1000);
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));

        account.WCoinC = 900;
        SharedAccountStore.Current = store;

        using var _ = SetPlayerContext(this.Player, contextProxy.Proxy);
        var result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, this.Player, "s9").ConfigureAwait(false);

        switch (scenario)
        {
            case "null_prepare":
                Assert.That((result.Outcome, result.IsSaved, this.Player.SavesDisabled), Is.EqualTo((SharedCoinCommitOutcome.Refused, false, false)));
                Assert.That(contextProxy.SaveWithOpCalls, Is.Zero);
                break;
            case "conflict":
            case "conflict_exception":
                Assert.That((result.Outcome, result.IsSaved, this.Player.SavesDisabled), Is.EqualTo((SharedCoinCommitOutcome.Refused, false, false)));
                Assert.That(store.RolledBackGids, Has.Count.EqualTo(1));
                Assert.That(store.CommittedGids, Is.Empty);
                Assert.That(store.CanonicalCoins[account.LoginName].WCoinC, Is.EqualTo(1000));
                break;
            case "already_committed":
                Assert.That((result.Outcome, result.IsSaved, this.Player.SavesDisabled), Is.EqualTo((SharedCoinCommitOutcome.AlreadyCommitted, true, false)));
                Assert.That(store.RolledBackGids, Has.Count.EqualTo(1));
                Assert.That(contextProxy.AcceptedCommittedOperation, Is.True);
                break;
        }

        this.World.Logger.Errors.Clear();
    }

    /// <summary>Stops after Prepare and BEFORE the local AssetOperation record is written; recovery rolls back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopBetweenPrepareAndCommitBeforeLocalRecordRollsBackOnRecoveryAsync()
    {
        var store = new FakeCoordinatedStore();
        var contextProxy = CreateContextProxy(this.Player.PersistenceContext);
        contextProxy.Hook = (_, _) => throw new TimeoutException("lost connection before local commit");

        var account = this.Player.Account!;
        store.CanonicalCoins[account.LoginName] = new(1000, 1000, 1000);
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));
        SharedAccountStore.Current = store;

        account.WCoinC = 800;
        SharedCoinCommitResult result;
        using (SetPlayerContext(this.Player, contextProxy.Proxy))
        {
            result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, this.Player, "s9").ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
            Assert.That(result.IsSaved, Is.False);
            Assert.That(this.Player.SavesDisabled, Is.True);
            Assert.That(store.Prepared, Has.Count.EqualTo(1));
            Assert.That(store.CommittedGids, Is.Empty);
            Assert.That(store.RolledBackGids, Is.Empty);
            Assert.That(store.ActiveOperationLocks, Is.Empty, "Operation lock must be released on indeterminate failure.");
        });

        // No AssetOperation exists in local persistence -> RecoverAsync rolls back canonical coins.
        var report = await SharedCoinCoordinator.RecoverAsync(store, this.World.PersistenceContextProvider, "s9", this.World.LoggerFactory.CreateLogger("recovery")).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(report, Is.EqualTo(new SharedCoinRecoveryReport(true, 1, 0, 1, 0, 0)));
            Assert.That(store.Prepared, Is.Empty);
            Assert.That(store.RolledBackGids, Has.Count.EqualTo(1));
            Assert.That(store.CanonicalCoins[account.LoginName].WCoinC, Is.EqualTo(1000));
        });

        this.World.Logger.Errors.Clear();
    }

    /// <summary>Stops after Prepare and AFTER the local AssetOperation record is written; recovery commits.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopBetweenPrepareAndCommitAfterLocalRecordCommitsOnRecoveryAsync()
    {
        var store = new FakeCoordinatedStore { ThrowOnCommitPrepared = true };
        var account = this.Player.Account!;
        store.CanonicalCoins[account.LoginName] = new(1000, 1000, 1000);
        SharedCoinCoordinator.SetBaseline(account, CoinBalances.Of(account));
        SharedAccountStore.Current = store;

        account.WCoinC = 750;
        var result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, this.Player, "s9").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
            Assert.That(result.IsSaved, Is.False);
            Assert.That(this.Player.SavesDisabled, Is.True);
            Assert.That(store.Prepared, Has.Count.EqualTo(1));
            Assert.That(store.CommittedGids, Is.Empty);
            Assert.That(store.RolledBackGids, Is.Empty);
            Assert.That(store.ActiveOperationLocks, Is.Empty, "Operation lock must be released when canonical commit throws.");
        });

        store.ThrowOnCommitPrepared = false;
        var report = await SharedCoinCoordinator.RecoverAsync(store, this.World.PersistenceContextProvider, "s9", this.World.LoggerFactory.CreateLogger("recovery")).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(report, Is.EqualTo(new SharedCoinRecoveryReport(true, 1, 1, 0, 0, 0)));
            Assert.That(store.Prepared, Is.Empty);
            Assert.That(store.CommittedGids, Has.Count.EqualTo(1));
            Assert.That(store.CanonicalCoins[account.LoginName].WCoinC, Is.EqualTo(750));
        });

        this.World.Logger.Errors.Clear();
    }

    /// <summary>Verifies <see cref="SharedCoins.SaveAsync"/> returns <c>false</c> when refused safely and <c>null</c> when saves are blocked on indeterminate failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedCoinsSaveDistinguishesSafeRefusalFromIndeterminateBlockAsync()
    {
        var store = new FakeCoordinatedStore();
        var account = this.Player.Account!;
        store.CanonicalCoins[account.LoginName] = new(10, 1000, 1000);
        SharedAccountStore.Current = store;

        account.WCoinC = 900;
        var refused = await SharedCoins.Instance.SaveAsync(this.Player, () => throw new InvalidOperationException("must not call fallback save")).ConfigureAwait(false);
        Assert.That((refused, this.Player.SavesDisabled), Is.EqualTo(((bool?)false, false)));

        store.CanonicalCoins[account.LoginName] = new(1000, 1000, 1000);
        store.ThrowOnCommitPrepared = true;
        var unknown = await SharedCoins.Instance.SaveAsync(this.Player, () => throw new InvalidOperationException("must not call fallback save")).ConfigureAwait(false);
        Assert.That((unknown, this.Player.SavesDisabled), Is.EqualTo(((bool?)null, true)));

        this.World.Logger.Errors.Clear();
    }

    /// <summary>A concurrent recovery invocation cannot acquire the realm recovery lock and leaves prepared items untouched.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentRecoveriesSerializeViaRecoveryLockAsync()
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var cancellationToken = timeoutCts.Token;
        var store = new FakeCoordinatedStore();
        var opId = GuidV7.NewGuid();
        var gid = SharedCoinGid.Create(opId, "s9");
        store.SeedPrepared("alice", new(-100, 0, 0), gid, new(1000, 1000, 1000));

        var recoveryLockEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstAcquire = true;
        store.OnRecoveryLockAcquired = async () =>
        {
            if (firstAcquire)
            {
                firstAcquire = false;
                recoveryLockEntered.SetResult();
                await releaseFirst.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        };

        var firstRecovery = SharedCoinCoordinator.RecoverAsync(store, this.World.PersistenceContextProvider, "s9", cancellationToken: cancellationToken).AsTask();
        await recoveryLockEntered.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        var secondReport = await SharedCoinCoordinator.RecoverAsync(store, this.World.PersistenceContextProvider, "s9", cancellationToken: cancellationToken).ConfigureAwait(false);
        Assert.That(secondReport, Is.EqualTo(new SharedCoinRecoveryReport(false, 0, 0, 0, 0, 0)));
        Assert.That(store.Prepared.ContainsKey(gid), Is.True, "Second recovery must not touch prepared transactions while first holds the lock.");

        releaseFirst.SetResult();
        var firstReport = await firstRecovery.ConfigureAwait(false);
        Assert.That(firstReport, Is.EqualTo(new SharedCoinRecoveryReport(true, 1, 0, 1, 0, 0)));
        Assert.That(store.Prepared, Is.Empty);
    }

    /// <summary>An operation whose lock is held is left untouched while unlocked orphaned operations settle.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ActiveOperationWhoseLockIsHeldStaysUntouchedAsync()
    {
        var store = new FakeCoordinatedStore();
        var activeGid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        var orphanedGid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");

        store.SeedPrepared("alice", new(-100, 0, 0), activeGid, new(1000, 0, 0));
        store.SeedPrepared("bob", new(-50, 0, 0), orphanedGid, new(500, 0, 0));
        store.HeldOperationLocks.Add(SharedCoinGid.OperationLockKey(activeGid));

        var report = await SharedCoinCoordinator.RecoverAsync(store, this.World.PersistenceContextProvider, "s9").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(report, Is.EqualTo(new SharedCoinRecoveryReport(true, 2, 0, 1, 1, 0)));
            Assert.That(store.Prepared.ContainsKey(activeGid), Is.True);
            Assert.That(store.Prepared.ContainsKey(orphanedGid), Is.False);
            Assert.That(store.RolledBackGids, Is.EqualTo(new[] { orphanedGid }));
        });
    }

    /// <summary>If checking the local database throws during recovery, the prepared transaction remains pending.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RecoveryLeavesTransactionPreparedWhenLocalDatabaseThrowsAsync()
    {
        var store = new FakeCoordinatedStore();
        var gid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        store.SeedPrepared("alice", new(-25, 0, 0), gid, new(1000, 0, 0));

        var contextProxy = CreateContextProxy(this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration));
        contextProxy.GetOpThrows = true;
        var failingProvider = new SinglePlayerContextProvider(this.World.PersistenceContextProvider, contextProxy.Proxy);

        var report = await SharedCoinCoordinator.RecoverAsync(store, failingProvider, "s9").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(report, Is.EqualTo(new SharedCoinRecoveryReport(true, 1, 0, 0, 0, 1)));
            Assert.That(store.Prepared.ContainsKey(gid), Is.True);
            Assert.That(store.CommittedGids, Is.Empty);
            Assert.That(store.RolledBackGids, Is.Empty);
        });
    }

    private static IDisposable SetPlayerContext(Player player, IPlayerContext replacement)
    {
        var property = typeof(Player).GetProperty(nameof(Player.PersistenceContext))!;
        var original = player.PersistenceContext;
        property.SetValue(player, replacement);
        return new RestoreAction(() => property.SetValue(player, original));
    }

    private static FailingPlayerContextProxy CreateContextProxy(IPlayerContext inner)
    {
        var proxy = System.Reflection.DispatchProxy.Create<IPlayerContext, FailingPlayerContextProxy>();
        var typed = (FailingPlayerContextProxy)(object)proxy;
        typed.Inner = inner;
        return typed;
    }

    private sealed class RestoreAction(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private class FailingPlayerContextProxy : System.Reflection.DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        public IPlayerContext Proxy => (IPlayerContext)(object)this;

        public Func<AssetOperationRequest, CancellationToken, ValueTask<AssetCommitStatus>>? Hook { get; set; }

        public bool GetOpThrows { get; set; }

        public int SaveWithOpCalls { get; private set; }

        public bool AcceptedCommittedOperation { get; private set; }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
            {
                this.SaveWithOpCalls++;
                if (this.Hook is not null)
                {
                    return this.Hook((AssetOperationRequest)args![0]!, (CancellationToken)args[1]!);
                }
            }
            else if (targetMethod.Name == nameof(IPlayerContext.AcceptChangesOfCommittedOperation))
            {
                this.AcceptedCommittedOperation = true;
            }
            else if (targetMethod.Name == nameof(IPlayerContext.GetAssetOperationAsync) && this.GetOpThrows)
            {
                throw new InvalidOperationException("Local database unreachable.");
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }

    private sealed class SinglePlayerContextProvider(IPersistenceContextProvider inner, IPlayerContext playerContext) : IPersistenceContextProvider
    {
        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => playerContext;

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    private sealed class FakeCoordinatedStore : ICoordinatedSharedCoinStore
    {
        private readonly Lock _gate = new();
        private int _recoveryHeld;

        public Dictionary<string, CoinBalances> CanonicalCoins { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, (string Login, CoinBalances Delta, CoinBalances Before)> Prepared { get; } = new(StringComparer.Ordinal);

        public HashSet<long> ActiveOperationLocks { get; } = [];

        public HashSet<long> HeldOperationLocks { get; } = [];

        public List<string> CommittedGids { get; } = [];

        public List<string> RolledBackGids { get; } = [];

        public int BeginCalls { get; private set; }

        public bool ThrowOnCommitPrepared { get; set; }

        public Func<Task>? OnRecoveryLockAcquired { get; set; }

        public void SeedPrepared(string login, CoinBalances delta, string gid, CoinBalances before)
        {
            this.CanonicalCoins[login] = new(before.WCoinC + delta.WCoinC, before.WCoinP + delta.WCoinP, before.GoblinPoints + delta.GoblinPoints);
            this.Prepared[gid] = (login, delta, before);
        }

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(
            string loginName,
            CoinBalances change,
            string gid,
            long operationLockKey,
            CancellationToken cancellationToken = default)
        {
            this.BeginCalls++;
            if (!this.CanonicalCoins.TryGetValue(loginName, out var before))
            {
                return new((PreparedCoinTransaction?)null);
            }

            var after = new CoinBalances(before.WCoinC + change.WCoinC, before.WCoinP + change.WCoinP, before.GoblinPoints + change.GoblinPoints);
            if (after.WCoinC < 0 || after.WCoinP < 0 || after.GoblinPoints < 0)
            {
                return new((PreparedCoinTransaction?)null);
            }

            lock (this._gate)
            {
                this.ActiveOperationLocks.Add(operationLockKey);
            }

            this.Prepared[gid] = (loginName, change, before);
            var tx = new PreparedCoinTransaction(gid, before, after, new ReleaseAction(() =>
            {
                lock (this._gate)
                {
                    this.ActiveOperationLocks.Remove(operationLockKey);
                }
            }));
            return new(tx);
        }

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this.ThrowOnCommitPrepared)
            {
                throw new InvalidOperationException("Canonical commit failed.");
            }

            if (this.Prepared.Remove(gid, out var entry))
            {
                this.CanonicalCoins[entry.Login] = new(
                    entry.Before.WCoinC + entry.Delta.WCoinC,
                    entry.Before.WCoinP + entry.Delta.WCoinP,
                    entry.Before.GoblinPoints + entry.Delta.GoblinPoints);
                this.CommittedGids.Add(gid);
            }

            return default;
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this.Prepared.Remove(gid, out var entry))
            {
                this.CanonicalCoins[entry.Login] = entry.Before;
                this.RolledBackGids.Add(gid);
            }

            return default;
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => new(this.Prepared.Keys.Where(x => x.StartsWith($"hnmo:{realmId}:", StringComparison.Ordinal)).ToList());

        public async ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref this._recoveryHeld, 1, 0) != 0)
            {
                return null;
            }

            if (this.OnRecoveryLockAcquired is not null)
            {
                await this.OnRecoveryLockAcquired().ConfigureAwait(false);
            }

            return new ReleaseAction(() => Volatile.Write(ref this._recoveryHeld, 0));
        }

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
        {
            lock (this._gate)
            {
                if (this.HeldOperationLocks.Contains(operationLockKey) || !this.ActiveOperationLocks.Add(operationLockKey))
                {
                    return new((IAsyncDisposable?)null);
                }

                return new(new ReleaseAction(() =>
                {
                    lock (this._gate)
                    {
                        this.ActiveOperationLocks.Remove(operationLockKey);
                    }
                }));
            }
        }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => new((SharedAccount?)null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => new((CoinBalances?)null);

        private sealed class ReleaseAction(Action release) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                release();
                return default;
            }
        }
    }
}
