// <copyright file="SharedAccountRoutingWhenSeasonSixOffTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Regression suite for Must-Fix #1: when Season 6.3 is off and requests hit the Season 9 panel,
/// website sign-up, password reset, email changes, bans, and coin top-ups must write to the shared
/// <c>hnmo</c> database rather than <c>hnmo_s9</c>, so <see cref="SeasonSharedAccounts.MirrorAsync"/>
/// never undoes changes and later Season 6.3 sign-ups cannot take over existing accounts.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedAccountRoutingWhenSeasonSixOffTests
{
    private ISharedAccountStore? _previousSharedStore;
    private InMemoryPersistenceContextProvider _sharedDb = null!;
    private InMemoryPersistenceContextProvider _s9Db = null!;
    private GameConfiguration _sharedConfig = null!;
    private GameConfiguration _s9Config = null!;
    private SharedAccountStoreDouble _sharedStore = null!;
    private DirectoryInfo _tempDir = null!;

    /// <summary>Sets up separate in-memory databases simulating shared <c>hnmo</c> and secondary <c>hnmo_s9</c>.</summary>
    /// <returns>The setup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        this._tempDir = Directory.CreateTempSubdirectory("hnmo-s6off-shared-");
        this._sharedDb = new InMemoryPersistenceContextProvider();
        this._s9Db = new InMemoryPersistenceContextProvider();

        using (var s = this._sharedDb.CreateNewContext())
        {
            this._sharedConfig = s.CreateNew<GameConfiguration>();
            await s.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var s = this._s9Db.CreateNewContext())
        {
            this._s9Config = s.CreateNew<GameConfiguration>();
            await s.SaveChangesAsync().ConfigureAwait(false);
        }

        this._sharedStore = new SharedAccountStoreDouble(this._sharedDb, this._sharedConfig);
        SharedAccountStore.Current = this._sharedStore;
    }

    /// <summary>Restores <see cref="SharedAccountStore.Current"/> and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        SharedAccountStore.Current = this._previousSharedStore;
        if (this._tempDir.Exists)
        {
            this._tempDir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Account created while Season 9 runs alone (S6 off) must persist to shared <c>hnmo</c>,
    /// reject a later duplicate registration on S6 (no takeover), and survive <see cref="SeasonSharedAccounts.MirrorAsync"/>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SignUpInSeasonNineWritesSharedDatabaseAndBlocksSeasonSixTakeoverAsync()
    {
        var s9ConfigSource = ConfigSource(this._s9Config);
        var s6ConfigSource = ConfigSource(this._sharedConfig);
        var executor = AdminOperationTestServices.CreateExecutor("api");
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

        var s9Controller = new AccountController(new AccountWriteOperations(this._s9Db, s9ConfigSource, login.Object, executor))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // 1. Player signs up on website while S6 is off (routed to S9 panel).
        var registerResult = await s9Controller.RegisterAsync(
            new AccountRegistration { LoginName = "alice", Password = "s9-owner-password", EMail = "alice@example.test" },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(registerResult, Is.InstanceOf<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>());
        Assert.That(((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)registerResult).StatusCode, Is.EqualTo(StatusCodes.Status201Created));

        // Canonical shared `hnmo` must already have `alice`.
        var sharedSnapshot = await this._sharedStore.FindAsync("alice").ConfigureAwait(false);
        Assert.That(sharedSnapshot, Is.Not.Null, "Sign-up while S6 is off must write to shared hnmo DB.");
        Assert.That(BCrypt.Net.BCrypt.Verify("s9-owner-password", sharedSnapshot!.PasswordHash), Is.True);

        // 2. Later, S6 starts up and someone tries to register the same login `alice` -> must be rejected (Conflict).
        var s6Controller = new AccountController(new AccountWriteOperations(this._sharedDb, s6ConfigSource, login.Object, executor))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var takeoverResult = await s6Controller.RegisterAsync(
            new AccountRegistration { LoginName = "alice", Password = "attacker-password", EMail = "evil@example.test" },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(takeoverResult, Is.InstanceOf<ConflictResult>(), "Duplicate sign-up on S6 must not take over an account registered while S9 ran alone.");

        // 3. Account can immediately check Website Overview on S9 before first game-client login.
        var overviewController = CreateWebsiteAccountController(this._s9Db, s9ConfigSource, login.Object);
        var overview = await overviewController.OverviewAsync(new WebsiteAccountRequest("alice", "s9-owner-password")).ConfigureAwait(false);
        Assert.That(overview, Is.InstanceOf<OkObjectResult>());

        // 4. First in-game login mirrors from shared `hnmo` and preserves the owner's password.
        await SeasonSharedAccounts.MirrorAsync(this._sharedStore, () => this._s9Db.CreateNewPlayerContext(this._s9Config), "alice").ConfigureAwait(false);
        using var verifyS9 = this._s9Db.CreateNewPlayerContext(this._s9Config);
        var mirrored = await verifyS9.GetAccountByLoginNameAsync("alice", "s9-owner-password").ConfigureAwait(false);
        Assert.That(mirrored, Is.Not.Null);
    }

    /// <summary>
    /// Password resets (admin &amp; website), email updates, bans, and cash-shop coin top-ups made via S9
    /// when S6 is off must persist to shared <c>hnmo</c> so next-login <see cref="SeasonSharedAccounts.MirrorAsync"/>
    /// never undoes them.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PasswordResetEmailBanAndTopUpInSeasonNinePersistInSharedDatabaseAsync()
    {
        // Seed canonical `bob` in shared `hnmo` and initial mirror in `hnmo_s9`.
        using (var sharedPlayers = this._sharedDb.CreateNewPlayerContext(this._sharedConfig))
        {
            var sharedBob = sharedPlayers.CreateNew<Account>();
            sharedBob.LoginName = "bob";
            sharedBob.PasswordHash = BCrypt.Net.BCrypt.HashPassword("initial-pass", 4);
            sharedBob.EMail = "old@example.test";
            sharedBob.WCoinC = 100;
            sharedBob.State = AccountState.Normal;
            await sharedPlayers.SaveChangesAsync().ConfigureAwait(false);
        }

        await SeasonSharedAccounts.MirrorAsync(this._sharedStore, () => this._s9Db.CreateNewPlayerContext(this._s9Config), "bob").ConfigureAwait(false);

        var s9ConfigSource = ConfigSource(this._s9Config);
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);

        // 1. Website password change on S9.
        var webAccount = CreateWebsiteAccountController(this._s9Db, s9ConfigSource, login.Object);
        var pwRes = await webAccount.ChangePasswordAsync(new WebsitePasswordChangeRequest("bob", "initial-pass", "web-pass-2")).ConfigureAwait(false);
        Assert.That(pwRes, Is.InstanceOf<OkObjectResult>());

        // 2. Admin password reset on S9.
        var writeOps = new AccountWriteOperations(this._s9Db, s9ConfigSource, login.Object, executor);
        await writeOps.ResetPasswordAsync("bob", "admin-pass-3", "Support ticket #1", CancellationToken.None).ConfigureAwait(false);

        // 3. Website email change on S9.
        var mail = new Mock<IWebsiteConfirmationMail>();
        var lastCode = string.Empty;
        mail.Setup(m => m.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((_, code, _, _) => lastCode = code)
            .Returns(Task.CompletedTask);
        var clock = new Mock<TimeProvider>();
        var now = new DateTimeOffset(2026, 12, 17, 1, 0, 0, TimeSpan.Zero);
        clock.Setup(c => c.GetUtcNow()).Returns(() => now);
        var protection = DataProtectionProvider.Create(this._tempDir);
        var mailSettings = new WebsiteMailSettingsStore(new HnmoStateStore(Path.Combine(this._tempDir.FullName, "mail-state.json")), protection);
        mailSettings.Save(new WebsiteMailSettings { Enabled = true, Host = "smtp.test", From = "host@test" }, null);
        var challenges = new WebsiteEmailChallengeStore(new InMemoryHnmoPlayerStateRowBackend(), protection);
        var emailController = new WebsiteAccountEmailController(
            this._s9Db, s9ConfigSource, login.Object, mailSettings, challenges, mail.Object, clock.Object, NullLogger<WebsiteAccountEmailController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        Assert.That(await emailController.RequestAsync(new("bob", "admin-pass-3", "bob-new@example.test")).ConfigureAwait(false), Is.InstanceOf<OkObjectResult>());
        Assert.That(await emailController.ConfirmAsync(new("bob", "admin-pass-3", Code: lastCode)).ConfigureAwait(false), Is.InstanceOf<OkObjectResult>());

        // 4. Cash shop coin top-up via S9 CashShopCoinService / BankTopUpService.
        var coinService = new CashShopCoinService(this._s9Db, s9ConfigSource);
        var (grantStatus, _) = await coinService.GrantAsync("bob", CashShopCoinType.WCoinC, 500, "Bank top-up", "topup:test:1", "bank", CancellationToken.None).ConfigureAwait(false);
        Assert.That(grantStatus, Is.EqualTo(CashShopCoinGrantStatus.Created));

        // 5. Ban via S9 BanAdminOperations (using default shared row store resolution).
        var banOps = new BanAdminOperations(this._s9Db, s9ConfigSource, login.Object, executor, clock.Object, rows: null, activity: _ => { });
        await banOps.IssueAsync(BanTargetKind.AccountBan, "bob", "Cheating", "Gian lận", expiresAtUtc: null, "Confirmed", CancellationToken.None).ConfigureAwait(false);

        // Canonical shared ban service must enforce bob's block immediately on S9 and website login-ticket endpoints.
        var sharedBlock = BanManagerService.SharedDefault.FindActiveLoginBlock("bob", null, null, now.UtcDateTime);
        Assert.That(sharedBlock, Is.Not.Null);

        // Now simulate next login in S9: MirrorAsync copies shared `hnmo` into `hnmo_s9`!
        await SeasonSharedAccounts.MirrorAsync(this._sharedStore, () => this._s9Db.CreateNewPlayerContext(this._s9Config), "bob").ConfigureAwait(false);

        // Canonical `hnmo` MUST retain all changes, and S9 mirror MUST NOT revert to `initial-pass` / `old@example.test` / `Normal`.
        var canonicalAfter = await this._sharedStore.FindAsync("bob").ConfigureAwait(false);
        Assert.That(canonicalAfter, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(BCrypt.Net.BCrypt.Verify("admin-pass-3", canonicalAfter!.PasswordHash), Is.True, "Password reset must persist to shared hnmo DB.");
            Assert.That(canonicalAfter.EMail, Is.EqualTo("bob-new@example.test"), "Email update must persist to shared hnmo DB.");
            Assert.That(canonicalAfter.State, Is.EqualTo(AccountState.Banned), "Ban must persist to shared hnmo DB.");
        });

        using (var checkShared = this._sharedDb.CreateNewPlayerContext(this._sharedConfig))
        {
            var sharedBob = await checkShared.GetAccountByLoginNameAsync("bob").ConfigureAwait(false);
            var sharedGrants = await checkShared.GetPendingCashShopCoinGrantsAsync(sharedBob!.GetId()).ConfigureAwait(false);
            Assert.That(sharedGrants.Sum(g => g.Amount), Is.EqualTo(500), "Top-up grant must be recorded in shared hnmo DB.");
        }

        using (var checkS9 = this._s9Db.CreateNewPlayerContext(this._s9Config))
        {
            var s9Bob = await checkS9.GetAccountByLoginNameAsync("bob").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(BCrypt.Net.BCrypt.Verify("admin-pass-3", s9Bob!.PasswordHash), Is.True, "MirrorAsync must not undo password reset.");
                Assert.That(s9Bob.EMail, Is.EqualTo("bob-new@example.test"), "MirrorAsync must not undo email change.");
                Assert.That(s9Bob.State, Is.EqualTo(AccountState.Banned), "MirrorAsync must not undo ban.");
            });
        }
    }

    /// <summary>
    /// Verifies that <see cref="CashShopController"/>, <see cref="BankTopUpService"/>, <see cref="AccountReadOperations"/>,
    /// and <see cref="WebsiteLoginTicketController"/> read/write shared <c>hnmo</c> data when invoked on Season 9 with Season 6.3 off.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task CashShopBankTopUpLoginTicketAndReadOpsRouteToSharedDatabaseAsync()
    {
        using (var sharedPlayers = this._sharedDb.CreateNewPlayerContext(this._sharedConfig))
        {
            var acc = sharedPlayers.CreateNew<Account>();
            acc.LoginName = "carol";
            acc.PasswordHash = BCrypt.Net.BCrypt.HashPassword("canon-pass", 4);
            acc.EMail = "carol@example.test";
            acc.WCoinC = 250;
            acc.State = AccountState.Normal;
            await sharedPlayers.SaveChangesAsync().ConfigureAwait(false);
        }

        // Seed a stale S9 shadow copy with an old password and old balance to verify canonical shared reads/writes override it.
        using (var s9Players = this._s9Db.CreateNewPlayerContext(this._s9Config))
        {
            var stale = s9Players.CreateNew<Account>();
            stale.LoginName = "carol";
            stale.PasswordHash = BCrypt.Net.BCrypt.HashPassword("stale-pass", 4);
            stale.EMail = "old-carol@example.test";
            stale.WCoinC = 10;
            stale.State = AccountState.Normal;
            await s9Players.SaveChangesAsync().ConfigureAwait(false);
        }

        var s9ConfigSource = ConfigSource(this._s9Config);
        var executor = AdminOperationTestServices.CreateExecutor("panel");
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());

        // 1. CashShopController on S9 creates grant in shared hnmo DB.
        var cashShopController = new CashShopController(this._s9Db, s9ConfigSource, NullLogger<CashShopController>.Instance, executor)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var grantResult = await cashShopController.GrantAsync(
            "carol",
            new CashShopCoinGrantRequest
            {
                CoinType = CashShopCoinType.WCoinC,
                Amount = 100,
                Reason = "Direct cashshop API",
                Reference = "cs-s9-solo-1",
            },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(((ObjectResult)grantResult).StatusCode, Is.EqualTo(StatusCodes.Status201Created));

        // 2. BankTopUpService on S9 credits transfer into shared hnmo DB.
        var bankService = new BankTopUpService(
            new CashShopCoinService(this._s9Db, s9ConfigSource),
            NullLogger<BankTopUpService>.Instance,
            BankTopUpPendingStore.Open(Path.Combine(this._tempDir.FullName, "pending-topups.json")));
        var bankResult = await bankService.CreditAsync(
            new BankTransfer("casso", "tx-1", "FT2601", 50_000, "HNMO carol"),
            new BankTopUpConfiguration
            {
                CoinType = CashShopCoinType.WCoinC,
                MinimumVnd = 10_000,
                VndPerCoin = 1_000,
                TransferPrefix = "HNMO",
            },
            CancellationToken.None).ConfigureAwait(false);
        Assert.That(bankResult, Is.EqualTo(BankTopUpResult.Credited));

        using (var checkShared = this._sharedDb.CreateNewPlayerContext(this._sharedConfig))
        {
            var sharedCarol = await checkShared.GetAccountByLoginNameAsync("carol").ConfigureAwait(false);
            var grants = await checkShared.GetPendingCashShopCoinGrantsAsync(sharedCarol!.GetId()).ConfigureAwait(false);
            Assert.That(grants.Sum(g => g.Amount), Is.EqualTo(150), "Both CashShop and BankTopUp grants must persist in shared hnmo.");
        }

        // 3. AccountReadOperations reads shared balance and email, not stale hnmo_s9 shadow values.
        var readOps = new AccountReadOperations(this._s9Db, s9ConfigSource, login.Object);
        var accountJson = await readOps.GetAsync("carol", CancellationToken.None).ConfigureAwait(false);
        Assert.That((accountJson["eMail"] ?? accountJson["EMail"])?.GetValue<string>(), Is.EqualTo("carol@example.test"));
        Assert.That(((accountJson["balance"]?["wCoinC"] ?? accountJson["balance"]?["WCoinC"]))?.GetValue<int>(), Is.EqualTo(250));

        // 4. WebsiteLoginTicketController rejects stale S9 password and authenticates canonical shared password.
        var ticketController = new WebsiteLoginTicketController(this._s9Db, s9ConfigSource)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var staleLoginRes = await ticketController.IssueAsync(new("carol", "stale-pass")).ConfigureAwait(false);
        Assert.That(staleLoginRes, Is.InstanceOf<UnauthorizedObjectResult>());
        var canonLoginRes = await ticketController.IssueAsync(new("carol", "canon-pass")).ConfigureAwait(false);
        Assert.That(canonLoginRes, Is.InstanceOf<OkObjectResult>());
    }

    /// <summary>
    /// The account page shows the characters of the season which runs. They are only in its own database, not in the shared
    /// one; asking who is online for the shared account made the page, and so the website's sign-in, fail for all of them.
    /// </summary>
    /// <param name="online">Whether the player is in the game.</param>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OverviewShowsCharactersOfTheSeasonWhichRunsAsync([Values] bool online)
    {
        using (var sharedPlayers = this._sharedDb.CreateNewPlayerContext(this._sharedConfig))
        {
            var account = sharedPlayers.CreateNew<Account>();
            account.LoginName = "dora";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("dora-pass", 4);
            account.State = AccountState.Normal;
            await sharedPlayers.SaveChangesAsync().ConfigureAwait(false);
        }

        await SeasonSharedAccounts.MirrorAsync(this._sharedStore, () => this._s9Db.CreateNewPlayerContext(this._s9Config), "dora").ConfigureAwait(false);
        Guid characterId;
        using (var s9Players = this._s9Db.CreateNewPlayerContext(this._s9Config))
        {
            var account = await s9Players.GetAccountByLoginNameAsync("dora").ConfigureAwait(false);
            var character = s9Players.CreateNew<Character>();
            character.Name = "DoraNine";
            account!.Characters.Add(character);
            characterId = character.GetId();
            await s9Players.SaveChangesAsync().ConfigureAwait(false);
        }

        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(online ? new Dictionary<string, byte> { ["dora"] = 0 } : []);
        var server = new Mock<IManageableServer>();
        server.SetupGet(s => s.Type).Returns(ServerType.GameServer);
        server.SetupGet(s => s.Id).Returns(0);
        server.As<IGameServerAdministration>().Setup(s => s.GetPlayerAsync("DoraNine", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LivePlayerInfo(characterId, "dora", "DoraNine", 0, 1, 2, 300, 0, null, false));
        var controller = CreateWebsiteAccountController(this._s9Db, ConfigSource(this._s9Config), login.Object, server.Object);

        var result = await controller.OverviewAsync(new WebsiteAccountRequest("dora", "dora-pass")).ConfigureAwait(false);

        Assert.That(result, Is.InstanceOf<OkObjectResult>());
        var shown = System.Text.Json.JsonSerializer.SerializeToElement(((OkObjectResult)result).Value).GetProperty("characters");
        Assert.That(shown.GetArrayLength(), Is.EqualTo(1));
        Assert.That(shown[0].GetProperty("Name").GetString(), Is.EqualTo("DoraNine"));
        Assert.That(shown[0].GetProperty("online").GetBoolean(), Is.EqualTo(online));
    }

    private static IDataSource<GameConfiguration> ConfigSource(GameConfiguration config)
    {
        var mock = new Mock<IDataSource<GameConfiguration>>();
        mock.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        return mock.Object;
    }

    private static WebsiteAccountController CreateWebsiteAccountController(
        IPersistenceContextProvider persistence,
        IDataSource<GameConfiguration> configSource,
        ILoginServer login,
        params IManageableServer[] running)
    {
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([.. running]);
        return new WebsiteAccountController(persistence, configSource, login, servers.Object, NullLogger<WebsiteAccountController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private sealed class SharedAccountStoreDouble(InMemoryPersistenceContextProvider shared, GameConfiguration config)
        : ISharedAccountStore, IPersistenceContextProvider, ISharedPersistenceContextProvider
    {
        private readonly InMemoryHnmoPlayerStateRowBackend _rows = new();

        public IRepositoryProvider RepositoryProvider => shared.RepositoryProvider;

        public IHnmoPlayerStateRowBackend RowBackend => this._rows;

        public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            return account is null
                ? null
                : new SharedAccount(
                    account.LoginName,
                    account.PasswordHash,
                    account.SecurityCode,
                    account.EMail,
                    account.State,
                    account.LanguageIsoCode,
                    account.ChatBanUntil,
                    CoinBalances.Of(account));
        }

        public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return null;
            }

            account.WCoinC = checked(account.WCoinC + change.WCoinC);
            account.WCoinP = checked(account.WCoinP + change.WCoinP);
            account.GoblinPoints = checked(account.GoblinPoints + change.GoblinPoints);
            await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CoinBalances.Of(account);
        }

        public IContext CreateNewContext() => shared.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => shared.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => shared.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => shared.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => shared.CreateNewPlayerContext(gameConfiguration);

        public IFriendServerContext CreateNewFriendServerContext() => shared.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => shared.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => shared.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }
}
