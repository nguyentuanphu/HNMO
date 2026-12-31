// <copyright file="Batch4AddendumTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch 4 Addendum items 8 (JewelBank/Market save ordering &amp; backup inventory guard) and 9 (20-per-IP lockout &amp; LicensedPlaces login wiring).</summary>
[TestFixture]
internal sealed class Batch4AddendumTests : CashShopTestBase
{
    /// <summary>Verifies <see cref="JewelBankPlugIn.TryDeposit"/> refuses when <see cref="Player.BackupInventory"/> is open, saves before writing state, and rolls back on save failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelBankRefusesWithBackupInventoryAndSavesBeforeWriteAsync()
    {
        var events = new List<string>();
        var store = new RecordingStateStore(events);
        var jb = new JewelBankPlugIn
        {
            Configuration = new() { FileName = "b4-jb.json", SafeZoneOnly = false, DepositZenFee = 50 },
            StateStore = store,
        };
        this.Player.Account!.LoginName = "b4jb";

        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10 };
        var stack = await this.AddAsync(12, def, durability: 4).ConfigureAwait(false);
        var moneyBefore = this.Player.Money;

        // 1. Refuse when BackupInventory is set (open trade or chaos machine).
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        try
        {
            var (backupOk, backupErr) = await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(backupOk, Is.False);
                Assert.That(backupErr, Is.EqualTo("tradeOrChaosOpen"));
                Assert.That(stack.Durability, Is.EqualTo(4));
                Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
                Assert.That(events, Is.Empty);
            });
        }
        finally
        {
            this.Player.BackupInventory = null;
        }

        // 2. When player save returns false, rollback item & Zen and do not write state store.
        jb.SavePlayer = _ =>
        {
            events.Add("save:fail");
            return false;
        };
        var (failOk, failErr) = await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(failOk, Is.False);
            Assert.That(failErr, Is.EqualTo("saveFailed"));
            Assert.That(stack.Durability, Is.EqualTo(4));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
            Assert.That(events, Is.EqualTo(new[] { "save:fail" }));
        });

        // 3. On success, player save happens BEFORE state store write.
        events.Clear();
        jb.SavePlayer = _ =>
        {
            events.Add("save:ok");
            return true;
        };
        var (ok, _) = await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(events, Is.EqualTo(new[] { "save:ok", "store:update" }));
            Assert.That(stack.Durability, Is.EqualTo(2));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore - 50));
            Assert.That(jb.GetBalance("b4jb", "bless"), Is.EqualTo(2));
        });
    }

    /// <summary>Verifies <see cref="MarketPlugIn.TryCreateListing"/> refuses when <see cref="Player.BackupInventory"/> is open, saves before writing state, and rolls back on save failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketRefusesWithBackupInventoryAndSavesBeforeWriteAsync()
    {
        var events = new List<string>();
        var store = new RecordingStateStore(events);
        var mk = new MarketPlugIn
        {
            Configuration = new() { FileName = "b4-mk.json", SafeZoneOnly = false, ListingZenFee = 30, AccessFee = 0 },
            StateStore = store,
        };
        this.Player.Account!.LoginName = "b4mk";

        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var item = await this.AddAsync(12, def).ConfigureAwait(false);
        var moneyBefore = this.Player.Money;

        // 1. Refuse when BackupInventory is set.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        try
        {
            var (backupOk, backupErr) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(backupOk, Is.False);
                Assert.That(backupErr, Is.EqualTo("tradeOrChaosOpen"));
                Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(item));
                Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
                Assert.That(events, Is.Empty);
            });
        }
        finally
        {
            this.Player.BackupInventory = null;
        }

        // 2. Save failure rolls back item & Zen without writing state store.
        mk.SavePlayer = _ =>
        {
            events.Add("save:fail");
            return false;
        };
        var (failOk, failErr) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(failOk, Is.False);
            Assert.That(failErr, Is.EqualTo("saveFailed"));
            Assert.That(this.Player.Inventory!.GetItem(12), Is.SameAs(item));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
            Assert.That(events, Is.EqualTo(new[] { "save:fail" }));
        });

        // 3. On success, player save happens BEFORE state store write.
        events.Clear();
        mk.SavePlayer = _ =>
        {
            events.Add("save:ok");
            return true;
        };
        var (ok, _) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(events, Is.EqualTo(new[] { "save:ok", "store:update" }));
            Assert.That(this.Player.Inventory!.GetItem(12), Is.Null);
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore - 30));
        });
    }

    /// <summary>Verifies <see cref="LoginRules"/> locks an IP address after 20 failed attempts across different accounts, persists across restarts, and does not reset on a valid login.</summary>
    [Test]
    public void LoginRulesLocksAddressAfterTwentyFailuresAndPersists()
    {
        var clock = new TestTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new RecordingStateStore([]);
        var rules1 = LoginRules.CreatePersistent("b4-login.json", timeProvider: clock, stateStore: store);
        var ipPlayer = new IpPlayer(this.Player.GameContext, new PlayerViews(), "203.0.113.42");
        var otherIpPlayer = new IpPlayer(this.Player.GameContext, new PlayerViews(), "203.0.113.99");

        // 19 failures across distinct accounts do not lock the IP yet.
        for (var i = 0; i < LoginRules.DefaultMaxFailuresPerAddress - 1; i++)
        {
            rules1.RecordAttempt(ipPlayer, $"acct{i}", isRight: false);
        }

        Assert.That(rules1.IsLocked(ipPlayer, "freshuser"), Is.False);

        // A valid login on another account from the same IP must not clear the address failure count.
        rules1.RecordAttempt(ipPlayer, "validuser", isRight: true);
        Assert.That(rules1.IsLocked(ipPlayer, "freshuser"), Is.False);

        // 20th failure locks the IP address (even for a brand-new login name).
        rules1.RecordAttempt(ipPlayer, "acct19", isRight: false);
        Assert.Multiple(() =>
        {
            Assert.That(rules1.IsLocked(ipPlayer, "freshuser"), Is.True);
            Assert.That(rules1.IsLocked(otherIpPlayer, "freshuser"), Is.False);
        });

        // Reloading from the state store preserves the active address lockout.
        var rules2 = LoginRules.CreatePersistent("b4-login.json", timeProvider: clock, stateStore: store);
        Assert.That(rules2.IsLocked(ipPlayer, "freshuser"), Is.True);

        // After the lockout duration expires, the IP unlocks.
        clock.Advance(LoginRules.DefaultLockoutDuration);
        Assert.That(rules2.IsLocked(ipPlayer, "freshuser"), Is.False);
    }

    /// <summary>Verifies <see cref="LoginAction"/> calls <see cref="ILicensedPlaces.TryAcquire"/>, refuses with <see cref="LoginResult.ServerIsFull"/> when denied, and releases once on disconnect.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginActionAcquiresAndReleasesLicensedPlaceAsync()
    {
        var world = new PlayerWorld();
        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        var fakePlaces = new FakeLicensedPlaces();
        world.LicensedPlaces = fakePlaces;

        using var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var account = context.CreateNew<Model.Account>();
        account.LoginName = "seatUser";
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw", 4);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var (player, views) = await ConnectAsync(world).ConfigureAwait(false);
        await using (player.ConfigureAwait(false))
        {
            // Denial path returns ServerIsFull and releases cleanly.
            fakePlaces.AllowAcquire = false;
            await new LoginAction().LoginAsync(player, "seatUser", "pw").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.ServerIsFull}" }));
                Assert.That(fakePlaces.AcquireCalls, Is.EqualTo(1));
                Assert.That(fakePlaces.ReleaseCalls, Is.EqualTo(1));
                Assert.That(player.Account, Is.Null);
            });

            // Allowed path holds seat until disconnect, releasing only once.
            fakePlaces.AllowAcquire = true;
            await new LoginAction().LoginAsync(player, "seatUser", "pw").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(views.TakeLog(), Is.EqualTo(new[] { $"login {LoginResult.Ok}" }));
                Assert.That(fakePlaces.AcquireCalls, Is.EqualTo(2));
                Assert.That(fakePlaces.ReleaseCalls, Is.EqualTo(1));
            });

            await player.DisconnectAsync().ConfigureAwait(false);
            Assert.That(fakePlaces.ReleaseCalls, Is.EqualTo(2));
        }
    }

    private static async Task<(Player Player, PlayerViews Views)> ConnectAsync(PlayerWorld world)
    {
        var views = new PlayerViews();
        var player = new Player(world, views, world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }

    private sealed class IpPlayer(IGameContext gameContext, PlayerViews views, string ipAddress)
        : Player(gameContext, views), IHasIpAddress
    {
        public string? IpAddress { get; } = ipAddress;
    }

    private sealed class FakeLicensedPlaces : ILicensedPlaces
    {
        public bool AllowAcquire { get; set; } = true;

        public int AcquireCalls { get; private set; }

        public int ReleaseCalls { get; private set; }

        public bool TryAcquire(Player player, int? maxLicensedPlaces)
        {
            this.AcquireCalls++;
            return this.AllowAcquire;
        }

        public void TransferToOffline(Player player, OfflinePlayer offlinePlayer)
        {
        }

        public void Release(Player player) => this.ReleaseCalls++;
    }

    private sealed class TestTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }

    private sealed class RecordingStateStore(List<string> events) : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutate)
            where T : class
        {
            events.Add("store:update");
            var next = mutate(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}:{sectionKey}"] = next;
            return next;
        }
    }
}
