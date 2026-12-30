// <copyright file="Batch51LoginCoinBaselineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Regression tests for Batch #51 login-mirror ordering, post-stop coin reads, post-commit baselines, and demo compatibility.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch51LoginCoinBaselineTests
{
    private const string LoginName = "mirror51";
    private const string Password = "ValidPassword1";

    private ISharedAccountStore? _previousStore;
    private PlayerWorld _world = null!;

    /// <summary>Initializes an isolated world and captures any previous shared account store.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousStore = SharedAccountStore.Current;
        this._world = new();
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
    }

    /// <summary>Restores the previous shared account store.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousStore;
    }

    /// <summary>Wrong password or already-online login attempts never mutate an existing local account row or its coin baseline.</summary>
    /// <param name="alreadyConnected">When <c>true</c>, tests an already-online attempt with the valid password; otherwise tests a wrong password.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedOrAlreadyOnlineLoginDoesNotMutateLocalAccountOrBaselineAsync(bool alreadyConnected)
    {
        var oldHash = BCrypt.Net.BCrypt.HashPassword("OldPassword1", workFactor: 4);
        var newHash = BCrypt.Net.BCrypt.HashPassword(Password, workFactor: 4);
        var localCoins = new CoinBalances(500, 200, 50);
        var sharedCoins = new CoinBalances(120, 40, 10);
        await this.SeedLocalAccountAsync(oldHash, "old@example.test", AccountState.Normal, localCoins).ConfigureAwait(false);

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(LoginName, newHash, "999999", "new@example.test", AccountState.Normal, "vi", null, sharedCoins));
        SharedAccountStore.Current = store;

        if (alreadyConnected)
        {
            this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => false;
        }

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, alreadyConnected ? Password : "WrongPassword!").ConfigureAwait(false);

        var expected = alreadyConnected ? LoginResult.AccountAlreadyConnected : LoginResult.InvalidPassword;
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expected}" }));

        using var verifyContext = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var persisted = await verifyContext.GetAccountByLoginNameAsync(LoginName).ConfigureAwait(false);
        Assert.That(persisted, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(persisted!.EMail, Is.EqualTo("old@example.test"));
            Assert.That(persisted.PasswordHash, Is.EqualTo(oldHash));
            Assert.That(CoinBalances.Of(persisted), Is.EqualTo(localCoins));
            Assert.That(SharedCoinCoordinator.EnsureBaseline(persisted), Is.EqualTo(localCoins));
        });
    }

    /// <summary>
    /// Shared coin balance is re-read and mirrored only after stopping an active offline session so coins spent or earned
    /// during the offline flush win over the pre-stop snapshot.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineSessionStopPrecedesCoinMirrorAndBaselineReadAsync()
    {
        var hash = BCrypt.Net.BCrypt.HashPassword(Password, workFactor: 4);
        var preStopCoins = new CoinBalances(400, 100, 20);
        var postStopCoins = new CoinBalances(275, 100, 35);
        await this.SeedLocalAccountAsync(hash, "off@example.test", AccountState.Normal, preStopCoins).ConfigureAwait(false);

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(LoginName, hash, "123456", "off@example.test", AccountState.Normal, "en", null, preStopCoins));
        SharedAccountStore.Current = store;

        var loginCalls = 0;
        var stopCalls = 0;
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => ++loginCalls >= 2;
        this._world.Servers.Answers[nameof(IEventPublisher.StopOfflineSessionAsync)] = _ =>
        {
            stopCalls++;
            store.UpsertAccount(new SharedAccount(LoginName, hash, "123456", "off@example.test", AccountState.Normal, "en", null, postStopCoins));
            return true;
        };

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
        Assert.Multiple(() =>
        {
            Assert.That(stopCalls, Is.EqualTo(1));
            Assert.That(loginCalls, Is.EqualTo(2));
            Assert.That(CoinBalances.Of(player.Account!), Is.EqualTo(postStopCoins));
            Assert.That(SharedCoinCoordinator.EnsureBaseline(player.Account!), Is.EqualTo(postStopCoins));
        });
    }

    /// <summary>After a coordinated coin commit where the local row updates to the post-commit balance, the baseline matches CoinBalances.Of(account).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedCoinCoordinatorSetsPostCommitBaselineFromAccountBalancesAsync()
    {
        var initial = new CoinBalances(300, 50, 10);
        var requested = new CoinBalances(250, 50, 10);
        var postCommitAuthoritative = new CoinBalances(280, 50, 10);

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(LoginName, "hash", "111", "c@example.test", AccountState.Normal, "en", null, initial));

        var inner = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = inner.CreateNew<Account>();
        account.LoginName = LoginName;
        initial.ApplyTo(account);
        Assert.That(await inner.SaveChangesAsync().ConfigureAwait(false), Is.True);
        SharedCoinCoordinator.SetBaseline(account, initial);

        var proxy = System.Reflection.DispatchProxy.Create<IPlayerContext, PostCommitMutatingProxy>();
        ((PostCommitMutatingProxy)(object)proxy).Configure(inner, account, postCommitAuthoritative);

        var player = new AccountInjectedPlayer(this._world, proxy, account);
        await using var dp = player.ConfigureAwait(false);
        requested.ApplyTo(account);

        var result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9").ConfigureAwait(false);
        Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Committed));
        Assert.Multiple(() =>
        {
            Assert.That(CoinBalances.Of(account), Is.EqualTo(postCommitAuthoritative));
            Assert.That(SharedCoinCoordinator.EnsureBaseline(account), Is.EqualTo(postCommitAuthoritative));
        });
    }

    /// <summary>Non-authoritative InMemorySharedAccountStore (used by -demo mode) skips the shared login mirror so local demo accounts log in.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NonAuthoritativeInMemoryStoreAllowsDemoLoginAsync()
    {
        await this.SeedLocalAccountAsync(BCrypt.Net.BCrypt.HashPassword(Password, workFactor: 4), "demo@example.test", AccountState.Normal, new CoinBalances(100, 0, 0)).ConfigureAwait(false);
        SharedAccountStore.Current = new InMemorySharedAccountStore { IsAuthoritativeForLogin = false };

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
        Assert.That(player.Account?.LoginName, Is.EqualTo(LoginName));
    }

    private async Task<(Player Player, PlayerViews Views)> ConnectAsync()
    {
        var views = new PlayerViews();
        var player = new Player(this._world, views, this._world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private async Task SeedLocalAccountAsync(string passwordHash, string email, AccountState state, CoinBalances coins)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = LoginName;
        account.PasswordHash = passwordHash;
        account.EMail = email;
        account.State = state;
        coins.ApplyTo(account);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private sealed class AccountInjectedPlayer : Player
    {
        public AccountInjectedPlayer(IGameContext gameContext, IPlayerContext context, Account account)
            : base(gameContext, new PlayerViews())
        {
            typeof(Player).GetProperty(nameof(this.PersistenceContext))!.SetValue(this, context);
            this.Account = account;
        }
    }

    private class PostCommitMutatingProxy : System.Reflection.DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Account _account = null!;
        private CoinBalances _postCommit;

        public void Configure(IPlayerContext inner, Account account, CoinBalances postCommit)
            => (this._inner, this._account, this._postCommit) = (inner, account, postCommit);

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync))
            {
                this._postCommit.ApplyTo(this._account);
                return ValueTask.FromResult(AssetCommitStatus.Committed);
            }

            return targetMethod?.Invoke(this._inner, args);
        }
    }
}
