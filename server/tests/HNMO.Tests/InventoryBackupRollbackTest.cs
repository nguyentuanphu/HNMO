// <copyright file="InventoryBackupRollbackTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Pathfinding;

/// <summary>
/// While a trade (or a crafting window) is open, the inventory has a backup, and a cancel rolls the
/// inventory back to it. Changes of the inventory in the meantime must not be possible, otherwise the
/// rollback duplicates (or loses) what changed: a dropped item comes back while it lies on the ground,
/// a stacked item comes back while the target keeps its pieces, a sold store item comes back to the seller.
/// </summary>
[TestFixture]
public class InventoryBackupRollbackTest
{
    private const byte BagSlot = 20;

    /// <summary>
    /// An item can't be dropped while a trade is open, so cancelling the trade can't give it back
    /// while it lies on the ground.
    /// </summary>
    [Test]
    public async ValueTask DropDuringTradeIsRefusedAsync()
    {
        var (player, partner) = await OpenTradeAsync().ConfigureAwait(false);
        var item = CreateItem(durability: 1);
        await player.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false);
        player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);

        await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMap!.GetDropsInRange(player.Position, 5).OfType<DroppedItem>(), Is.Empty, "dropped");
            Assert.That(player.Inventory.Items, Does.Contain(item));
            Assert.That(partner.TradingPartner, Is.Null);
        });
    }

    /// <summary>
    /// A stack can't be put completely onto another one while a trade is open: the cancel would bring
    /// the moved stack back while the target keeps its pieces.
    /// </summary>
    [Test]
    public async ValueTask CompleteStackDuringTradeIsRefusedAsync()
    {
        var (player, _) = await OpenTradeAsync().ConfigureAwait(false);
        var definition = CreateStackableDefinition();
        var moved = CreateItem(durability: 5, definition);
        var target = CreateItem(durability: 5, definition);
        await player.Inventory!.AddItemAsync(BagSlot, moved).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(BagSlot + 1, target).ConfigureAwait(false);
        player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);

        await new MoveItemAction().MoveItemAsync(player, BagSlot, Storages.Inventory, BagSlot + 1, Storages.Inventory).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        var pieces = player.Inventory.Items.Where(i => i.Definition == definition).Sum(i => i.Durability);
        Assert.That(pieces, Is.EqualTo(10), "pieces after the cancelled trade");
    }

    /// <summary>
    /// A complete stack outside of a trade still works.
    /// </summary>
    [Test]
    public async ValueTask CompleteStackOutsideOfTradeWorksAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = CreateStackableDefinition();
        var moved = CreateItem(durability: 5, definition);
        var target = CreateItem(durability: 5, definition);
        await player.Inventory!.AddItemAsync(BagSlot, moved).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(BagSlot + 1, target).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(player, BagSlot, Storages.Inventory, BagSlot + 1, Storages.Inventory).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(target.Durability, Is.EqualTo(10));
            Assert.That(player.Inventory.Items, Does.Not.Contain(moved));
        });
    }

    /// <summary>
    /// A store item can't be bought while the seller has a trade open: cancelling it would give the
    /// sold item back to the seller.
    /// </summary>
    [Test]
    public async ValueTask StorePurchaseWhileTheSellerTradesIsRefusedAsync()
    {
        var (seller, _) = await OpenTradeAsync().ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(seller.GameContext).ConfigureAwait(false);
        buyer.Money = 50000;
        var storeItem = CreateItem(durability: 1);
        storeItem.StorePrice = 1500;
        Assert.That(await seller.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, storeItem).ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        seller.BackupInventory = new BackupItemStorage(seller.Inventory!.ItemStorage);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, InventoryConstants.FirstStoreItemSlotIndex).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(buyer.Inventory!.Items, Does.Not.Contain(storeItem));
            Assert.That(buyer.Money, Is.EqualTo(50000));
        });
    }

    /// <summary>A worn item isn't repaired while a trade is open, neither alone nor with all others; afterwards it is.</summary>
    /// <param name="all">If set to <c>true</c>, all worn items are repaired.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask RepairDuringTradeIsRefusedAsync(bool all)
    {
        var (player, _) = await OpenTradeAsync().ConfigureAwait(false);
        var item = CreateItem(durability: 1);
        item.Definition!.ItemSlot = new HNMO.Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.LeftHandSlot } };
        Assert.That(await player.Inventory!.AddItemAsync(InventoryConstants.LeftHandSlot, item).ConfigureAwait(false), Is.True);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Money = 1_000_000;
        player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);
        ValueTask RepairAsync() => all ? new ItemRepairAction().RepairAllItemsAsync(player) : new ItemRepairAction().RepairItemAsync(player, InventoryConstants.LeftHandSlot);

        await RepairAsync().ConfigureAwait(false);
        Assert.That(item.Durability, Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(1_000_000));

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);
        await RepairAsync().ConfigureAwait(false);
        Assert.That(item.Durability, Is.EqualTo(10));
    }

    /// <summary>
    /// A reward which comes while a trade is open waits instead of being given: the cancel would take it away again.
    /// </summary>
    /// <param name="source">Who gives the reward.</param>
    [TestCase("guild")]
    [TestCase("s6")]
    [TestCase("s9")]
    public async ValueTask ARewardDuringTradeWaitsAsync(string source)
    {
        var (player, _) = await OpenTradeAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var money = player.Money;
        ValueTask<bool> GiveAsync() => source switch
        {
            "guild" => GuildsPlugIn.GiveGoodsAsync(player, new MissionReward { Zen = 500 }),
            "s6" => S6EventsEngine.TryDeliverGoodsAsync(player, new S6EventsOwedReward { Zen = 500 }),
            _ => SeasonNineEventsEngine.TryDeliverGoodsAsync(player, new S9EventOwedReward { Zen = 500 }),
        };

        Assert.That(await GiveAsync().ConfigureAwait(false), Is.False, "it waits");
        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(money));

        Assert.That(await GiveAsync().ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.EqualTo(money + 500));
    }

    /// <summary>
    /// The backups of both traders are made while nothing else can change their bag or money: the lock of each is held
    /// when its bag and money are read for the backup.
    /// </summary>
    [Test]
    public async ValueTask TheBackupIsMadeUnderTheTradersOwnLockAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        player.Position = new Point(10, 10);
        partner.Position = new Point(11, 10);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        var playerLock = ObserveLock(player);
        var partnerLock = ObserveLock(partner);

        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);

        Assert.That(player.BackupInventory, Is.Not.Null, "test setup");
        Assert.That(playerLock(), Is.True);
        Assert.That(partnerLock(), Is.True);
    }

    /// <summary>Tells if the player's lock was held at the last read of the bag's money before the backup existed.</summary>
    private static Func<bool?> ObserveLock(Player player)
    {
        bool? isHeld = null;
        var storage = player.SelectedCharacter!.Inventory!;
        var money = storage.Money;
        Moq.Mock.Get(storage).SetupGet(s => s.Money).Returns(() =>
        {
            if (player.BackupInventory is null)
            {
                using var patience = new CancellationTokenSource(100);
                var other = DetachedTask.Run(() => player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(true), patience.Token).AsTask());
                isHeld = !Task.WhenAny(other).ContinueWith(_ => other.IsCompletedSuccessfully, TaskScheduler.Default).GetAwaiter().GetResult();
            }

            return money;
        });
        return () => isHeld;
    }

    private static async ValueTask<(Player Player, Player Partner)> OpenTradeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        player.Position = new Point(10, 10);
        partner.Position = new Point(11, 10);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened), "test setup");
        return (player, partner);
    }

    private static HNMO.Persistence.BasicModel.ItemDefinition CreateStackableDefinition()
    {
        return new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Name = "Healing Potion",
            Group = 14,
            Number = 1,
            Width = 1,
            Height = 1,
            Durability = 20,
            IsDroppable = true,
            IsTradable = true,
            IsStorable = true,
        };
    }

    private static HNMO.Persistence.BasicModel.Item CreateItem(byte durability, ItemDefinition? definition = null)
    {
        definition ??= new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Name = "Kris",
            Width = 1,
            Height = 2,
            Durability = 10,
            IsDroppable = true,
            IsTradable = true,
            IsPersonalStoreSellable = true,
            IsStorable = true,
            IsSellableToNpc = true,
            IsRepairable = true,
        };

        return new HNMO.Persistence.BasicModel.Item { Id = Guid.NewGuid(), Definition = definition, Durability = durability };
    }
}
