// <copyright file="Batch54FollowUpBTests.cs" company="HNMO">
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

/// <summary>Deterministic tests for Batch #54 Group 1 follow-up Track F1B (Points 1, 2, and 5).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54FollowUpBTests
{
    private ISharedAccountStore? _previousStore;
    private Func<ICoordinatedSharedCoinStore, IPersistenceContextProvider, string, ILogger, Task>? _previousTrigger;
    private string? _previousRealmEnv;

    /// <summary>Snapshots global state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        this._previousTrigger = SharedCoinCoordinator.IndeterminateRecoveryTrigger;
        this._previousRealmEnv = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) => Task.CompletedTask;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Restores global state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = this._previousTrigger;
        PendingCoinSaveGuard.ClearAll();
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, this._previousRealmEnv);
    }

    /// <summary>Point 1: Two processes without HNMO_REALM_ID receive distinct owner identifiers so they never count as one.</summary>
    [Test]
    public void Point1_TwoProcessesWithoutRealmIdProduceDistinctOwners()
    {
        var procA = ActiveCrossSeasonSession.ResolveOwnerSeason(null, static _ => null, "s6", processToken: "aaaa1111");
        var procB = ActiveCrossSeasonSession.ResolveOwnerSeason(null, static _ => null, "s6", processToken: "bbbb2222");
        var explicitA = ActiveCrossSeasonSession.ResolveOwnerSeason("s9", static _ => null, "s6", processToken: "aaaa1111");
        var explicitB = ActiveCrossSeasonSession.ResolveOwnerSeason(null, key => key == SharedCoinRealm.EnvironmentVariableName ? "S9" : null, "s6", processToken: "bbbb2222");

        Assert.Multiple(() =>
        {
            Assert.That(procA, Is.Not.EqualTo(procB));
            Assert.That(procA, Does.StartWith("s6-"));
            Assert.That(procB, Does.StartWith("s6-"));
            Assert.That(explicitA, Is.EqualTo("s9"));
            Assert.That(explicitB, Is.EqualTo("s9"));
        });
    }

    /// <summary>Point 1: Cross-season session marks expire after a hard stop, support heartbeat renewal, clean up dead marks, and compare case-insensitively.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point1_CrossSeasonLeaseExpiryRenewalCleanupAndCaseInsensitivityAsync()
    {
        var store = new InMemorySharedAccountStore { CrossSeasonLeaseDuration = TimeSpan.FromMinutes(2) };
        var t0 = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("Alice", "S9", 1, t0).ConfigureAwait(false)).Acquired, Is.True);

        // Heartbeat keeps the session alive past the original deadline.
        await store.RenewCrossSeasonSessionAsync("ALICE", "s9", 1, t0.AddMinutes(1)).ConfigureAwait(false);
        var blocked = await store.TryAcquireCrossSeasonSessionAsync("alice", "classic", 1, t0.AddMinutes(2.5)).ConfigureAwait(false);
        Assert.That(blocked.Acquired, Is.False);
        Assert.That(blocked.ExistingSession?.Season, Is.EqualTo("S9"));

        // After lease expires without renewal, another season can take over cleanly.
        var takenOver = await store.TryAcquireCrossSeasonSessionAsync("ALICE", "CLASSIC", 2, t0.AddMinutes(3.5)).ConfigureAwait(false);
        Assert.That(takenOver.Acquired, Is.True);

        // Cleanup removes expired marks left behind by stopped servers.
        var cleaned = await store.CleanupExpiredCrossSeasonSessionsAsync(t0.AddMinutes(4)).ConfigureAwait(false);
        Assert.That(cleaned, Is.EqualTo(1));
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("alice", "s9", 1, t0.AddMinutes(5)).ConfigureAwait(false)).Acquired, Is.True);
    }

    /// <summary>Point 2: Real login continues refusing across restarts and beyond 2 minutes until the shared database prepared transaction is settled.</summary>
    /// <param name="language">The account language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Point2_RealLoginWaitsForSharedDbPreparedTxAfterRestartAndPastTwoMinutesAsync(string language)
    {
        var world = new PlayerWorld();
        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        var store = new InMemorySharedAccountStore();
        const string loginName = "durable54";
        const string password = "Password54!";
        store.UpsertAccount(new SharedAccount(
            loginName,
            BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            "123456",
            "d@x.io",
            AccountState.Normal,
            language,
            null,
            new CoinBalances(500, 0, 0)));
        SharedAccountStore.Current = store;

        var (player1, _) = await world.EnterAsync().ConfigureAwait(false);
        player1.Account!.LoginName = loginName;
        player1.Account.LanguageIsoCode = language;
        SharedCoinCoordinator.SetBaseline(player1.Account, new CoinBalances(500, 0, 0));
        player1.Account.WCoinC = 400;

        var proxy = CreateContextProxy(player1.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = false;
        proxy.SaveHook = (_, _) => throw new TimeoutException("lost connection mid-commit");

        using (SetPlayerContext(player1, proxy.Proxy))
        {
            var result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player1, "s9").ConfigureAwait(false);
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
        }

        // Simulate process restart / different season (in-memory guard gone) AND 10 minutes elapsed (past 2-minute wait).
        PendingCoinSaveGuard.ClearAll();
        world.Clock.Advance(TimeSpan.FromMinutes(10).TotalMilliseconds);

        Assert.That(await store.HasPendingPreparedTransactionAsync(loginName.ToUpperInvariant()).ConfigureAwait(false), Is.True);

        var (reloginBlocked, viewsBlocked) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(reloginBlocked, loginName, password).ConfigureAwait(false);
        var blockedLog = viewsBlocked.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(blockedLog, Does.Contain($"login {LoginResult.TemporaryBlocked}"));
            if (language == "vi")
            {
                Assert.That(blockedLog.Any(x => x.Contains("kiểm tra", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", blockedLog));
            }
            else
            {
                Assert.That(blockedLog.Any(x => x.Contains("still being checked", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", blockedLog));
            }
        });

        // Once recovery settles the prepared transaction in the shared store, real login succeeds immediately.
        var report = await SharedCoinCoordinator.RecoverAsync(store, world.PersistenceContextProvider, "s9").ConfigureAwait(false);
        Assert.That(report.RolledBackCount, Is.EqualTo(1));
        Assert.That(await store.HasPendingPreparedTransactionAsync(loginName).ConfigureAwait(false), Is.False);

        var (reloginOk, viewsOk) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(reloginOk, loginName, password).ConfigureAwait(false);
        Assert.That(viewsOk.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));

        await player1.DisposeAsync().ConfigureAwait(false);
        await reloginBlocked.DisposeAsync().ConfigureAwait(false);
        await reloginOk.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Point 5: When rollback of a prepared transaction fails after a pre-commit failure, treat it as indeterminate, block saves, guard relogin, and trigger recovery.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point5_RollbackFailureOnPreCommitIsTreatedAsIndeterminateAndTriggersRecoveryAsync()
    {
        var world = new PlayerWorld();
        var innerStore = new InMemorySharedAccountStore();
        var store = new RollbackThrowingStore(innerStore);
        var triggered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, realm, _) =>
        {
            triggered.TrySetResult(realm);
            return Task.CompletedTask;
        };

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        var account = player.Account!;
        account.LoginName = "rb_fail_54";
        account.WCoinC = 1000;
        innerStore.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "r@x.io", AccountState.Normal, "en", null, new CoinBalances(1000, 0, 0)));
        SharedCoinCoordinator.SetBaseline(account, new CoinBalances(1000, 0, 0));
        account.WCoinC = 850;

        var proxy = CreateContextProxy(player.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = true;
        proxy.SaveHook = (_, _) => throw new InvalidOperationException("pre-commit error");

        SharedCoinCommitResult result;
        using (SetPlayerContext(player, proxy.Proxy))
        {
            result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9").ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
            Assert.That(result.IsSaved, Is.False);
            Assert.That(player.SavesDisabled, Is.True);
            Assert.That(PendingCoinSaveGuard.TryGetRemainingWait(account.LoginName, world.Clock.UtcNow, out _), Is.True);
            Assert.That(triggered.Task.IsCompleted, Is.True);
        });
        Assert.That(await innerStore.HasPendingPreparedTransactionAsync(account.LoginName).ConfigureAwait(false), Is.True);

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
        return typed;
    }

    private sealed class RestoreAction(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class RollbackThrowingStore(InMemorySharedAccountStore inner) : ICoordinatedSharedCoinStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default) => inner.CommitPreparedAsync(gid, cancellationToken);

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => throw new TimeoutException("rollback lost connection");

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    private class ContextProxy : DispatchProxy
    {
        public IPlayerContext Inner { get; set; } = null!;

        public IPlayerContext Proxy => (IPlayerContext)(object)this;

        public bool LastSaveFailedBeforeCommitValue { get; set; }

        public Func<AssetOperationRequest, CancellationToken, ValueTask<AssetCommitStatus>>? SaveHook { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == "get_LastSaveFailedBeforeCommit")
            {
                return this.LastSaveFailedBeforeCommitValue;
            }

            if (targetMethod.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync) && this.SaveHook is not null)
            {
                return this.SaveHook((AssetOperationRequest)args![0]!, (CancellationToken)args[1]!);
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }
}
