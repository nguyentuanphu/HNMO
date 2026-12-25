// <copyright file="InventoryBackupRollbackTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;

/// <summary>
/// While a trade (or a crafting window) is open, the slots of the items are remembered. A cancel gives back
/// what is in the offer, and nothing else. Changes of the inventory by the player are refused in the meantime.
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
    /// A cancelled trade gives back what was offered and nothing else: money earned and paid, a new item, a moved item
    /// and used up pieces stay as they are.
    /// </summary>
    [Test]
    public async ValueTask ACancelledTradeOnlyGivesBackTheOfferAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var offered = CreateItem(durability: 1);
        var moved = CreateItem(durability: 1);
        var usedUp = CreateItem(durability: 1);
        await player.Inventory!.AddItemAsync(BagSlot, offered).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(BagSlot + 1, moved).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(BagSlot + 2, usedUp).ConfigureAwait(false);
        player.Money = 1000;
        await OpenTradeAsync(player).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(player, BagSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(player, 400).ConfigureAwait(false);
        Assert.That(player.TemporaryStorage!.Items, Does.Contain(offered), "test setup");
        Assert.That(player.Money, Is.EqualTo(600), "test setup");
        await new MoveItemAction().MoveItemAsync(player, BagSlot + 1, Storages.Inventory, BagSlot + 4, Storages.Inventory).ConfigureAwait(false);
        await player.Inventory.RemoveItemAsync(usedUp).ConfigureAwait(false);
        var reward = CreateItem(durability: 1);
        await player.Inventory.AddItemAsync(BagSlot + 3, reward).ConfigureAwait(false);
        player.TryAddMoney(50);
        player.TryRemoveMoney(20);

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(1030));
            Assert.That(player.TradingMoney, Is.Zero);
            Assert.That(player.Inventory.GetItem(BagSlot), Is.SameAs(offered));
            Assert.That(player.Inventory.GetItem(BagSlot + 4), Is.SameAs(moved));
            Assert.That(player.Inventory.GetItem(BagSlot + 3), Is.SameAs(reward));
            Assert.That(player.Inventory.Items, Does.Not.Contain(usedUp));
            Assert.That(player.Inventory.ItemStorage.Items, Has.Count.EqualTo(3));
            Assert.That(player.TemporaryStorage.Items, Is.Empty);
            Assert.That(player.BackupInventory, Is.Null);
        });
    }

    /// <summary>
    /// An offered item whose former slot is taken goes to another free slot. Without any free slot it's still saved with
    /// the inventory, and gets a place when the character enters again.
    /// </summary>
    /// <param name="isFull">If set to <c>true</c>, no slot is free at all.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask AnOfferedItemIsNeverLostAsync(bool isFull)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var offered = CreateItem(durability: 1);
        await player.Inventory!.AddItemAsync(BagSlot, offered).ConfigureAwait(false);
        await OpenTradeAsync(player).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, BagSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        Assert.That(player.TemporaryStorage!.Items, Does.Contain(offered), "test setup");
        await player.Inventory.AddItemAsync(BagSlot, CreateItem(durability: 1)).ConfigureAwait(false);
        while (isFull && await player.Inventory.AddItemAsync(CreateItem(durability: 1, CreateStackableDefinition())).ConfigureAwait(false))
        {
            // Until it's full.
        }

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory.ItemStorage.Items.Count(i => ReferenceEquals(i, offered)), Is.EqualTo(1));
        Assert.That(player.Inventory.Items.Contains(offered), Is.EqualTo(!isFull));
        Assert.That(offered.ItemSlot, Is.GreaterThanOrEqualTo(InventoryConstants.EquippableSlotsCount));
        if (isFull)
        {
            foreach (var other in player.Inventory.Items.Where(i => i.Definition!.Group == 14).ToList())
            {
                await player.Inventory.RemoveItemAsync(other).ConfigureAwait(false);
            }

            Assert.That(new InventoryStorage(player, player.GameContext).Items, Does.Contain(offered));
        }
    }

    /// <summary>
    /// The former slot of a small offered item is taken: it doesn't get the place of a big one which goes back as well.
    /// </summary>
    [Test]
    public async ValueTask ASmallItemDoesNotTakeThePlaceOfABigOneAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var small = CreateItem(durability: 1);
        var bigDefinition = CreateStackableDefinition();
        bigDefinition.Width = 2;
        bigDefinition.Height = 2;
        var big = CreateItem(durability: 1, bigDefinition);
        await player.Inventory!.AddItemAsync(BagSlot, small).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(BagSlot + 1, big).ConfigureAwait(false);
        await OpenTradeAsync(player).ConfigureAwait(false);
        foreach (var (item, slot) in new[] { (small, (byte)0), (big, (byte)1) })
        {
            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            Assert.That(await player.TemporaryStorage!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True, "test setup");
        }

        await player.Inventory.AddItemAsync(BagSlot, CreateItem(durability: 1)).ConfigureAwait(false);

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(BagSlot + 1), Is.SameAs(big));
        Assert.That(player.Inventory.Items, Does.Contain(small));
    }

    /// <summary>
    /// A worn item which was offered is worn again after the cancellation, but not if something else was put on
    /// meanwhile, e.g. a two-handed weapon instead of an offered shield.
    /// </summary>
    /// <param name="isOtherPutOn">If set to <c>true</c>, another item was put on meanwhile.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask AnOfferedWornItemIsOnlyWornAgainWithTheSameEquipmentAsync(bool isOtherPutOn)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var offered = CreateItem(durability: 1);
        await player.Inventory!.AddItemAsync(InventoryConstants.RightHandSlot, offered).ConfigureAwait(false);
        await OpenTradeAsync(player).ConfigureAwait(false);
        await player.Inventory.RemoveItemAsync(offered).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(0, offered).ConfigureAwait(false);
        if (isOtherPutOn)
        {
            await player.Inventory.AddItemAsync(InventoryConstants.LeftHandSlot, CreateItem(durability: 1)).ConfigureAwait(false);
        }

        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory.Items, Does.Contain(offered));
        Assert.That(offered.ItemSlot == InventoryConstants.RightHandSlot, Is.EqualTo(!isOtherPutOn));
    }

    /// <summary>
    /// The money of a finished trade isn't given back by the cancellation of a later one, nor when the player leaves.
    /// </summary>
    /// <param name="isLeaving">If set to <c>true</c>, the player leaves the game instead of cancelling a later trade.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask MoneyOfAFinishedTradeStaysWithThePartnerAsync(bool isLeaving)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        player.Money = 1000;
        var partner = await OpenTradeAsync(player).ConfigureAwait(false);
        var partnerMoney = partner.Money;
        var storage = player.Inventory!.ItemStorage;
        await new TradeMoneyAction().TradeMoneyAsync(player, 400).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(player, TradeButtonState.Checked).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(partner.Money, Is.EqualTo(partnerMoney + 400), "test setup");

        if (isLeaving)
        {
            await player.RemoveFromGameAsync().ConfigureAwait(false);
        }
        else
        {
            Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
            await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);
        }

        Assert.That(storage.Money, Is.EqualTo(600));
        Assert.That(partner.Money, Is.EqualTo(partnerMoney + 400));
    }

    /// <summary>
    /// The backups of both traders are made while nothing else can change their bag: the lock of each is held
    /// when its bag is read for the backup.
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

    /// <summary>Tells if the player's lock was held at the last read of the bag before the backup existed.</summary>
    private static Func<bool?> ObserveLock(Player player)
    {
        bool? isHeld = null;
        var adapter = typeof(ItemStorageAdapter).GetField("_adapter", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player.Inventory!.ItemStorage)!;
        var field = adapter.GetType().GetField("_actualCollection", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(adapter, new ObservedItems((ICollection<Item>)field.GetValue(adapter)!, () =>
        {
            if (player.BackupInventory is null)
            {
                using var patience = new CancellationTokenSource(100);
                var other = DetachedTask.Run(() => player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(true), patience.Token).AsTask());
                isHeld = !Task.WhenAny(other).ContinueWith(_ => other.IsCompletedSuccessfully, TaskScheduler.Default).GetAwaiter().GetResult();
            }
        }));
        return () => isHeld;
    }

    private static async ValueTask<(Player Player, Player Partner)> OpenTradeAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        return (player, await OpenTradeAsync(player).ConfigureAwait(false));
    }

    private static async ValueTask<Player> OpenTradeAsync(Player player)
    {
        var partner = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        player.Position = new Point(10, 10);
        partner.Position = new Point(11, 10);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened), "test setup");
        return partner;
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

    /// <summary>The items of a storage, which tell when they are read.</summary>
    private sealed class ObservedItems(ICollection<Item> items, Action onRead) : ICollection<Item>
    {
        public int Count => items.Count;

        public bool IsReadOnly => false;

        public void Add(Item item) => items.Add(item);

        public void Clear() => items.Clear();

        public bool Contains(Item item) => items.Contains(item);

        public void CopyTo(Item[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

        public bool Remove(Item item) => items.Remove(item);

        public IEnumerator<Item> GetEnumerator()
        {
            onRead();
            return items.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
