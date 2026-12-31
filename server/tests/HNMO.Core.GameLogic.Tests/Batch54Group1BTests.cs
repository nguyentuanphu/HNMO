// <copyright file="Batch54Group1BTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Deterministic tests for Batch #54 Group 1B (Items 4, 5, 6, and 7).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54Group1BTests
{
    private ISharedAccountStore? _previousStore;
    private Func<ICoordinatedSharedCoinStore, IPersistenceContextProvider, string, ILogger, Task>? _previousTrigger;
    private TimeSpan _previousWait;
    private string? _previousRealmEnv;

    /// <summary>Snapshots global shared state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        this._previousTrigger = SharedCoinCoordinator.IndeterminateRecoveryTrigger;
        this._previousWait = PendingCoinSaveGuard.WaitDuration;
        this._previousRealmEnv = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) => Task.CompletedTask;
        PendingCoinSaveGuard.ClearAll();
    }

    /// <summary>Restores global shared state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = this._previousTrigger;
        PendingCoinSaveGuard.WaitDuration = this._previousWait;
        PendingCoinSaveGuard.ClearAll();
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, this._previousRealmEnv);
    }

    /// <summary>Item 4: After an indeterminate save, relogin is blocked with clear EN and VI messages until settled or wait expires.</summary>
    /// <param name="language">The account language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Item4_IndeterminateSaveBlocksReloginWithLocalizedMessageUntilSettledOrWaitExpiresAsync(string language)
    {
        var world = new PlayerWorld();
        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        var store = new InMemorySharedAccountStore();
        const string loginName = "indet54";
        const string password = "Password54!";
        store.UpsertAccount(new SharedAccount(
            loginName,
            BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            "123456",
            "i@x.io",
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

        SharedCoinCommitResult result;
        using (SetPlayerContext(player1, proxy.Proxy))
        {
            result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player1, "s9").ConfigureAwait(false);
        }

        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
        Assert.That(player1.SavesDisabled, Is.True);

        // Immediate relogin must be refused with a clear EN/VI message.
        var (relogin1, views1) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(relogin1, loginName, password).ConfigureAwait(false);
        var log1 = views1.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(log1, Does.Contain($"login {LoginResult.TemporaryBlocked}"));
            if (language == "vi")
            {
                Assert.That(log1.Any(x => x.Contains("kiểm tra", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", log1));
            }
            else
            {
                Assert.That(log1.Any(x => x.Contains("still being checked", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", log1));
            }
        });

        // Recovery settles the open transaction -> relogin is allowed immediately.
        var report = await SharedCoinCoordinator.RecoverAsync(store, world.PersistenceContextProvider, "s9").ConfigureAwait(false);
        Assert.That(report.RolledBackCount, Is.EqualTo(1));

        var (relogin2, views2) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(relogin2, loginName, password).ConfigureAwait(false);
        Assert.That(views2.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));

        // Also verify wait-duration expiry unblocks even when no recovery settles it.
        PendingCoinSaveGuard.RecordPending(loginName, "s9", gid: null, world.Clock.UtcNow, TimeSpan.FromSeconds(10));
        var (relogin3, views3) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(relogin3, loginName, password).ConfigureAwait(false);
        Assert.That(views3.TakeLog(), Does.Contain($"login {LoginResult.TemporaryBlocked}"));

        world.Clock.Advance(10_000);
        var (relogin4, views4) = await ConnectAsync(world).ConfigureAwait(false);
        await new LoginAction().LoginAsync(relogin4, loginName, password).ConfigureAwait(false);
        Assert.That(views4.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));

        await player1.DisposeAsync().ConfigureAwait(false);
        await relogin1.DisposeAsync().ConfigureAwait(false);
        await relogin2.DisposeAsync().ConfigureAwait(false);
        await relogin3.DisposeAsync().ConfigureAwait(false);
        await relogin4.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 4: A non-coin unknown save outcome via Player's UnknownSaveOutcome hook blocks relogin until wait expires.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item4_NonCoinUnknownSaveOutcomeBlocksReloginUntilWaitExpiresAsync()
    {
        var world = new PlayerWorld();
        const string loginName = "noncoin54";
        const string password = "Password54!";
        await SeedLocalAccountAsync(world, loginName, password).ConfigureAwait(false);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        var persistence = GetPersistence(player);
        var triggerHook = (Action)persistence.GetType().GetProperty("UnknownSaveOutcome", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(persistence)!;
        triggerHook();

        Assert.That(PendingCoinSaveGuard.TryGetRemainingWait(loginName, world.Clock.UtcNow, out var remaining), Is.True);
        Assert.That(remaining, Is.GreaterThan(TimeSpan.Zero));

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 5: A failure confirmed before commit rolls back the prepared change, keeps the player online, and does not trigger recovery.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_PreCommitFailureRollsBackPreparedAndKeepsPlayerOnlineAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        var recoveryCalls = 0;
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, _, _) =>
        {
            recoveryCalls++;
            return Task.CompletedTask;
        };

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        var account = player.Account!;
        account.LoginName = "precommit54";
        account.WCoinC = 1000;
        store.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "p@x.io", AccountState.Normal, "en", null, new CoinBalances(1000, 0, 0)));
        SharedCoinCoordinator.SetBaseline(account, new CoinBalances(1000, 0, 0));
        SharedAccountStore.Current = store;

        account.WCoinC = 850;
        var proxy = CreateContextProxy(player.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = true;
        proxy.SaveHook = (_, _) => throw new InvalidOperationException("connection refused before commit");

        SharedCoinCommitResult result;
        using (SetPlayerContext(player, proxy.Proxy))
        {
            result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9").ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
            Assert.That(result.IsSaved, Is.False);
            Assert.That(player.SavesDisabled, Is.False, "Player must stay online after a confirmed pre-commit failure.");
            Assert.That(recoveryCalls, Is.Zero, "Recovery must not fire for a confirmed pre-commit failure.");
            Assert.That(PendingCoinSaveGuard.TryGetRemainingWait(account.LoginName, world.Clock.UtcNow, out _), Is.False);
        });

        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That((await store.FindAsync(account.LoginName).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(1000));

        // SharedCoins.SaveAsync must return false (not null) so PlayerPersistence keeps saves enabled.
        bool? wrapperOutcome;
        using (SetPlayerContext(player, proxy.Proxy))
        {
            wrapperOutcome = await SharedCoins.Instance.SaveAsync(player, () => throw new InvalidOperationException("must not fallback")).ConfigureAwait(false);
        }

        Assert.That(wrapperOutcome, Is.EqualTo((bool?)false));
        Assert.That(player.SavesDisabled, Is.False);

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 5: Cancellation confirmed before commit rolls back prepared state and keeps saves enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item5_PreCommitCancellationRollsBackPreparedAndKeepsPlayerOnlineAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        var account = player.Account!;
        account.LoginName = "precancel54";
        account.WCoinC = 500;
        store.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "c@x.io", AccountState.Normal, "en", null, new CoinBalances(500, 0, 0)));
        SharedCoinCoordinator.SetBaseline(account, new CoinBalances(500, 0, 0));
        account.WCoinC = 400;

        using var cts = new CancellationTokenSource();
        var proxy = CreateContextProxy(player.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = true;
        proxy.SaveHook = (_, ct) =>
        {
            cts.Cancel();
            throw new OperationCanceledException(ct);
        };

        using (SetPlayerContext(player, proxy.Proxy))
        {
            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9", cts.Token).ConfigureAwait(false));
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.SavesDisabled, Is.False);
            Assert.That(PendingCoinSaveGuard.TryGetRemainingWait(account.LoginName, world.Clock.UtcNow, out _), Is.False);
        });
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That((await store.FindAsync(account.LoginName).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(500));

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 6: Indeterminate outcomes trigger immediate recovery after the operation lock has been released.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_IndeterminateOutcomeTriggersImmediateRecoveryAfterLockReleaseAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        var triggered = new TaskCompletionSource<SharedCoinRecoveryReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = async (s, p, r, l) =>
        {
            var report = await SharedCoinCoordinator.RecoverAsync(s, p, r, l).ConfigureAwait(false);
            triggered.TrySetResult(report);
        };

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        var account = player.Account!;
        account.LoginName = "recovernow54";
        account.WCoinC = 1000;
        store.UpsertAccount(new SharedAccount(account.LoginName, "h", "s", "r@x.io", AccountState.Normal, "en", null, new CoinBalances(1000, 0, 0)));
        SharedCoinCoordinator.SetBaseline(account, new CoinBalances(1000, 0, 0));
        account.WCoinC = 900;

        var proxy = CreateContextProxy(player.PersistenceContext);
        proxy.LastSaveFailedBeforeCommitValue = false;
        proxy.SaveHook = (_, _) => throw new TimeoutException("lost response");

        SharedCoinCommitResult result;
        using (SetPlayerContext(player, proxy.Proxy))
        {
            result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9").ConfigureAwait(false);
        }

        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate));
        var report = await triggered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(report.LockAcquired, Is.True);
            Assert.That(report.RolledBackCount, Is.EqualTo(1));
            Assert.That(report.SkippedActiveCount, Is.Zero, "Operation lock must already be released when immediate recovery runs.");
            Assert.That(PendingCoinSaveGuard.TryGetRemainingWait(account.LoginName, world.Clock.UtcNow, out _), Is.False);
        });

        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 6: Periodic recovery settles orphaned transactions and stops cleanly on cancellation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_PeriodicRecoverySettlesAndStopsCleanlyAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount("periodic54", "h", "s", "p@x.io", AccountState.Normal, "en", null, new CoinBalances(300, 0, 0)));
        var gid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        await using (await store.BeginPreparedCoinChangeAsync("periodic54", new CoinBalances(-50, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false))
        {
            // Release operation lock while leaving tx prepared to simulate a crashed process.
        }

        using var cts = new CancellationTokenSource();
        var loop = SharedCoinCoordinator.RunPeriodicRecoveryAsync(
            store,
            world.PersistenceContextProvider,
            "s9",
            TimeSpan.FromMilliseconds(20),
            null,
            cts.Token);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while ((await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false)).Count > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15).ConfigureAwait(false);
        }

        await cts.CancelAsync().ConfigureAwait(false);
        await loop.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That((await store.FindAsync("periodic54").ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(300));
    }

    /// <summary>Item 6: Open transactions from another season are left untouched while being surfaced and logged to the host.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item6_RecoveryLeavesOtherSeasonTransactionsUntouchedAndLogsVisibilityAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        var logger = new CapturingLogger();
        store.UpsertAccount(new SharedAccount("multi54", "h", "s", "m@x.io", AccountState.Normal, "en", null, new CoinBalances(500, 0, 0)));

        var ownGid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        var otherGid = SharedCoinGid.Create(GuidV7.NewGuid(), "classic");
        await using (await store.BeginPreparedCoinChangeAsync("multi54", new CoinBalances(-100, 0, 0), ownGid, SharedCoinGid.OperationLockKey(ownGid)).ConfigureAwait(false))
        await using (await store.BeginPreparedCoinChangeAsync("multi54", new CoinBalances(-50, 0, 0), otherGid, SharedCoinGid.OperationLockKey(otherGid)).ConfigureAwait(false))
        {
        }

        var report = await SharedCoinCoordinator.RecoverAsync(store, world.PersistenceContextProvider, "s9", logger).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(report, Is.EqualTo(new SharedCoinRecoveryReport(true, 1, 0, 1, 0, 0, 1)));
            Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains(otherGid, StringComparison.Ordinal)), Is.True);
        });
        Assert.That(await store.ListPreparedTransactionsAsync("s9").ConfigureAwait(false), Is.Empty);
        Assert.That(await store.ListPreparedTransactionsAsync("classic").ConfigureAwait(false), Is.EqualTo(new[] { otherGid }));
    }

    /// <summary>Item 7: When allowed (default), two seasons keep shared coins exact without lost/double changes and grant account rewards once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item7_AllowedCrossSeasonKeepsCoinsExactAndGrantsAccountRewardOnceAsync()
    {
        Assert.That(LoginRules.Instance.AllowSameAccountAcrossSeasons, Is.True);

        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        const string loginName = "both54";
        store.UpsertAccount(new SharedAccount(loginName, "h", "s", "b@x.io", AccountState.Normal, "en", null, new CoinBalances(1000, 0, 0)));

        var (seasonA, _) = await world.EnterAsync().ConfigureAwait(false);
        var (seasonB, _) = await world.EnterAsync().ConfigureAwait(false);
        seasonA.Account!.LoginName = loginName;
        seasonB.Account!.LoginName = loginName;
        seasonA.Account.WCoinC = 1000;
        seasonB.Account.WCoinC = 1000;
        SharedCoinCoordinator.SetBaseline(seasonA.Account, new CoinBalances(1000, 0, 0));
        SharedCoinCoordinator.SetBaseline(seasonB.Account, new CoinBalances(1000, 0, 0));

        seasonA.Account.WCoinC = 850;
        var resA = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, seasonA, "s9").ConfigureAwait(false);
        Assert.That(resA.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));

        seasonB.Account.WCoinC = 700;
        var resB = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, seasonB, "classic").ConfigureAwait(false);
        Assert.That(resB.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));

        // 1000 - 150 (s9) - 300 (classic) = 550 exact.
        Assert.That((await store.FindAsync(loginName).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(550));

        // Attempting to spend 600 more from season A must be refused against canonical 550.
        seasonA.Account.WCoinC = 250;
        var refused = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, seasonA, "s9").ConfigureAwait(false);
        Assert.That(refused.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Refused));
        Assert.That((await store.FindAsync(loginName).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(550));

        // Account-wide reward issued from both seasons must apply only once.
        var now = world.Clock.UtcNow;
        var g1 = await store.EnqueueAndApplyAccountGrantAsync(loginName, "reward-54", CashShopCoinType.WCoinC, 100, now, "sys", "once").ConfigureAwait(false);
        var g2 = await store.EnqueueAndApplyAccountGrantAsync(loginName, "reward-54", CashShopCoinType.WCoinC, 100, now, "sys", "once").ConfigureAwait(false);
        Assert.That((g1?.WasInserted, g1?.AppliedCount), Is.EqualTo((true, 1)));
        Assert.That((g2?.WasInserted, g2?.AppliedCount), Is.EqualTo((false, 0)));
        Assert.That((await store.FindAsync(loginName).ConfigureAwait(false))!.Coins.WCoinC, Is.EqualTo(650));

        await seasonA.DisposeAsync().ConfigureAwait(false);
        await seasonB.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Item 7: When disallowed, a second season refuses login with a clear EN/VI message until the first season finishes saving and logs off.</summary>
    /// <param name="language">The account language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Item7_DisallowedCrossSeasonRefusesSecondSeasonUntilFirstLogsOffAsync(string language)
    {
        var rules = new LoginRules { AllowSameAccountAcrossSeasons = false };
        var worldA = new PlayerWorld { LoginRules = rules };
        var worldB = new PlayerWorld { LoginRules = rules };
        worldA.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        worldB.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;

        var store = new InMemorySharedAccountStore();
        const string loginName = "exclusive54";
        const string password = "Password54!";
        store.UpsertAccount(new SharedAccount(
            loginName,
            BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            "123456",
            "e@x.io",
            AccountState.Normal,
            language,
            null,
            new CoinBalances(200, 0, 0)));
        SharedAccountStore.Current = store;

        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");
        var (playerA, viewsA) = await ConnectAsync(worldA).ConfigureAwait(false);
        await new LoginAction().LoginAsync(playerA, loginName, password).ConfigureAwait(false);
        Assert.That(viewsA.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));

        // Second season tries to enter while first season is still online.
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "classic");
        var (playerB, viewsB) = await ConnectAsync(worldB).ConfigureAwait(false);
        await new LoginAction().LoginAsync(playerB, loginName, password).ConfigureAwait(false);
        var logB = viewsB.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(logB, Does.Contain($"login {LoginResult.AccountAlreadyConnected}"));
            Assert.That(logB.Any(x => x.Contains("s9", StringComparison.Ordinal)), Is.True, string.Join(" | ", logB));
            if (language == "vi")
            {
                Assert.That(logB.Any(x => x.Contains("mùa khác", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", logB));
            }
            else
            {
                Assert.That(logB.Any(x => x.Contains("another season", StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", logB));
            }
        });

        // Once the first season finishes saving and disconnects, the second season may enter.
        await playerA.DisconnectAsync().ConfigureAwait(false);
        await playerA.DisposeAsync().ConfigureAwait(false);

        var (playerB2, viewsB2) = await ConnectAsync(worldB).ConfigureAwait(false);
        await new LoginAction().LoginAsync(playerB2, loginName, password).ConfigureAwait(false);
        Assert.That(viewsB2.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));

        await playerB.DisposeAsync().ConfigureAwait(false);
        await playerB2.DisconnectAsync().ConfigureAwait(false);
        await playerB2.DisposeAsync().ConfigureAwait(false);
    }

    private static async Task<(Player Player, PlayerViews Views)> ConnectAsync(PlayerWorld world)
    {
        var views = new PlayerViews();
        var player = new Player(world, views, world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private static async Task SeedLocalAccountAsync(PlayerWorld world, string loginName, string password)
    {
        using var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = loginName;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4);
        account.State = AccountState.Normal;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private static object GetPersistence(Player player)
        => typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;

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

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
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
