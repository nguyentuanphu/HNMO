// <copyright file="ItemEndTimeExpiryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Layer C1 time-limited item expiration, binding, client sync, login removal, and periodic sweep.</summary>
[TestFixture]
internal sealed class ItemEndTimeExpiryTests : ActionTestBase
{
    /// <summary>Verifies <see cref="ItemExpiration.AsUtc(DateTime)"/>, <see cref="ItemExpiration.IsExpired"/>, <see cref="ItemExpiration.IsBoundToOwner"/>, and <see cref="GiftItemRegistry.TryUnbind"/>.</summary>
    [Test]
    public void HelpersNormalizeUtcCheckBoundariesAndProtectTimedItemsFromUnbind()
    {
        var unspecified = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Unspecified);
        var utc = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
        var local = utc.ToLocalTime();

        Assert.Multiple(() =>
        {
            Assert.That(ItemExpiration.AsUtc(unspecified), Is.EqualTo(utc));
            Assert.That(ItemExpiration.AsUtc(unspecified).Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(ItemExpiration.AsUtc(local), Is.EqualTo(utc));
            Assert.That(ItemExpiration.AsUtc(local).Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(ItemExpiration.AsUtc(utc), Is.EqualTo(utc));
            Assert.That(ItemExpiration.AsUtc((DateTime?)null), Is.Null);
        });

        var permanent = new Model.Item();
        var timed = new Model.Item { ExpiresAtUtc = utc };
        Assert.Multiple(() =>
        {
            Assert.That(ItemExpiration.IsExpired(permanent, utc), Is.False);
            Assert.That(ItemExpiration.IsExpired(timed, utc.AddTicks(-1)), Is.False);
            Assert.That(ItemExpiration.IsExpired(timed, utc), Is.True);
            Assert.That(ItemExpiration.IsExpired(timed, utc.AddSeconds(1)), Is.True);
        });

        var registry = GiftItemRegistry.Instance;
        var gift = new Model.Item();
        var normal = new Model.Item();
        registry.Bind(gift);
        registry.Bind(timed);

        Assert.Multiple(() =>
        {
            Assert.That(ItemExpiration.IsBoundToOwner(normal), Is.False);
            Assert.That(ItemExpiration.IsBoundToOwner(gift), Is.True);
            Assert.That(ItemExpiration.IsBoundToOwner(timed), Is.True);
            Assert.That(registry.TryUnbind(timed), Is.False);
            Assert.That(registry.IsBound(timed), Is.True);
            Assert.That(registry.TryUnbind(gift), Is.True);
            Assert.That(registry.IsBound(gift), Is.False);
            Assert.That(registry.TryUnbind(normal), Is.False);
        });
    }

    /// <summary>Verifies <see cref="PlayerRestrictions.IsBound"/> treats timed items as bound and blocks drop, NPC sell, trade move, and personal store listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimedItemsAreBlockedFromDropSellTradeMoveAndPersonalStoreAsync()
    {
        var restrictions = PlayerRestrictions.Instance;
        var def = this.Kind();
        (def.IsDroppable, def.IsSellableToNpc, def.IsTradable, def.IsPersonalStoreSellable) = (true, true, true, true);
        var timed = await this.AddAsync(20, def, 1).ConfigureAwait(false);
        timed.ExpiresAtUtc = this.World.Clock.UtcNow.AddHours(1);

        Assert.That(restrictions.IsBound(timed), Is.True);

        // Use real PlayerRestrictions for this test so PlayerRestrictions.IsBound -> ItemExpiration.IsBoundToOwner is exercised end-to-end.
        this.World.Restrictions = restrictions;
        var (player, _) = await this.EnterAsync("TimedPlayer").ConfigureAwait(false);
        try
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            (item.Definition, item.Durability, item.ExpiresAtUtc) = (def, 1, this.World.Clock.UtcNow.AddHours(1));
            Assert.That(await player.Inventory!.AddItemAsync(20, item).ConfigureAwait(false), Is.True);

            await new DropItemAction().DropItemAsync(player, 20, player.Position).ConfigureAwait(false);
            Assert.That(player.Inventory.GetItem(20), Is.SameAs(item));

            await new SellItemToNpcAction().SellItemAsync(player, 20).ConfigureAwait(false);
            Assert.That(player.Inventory.GetItem(20), Is.SameAs(item));

            await new SetItemPriceAction().SetPriceAsync(player, 20, 100).ConfigureAwait(false);
            Assert.That(item.StorePrice, Is.Null);

            // Crossing into personal store slot fails.
            await new MoveItemAction().MoveItemAsync(player, 20, Storages.Inventory, InventoryConstants.FirstStoreItemSlotIndex, Storages.PersonalStore).ConfigureAwait(false);
            Assert.That(player.Inventory.GetItem(20), Is.SameAs(item));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies <see cref="ItemExpirySender.ToExpirationUnixSeconds"/> clamps bounds and skips permanent items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExpirySenderClampsUnixSecondsAndSkipsPermanentItemsAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ItemExpirySender.ToExpirationUnixSeconds(new DateTime(1969, 12, 31, 0, 0, 0, DateTimeKind.Utc)), Is.EqualTo(1u));
            Assert.That(ItemExpirySender.ToExpirationUnixSeconds(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)), Is.EqualTo(1u));
            Assert.That(ItemExpirySender.ToExpirationUnixSeconds(new DateTime(2050, 1, 1, 0, 0, 0, DateTimeKind.Utc)), Is.EqualTo((uint)int.MaxValue));
        });

        var sample = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var expected = (uint)new DateTimeOffset(sample, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.That(ItemExpirySender.ToExpirationUnixSeconds(sample), Is.EqualTo(expected));

        var sent = new List<(ushort Slot, uint Expiry)>();
        var container = new RecordingExpiryViewContainer(sent);
        var customPlayer = new Player(this.World, container);
        try
        {
            var permanent = new Model.Item { ItemSlot = 12 };
            var timed = new Model.Item { ItemSlot = 13, ExpiresAtUtc = sample };

            await ItemExpirySender.SendItemExpiryAsync(customPlayer, permanent).ConfigureAwait(false);
            await ItemExpirySender.SendItemExpiryAsync(customPlayer, timed).ConfigureAwait(false);

            Assert.That(sent, Is.EqualTo(new[] { ((ushort)13, expected) }));
        }
        finally
        {
            await customPlayer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies login removal uses <c>updateClient: false</c>, audits <see cref="ItemMoveKinds.Expired"/>, and defers notice until map ready.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginRemovalAuditsAndDefersNoticeUntilClientReadyAsync()
    {
        var sink = new RecordingAuditSink();
        var def = this.Kind();
        def.Name = "Timed Sword";

        var character = this.World.Character();
        character.Name = "LoginTimed";
        var expired = new Model.Item
        {
            Id = Guid.NewGuid(),
            Definition = def,
            ItemSlot = 20,
            Durability = 1,
            ExpiresAtUtc = this.World.Clock.UtcNow.AddMinutes(-5),
        };
        character.Inventory!.Items.Add(expired);

        var (player, views) = await this.World.EnterAsync(character).ConfigureAwait(false);
        try
        {
            // EnterWorldAsync already called RemoveExpiredItemsAsync with Default/Null sink; verify item was removed and notice deferred.
            Assert.That(player.Inventory!.GetItem(20), Is.Null);
            var beforeReady = views.TakeLog();
            Assert.That(beforeReady, Does.Not.Contain("Timed Sword"));

            // Also verify explicit RemoveExpiredItemsAsync with audit sink & updateClient: false.
            var expired2 = player.PersistenceContext.CreateNew<Item>();
            (expired2.Definition, expired2.Durability, expired2.ExpiresAtUtc) = (def, 1, this.World.Clock.UtcNow.AddMinutes(-1));
            Assert.That(await player.Inventory.AddItemAsync(21, expired2).ConfigureAwait(false), Is.True);
            var removed = await ItemExpiration.RemoveExpiredItemsAsync(player, this.World.Clock.UtcNow, updateClient: false, sink).ConfigureAwait(false);
            Assert.That(removed, Is.EqualTo(new[] { "Timed Sword" }));
            Assert.That(sink.Records, Has.Count.EqualTo(1));
            Assert.That(sink.Records[0].MoveKind, Is.EqualTo(ItemMoveKinds.Expired));
            Assert.That(sink.Records[0].Slot, Is.EqualTo((ushort)21));

            // Warp/map ready triggers deferred login notices via public ClientReadyAfterMapChangeAsync path.
            var gate = new Model.ExitGate { Map = player.CurrentMap!.Definition, IsSpawnGate = true, X1 = 10, Y1 = 10, X2 = 10, Y2 = 10 };
            Assert.That(await player.WarpToAsync(gate).ConfigureAwait(false), Is.True);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(views.TakeLog(), Has.Some.Contains("Timed Sword"));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies periodic task defaults to 30 seconds, skips disconnected players, removes expired items, saves, notifies, and warps to safezone when an equipped item breaks map requirements.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PeriodicSweepRespectsIntervalDisconnectRemovesAndWarpsToSafezoneAsync()
    {
        Assert.That(ItemExpiryPeriodicTaskPlugIn.DefaultInterval, Is.EqualTo(TimeSpan.FromSeconds(30)));

        var clock = new AdvanceableTimeProvider(new DateTimeOffset(this.World.Clock.UtcNow, TimeSpan.Zero));
        var sink = new RecordingAuditSink();
        var task = new ItemExpiryPeriodicTaskPlugIn(TimeSpan.FromSeconds(30), clock, sink);

        // Configure a map requirement and safezone spawn gate so removing equipped wings triggers safezone warp.
        var mapDef = this.Player.CurrentMap!.Definition;
        mapDef.ExitGates.Add(new Model.ExitGate { Map = mapDef, IsSpawnGate = true, X1 = 10, Y1 = 10, X2 = 10, Y2 = 10 });
        var wingsSlot = new Model.ItemSlotType();
        wingsSlot.ItemSlots.Add(InventoryConstants.WingsSlot);
        var wingsDef = this.Kind();
        (wingsDef.Group, wingsDef.Number, wingsDef.Width, wingsDef.Height, wingsDef.MaximumItemLevel, wingsDef.Durability, wingsDef.Name, wingsDef.ItemSlot)
            = (12, 0, 2, 2, 11, 200, "Expired Wings", wingsSlot);

        var requirement = new Model.AttributeRequirement { Attribute = Stats.Level, MinimumValue = 999 };
        mapDef.MapRequirements.Add(requirement);

        var equipped = await this.AddAsync(InventoryConstants.WingsSlot, wingsDef, 1).ConfigureAwait(false);
        equipped.ExpiresAtUtc = clock.UtcNow.AddSeconds(10);

        // First tick runs immediately (not expired yet).
        await task.SweepPlayerAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(InventoryConstants.WingsSlot), Is.SameAs(equipped));

        // Advancing 15s (below 30s interval) does not sweep again.
        clock.Advance(TimeSpan.FromSeconds(15));
        await task.SweepPlayerAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Player.Inventory.GetItem(InventoryConstants.WingsSlot), Is.SameAs(equipped));

        // Advancing another 15s triggers sweep -> removes equipped item, audits Expired, sends notice.
        clock.Advance(TimeSpan.FromSeconds(15));
        await task.SweepPlayerAsync(this.Player).ConfigureAwait(false);

        var log = this.Views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory.GetItem(InventoryConstants.WingsSlot), Is.Null);
            Assert.That(sink.Records, Has.Count.EqualTo(1));
            Assert.That(sink.Records[0].MoveKind, Is.EqualTo(ItemMoveKinds.Expired));
            Assert.That(sink.Records[0].ItemName, Is.EqualTo("Expired Wings"));
            Assert.That(log, Has.Some.Contains("removed 7"));
            Assert.That(log, Has.Some.Contains("map"));
            Assert.That(log, Has.Some.Contains("Expired Wings"));
        });

        // Disconnected player is skipped cleanly without throwing.
        await this.Player.DisconnectAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(60));
        await task.SweepPlayerAsync(this.Player).ConfigureAwait(false);
    }

    private sealed class RecordingAuditSink : IItemExpiryAuditSink
    {
        public List<ItemExpiryAuditRecord> Records { get; } = [];

        public ValueTask RecordExpiredAsync(ItemExpiryAuditRecord record, System.Threading.CancellationToken cancellationToken = default)
        {
            this.Records.Add(record);
            return default;
        }
    }

    private sealed class RecordingExpiryViewContainer(List<(ushort Slot, uint Expiry)> sent) : ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>, IPeriodItemInfoPlugIn
    {
        public T? GetPlugIn<T>()
            where T : class, HNMO.Core.PlugIns.IViewPlugIn
            => this as T;

        public ValueTask SendPeriodItemInfoAsync(ushort itemSlot, uint expirationUnixSeconds)
        {
            sent.Add((itemSlot, expirationUnixSeconds));
            return default;
        }
    }

    private sealed class AdvanceableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public DateTime UtcNow => this._utcNow.UtcDateTime;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow += delta;
    }
}
