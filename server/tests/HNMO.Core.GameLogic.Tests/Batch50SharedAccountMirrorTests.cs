// <copyright file="Batch50SharedAccountMirrorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Regression tests for Batch #50 shared-account mirroring at login across S9, Classic, and Arena.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch50SharedAccountMirrorTests
{
    private const string LoginName = "shared50";
    private const string OldPassword = "OldPassword1";
    private const string NewPassword = "NewPassword2";

    private ISharedAccountStore? _previousStore;
    private PlayerWorld _world = null!;

    /// <summary>Initializes an isolated world and saves any previous shared store.</summary>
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

    /// <summary>
    /// A first-time shared-DB account entering another realm is created locally and mirrored with all shared fields
    /// for both password and ticket logins.
    /// </summary>
    /// <param name="useTicket">Whether to log in via web login ticket instead of password.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FirstTimeSharedAccountMirrorsAllFieldsAtLoginAsync(bool useTicket)
    {
        var store = new InMemorySharedAccountStore();
        var chatBanUntil = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var sharedCoins = new CoinBalances(350, 120, 45);
        store.UpsertAccount(new SharedAccount(
            LoginName,
            BCrypt.Net.BCrypt.HashPassword(NewPassword, workFactor: 4),
            "987654",
            "player@example.test",
            AccountState.Normal,
            "vi",
            chatBanUntil,
            sharedCoins));
        SharedAccountStore.Current = store;

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        if (useTicket)
        {
            var ticketStore = new WebLoginTicketStore();
            var (ticket, _) = ticketStore.Issue(LoginName);
            await new LoginAction().LoginWithTicketAsync(player, LoginName, ticket, ticketStore).ConfigureAwait(false);
        }
        else
        {
            await new LoginAction().LoginAsync(player, LoginName, NewPassword).ConfigureAwait(false);
        }

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
        Assert.That(player.Account, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(player.Account!.LoginName, Is.EqualTo(LoginName));
            Assert.That(player.Account.SecurityCode, Is.EqualTo("987654"));
            Assert.That(player.Account.EMail, Is.EqualTo("player@example.test"));
            Assert.That(player.Account.LanguageIsoCode, Is.EqualTo("vi"));
            Assert.That(player.Account.ChatBanUntil, Is.EqualTo(chatBanUntil));
            Assert.That(CoinBalances.Of(player.Account), Is.EqualTo(sharedCoins));
            Assert.That(SharedCoinCoordinator.EnsureBaseline(player.Account), Is.EqualTo(sharedCoins));
        });

        using var verifyContext = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var persisted = await verifyContext.GetAccountByLoginNameAsync(LoginName).ConfigureAwait(false);
        Assert.That(persisted, Is.Not.Null);
        Assert.That(CoinBalances.Of(persisted!), Is.EqualTo(sharedCoins));
    }

    /// <summary>A ban in the shared database overrides a previously Normal local account row and blocks login.</summary>
    /// <param name="bannedState">The banned account state in the shared store.</param>
    /// <param name="expectedResult">The expected login refusal result.</param>
    /// <returns>The task.</returns>
    [TestCase(AccountState.Banned, LoginResult.AccountBlocked)]
    [TestCase(AccountState.TemporarilyBanned, LoginResult.TemporaryBlocked)]
    public async Task SharedBanBlocksLoginEvenWhenLocalAccountWasNormalAsync(AccountState bannedState, LoginResult expectedResult)
    {
        var hash = BCrypt.Net.BCrypt.HashPassword(NewPassword, workFactor: 4);
        await this.SeedLocalAccountAsync(hash, AccountState.Normal, new CoinBalances(100, 0, 0)).ConfigureAwait(false);

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(LoginName, hash, "111111", "ban@example.test", bannedState, "en", null, new CoinBalances(100, 0, 0)));
        SharedAccountStore.Current = store;

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, NewPassword).ConfigureAwait(false);

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {expectedResult}" }));
        Assert.That(player.Account, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
    }

    /// <summary>A password change in the shared database invalidates the old local password and accepts the new password.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedPasswordChangeInvalidatesOldPasswordAndAcceptsNewAsync()
    {
        await this.SeedLocalAccountAsync(BCrypt.Net.BCrypt.HashPassword(OldPassword, workFactor: 4), AccountState.Normal, new CoinBalances(50, 0, 0)).ConfigureAwait(false);

        var store = new InMemorySharedAccountStore();
        store.UpsertAccount(new SharedAccount(
            LoginName,
            BCrypt.Net.BCrypt.HashPassword(NewPassword, workFactor: 4),
            "222222",
            "pw@example.test",
            AccountState.Normal,
            "en",
            null,
            new CoinBalances(50, 0, 0)));
        SharedAccountStore.Current = store;

        var (oldAttempt, oldViews) = await this.ConnectAsync().ConfigureAwait(false);
        await using var oldDp = oldAttempt.ConfigureAwait(false);
        await new LoginAction().LoginAsync(oldAttempt, LoginName, OldPassword).ConfigureAwait(false);
        Assert.That(oldViews.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.InvalidPassword}" }));
        Assert.That(oldAttempt.Account, Is.Null);

        var (newAttempt, newViews) = await this.ConnectAsync().ConfigureAwait(false);
        await using var newDp = newAttempt.ConfigureAwait(false);
        await new LoginAction().LoginAsync(newAttempt, LoginName, NewPassword).ConfigureAwait(false);
        Assert.That(newViews.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
        Assert.That(newAttempt.Account?.LoginName, Is.EqualTo(LoginName));
    }

    /// <summary>
    /// A coin spend in the shared database refreshes the local balance and baseline on login so subsequent local Zen saves
    /// persist cleanly without resurrecting spent coins.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedCoinSpendUpdatesLocalBalanceAndBaselineWithoutResurrectingCoinsAsync()
    {
        var hash = BCrypt.Net.BCrypt.HashPassword(NewPassword, workFactor: 4);
        await this.SeedLocalAccountAsync(hash, AccountState.Normal, new CoinBalances(500, 100, 50), initialZen: 10_000).ConfigureAwait(false);

        var store = new InMemorySharedAccountStore();
        var afterSpend = new CoinBalances(200, 100, 20);
        store.UpsertAccount(new SharedAccount(LoginName, hash, "333333", "coins@example.test", AccountState.Normal, "en", null, afterSpend));
        SharedAccountStore.Current = store;

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, NewPassword).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
        Assert.That(CoinBalances.Of(player.Account!), Is.EqualTo(afterSpend));
        Assert.That(SharedCoinCoordinator.EnsureBaseline(player.Account!), Is.EqualTo(afterSpend));

        var character = player.Account!.Characters.Single();
        character.Inventory!.Money += 25_000;
        var saved = await SharedCoins.Instance.SaveAsync(player, () => player.PersistenceContext.SaveChangesAsync()).ConfigureAwait(false);
        Assert.That(saved, Is.True);

        var sharedAfterSave = await store.FindAsync(LoginName).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedAfterSave?.Coins, Is.EqualTo(afterSpend));
            Assert.That(CoinBalances.Of(player.Account), Is.EqualTo(afterSpend));
            Assert.That(character.Inventory.Money, Is.EqualTo(35_000));
        });
    }

    /// <summary>An account missing from the shared store is rejected without creating a phantom local account.</summary>
    /// <param name="useTicket">Whether to test the ticket login path.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MissingAccountInSharedStoreIsRejectedWithoutCreatingLocalRowAsync(bool useTicket)
    {
        SharedAccountStore.Current = new InMemorySharedAccountStore();

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);
        var ticketStore = new WebLoginTicketStore();
        var (ticket, _) = ticketStore.Issue("ghost50");

        if (useTicket)
        {
            await new LoginAction().LoginWithTicketAsync(player, "ghost50", ticket, ticketStore).ConfigureAwait(false);
        }
        else
        {
            await new LoginAction().LoginAsync(player, "ghost50", NewPassword).ConfigureAwait(false);
        }

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.InvalidPassword}" }));
        using var verifyContext = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        Assert.That(await verifyContext.GetAccountByLoginNameAsync("ghost50").ConfigureAwait(false), Is.Null);
    }

    /// <summary>When the shared store throws, login fails closed with ConnectionError instead of trusting stale local credentials.</summary>
    /// <param name="useTicket">Whether to test the ticket login path.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UnreachableSharedStoreFailsClosedWithConnectionErrorAsync(bool useTicket)
    {
        await this.SeedLocalAccountAsync(BCrypt.Net.BCrypt.HashPassword(NewPassword, workFactor: 4), AccountState.Normal, new CoinBalances(100, 0, 0)).ConfigureAwait(false);
        SharedAccountStore.Current = new ThrowingSharedAccountStore();

        var (player, views) = await this.ConnectAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        if (useTicket)
        {
            var ticketStore = new WebLoginTicketStore();
            var (ticket, _) = ticketStore.Issue(LoginName);
            await new LoginAction().LoginWithTicketAsync(player, LoginName, ticket, ticketStore).ConfigureAwait(false);
        }
        else
        {
            await new LoginAction().LoginAsync(player, LoginName, NewPassword).ConfigureAwait(false);
        }

        Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.ConnectionError}" }));
        Assert.That(player.Account, Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
    }

    private async Task<(Player Player, PlayerViews Views)> ConnectAsync()
    {
        var views = new PlayerViews();
        var player = new Player(this._world, views, this._world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private async Task SeedLocalAccountAsync(string passwordHash, AccountState state, CoinBalances coins, int initialZen = 0)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = LoginName;
        account.PasswordHash = passwordHash;
        account.State = state;
        coins.ApplyTo(account);

        var character = context.CreateNew<Character>();
        character.Name = "Hero50";
        character.Inventory = context.CreateNew<ItemStorage>();
        character.Inventory.Money = initialZen;
        account.Characters.Add(character);

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private sealed class ThrowingSharedAccountStore : ISharedAccountStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Shared database unavailable.");

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Shared database unavailable.");
    }
}
