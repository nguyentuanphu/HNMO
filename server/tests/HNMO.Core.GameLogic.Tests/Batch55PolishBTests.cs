// <copyright file="Batch55PolishBTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Tests for Batch #55 polish Track P2 (Notes 1, 2, and 4): remaining pending wait time via real login, non-cancellable coordinator rollbacks, and heartbeat cleanup.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch55PolishBTests
{
    private ISharedAccountStore? _previousStore;
    private Func<ICoordinatedSharedCoinStore, IPersistenceContextProvider, string, ILogger, Task>? _previousTrigger;
    private TimeSpan _previousWaitDuration;

    /// <summary>Snapshots global state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        this._previousTrigger = SharedCoinCoordinator.IndeterminateRecoveryTrigger;
        this._previousWaitDuration = PendingCoinSaveGuard.WaitDuration;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) => Task.CompletedTask;
        PendingCoinSaveGuard.WaitDuration = TimeSpan.FromSeconds(120);
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Restores global state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = this._previousTrigger;
        PendingCoinSaveGuard.WaitDuration = this._previousWaitDuration;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Note 2: real login shows the real remaining wait time from the local guard when an open prepared tx exists (not hardcoded 120 s).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note2_RealLoginShowsActualRemainingSecondsWithLocalGuardAsync()
    {
        var world = new PlayerWorld();
        const string loginName = "waitreal55";
        const string password = "Password55!";
        var store = new PendingTimestampStore(
            new SharedAccount(
                loginName,
                BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
                "123456",
                "w@x.io",
                AccountState.Normal,
                "en",
                null,
                new CoinBalances(100, 0, 0)),
            oldestCreatedUtc: null);
        SharedAccountStore.Current = store;

        PendingCoinSaveGuard.RecordPending(loginName, "s9", "hnmo:s9:0123456789abcdef0123456789abcdef", world.Clock.UtcNow, TimeSpan.FromSeconds(120));
        world.Clock.Advance(TimeSpan.FromSeconds(83).TotalMilliseconds);

        var (player, views) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, loginName, password).ConfigureAwait(false);
        var log = views.TakeLog();

        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain($"login {LoginResult.TemporaryBlocked}"));
            Assert.That(log.Any(x => x.Contains("37", StringComparison.Ordinal)), Is.True, string.Join(" | ", log));
            Assert.That(log.Any(x => x.Contains("120", StringComparison.Ordinal)), Is.False, string.Join(" | ", log));
        });

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Note 2: real login shows the real remaining wait time derived from the shared store's oldest prepared tx timestamp when no local guard exists.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note2_RealLoginShowsActualRemainingSecondsFromSharedStoreTimestampAsync()
    {
        var world = new PlayerWorld();
        const string loginName = "waitremote55";
        const string password = "Password55!";
        var createdUtc = world.Clock.UtcNow - TimeSpan.FromSeconds(83);
        var store = new PendingTimestampStore(
            new SharedAccount(
                loginName,
                BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
                "123456",
                "wr@x.io",
                AccountState.Normal,
                "en",
                null,
                new CoinBalances(100, 0, 0)),
            oldestCreatedUtc: createdUtc);
        SharedAccountStore.Current = store;

        var (player, views) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, loginName, password).ConfigureAwait(false);
        var log = views.TakeLog();

        Assert.Multiple(() =>
        {
            Assert.That(log, Does.Contain($"login {LoginResult.TemporaryBlocked}"));
            Assert.That(log.Any(x => x.Contains("37", StringComparison.Ordinal)), Is.True, string.Join(" | ", log));
            Assert.That(log.Any(x => x.Contains("120", StringComparison.Ordinal)), Is.False, string.Join(" | ", log));
        });

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Note 4: all rollback paths inside <see cref="SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync"/> pass <see cref="CancellationToken.None"/>.</summary>
    /// <param name="scenario">The local save outcome triggering rollback.</param>
    /// <returns>The task.</returns>
    [TestCase("conflict")]
    [TestCase("precommit-error")]
    [TestCase("already-committed")]
    [TestCase("refused")]
    public async Task Note4_RollbackAlwaysUsesNonCancellableTokenAsync(string scenario)
    {
        var world = new PlayerWorld();
        var innerStore = new InMemorySharedAccountStore();
        var recordingStore = new RecordingRollbackStore(innerStore);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        var account = player.Account!;
        account.LoginName = $"rb_ct_{scenario}";
        account.WCoinC = 500;
        innerStore.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "c@x.io", AccountState.Normal, "en", null, new CoinBalances(500, 0, 0)));
        SharedCoinCoordinator.SetBaseline(account, new CoinBalances(500, 0, 0));
        account.WCoinC = 450;

        using var cts = new CancellationTokenSource();
        var proxy = CreateContextProxy(player.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = scenario == "precommit-error";
        proxy.SaveHook = (_, _) =>
        {
            // Cancel caller token right before returning/throwing so a forwarded token would abort rollback.
            cts.Cancel();
            return scenario switch
            {
                "conflict" => throw new PersistenceConflictException("conflict"),
                "precommit-error" => throw new InvalidOperationException("pre-commit boom"),
                "already-committed" => AssetCommitStatus.AlreadyCommitted,
                "refused" => AssetCommitStatus.Refused,
                _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
            };
        };

        using (SetPlayerContext(player, proxy.Proxy))
        {
            _ = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(recordingStore, player, "s9", cts.Token).ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(recordingStore.RollbackTokens, Has.Count.EqualTo(1));
            Assert.That(recordingStore.RollbackTokens[0].CanBeCanceled, Is.False);
            Assert.That(recordingStore.RollbackTokens[0].IsCancellationRequested, Is.False);
        });

        await player.DisposeAsync().ConfigureAwait(false);
    }

    private static async Task<(Player Player, PlayerViews Views)> ConnectAsync(PlayerWorld world)
    {
        var views = new PlayerViews();
        var player = new Player(world, views, world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private static IDisposable SetPlayerContext(Player player, IPlayerContext replacement)
    {
        var property = typeof(Player).GetProperty(nameof(Player.PersistenceContext))!;
        var original = player.PersistenceContext;
        property.SetValue(player, replacement);
        return new RestoreAction(() => property.SetValue(player, original));
    }

    private static ContextProxy CreateContextProxy(IPlayerContext inner)
    {
        var proxy = DispatchProxy.Create<IPlayerContext, ContextProxy>();
        var typed = (ContextProxy)(object)proxy;
        typed.Inner = inner;
        typed.Proxy = proxy;
        return typed;
    }

    private sealed class PendingTimestampStore(SharedAccount account, DateTime? oldestCreatedUtc) : ISharedAccountStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => new(string.Equals(loginName, account.LoginName, StringComparison.OrdinalIgnoreCase) ? account : null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => new((CoinBalances?)null);

        public ValueTask<bool> HasPendingPreparedTransactionAsync(string loginName, CancellationToken cancellationToken = default)
            => new(string.Equals(loginName, account.LoginName, StringComparison.OrdinalIgnoreCase));

        public ValueTask<DateTime?> GetOldestPendingPreparedTransactionUtcAsync(string loginName, CancellationToken cancellationToken = default)
            => new(string.Equals(loginName, account.LoginName, StringComparison.OrdinalIgnoreCase) ? oldestCreatedUtc : null);
    }

    private sealed class RecordingRollbackStore(ICoordinatedSharedCoinStore inner) : ICoordinatedSharedCoinStore
    {
        public List<CancellationToken> RollbackTokens { get; } = [];

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => inner.CommitPreparedAsync(gid, cancellationToken);

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            this.RollbackTokens.Add(cancellationToken);
            return inner.RollbackPreparedAsync(gid, cancellationToken);
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IReadOnlyList<string>> ListOtherRealmPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.ListOtherRealmPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    private sealed class RestoreAction(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private class ContextProxy : DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        public IPlayerContext Proxy { get; set; } = null!;

        public bool LastSaveFailedBeforeCommitValue { get; set; }

        public Func<AssetOperationRequest, CancellationToken, AssetCommitStatus>? SaveHook { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null)
            {
                return null;
            }

            if (targetMethod.Name == $"get_{nameof(IContext.LastSaveFailedBeforeCommit)}")
            {
                return this.LastSaveFailedBeforeCommitValue;
            }

            if (targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync) && this.SaveHook is not null)
            {
                var status = this.SaveHook((AssetOperationRequest)args![0]!, (CancellationToken)args[1]!);
                return new ValueTask<AssetCommitStatus>(status);
            }

            if (targetMethod.Name == nameof(IPlayerContext.AcceptChangesOfCommittedOperation))
            {
                return null;
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }
}
