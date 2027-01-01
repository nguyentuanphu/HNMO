// <copyright file="SeasonSharedAccountsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Seasons;

using System.IO;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Shared accounts and coins between Season 6.3 and Season 9 (<see cref="SeasonSharedAccounts"/>).
/// </summary>
[TestFixture]
public class SeasonSharedAccountsTest
{
    /// <summary>Starts every test with nothing taken.</summary>
    [SetUp]
    public void SetUp() => SeasonSharedAccounts.Reset();

    /// <summary>Season 6.3 (no store) changes nothing.</summary>
    [Test]
    public async Task SeasonSixDoesNothingAsync()
    {
        var account = new Account { LoginName = "a", WCoinC = 5 };
        Assert.That(await SeasonSharedAccounts.SyncCoinsAsync(null, account).ConfigureAwait(false), Is.False);
        Assert.That(await SeasonSharedAccounts.MirrorAsync(null, () => throw new InvalidOperationException(), "a").ConfigureAwait(false), Is.False);
        Assert.That(account.WCoinC, Is.EqualTo(5));
    }

    /// <summary>
    /// At login the season's account takes the shared login and coins; a later save adds only what this season spent
    /// and takes back a top-up made on the website meanwhile.
    /// </summary>
    [Test]
    public async Task CoinsSpentInSeasonNineAndToppedUpOnTheWebsiteBothCountAsync()
    {
        var store = new FakeStore(new SharedAccount("test1", "hash", "code", "a@b.c", AccountState.Normal, "vi", null, new CoinBalances(100, 50, 10)));
        var account = new Account { LoginName = "test1", PasswordHash = "old", WCoinC = 0 };
        var context = new Mock<IPlayerContext>();
        context.Setup(c => c.GetAccountByLoginNameAsync("test1", It.IsAny<CancellationToken>())).ReturnsAsync(account);
        context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        Assert.That(await SeasonSharedAccounts.MirrorAsync(store, () => context.Object, "TEST1").ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(account.PasswordHash, Is.EqualTo("hash"), "the shared password");
            Assert.That(account.EMail, Is.EqualTo("a@b.c"));
            Assert.That(account.LanguageIsoCode, Is.EqualTo("vi"));
            Assert.That(CoinBalances.Of(account), Is.EqualTo(new CoinBalances(100, 50, 10)));
        });

        account.WCoinC -= 30; // bought something in Season 9
        account.GoblinPoints += 2; // earned while playing
        store.Shared = store.Shared with { Coins = store.Shared.Coins with { WCoinP = 70 } }; // website top-up meanwhile

        Assert.That(await SeasonSharedAccounts.SyncCoinsAsync(store, account).ConfigureAwait(false), Is.True);
        Assert.That(store.Shared.Coins, Is.EqualTo(new CoinBalances(70, 70, 12)));
        Assert.That(CoinBalances.Of(account), Is.EqualTo(new CoinBalances(70, 70, 12)));

        // Nothing changed: a save adds nothing.
        Assert.That(await SeasonSharedAccounts.SyncCoinsAsync(store, account).ConfigureAwait(false), Is.True);
        Assert.That(store.Shared.Coins, Is.EqualTo(new CoinBalances(70, 70, 12)));
    }

    /// <summary>A failed save to the shared balances keeps the change for the next save; nothing is counted twice.</summary>
    [Test]
    public async Task AFailedSyncIsRetriedOnceAsync()
    {
        var store = new FakeStore(new SharedAccount("p", string.Empty, string.Empty, string.Empty, AccountState.Normal, null, null, new CoinBalances(10, 0, 0)));
        var account = new Account { LoginName = "p" };
        var context = new Mock<IPlayerContext>();
        context.Setup(c => c.GetAccountByLoginNameAsync("p", It.IsAny<CancellationToken>())).ReturnsAsync(account);
        context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await SeasonSharedAccounts.MirrorAsync(store, () => context.Object, "p").ConfigureAwait(false);

        account.WCoinC -= 4;
        store.Fail = true;
        // The save catches it (PlayerPersistence) and goes on; the change waits.
        Assert.ThrowsAsync<InvalidOperationException>(async () => await SeasonSharedAccounts.SyncCoinsAsync(store, account).ConfigureAwait(false));
        Assert.That(account.WCoinC, Is.EqualTo(6));
        store.Fail = false;
        Assert.That(await SeasonSharedAccounts.SyncCoinsAsync(store, account).ConfigureAwait(false), Is.True);
        Assert.That(store.Shared.Coins.WCoinC, Is.EqualTo(6));
        Assert.That(account.WCoinC, Is.EqualTo(6));
    }

    /// <summary>Bots and template accounts never touch the shared balances.</summary>
    [Test]
    public async Task BotsAreLeftAloneAsync()
    {
        var store = new FakeStore(new SharedAccount("bot", string.Empty, string.Empty, string.Empty, AccountState.Normal, null, null, default));
        Assert.That(await SeasonSharedAccounts.SyncCoinsAsync(store, new Account { LoginName = "bot", IsBot = true, WCoinC = 9 }).ConfigureAwait(false), Is.False);
        Assert.That(store.Calls, Is.Zero);
    }

    /// <summary>
    /// Secondary realms (S9 / Arena / Classic) must fail closed on outage/save failure
    /// (<see cref="LoginResult.ConnectionError"/>) and return <see cref="LoginResult.InvalidPassword"/> when the
    /// canonical shared account does not exist (Owner decision 7815347054 #3) — even for GM accounts — without
    /// falling back to the realm-local shadow copy or counting a failed password attempt.
    /// </summary>
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public async Task SecondaryLoginFailsClosedWhenSharedAccountVerificationFailsAsync(
        bool storeThrows,
        bool missingSharedAccount,
        bool mirrorSaveFails)
    {
        var previousStore = SharedAccountStore.Current;
        SharedAccountHealth.RecordSuccess();
        LoginAttemptGuard.Reset();
        try
        {
            var shared = new SharedAccount("gmuser", "hash", "code", "gm@example.com", AccountState.GameMaster, "vi", null, default);
            var store = new FailingMirrorStore(shared, storeThrows, missingSharedAccount);
            SharedAccountStore.Current = store;

            var localGmAccount = new Persistence.BasicModel.Account
            {
                LoginName = "gmuser",
                PasswordHash = "local-hash",
                State = AccountState.GameMaster,
            };
            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            playerContext.Setup(c => c.GetAccountByLoginNameAsync("gmuser", It.IsAny<CancellationToken>())).ReturnsAsync(localGmAccount);
            playerContext.Setup(c => c.AuthenticateAsync("gmuser", "pw", It.IsAny<CancellationToken>())).ReturnsAsync(AccountState.GameMaster);
            playerContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(!mirrorSaveFails);

            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.TryLoginAsync(It.IsAny<string>(), It.IsAny<byte>())).ReturnsAsync(true);
            await using var gameServer = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer.Object);
            var player = new LoginTestPlayer(gameServer);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

            await new LoginAction().LoginAsync(player, "gmuser", "pw").ConfigureAwait(false);

            var expectedResult = missingSharedAccount ? LoginResult.InvalidPassword : LoginResult.ConnectionError;
            Assert.Multiple(() =>
            {
                Assert.That(player.Account, Is.Null, "Login must never authenticate from realm-local shadow copy.");
                playerContext.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
                Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(p => p.ShowLoginResultAsync(expectedResult), Times.Once);
                Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                    p => p.ShowMessageAsync(
                        It.Is<string>(m => m.Contains("gmuser", StringComparison.OrdinalIgnoreCase) || m.Contains("pw", StringComparison.OrdinalIgnoreCase)),
                        It.IsAny<MessageType>()),
                    Times.Never);
                Assert.That(LoginAttemptGuard.IsLocked("gmuser", null), Is.False);
                Assert.That(SharedAccountHealth.CurrentOutage, missingSharedAccount ? Is.Null : Is.Not.Null);
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            SharedAccountHealth.RecordSuccess();
            LoginAttemptGuard.Reset();
        }
    }

    private sealed class FailingMirrorStore(SharedAccount shared, bool throws, bool missing) : ISharedAccountStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            if (throws)
            {
                throw new InvalidOperationException("Shared database unavailable");
            }

            return ValueTask.FromResult<SharedAccount?>(missing ? null : shared);
        }

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CoinBalances?>(shared.Coins);
    }

    private sealed class FakeStore(SharedAccount shared) : ISharedAccountStore
    {
        public SharedAccount Shared { get; set; } = shared;

        public bool Fail { get; set; }

        public int Calls { get; private set; }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(loginName, this.Shared.LoginName, StringComparison.OrdinalIgnoreCase) ? this.Shared : null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            this.Calls++;
            if (this.Fail)
            {
                throw new InvalidOperationException("The shared database is out of reach.");
            }

            var coins = this.Shared.Coins;
            var updated = new CoinBalances(Math.Max(0, coins.WCoinC + change.WCoinC), Math.Max(0, coins.WCoinP + change.WCoinP), Math.Max(0, coins.GoblinPoints + change.GoblinPoints));
            this.Shared = this.Shared with { Coins = updated };
            return ValueTask.FromResult<CoinBalances?>(updated);
        }

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Shared.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(false);
            }

            this.Shared = this.Shared with { State = state };
            return ValueTask.FromResult(true);
        }
    }

    private sealed class FakeSharedStoreWithBackend(SharedAccount shared, IHnmoPlayerStateRowBackend rowBackend) : ISharedAccountStore, ISharedPersistenceContextProvider
    {
        public SharedAccount Shared { get; set; } = shared;

        public IHnmoPlayerStateRowBackend RowBackend => rowBackend;

        public IPlayerContext CreateNewPlayerContext(HNMO.DataModel.Configuration.GameConfiguration gameConfiguration) => throw new NotSupportedException();

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(loginName, this.Shared.LoginName, StringComparison.OrdinalIgnoreCase) ? this.Shared : null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<CoinBalances?>(this.Shared.Coins);

        public ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Shared.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult(false);
            }

            this.Shared = this.Shared with { State = state };
            return ValueTask.FromResult(true);
        }
    }

    /// <summary>Verifies a ban on the shared account mirrors into a second season's local account state.</summary>
    [Test]
    public async ValueTask BanInSharedStoreMirrorsToSecondSeasonAsync()
    {
        var shared = new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, new CoinBalances(100, 0, 0));
        var store = new FakeStore(shared);
        var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var setupCtx = provider.CreateNewContext();
        var gameConfig = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        await setupCtx.SaveChangesAsync().ConfigureAwait(false);

        Assert.That(await SeasonSharedAccounts.MirrorDetailedAsync(store, () => provider.CreateNewPlayerContext(gameConfig), "hero").ConfigureAwait(false), Is.EqualTo(SharedAccountMirrorStatus.Mirrored));

        store.Shared = shared with { State = AccountState.Banned };
        Assert.That(await SeasonSharedAccounts.MirrorDetailedAsync(store, () => provider.CreateNewPlayerContext(gameConfig), "hero").ConfigureAwait(false), Is.EqualTo(SharedAccountMirrorStatus.Mirrored));

        using var verifyCtx = provider.CreateNewPlayerContext(gameConfig);
        var mirrored = await verifyCtx.GetAccountByLoginNameAsync("hero").ConfigureAwait(false);
        Assert.That(mirrored, Is.Not.Null);
        Assert.That(mirrored!.State, Is.EqualTo(AccountState.Banned));
    }

    /// <summary>Verifies an online player is disconnected when their shared account is banned in another season.</summary>
    [Test]
    public async ValueTask SharedBanDisconnectPlugInDisconnectsOnlinePlayerWhenBannedAsync()
    {
        var previousStore = SharedAccountStore.Current;
        try
        {
            var store = new FakeStore(new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default));
            SharedAccountStore.Current = store;

            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            var loginServer = new Mock<ILoginServer>();
            await using var gameServer = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer.Object);
            var player = new LoginTestPlayer(gameServer)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "hero", State = AccountState.Normal },
            };
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameServer.AddPlayerAsync(player).ConfigureAwait(false);

            store.Shared = store.Shared with { State = AccountState.Banned };
            await new SharedBanDisconnectPlugIn().CheckOnceAsync(gameServer, DateTime.UtcNow).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player.Account.State, Is.EqualTo(AccountState.Banned));
                Assert.That(player.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True);
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
        }
    }

    /// <summary>Verifies ExecuteTaskAsync tracks the 15-second throttle independently per GameContext.</summary>
    [Test]
    public async ValueTask SharedBanDisconnectPlugInTracksCheckIntervalPerGameContextAsync()
    {
        var previousStore = SharedAccountStore.Current;
        try
        {
            var store = new FakeStore(new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Banned, "en", null, default));
            SharedAccountStore.Current = store;

            var playerContext1 = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            var loginServer1 = new Mock<ILoginServer>();
            await using var gameServer1 = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext1.Object), loginServer1.Object);
            var player1 = new LoginTestPlayer(gameServer1)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "hero", State = AccountState.Normal },
            };
            await player1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player1.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameServer1.AddPlayerAsync(player1).ConfigureAwait(false);

            var playerContext2 = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            var loginServer2 = new Mock<ILoginServer>();
            await using var gameServer2 = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext2.Object), loginServer2.Object);
            var player2 = new LoginTestPlayer(gameServer2)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "hero", State = AccountState.Normal },
            };
            await player2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player2.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameServer2.AddPlayerAsync(player2).ConfigureAwait(false);

            var plugIn = new SharedBanDisconnectPlugIn();
            await plugIn.ExecuteTaskAsync(gameServer1).ConfigureAwait(false);
            await plugIn.ExecuteTaskAsync(gameServer2).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player1.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True, "first game server checked");
                Assert.That(player2.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True, "second game server also checked independently");
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
        }
    }

    /// <summary>Verifies an expired temporary ban does not disconnect an online player and clears shared state.</summary>
    [Test]
    public async ValueTask SharedBanDisconnectPlugInClearsExpiredTempBanAsync()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-shared-ban-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(tempDir, "shared.json"));
            var store = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.TemporarilyBanned, "en", null, default),
                sharedBackend);
            SharedAccountStore.Current = store;

            var now = DateTime.UtcNow;
            BanManagerService.SharedDefault.Issue(
                BanTargetKind.AccountBan,
                "hero",
                "test temp ban",
                "tam khoa",
                "GM",
                now.AddMinutes(-10),
                now.AddMinutes(-1));

            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            var loginServer = new Mock<ILoginServer>();
            await using var gameServer = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer.Object);
            var player = new LoginTestPlayer(gameServer)
            {
                Account = new Persistence.BasicModel.Account { LoginName = "hero", State = AccountState.Normal },
            };
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameServer.AddPlayerAsync(player).ConfigureAwait(false);

            await new SharedBanDisconnectPlugIn().CheckOnceAsync(gameServer, now).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.False);
                Assert.That(store.Shared.State, Is.EqualTo(AccountState.Normal));
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies OnboardingStore shares account-level kit claims across seasons while preserving legacy local rows.</summary>
    [Test]
    public void OnboardingStoreSharesAccountClaimsAcrossSeasonsAndPreservesLocalLegacy()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-onboarding-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var s6Path = Path.Combine(tempDir, "s6.json");
            var s9Path = Path.Combine(tempDir, "s9.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");

            var legacyStore = new OnboardingStore(s9Path);
            legacyStore.Data.Accounts["legacyuser"] = new OnboardingAccountState { KitCharacter = "legacy-char" };
            legacyStore.Changed();
            legacyStore.SaveIfChanged();

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            var s6Store = new OnboardingStore(s6Path);
            s6Store.Data.Accounts["hero"] = new OnboardingAccountState { KitCharacter = "hero-s6" };
            s6Store.Changed();
            s6Store.SaveIfChanged();

            var s9Store = new OnboardingStore(s9Path);
            Assert.Multiple(() =>
            {
                Assert.That(s9Store.Data.Accounts.ContainsKey("hero"), Is.True, "shared account claim visible in Season 9");
                Assert.That(s9Store.Data.Accounts.ContainsKey("legacyuser"), Is.True, "existing local claim preserved");
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies TryClaimAccount shares account/money/gift claims across seasons while preserving legacy local claims and keeping kit claims per-season.</summary>
    [Test]
    public void OnboardingStoreTryClaimAccountSharesAcrossSeasonsAndPreservesLocalLegacy()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-claims-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var s6Path = Path.Combine(tempDir, "s6.json");
            var s9Path = Path.Combine(tempDir, "s9.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");
            var now = DateTime.UtcNow;

            var legacyS6 = new OnboardingStore(s6Path);
            Assert.That(legacyS6.TryClaim("account|legacy", "char-legacy", now), Is.EqualTo(OnboardingClaim.Claimed));

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            var s6Store = new OnboardingStore(s6Path);
            var s9Store = new OnboardingStore(s9Path);

            Assert.Multiple(() =>
            {
                Assert.That(s6Store.TryClaimAccount("account|hero", "char-s6", now), Is.EqualTo(OnboardingClaim.Claimed));
                Assert.That(s9Store.TryClaimAccount("account|hero", "char-s9", now), Is.EqualTo(OnboardingClaim.HeldByOther), "account claim shared across seasons");
                Assert.That(s6Store.TryClaimAccount("account|legacy", "char-s9", now), Is.EqualTo(OnboardingClaim.HeldByOther), "legacy local claim still counts and backfills shared");
                Assert.That(s9Store.TryClaimAccount("account|legacy", "char-s9", now), Is.EqualTo(OnboardingClaim.HeldByOther), "backfilled legacy claim visible in second season");
                Assert.That(s9Store.TryClaimWithOwed("kit|char-s9", "char-s9", now, "char-s9", []), Is.EqualTo(OnboardingClaim.Claimed), "character kit stays per-season");
            });
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies Load uses a separate sync for legacy local accounts and persists taken-over entries into AccountBackend.</summary>
    [Test]
    public void OnboardingStoreLoadPersistsTakenOverLocalAccountsToSharedBackend()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-load-sync-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var s6Path = Path.Combine(tempDir, "s6.json");
            var s9Path = Path.Combine(tempDir, "s9.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");

            var localS9 = new OnboardingStore(s9Path);
            localS9.Data.Accounts["localuser"] = new OnboardingAccountState { KitCharacter = "local-char" };
            localS9.Changed();
            localS9.SaveIfChanged();

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            var sharedSeed = new OnboardingStore(s6Path);
            sharedSeed.Data.Accounts["shareduser"] = new OnboardingAccountState { KitCharacter = "shared-char" };
            sharedSeed.Changed();
            sharedSeed.SaveIfChanged();

            var s9Store = new OnboardingStore(s9Path);
            Assert.Multiple(() =>
            {
                Assert.That(s9Store.Data.Accounts.ContainsKey("shareduser"), Is.True);
                Assert.That(s9Store.Data.Accounts.ContainsKey("localuser"), Is.True);
            });

            var s6Reloaded = new OnboardingStore(s6Path);
            Assert.That(s6Reloaded.Data.Accounts.ContainsKey("localuser"), Is.True, "taken-over local account entry saved to shared backend");
        }
        finally
        {
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies an old mark in Season A (not running) blocks a second gift/account/money claim on first login in Season B.</summary>
    [Test]
    public void OldMarkInSeasonA_FirstLoginInSeasonB_GivesNoSecondGift()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-old-season-a-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var seasonAPath = Path.Combine(tempDir, "seasonA.json");
            var seasonBPath = Path.Combine(tempDir, "seasonB.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");
            var now = DateTime.UtcNow;

            // Season A took the account/money/gift claims BEFORE the multi-season update, and Season A is NOT running now.
            var oldSeasonA = new OnboardingStore(seasonAPath);
            Assert.Multiple(() =>
            {
                Assert.That(oldSeasonA.TryClaim("account|hero", "char-a", now), Is.EqualTo(OnboardingClaim.Claimed));
                Assert.That(oldSeasonA.TryClaim("money|hero", "char-a", now), Is.EqualTo(OnboardingClaim.Claimed));
                Assert.That(oldSeasonA.TryClaim("gift|hero|step1", "char-a", now), Is.EqualTo(OnboardingClaim.Claimed));
            });

            // Now Season B starts with SharedAccountStore and access to Season A's row backend.
            var seasonABackend = HnmoPlayerStateRowStoreRegistry.GetBackend(seasonAPath);
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(() => [seasonABackend]);

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            // First login in Season B must copy Season A's old marks and refuse a second gift/account/money claim.
            var seasonB = new OnboardingStore(seasonBPath);
            Assert.Multiple(() =>
            {
                Assert.That(seasonB.TryClaimAccount("account|hero", "char-b", now), Is.EqualTo(OnboardingClaim.HeldByOther));
                Assert.That(seasonB.TryClaimAccount("money|hero", "char-b", now), Is.EqualTo(OnboardingClaim.HeldByOther));
                Assert.That(seasonB.TryClaimAccount("gift|hero|step1", "char-b", now), Is.EqualTo(OnboardingClaim.HeldByOther));
            });
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(null);
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies an error reading another season's DB defers account gifts without failing login, and recovers once readable.</summary>
    [Test]
    public void OtherSeasonError_GivesNoAccountGift_AndRetriesWhenRecovered()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-other-err-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var seasonBPath = Path.Combine(tempDir, "seasonB.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");
            var now = DateTime.UtcNow;

            var failingOther = new ThrowingVersionedBackend(() => new TimeoutException("other DB busy"));
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(() => [failingOther]);

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            var config = new OnboardingConfiguration
            {
                GiftsPerAccount = true,
                StarterKit = new StarterKitConfiguration
                {
                    Enabled = true,
                    PerAccount = true,
                    ZenEnabled = true,
                    Zen = 5000,
                },
            };

            var store = new OnboardingStore(seasonBPath, now);
            var engine = new OnboardingEngine(config, store);
            engine.See("char-b", "hero", "HeroB", now, 1, now);

            Assert.Multiple(() =>
            {
                Assert.That(engine.TakeStarterKit("char-b", "hero", 0, now), Is.Null, "starter kit must not be given while other DB errors");
                Assert.That(store.Data.Characters["char-b"].KitGiven, Is.False, "KitGiven must stay false so next login can retry");
            });

            // Once the other DB recovers with no old mark, the next login/attempt grants the kit.
            failingOther.ExceptionFactory = null;
            var kit = engine.TakeStarterKit("char-b", "hero", 0, now);
            Assert.That(kit, Is.Not.Null);
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(null);
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    /// <summary>Verifies a missing other-season DB is skipped and allows the account gift to be granted.</summary>
    [Test]
    public void OtherSeasonDoesNotExist_GivesAccountGift()
    {
        var previousStore = SharedAccountStore.Current;
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-other-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var seasonBPath = Path.Combine(tempDir, "seasonB.json");
            var sharedPath = Path.Combine(tempDir, "shared.json");
            var now = DateTime.UtcNow;

            var missingOther = new ThrowingVersionedBackend(() => new HnmoDatabaseNotFoundException("3D000: database does not exist"));
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(() => [missingOther]);

            var sharedBackend = HnmoPlayerStateRowStoreRegistry.GetBackend(sharedPath);
            SharedAccountStore.Current = new FakeSharedStoreWithBackend(
                new SharedAccount("hero", "hash", "1234", "hero@example.com", AccountState.Normal, "en", null, default),
                sharedBackend);

            var config = new OnboardingConfiguration
            {
                GiftsPerAccount = true,
                StarterKit = new StarterKitConfiguration
                {
                    Enabled = true,
                    PerAccount = true,
                    ZenEnabled = true,
                    Zen = 5000,
                },
            };

            var store = new OnboardingStore(seasonBPath, now);
            var engine = new OnboardingEngine(config, store);
            engine.See("char-b", "hero", "HeroB", now, 1, now);

            var kit = engine.TakeStarterKit("char-b", "hero", 0, now);
            Assert.That(kit, Is.Not.Null);
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ConfigureOtherSeasonBackendsFactory(null);
            SharedAccountStore.Current = previousStore;
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    private sealed class ThrowingVersionedBackend(Func<Exception>? exceptionFactory) : IHnmoVersionedRowBackend
    {
        public Func<Exception>? ExceptionFactory { get; set; } = exceptionFactory;

        public void EnsureSchema()
        {
            if (this.ExceptionFactory is { } factory)
            {
                throw factory();
            }
        }

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            if (this.ExceptionFactory is { } factory)
            {
                throw factory();
            }

            return [];
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
        }

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => 0;

        public int CountRows(string? feature = null) => 0;

        public int CountArchivedRows(string? feature = null) => 0;

        public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature)
        {
            if (this.ExceptionFactory is { } factory)
            {
                throw factory();
            }

            return [];
        }

        public HnmoVersionedRow? FindVersioned(string feature, string scopeId)
        {
            if (this.ExceptionFactory is { } factory)
            {
                throw factory();
            }

            return null;
        }

        public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix)
        {
            if (this.ExceptionFactory is { } factory)
            {
                throw factory();
            }

            return [];
        }

        public bool TryCommit(
            HnmoVersionedWrite? write,
            IReadOnlyList<HnmoFeatureRow> appends,
            IReadOnlyList<(string Feature, string ScopeId)> deletes) => false;
    }
}
