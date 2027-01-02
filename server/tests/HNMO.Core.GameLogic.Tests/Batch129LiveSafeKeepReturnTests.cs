// <copyright file="Batch129LiveSafeKeepReturnTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 129 tests verifying that items queued at <see cref="StorageLayout.NoSlot"/> return live
/// as soon as a player frees a bag slot while online, and remain safely deferred during trade or
/// backup-inventory sessions.
/// </summary>
[TestFixture]
internal sealed class Batch129LiveSafeKeepReturnTests
{
    private const byte BagStart = 12;
    private const int BagSlotCount = 64;
    private const int HighMaxMoney = 2_000_000_000;

    /// <summary>
    /// Dropping one item from a full bag while online immediately places a queued
    /// <see cref="StorageLayout.NoSlot"/> item into the freed slot, fires <c>IItemAppearPlugIn</c>,
    /// and preserves exact serials with zero loss or duplication.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DropItemPlacesPendingNoSlotItemLiveAsync()
    {
        var (world, player, views, _, pendingSerial, allSerials) = await CreateFullBagWithPendingItemAsync("LiveDrop").ConfigureAwait(false);
        await using var scope = player.ConfigureAwait(false);
        var freedSerial = player.Inventory!.GetItem(BagStart)!.Serial!.Value;
        views.TakeLog();

        await new DropItemAction().DropItemAsync(player, BagStart, new Point(101, 100)).ConfigureAwait(false);

        var log = views.TakeLog();
        var dropIndex = log.IndexOf($"dropped {BagStart} True");
        var appearIndex = log.ToList().FindIndex(entry => entry.StartsWith($"new {BagStart} x", StringComparison.Ordinal));
        var items = player.Inventory.ItemStorage.Items.ToList();
        var returnedItem = items.Single(i => i.Serial == pendingSerial);
        var expectedRemaining = allSerials.Where(s => s != freedSerial).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(dropIndex, Is.GreaterThanOrEqualTo(0), "Drop action must succeed and notify the client.");
            Assert.That(appearIndex, Is.GreaterThan(dropIndex), "IItemAppearPlugIn must fire after drop success so the client frees the slot first.");
            Assert.That(returnedItem.ItemSlot, Is.EqualTo(BagStart), "Queued item must immediately move into the freed slot.");
            Assert.That(items.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No item may remain stuck at NoSlot.");
            Assert.That(items.Select(i => i.Serial), Is.EquivalentTo(expectedRemaining), "Exact serials must be preserved with zero loss or duplication.");
        });
    }

    /// <summary>
    /// Selling one item to a merchant NPC from a full bag while online immediately places a queued
    /// <see cref="StorageLayout.NoSlot"/> item into the freed slot, fires <c>IItemAppearPlugIn</c>,
    /// and preserves exact serials with zero loss or duplication.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellItemToNpcPlacesPendingNoSlotItemLiveAsync()
    {
        var (world, player, views, _, pendingSerial, allSerials) = await CreateFullBagWithPendingItemAsync("LiveSell").ConfigureAwait(false);
        await using var scope = player.ConfigureAwait(false);
        var freedSerial = player.Inventory!.GetItem(BagStart)!.Serial!.Value;

        var merchant = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.Merchant, Number = 251, Designation = "Merchant", MerchantStore = new Model.ItemStorage() },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };

        await new TalkNpcAction().TalkToNpcAsync(player, merchant).ConfigureAwait(false);
        views.TakeLog();

        var sold = await new SellItemToNpcAction().SellItemAsync(player, BagStart).ConfigureAwait(false);

        var log = views.TakeLog();
        var soldIndex = log.IndexOf("sold True");
        var appearIndex = log.ToList().FindIndex(entry => entry.StartsWith($"new {BagStart} x", StringComparison.Ordinal));
        var items = player.Inventory.ItemStorage.Items.ToList();
        var returnedItem = items.Single(i => i.Serial == pendingSerial);
        var expectedRemaining = allSerials.Where(s => s != freedSerial).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(sold, Is.True, "Sell action must succeed.");
            Assert.That(soldIndex, Is.GreaterThanOrEqualTo(0), "Sell success notification must be sent.");
            Assert.That(appearIndex, Is.GreaterThan(soldIndex), "IItemAppearPlugIn must fire after sell success so the client frees the slot first.");
            Assert.That(returnedItem.ItemSlot, Is.EqualTo(BagStart), "Queued item must immediately move into the freed slot.");
            Assert.That(items.Any(i => i.ItemSlot == StorageLayout.NoSlot), Is.False, "No item may remain stuck at NoSlot.");
            Assert.That(items.Select(i => i.Serial), Is.EquivalentTo(expectedRemaining), "Exact serials must be preserved with zero loss or duplication.");
        });
    }

    /// <summary>
    /// <see cref="TemporaryStorageReturner.TryPlacePendingItemsLiveAsync"/> returns <c>0</c> and
    /// leaves <see cref="StorageLayout.NoSlot"/> items queued while <see cref="Player.TradeSession"/>
    /// or <see cref="Player.BackupInventory"/> is active.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TryPlacePendingItemsLiveSkipsWhenTradeOrBackupActiveAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        var itemDef = AddUnitItemDefinition(world);

        var traderChar = world.Character();
        traderChar.Id = Guid.NewGuid();
        traderChar.Name = "GuardTrader";
        var (trader, traderViews) = await world.EnterAsync(traderChar).ConfigureAwait(false);
        await using var traderScope = trader.ConfigureAwait(false);

        var partnerChar = world.Character();
        partnerChar.Id = Guid.NewGuid();
        partnerChar.Name = "GuardPartner";
        var (partner, _) = await world.EnterAsync(partnerChar).ConfigureAwait(false);
        await using var partnerScope = partner.ConfigureAwait(false);

        var pending = CreateItem(itemDef, StorageLayout.NoSlot);
        lock (trader.Inventory!.ItemStorage)
        {
            trader.Inventory.ItemStorage.Items.Add(pending);
        }

        // Guard 1: active trade session.
        Assert.That(await new TradeRequestAction().RequestTradeAsync(trader, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(trader.TradeSession, Is.Not.Null);

        traderViews.TakeLog();
        var placedDuringTrade = await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(trader).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(placedDuringTrade, Is.EqualTo(0), "Must not place pending items while TradeSession is active.");
            Assert.That(pending.ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "Pending item must stay queued at NoSlot during trade.");
            Assert.That(traderViews.TakeLog().Any(entry => entry.StartsWith("new ", StringComparison.Ordinal)), Is.False);
        });

        await new TradeCancelAction().CancelTradeAsync(trader).ConfigureAwait(false);
        Assert.That(trader.TradeSession, Is.Null);

        // Guard 2: active BackupInventory (Chaos Machine window with an offered item).
        var offered = CreateItem(itemDef, BagStart);
        await trader.Inventory.AddItemAsync(BagStart, offered).ConfigureAwait(false);
        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };
        await new TalkNpcAction().TalkToNpcAsync(trader, machine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(trader, BagStart, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(trader.BackupInventory, Is.Not.Null);

        traderViews.TakeLog();
        var placedDuringBackup = await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(trader).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(placedDuringBackup, Is.EqualTo(0), "Must not place pending items while BackupInventory is active.");
            Assert.That(pending.ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "Pending item must stay queued at NoSlot while BackupInventory is active.");
            Assert.That(traderViews.TakeLog().Any(entry => entry.StartsWith("new ", StringComparison.Ordinal)), Is.False);
        });
    }

    private static async Task<(
        PlayerWorld World,
        Player Player,
        PlayerViews Views,
        Model.ItemDefinition ItemDef,
        Guid PendingSerial,
        List<Guid> AllSerials)> CreateFullBagWithPendingItemAsync(string name)
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        var itemDef = AddUnitItemDefinition(world);

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = name;
        character.Inventory!.Money = 1_000;

        var (player, views) = await world.EnterAsync(character).ConfigureAwait(false);
        var allSerials = new List<Guid>(BagSlotCount + 1);
        for (var slot = BagStart; slot < BagStart + BagSlotCount; slot++)
        {
            var filler = CreateItem(itemDef, (byte)slot);
            allSerials.Add(filler.Serial!.Value);
            Assert.That(await player.Inventory!.AddItemAsync((byte)slot, filler).ConfigureAwait(false), Is.True, $"Bag slot {slot} must fill cleanly.");
        }

        var pending = CreateItem(itemDef, StorageLayout.NoSlot);
        var pendingSerial = pending.Serial!.Value;
        allSerials.Add(pendingSerial);
        lock (player.Inventory!.ItemStorage)
        {
            player.Inventory.ItemStorage.Items.Add(pending);
        }

        return (world, player, views, itemDef, pendingSerial, allSerials);
    }

    private static Model.ItemDefinition AddUnitItemDefinition(PlayerWorld world)
    {
        var itemDef = ModelBuilder.Definition();
        (itemDef.Width, itemDef.Height, itemDef.Name) = (1, 1, "LiveUnitGem");
        itemDef.IsDroppable = true;
        itemDef.IsSellableToNpc = true;
        itemDef.Value = 100;
        itemDef.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(itemDef);
        return itemDef;
    }

    private static Model.Item CreateItem(Model.ItemDefinition definition, byte slot)
    {
        var item = ModelBuilder.Item(definition);
        item.Id = Guid.NewGuid();
        item.Durability = 1;
        item.Serial = Guid.NewGuid();
        item.ItemSlot = slot;
        return item;
    }
}
