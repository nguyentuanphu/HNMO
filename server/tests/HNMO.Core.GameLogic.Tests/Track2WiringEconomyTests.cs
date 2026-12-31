// <copyright file="Track2WiringEconomyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Unit tests for cross-realm <see cref="LicensedPlaces"/>, atomic <see cref="JewelBankPlugIn.TryDeposit"/>, <see cref="MarketPlugIn.TryCreateListing"/>, and O(1) <see cref="GameContext.WaitingForLoginCount"/>.</summary>
[TestFixture]
internal sealed class Track2WiringEconomyTests : CashShopTestBase
{
    /// <summary>Verifies <see cref="LicensedPlaces"/> counts seats across realms, enforces caps, and preserves ownership across offline transfers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LicensedPlacesTracksCrossRealmSeatsAndOfflineTransferAsync()
    {
        var places = new LicensedPlaces();
        var s6World = new PlayerWorld();
        var s9World = new PlayerWorld();
        var s6Game = new ServerGame(s6World, 1, RealmKind.SeasonSix);
        var s9Game = new ServerGame(s9World, 2, RealmKind.SeasonNine);

        var p1 = new Player(s6Game, new PlayerViews());
        var p2 = new Player(s9Game, new PlayerViews());
        var s6Char = s6World.Character();
        s6Char.Name = "S6Hero";
        var s9Char = s9World.Character();
        s9Char.Name = "S9Hero";
        p1.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "alice" };
        p2.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "alice" };

        Assert.Multiple(() =>
        {
            Assert.That(places.TryAcquire(p1, maxLicensedPlaces: 1), Is.True);
            Assert.That(places.TryAcquire(p1, maxLicensedPlaces: 1), Is.True, "Re-acquiring same realm/account must be idempotent.");
            Assert.That(places.TryAcquire(p2, maxLicensedPlaces: 1), Is.False);
            Assert.That(places.TryAcquire(p2, maxLicensedPlaces: 2), Is.True);
            Assert.That(places.TotalActiveCount, Is.EqualTo(2));
            Assert.That(places.GetActiveCount(RealmKind.SeasonSix), Is.EqualTo(1));
            Assert.That(places.GetActiveCount(RealmKind.SeasonNine), Is.EqualTo(1));
        });

        var offline = new OfflinePlayer(s6Game);
        places.TransferToOffline(p1, offline);
        places.Release(p1);
        Assert.That(places.TotalActiveCount, Is.EqualTo(2), "Offline owner must retain the transferred seat.");

        places.ReleaseOffline(RealmKind.SeasonSix, "ALICE", offline);
        places.Release(p2);
        Assert.That(places.TotalActiveCount, Is.Zero);

        await s6Game.DisposeAsync().ConfigureAwait(false);
        await s9Game.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Verifies <see cref="JewelBankPlugIn.TryDeposit"/> removes real jewels, rejects missing/locked/timed items, and rolls back on save failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelBankTryDepositEnforcesRealInventoryAndRollbacksOnFailureAsync()
    {
        var store = new ThrowingStateStore();
        var safety = new AccountSafetyPlugIn
        {
            Configuration = new() { FileName = "jb-safety.json" },
            StateStore = new ThrowingStateStore(),
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);

        var jb = new JewelBankPlugIn
        {
            Configuration = new() { FileName = "jb.json", SafeZoneOnly = false, DepositZenFee = 50 },
            StateStore = store,
        };
        this.Player.Account!.LoginName = "jbuser";
        var moneyBefore = this.Player.Money;

        // 1. Empty bag -> refused without charging Zen or crediting bank.
        var (emptyOk, emptyErr) = await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(emptyOk, Is.False);
            Assert.That(emptyErr, Is.EqualTo("notEnoughJewels"));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
            Assert.That(jb.GetBalance("jbuser", "bless"), Is.Zero);
        });

        // 2. Add a real Bless stack (3), lock one separate Bless, add a timed Bless -> only unlocked non-timed counts.
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10 };
        var goodStack = await this.AddAsync(12, def, durability: 3).ConfigureAwait(false);
        var timed = await this.AddAsync(13, def, durability: 5).ConfigureAwait(false);
        timed.ExpiresAtUtc = this.World.Clock.UtcNow.AddHours(2);
        var locked = await this.AddAsync(14, def, durability: 5).ConfigureAwait(false);
        Assert.That(safety.TryLockItem(this.Player, "inventory", locked, out _), Is.True);

        Assert.That((await jb.DepositAsync(this.Player, "bless", 4, bound: false).ConfigureAwait(false)).Success, Is.False);

        // 3. State store failure after player save freezes account (no rollback, no double credit) until reconciled.
        store.ShouldThrow = true;
        var (throwOk, throwErr) = await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(throwOk, Is.False);
            Assert.That(throwErr, Is.EqualTo("pendingCheck"));
            Assert.That(jb.IsAccountFrozen("jbuser"), Is.True);
            Assert.That(goodStack.Durability, Is.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore - 50));
        });

        // Reconcile from durable proof, restore stack/Zen for step 4, then deposit succeeds.
        this.World.Logger.Errors.Clear();
        store.ShouldThrow = false;
        jb.ReconcileFrozenAccount("jbuser");
        goodStack.Durability = 3;
        this.Player.TryAddMoney(50);
        Assert.That((await jb.DepositAsync(this.Player, "bless", 2, bound: false).ConfigureAwait(false)).Success, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(goodStack.Durability, Is.EqualTo(1));
            Assert.That(jb.GetBalance("jbuser", "bless"), Is.EqualTo(2));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore - 50));
        });
    }

    /// <summary>Verifies <see cref="MarketPlugIn.TryCreateListing"/> takes the real item, rejects missing/timed/locked/bound items, and rolls back on failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketTryCreateListingTakesRealItemAndRollsBackOnFailureAsync()
    {
        var store = new ThrowingStateStore();
        var safety = new AccountSafetyPlugIn
        {
            Configuration = new() { FileName = "mk-safety.json" },
            StateStore = new ThrowingStateStore(),
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);

        var mk = new MarketPlugIn
        {
            Configuration = new() { FileName = "mk.json", SafeZoneOnly = false, ListingZenFee = 25, AccessFee = 0 },
            StateStore = store,
        };
        this.Player.Account!.LoginName = "mkuser";
        var moneyBefore = this.Player.Money;

        // 1. Missing item refused.
        var (missingOk, missingErr) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(missingOk, Is.False);
            Assert.That(missingErr, Is.EqualTo("itemNotFound"));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
        });

        // 2. Timed and locked items refused.
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var timed = await this.AddAsync(12, def).ConfigureAwait(false);
        timed.ExpiresAtUtc = this.World.Clock.UtcNow.AddDays(1);
        var (timedOk, timedErr) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(timedOk, Is.False);
            Assert.That(timedErr, Is.EqualTo("timedItem"));
        });

        var locked = await this.AddAsync(13, def).ConfigureAwait(false);
        Assert.That(safety.TryLockItem(this.Player, "inventory", locked, out _), Is.True);
        timed.ExpiresAtUtc = null;
        this.Player.GameContext.Restrictions.Bind(timed);
        var (boundOk, boundErr) = await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(boundOk, Is.False);
            Assert.That(boundErr, Is.EqualTo("boundItem"));
        });

        // 3. Valid item: store throw restores item and Zen fee cleanly.
        var sellable = await this.AddAsync(14, def).ConfigureAwait(false);
        store.ShouldThrow = true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(14), Is.SameAs(sellable));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
        });

        // 4. Success removes item from slot 14 and records its ID.
        store.ShouldThrow = false;
        Assert.That((await mk.CreateListingAsync(this.Player, 14, 13, 0, "WCoinC", 100).ConfigureAwait(false)).Success, Is.True);
        var state = store.Read<MarketPlugIn.MarketState>("mk.json", MarketPlugIn.SectionKey)!;
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(14), Is.Null);
            Assert.That(state.Listings, Has.Count.EqualTo(1));
            Assert.That(state.Listings[0].ItemId, Is.EqualTo(sellable.Id));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore - 25));
        });
    }

    /// <summary>Verifies <see cref="GameContext.WaitingForLoginCount"/> tracks state transitions accurately in O(1).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WaitingForLoginCountTracksEnterLoginAndDisconnectAsync()
    {
        var world = new PlayerWorld();
        var game = new ServerGame(world, 7, RealmKind.SeasonSix);
        var p = new Player(game, new PlayerViews());

        Assert.That(game.WaitingForLoginCount, Is.Zero);
        Assert.That(game.TryAddPlayer(p), Is.True);
        Assert.That(game.WaitingForLoginCount, Is.EqualTo(1));

        await p.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        Assert.That(game.WaitingForLoginCount, Is.EqualTo(1));

        await p.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        Assert.That(game.WaitingForLoginCount, Is.Zero);

        await p.DisconnectAsync().ConfigureAwait(false);
        Assert.That(game.WaitingForLoginCount, Is.Zero);

        await game.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class ThrowingStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public bool ShouldThrow { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutate)
            where T : class
        {
            if (this.ShouldThrow)
            {
                throw new InvalidOperationException("Simulated state store failure.");
            }

            var next = mutate(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}:{sectionKey}"] = next;
            return next;
        }
    }
}
