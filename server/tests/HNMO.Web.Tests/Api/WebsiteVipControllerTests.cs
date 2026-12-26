// <copyright file="WebsiteVipControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Checks authenticated website purchases, ownership reservations and actual coin/reward persistence.</summary>
[TestFixture]
public class WebsiteVipControllerTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 1, 0, 0, DateTimeKind.Utc);
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _game = null!;
    private Account _account = null!;
    private PlugInConfiguration _plugin = null!;
    private PlugInConfiguration _cashShop = null!;
    private Mock<ILoginServer> _login = null!;
    private WebsiteVipController _controller = null!;

    /// <summary>Creates an enabled isolated configuration and a real persisted account.</summary>
    /// <returns>The setup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._provider = new();
        using var setup = this._provider.CreateNewContext();
        this._game = setup.CreateNew<GameConfiguration>();
        foreach (var attribute in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
        {
            this._game.Attributes.Add(setup.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description));
        }

        this._plugin = setup.CreateNew<PlugInConfiguration>();
        this._plugin.TypeId = typeof(VipPlugIn).GUID;
        this._plugin.IsActive = true;
        this._plugin.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true });

        // The season's cash shop is on (its daily coins are given only then).
        this._cashShop = setup.CreateNew<PlugInConfiguration>();
        this._cashShop.TypeId = typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn).GUID;
        this._cashShop.IsActive = true;
        await setup.SaveChangesAsync().ConfigureAwait(false);
        using var players = this._provider.CreateNewPlayerContext(this._game);
        this._account = players.CreateNew<Account>();
        this._account.LoginName = "ann";
        this._account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
        this._account.EMail = "private@example.test";
        this._account.VaultPassword = "private-pin";
        this._account.WCoinC = 1000;
        await players.SaveChangesAsync().ConfigureAwait(false);
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._game);
        this._login = new();
        this._login.Setup(login => login.TryReserveAccountAsync("ann", It.IsAny<int>())).ReturnsAsync(true);
        this._login.Setup(login => login.ReleaseAccountReservationAsync("ann", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        this._controller = new(this._provider, configurations.Object, this._login.Object, NullLogger<WebsiteVipController>.Instance, VipStateStore.CreateInMemory(), new FixedClock())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    /// <summary>The bridge policy applies to all three endpoints and safe state never exposes private account fields.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task StateRequiresBridgePolicyAndExposesOnlySafeFieldsAsync()
    {
        var policy = typeof(WebsiteVipController).GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Single();
        Assert.That(policy.Policy, Is.EqualTo(AdminPolicies.AuthenticatedOperator));
        Assert.That(policy.AuthenticationSchemes, Is.EqualTo(ApiKeyAuthenticationDefaults.ApiSchemes));
        var result = Content(await this._controller.StateAsync(new("ann", "secret")).ConfigureAwait(false));
        Assert.That(result.GetProperty("enabled").GetBoolean(), Is.True);
        Assert.That(result.GetProperty("offers").GetArrayLength(), Is.EqualTo(9));
        var raw = result.GetRawText();
        Assert.That(raw, Does.Not.Contain("private@example.test").And.Not.Contain("private-pin").And.Not.Contain(this._account.PasswordHash).And.Not.Contain(this._account.GetId().ToString()));
        Assert.That(this._controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
    }

    /// <summary>Repeated requests with the same reviewed offer save exactly one debit and one entitlement interval.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PurchaseAndRetryHaveOneDebitAsync()
    {
        var request = await this.PurchaseRequestAsync().ConfigureAwait(false);
        var first = Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false));
        var second = Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false));
        Assert.That(first.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(second.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(first.GetProperty("active").GetProperty("untilUtc").GetDateTime(), Is.EqualTo(Now.AddDays(7)));
        Assert.That(this._account.WCoinC, Is.EqualTo(900));
        Assert.That(this._account.AttributeGrants, Has.Count.EqualTo(3));
        using var players = this._provider.CreateNewPlayerContext(this._game);
        Assert.That(await players.GetCashShopCoinHistoryAsync(this._account.GetId(), 0, 20).ConfigureAwait(false), Has.Count.EqualTo(1));
        this._login.Verify(login => login.ReleaseAccountReservationAsync("ann", It.IsAny<int>()), Times.Exactly(2));
    }

    /// <summary>Bad credentials or a banned account cannot acquire a mutation reservation.</summary>
    /// <param name="banned">Whether the authenticated account is banned.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RejectsUnauthorizedAccountsBeforeReservationAsync(bool banned)
    {
        this._account.State = banned ? AccountState.Banned : AccountState.Normal;
        var request = new WebsiteVipRequest("ann", banned ? "secret" : "wrong", Guid.NewGuid(), 1, 7, new string('a', 64));
        Assert.That(await this._controller.PurchaseAsync(request).ConfigureAwait(false), Is.InstanceOf<UnauthorizedObjectResult>());
        this._login.Verify(login => login.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>()), Times.Never);
        Assert.That(this._account.WCoinC, Is.EqualTo(1000));
    }

    /// <summary>A password changed before reservation ownership is obtained invalidates the original authorization.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ReauthenticatesAfterObtainingReservationAsync()
    {
        var request = await this.PurchaseRequestAsync().ConfigureAwait(false);
        this._login.Setup(login => login.TryReserveAccountAsync("ann", It.IsAny<int>()))
            .Callback(() => this._account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("replacement", 4)).ReturnsAsync(true);
        Assert.That(await this._controller.PurchaseAsync(request).ConfigureAwait(false), Is.InstanceOf<UnauthorizedObjectResult>());
        Assert.That(this._account.WCoinC, Is.EqualTo(1000));
        Assert.That(this._account.AttributeGrants, Is.Empty);
        this._login.Verify(login => login.ReleaseAccountReservationAsync("ann", It.IsAny<int>()), Times.Once);
    }

    /// <summary>An online account is directed to the game window without an offline balance write.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RefusesAnAccountOwnedByTheGameAsync()
    {
        var request = await this.PurchaseRequestAsync().ConfigureAwait(false);
        this._login.Setup(login => login.TryReserveAccountAsync("ann", It.IsAny<int>())).ReturnsAsync(false);
        var result = Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false));
        Assert.That(result.GetProperty("status").GetString(), Is.EqualTo("Online"));
        Assert.That(this._account.WCoinC, Is.EqualTo(1000));
        Assert.That(this._account.AttributeGrants, Is.Empty);
    }

    /// <summary>Pending top-up credits settle before the reviewed VIP price is charged.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SettlesPendingCoinsBeforePurchaseAsync()
    {
        this._account.WCoinC = 50;
        using var players = this._provider.CreateNewPlayerContext(this._game);
        var credit = players.CreateNew<CashShopCoinGrant>();
        credit.AccountId = this._account.GetId();
        credit.CoinType = CashShopCoinType.WCoinC;
        credit.Amount = 100;
        credit.CreatedAt = Now;
        await players.SaveChangesAsync().ConfigureAwait(false);
        var request = await this.PurchaseRequestAsync().ConfigureAwait(false);
        Assert.That(Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false)).GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(this._account.WCoinC, Is.EqualTo(50));
        Assert.That(credit.AppliedAt, Is.Not.Null);
        Assert.That(this._account.AttributeGrants, Has.Count.EqualTo(3));
    }

    /// <summary>A reviewed version mismatch never spends coins.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChangedOfferRequiresFreshReviewAsync()
    {
        var request = (await this.PurchaseRequestAsync().ConfigureAwait(false)) with { OfferToken = new string('0', 64) };
        var result = Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false));
        Assert.That(result.GetProperty("status").GetString(), Is.EqualTo("PriceChanged"));
        Assert.That(this._account.WCoinC, Is.EqualTo(1000));
        Assert.That(this._account.AttributeGrants, Is.Empty);
    }

    /// <summary>Daily reward records apply through normal coin grants and repeated requests cannot add another bonus.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DailyCoinsAreRecordedAndAppliedOnceAsync()
    {
        await this._controller.PurchaseAsync(await this.PurchaseRequestAsync().ConfigureAwait(false)).ConfigureAwait(false);
        var first = Content(await this._controller.DailyAsync(new("ann", "secret")).ConfigureAwait(false));
        var second = Content(await this._controller.DailyAsync(new("ann", "secret")).ConfigureAwait(false));
        Assert.That(first.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"));
        Assert.That(second.GetProperty("status").GetString(), Is.EqualTo("AlreadyClaimed"));
        Assert.That(second.GetProperty("daily").GetProperty("claimed").GetBoolean(), Is.True);
        Assert.That(this._account.GoblinPoints, Is.EqualTo(10));
        Assert.That(this._account.WCoinC, Is.EqualTo(900));
    }

    /// <summary>A season whose cash shop is off still sells VIP for coins, but gives no daily coins (owner 2026-11-28).</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NoDailyCoinsWhileTheCashShopIsOffAsync()
    {
        this._cashShop.IsActive = false;
        var purchase = Content(await this._controller.PurchaseAsync(await this.PurchaseRequestAsync().ConfigureAwait(false)).ConfigureAwait(false));
        Assert.That(purchase.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        var daily = Content(await this._controller.DailyAsync(new("ann", "secret")).ConfigureAwait(false));
        Assert.That(daily.GetProperty("status").GetString(), Is.EqualTo("DailyUnavailable"));
        Assert.That(this._account.GoblinPoints, Is.EqualTo(0));
        Assert.That(this._account.WCoinC, Is.EqualTo(900));
    }

    /// <summary>While the shop only closes, the website gives no daily coins either; bought VIP and coins stay.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task NoDailyCoinsWhileTheCashShopClosesAsync()
    {
        await this._controller.PurchaseAsync(await this.PurchaseRequestAsync().ConfigureAwait(false)).ConfigureAwait(false);
        HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(false, null, now));
        try
        {
            var daily = Content(await this._controller.DailyAsync(new("ann", "secret")).ConfigureAwait(false));
            Assert.That(daily.GetProperty("status").GetString(), Is.Not.EqualTo("DailyApplied"));
        }
        finally
        {
            HNMO.GameLogic.HostFeatureSource.Use(null);
        }

        Assert.That(this._account.GoblinPoints, Is.Zero);
        Assert.That(this._account.WCoinC, Is.EqualTo(900));
    }

    /// <summary>A stored but deactivated feature cannot start purchases.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task StoredInactivePluginDoesNotAllowPurchasesAsync()
    {
        var request = await this.PurchaseRequestAsync().ConfigureAwait(false);
        this._plugin.IsActive = false;
        var result = Content(await this._controller.PurchaseAsync(request).ConfigureAwait(false));
        Assert.That(result.GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(result.GetProperty("rule").GetString(), Is.EqualTo("Disabled"));
        Assert.That(this._account.WCoinC, Is.EqualTo(1000));
    }

    /// <summary>Real purchase and daily receipts are presented in the admin's language rather than as implementation JSON.</summary>
    /// <param name="language">The admin language.</param>
    /// <returns>The test task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    [NonParallelizable]
    public async Task ReceiptHistoryUsesBilingualDescriptionsAsync(string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        var previousResource = Resources.Culture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            Resources.Culture = CultureInfo.CurrentUICulture;
            await this._controller.PurchaseAsync(await this.PurchaseRequestAsync().ConfigureAwait(false)).ConfigureAwait(false);
            await this._controller.DailyAsync(new("ann", "secret")).ConfigureAwait(false);
            using var players = this._provider.CreateNewPlayerContext(this._game);
            var rows = await players.GetCashShopCoinHistoryAsync(this._account.GetId(), 0, 20).ConfigureAwait(false);
            var purchase = rows.Single(row => VipWallet.ReadReceipt(row.Reason) is not null);
            var daily = rows.Single(row => VipDailyCoins.ReadReceipt(row.Reason) is not null);
            Assert.That(CashShopHistoryText.Format(purchase.Reason), Is.EqualTo(language == "vi" ? "VIP Đồng: 7 ngày" : "VIP Bronze: 7 days"));
            Assert.That(CashShopHistoryText.Format(daily.Reason), Is.EqualTo(language == "vi" ? "Quà VIP hằng ngày: Đồng" : "VIP daily reward: Bronze"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            Resources.Culture = previousResource;
        }
    }

    private static JsonElement Content(IActionResult result)
    {
        Assert.That(result, Is.InstanceOf<ContentResult>());
        using var json = JsonDocument.Parse(((ContentResult)result).Content!);
        return json.RootElement.Clone();
    }

    private async Task<WebsiteVipRequest> PurchaseRequestAsync()
    {
        var state = Content(await this._controller.StateAsync(new("ann", "secret")).ConfigureAwait(false));
        var offer = state.GetProperty("offers")[0];
        return new("ann", "secret", Guid.NewGuid(), offer.GetProperty("levelId").GetInt32(), offer.GetProperty("days").GetInt32(), offer.GetProperty("offerToken").GetString());
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    /// <summary>Secondary realms mirror shared accounts on demand and commit VIP purchases against the canonical coin store.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task SecondaryRealmMirrorsSharedAccountAndCoordinatesCoinsAsync()
    {
        var secondaryProvider = new InMemoryPersistenceContextProvider();
        GameConfiguration secondaryGame;
        using (var setup = secondaryProvider.CreateNewContext())
        {
            secondaryGame = setup.CreateNew<GameConfiguration>();
            foreach (var attribute in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
            {
                secondaryGame.Attributes.Add(setup.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description));
            }

            var vipPlugin = setup.CreateNew<PlugInConfiguration>();
            vipPlugin.TypeId = typeof(VipPlugIn).GUID;
            vipPlugin.IsActive = true;
            vipPlugin.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true });
            var cashShop = setup.CreateNew<PlugInConfiguration>();
            cashShop.TypeId = typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn).GUID;
            cashShop.IsActive = true;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(secondaryGame);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.TryReserveAccountAsync("sharedvip", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(l => l.ReleaseAccountReservationAsync("sharedvip", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var sharedStore = new InMemoryCoordinatedSharedStore(new SharedAccount(
            "sharedvip",
            BCrypt.Net.BCrypt.HashPassword("secret", 4),
            string.Empty,
            "vip@example.test",
            AccountState.Normal,
            "en",
            null,
            new CoinBalances(500, 0, 0)));
        var controller = new WebsiteVipController(
            secondaryProvider,
            configurations.Object,
            login.Object,
            NullLogger<WebsiteVipController>.Instance,
            VipStateStore.CreateInMemory(),
            new FixedClock(),
            sharedAccountStore: sharedStore)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        // 1. State mirrors shared account from S6 into secondary DB even before in-game login.
        var stateJson = Content(await controller.StateAsync(new("sharedvip", "secret")).ConfigureAwait(false));
        Assert.That(stateJson.GetProperty("enabled").GetBoolean(), Is.True);
        var firstOffer = stateJson.GetProperty("offers")[0];

        // 2. Wrong canonical password fails closed (401) even after mirroring.
        Assert.That(await controller.StateAsync(new("sharedvip", "wrong")).ConfigureAwait(false), Is.InstanceOf<UnauthorizedObjectResult>());

        // 3. Purchase coordinates canonical debit + local entitlement commit.
        var purchaseRequest = new WebsiteVipRequest(
            "sharedvip",
            "secret",
            Guid.NewGuid(),
            firstOffer.GetProperty("levelId").GetInt32(),
            firstOffer.GetProperty("days").GetInt32(),
            firstOffer.GetProperty("offerToken").GetString());
        var purchaseJson = Content(await controller.PurchaseAsync(purchaseRequest).ConfigureAwait(false));
        Assert.That(purchaseJson.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(sharedStore.Account.Coins.WCoinC, Is.EqualTo(500 - firstOffer.GetProperty("price").GetInt32()));
        Assert.That(sharedStore.PreparedCommits, Is.EqualTo(1));

        // 4. Daily claim writes local pending grant and settles canonical GoblinPoints cleanly.
        var dailyJson = Content(await controller.DailyAsync(new("sharedvip", "secret")).ConfigureAwait(false));
        Assert.That(dailyJson.GetProperty("status").GetString(), Is.EqualTo("DailyApplied"));
        Assert.That(sharedStore.Account.Coins.GoblinPoints, Is.EqualTo(purchaseJson.GetProperty("active").GetProperty("dailyCoins").GetInt32()));

        // 5. If canonical coins drop below the offer price concurrently, secondary purchase refuses without granting free VIP.
        sharedStore.Account = sharedStore.Account with { Coins = new CoinBalances(1, 0, 0) };
        var secondOffer = stateJson.GetProperty("offers")[0];
        var insufficientRequest = new WebsiteVipRequest(
            "sharedvip",
            "secret",
            Guid.NewGuid(),
            secondOffer.GetProperty("levelId").GetInt32(),
            secondOffer.GetProperty("days").GetInt32(),
            secondOffer.GetProperty("offerToken").GetString());
        var refusedJson = Content(await controller.PurchaseAsync(insufficientRequest).ConfigureAwait(false));
        Assert.That(refusedJson.GetProperty("status").GetString(), Is.Not.EqualTo("Applied"));
    }

    private sealed class InMemoryCoordinatedSharedStore(SharedAccount initial) : ICoordinatedSharedCoinStore
    {
        private readonly Dictionary<string, CoinBalances> _prepared = new(StringComparer.Ordinal);
        private readonly HashSet<string> _dailyReferences = new(StringComparer.Ordinal);

        public SharedAccount Account { get; set; } = initial;

        public int PreparedCommits { get; private set; }

        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SharedAccount?>(
                string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase) ? this.Account : null);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<CoinBalances?>(null);
            }

            var current = this.Account.Coins;
            var next = new CoinBalances(
                checked((int)Math.Clamp((long)current.WCoinC + change.WCoinC, 0L, int.MaxValue)),
                checked((int)Math.Clamp((long)current.WCoinP + change.WCoinP, 0L, int.MaxValue)),
                checked((int)Math.Clamp((long)current.GoblinPoints + change.GoblinPoints, 0L, int.MaxValue)));
            this.Account = this.Account with { Coins = next };
            return ValueTask.FromResult<CoinBalances?>(next);
        }

        public ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(
            string loginName,
            string hostDay,
            CashShopCoinType coinType,
            int amount,
            DateTime nowUtc,
            string? grantedBy,
            string? reason,
            string? realm = null,
            CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(hostDay)
                || amount <= 0
                || !Enum.IsDefined(coinType))
            {
                return ValueTask.FromResult<SharedDailyOutboxResult?>(null);
            }

            var reference = $"vip-daily:{SharedCoinRealm.Resolve(realm)}:{loginName.ToUpperInvariant()}:{hostDay}";
            if (!this._dailyReferences.Add(reference))
            {
                return ValueTask.FromResult<SharedDailyOutboxResult?>(new SharedDailyOutboxResult(this.Account.Coins, 0, false, true, false));
            }

            var current = this.Account.Coins;
            var currentBalance = coinType switch
            {
                CashShopCoinType.WCoinC => current.WCoinC,
                CashShopCoinType.WCoinP => current.WCoinP,
                _ => current.GoblinPoints,
            };
            if ((long)currentBalance + amount > int.MaxValue)
            {
                return ValueTask.FromResult<SharedDailyOutboxResult?>(new SharedDailyOutboxResult(current, 0, true, false, true));
            }

            var next = coinType switch
            {
                CashShopCoinType.WCoinC => current with { WCoinC = current.WCoinC + amount },
                CashShopCoinType.WCoinP => current with { WCoinP = current.WCoinP + amount },
                _ => current with { GoblinPoints = current.GoblinPoints + amount },
            };
            this.Account = this.Account with { Coins = next };
            return ValueTask.FromResult<SharedDailyOutboxResult?>(new SharedDailyOutboxResult(next, 1, true, true, false));
        }

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
        {
            if (!string.Equals(loginName, this.Account.LoginName, StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.FromResult<PreparedCoinTransaction?>(null);
            }

            var before = this.Account.Coins;
            var after = new CoinBalances(before.WCoinC + change.WCoinC, before.WCoinP + change.WCoinP, before.GoblinPoints + change.GoblinPoints);
            if (after.WCoinC < 0 || after.WCoinP < 0 || after.GoblinPoints < 0)
            {
                return ValueTask.FromResult<PreparedCoinTransaction?>(null);
            }

            this._prepared[gid] = after;
            return ValueTask.FromResult<PreparedCoinTransaction?>(new PreparedCoinTransaction(gid, before, after, NoopLock.Instance));
        }

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            if (this._prepared.Remove(gid, out var after))
            {
                this.Account = this.Account with { Coins = after };
            }

            this.PreparedCommits++;
            return ValueTask.CompletedTask;
        }

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
        {
            this._prepared.Remove(gid);
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<string>>(this._prepared.Keys.ToList());

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(NoopLock.Instance);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IAsyncDisposable?>(NoopLock.Instance);

        private sealed class NoopLock : IAsyncDisposable
        {
            public static readonly NoopLock Instance = new();

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
