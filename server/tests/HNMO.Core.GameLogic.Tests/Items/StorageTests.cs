// <copyright file="StorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Items;

using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the storages with stored items.</summary>
[TestFixture]
internal class StorageTests
{
    private readonly Model.ItemStorage _stored = new();

    /// <summary>Starts with an empty storage.</summary>
    [SetUp]
    public void SetUp()
    {
        this._stored.Items.Clear();
        this._stored.Money = 0;
    }

    /// <summary>The inventory, its extensions and the store are parts of one list of items.</summary>
    [Test]
    public void PartsOfTheInventory()
    {
        var items = new byte[] { 0, 12, 75, 76, 107, 108, 204, 235, 236 }.Select(x => this.Stored(x)).ToArray();
        var inventory = new InventoryStorage(this._stored, 1);
        var shop = new ShopStorage(this._stored);
        Assert.That(inventory.Items, Is.EqualTo(items.Take(3)));
        Assert.That(inventory.Extensions.SelectMany(x => x.Items), Is.EqualTo(new[] { items[3], items[4], items[8] }));
        Assert.That(shop.Items, Is.EqualTo(items[6..8]));
        Assert.That(inventory.UnplacedItems.Concat(shop.UnplacedItems), Is.Empty);
        Assert.That(new byte[] { 0, 76, 236, 13, 108, 204 }.Select(inventory.GetItem), Is.EqualTo(new[] { items[0], items[3], items[8], null, null, null }));
        Assert.That(inventory.EquippedItems, Is.EqualTo(new[] { items[0], items[8] }));
    }

    /// <summary>An item which finds no place when it's loaded stays stored, and is reported.</summary>
    [Test]
    public void WithoutPlace()
    {
        var first = this.Stored(0, 2, 2);
        var covered = this.Stored(9);
        var withoutKind = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 20 };
        this._stored.Items.Add(withoutKind);
        var storage = new Storage(StorageLayout.Vault, this._stored);
        Assert.That(storage.Items, Is.EqualTo(new[] { first }));
        Assert.That(storage.UnplacedItems, Is.EqualTo(new[] { covered, withoutKind }));
        Assert.That(this._stored.Items, Has.Count.EqualTo(3));
    }

    /// <summary>An item is put in a slot only when it fits, and then it's stored with its slot.</summary>
    [Test]
    public async Task AddAsync()
    {
        var storage = new Storage(StorageLayout.Temporary, this._stored);
        var item = Item(2, 2);
        Assert.That(await storage.AddItemAsync(7, item).ConfigureAwait(false), Is.False);
        Assert.That(this._stored.Items, Is.Empty);
        Assert.That(await storage.AddItemAsync(6, item).ConfigureAwait(false), Is.True);
        Assert.That((item.ItemSlot, this._stored.Items.Single(), storage.GetItem(6)), Is.EqualTo(((byte)6, item, item)));
        Assert.That(await storage.AddItemAsync(32, Item()).ConfigureAwait(false), Is.False);
        Assert.That(await storage.AddItemAsync(0, new Model.Item()).ConfigureAwait(false), Is.False);
        Assert.That(storage.FreeSlots, Is.EqualTo(Enumerable.Range(0, 32).Except([6, 7, 14, 15])));
    }

    /// <summary>The same item can't be in a storage twice.</summary>
    [Test]
    public async Task AddTwiceAsync()
    {
        var storage = new Storage(StorageLayout.Temporary, this._stored);
        var item = Item();
        await storage.AddItemAsync(1, item).ConfigureAwait(false);
        Assert.That(await storage.AddItemAsync(2, item).ConfigureAwait(false), Is.False);
        Assert.That((item.ItemSlot, this._stored.Items.Count), Is.EqualTo(((byte)1, 1)));
    }

    /// <summary>Without a slot, the first free place counts, then the extensions, but not the slot of the pentagram.</summary>
    [Test]
    public async Task FirstPlaceAsync()
    {
        var inventory = new InventoryStorage(this._stored, 1);
        var slots = new List<byte?>();
        for (var i = 0; i < 4; i++)
        {
            var item = Item(8, 4);
            slots.Add(inventory.CheckInvSpace(item));
            Assert.That(await inventory.AddItemAsync(item).ConfigureAwait(false), Is.EqualTo(i < 3));
        }

        Assert.That(slots, Is.EqualTo(new byte?[] { 12, 44, 76, null }));
        Assert.That(this._stored.Items.Select(x => x.ItemSlot), Is.EqualTo(new byte[] { 12, 44, 76 }));
    }

    /// <summary>Only the one who really took an item gets it, also after its kind got another size.</summary>
    [Test]
    public async Task RemoveAsync()
    {
        var inventory = new InventoryStorage(this._stored, 1);
        var item = Item(2, 2);
        await inventory.AddItemAsync(76, item).ConfigureAwait(false);
        item.Definition!.Width = 1;
        var stranger = Item();
        stranger.ItemSlot = 76;
        Assert.That(await inventory.RemoveItemAsync(stranger).ConfigureAwait(false), Is.False);
        Assert.That(await inventory.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
        Assert.That(await inventory.RemoveItemAsync(item).ConfigureAwait(false), Is.False);
        Assert.That((this._stored.Items.Count, inventory.FreeSlots.Count()), Is.EqualTo((0, 96)));
    }

    /// <summary>All items move, or none.</summary>
    /// <param name="width">The width of the last item.</param>
    /// <param name="isMoved">If set to <c>true</c>, all items fit.</param>
    [TestCase(8, true)]
    [TestCase(9, false)]
    public async Task TakeAllAsync(int width, bool isMoved)
    {
        var source = new Storage(StorageLayout.Temporary, new TemporaryItemStorage());
        var items = new[] { Item(2, 2), Item() };
        await source.AddItemAsync(3, items[0]).ConfigureAwait(false);
        await source.AddItemAsync(31, items[1]).ConfigureAwait(false);
        this.Stored(0);
        items[1].Definition!.Width = (byte)width;
        var target = new Storage(StorageLayout.Vault, this._stored);
        Assert.That(await target.TryTakeAllAsync(source).ConfigureAwait(false), Is.EqualTo(isMoved));
        Assert.That(items.Select(x => x.ItemSlot), Is.EqualTo(isMoved ? new byte[] { 1, 16 } : new byte[] { 3, 31 }));
        Assert.That((source.Items.Count, source.ItemStorage.Items.Count, target.Items.Count, this._stored.Items.Count), Is.EqualTo(isMoved ? (0, 0, 3, 3) : (2, 2, 1, 1)));
    }

    /// <summary>Finds items by their kind, also in the extensions.</summary>
    [Test]
    public void Find()
    {
        var item = this.Stored(80);
        this.Stored(12);
        Assert.That(new InventoryStorage(this._stored, 1).FindItemsByDefinition(item.Definition!), Is.EqualTo(new[] { item }));
    }

    /// <summary>Clearing the inventory doesn't touch the items of the store.</summary>
    [Test]
    public void Clear()
    {
        this.Stored(0);
        this.Stored(80);
        var sold = this.Stored(204);
        var inventory = new InventoryStorage(this._stored, 1);
        inventory.Clear();
        Assert.That(this._stored.Items, Is.EqualTo(new[] { sold }));
        Assert.That(inventory.FreeSlots.Count(), Is.EqualTo(96));
    }

    /// <summary>The money never gets negative.</summary>
    [Test]
    public void Money()
    {
        var storage = new Storage(StorageLayout.Vault, this._stored);
        Assert.That((storage.TryAddMoney(50), storage.TryRemoveMoney(51), storage.TryRemoveMoney(20), storage.TryAddMoney(int.MaxValue)), Is.EqualTo((true, false, true, false)));
        Assert.That(this._stored.Money, Is.EqualTo(30));
    }

    /// <summary>A two-handed item and one of the other hand exclude each other, but stored ones are kept.</summary>
    [Test]
    public async Task HandsAsync()
    {
        var shield = Item(1, 1, 1);
        shield.Definition!.Group = 6;
        var twoHanded = Item(2, 1, 0);
        var inventory = new InventoryStorage(this._stored, 0);
        await inventory.AddItemAsync(1, shield).ConfigureAwait(false);
        Assert.That(await inventory.AddItemAsync(0, twoHanded).ConfigureAwait(false), Is.False);
        await inventory.RemoveItemAsync(shield).ConfigureAwait(false);
        Assert.That(await inventory.AddItemAsync(0, twoHanded).ConfigureAwait(false), Is.True);
        Assert.That(await inventory.AddItemAsync(1, shield).ConfigureAwait(false), Is.False);
        shield.ItemSlot = 1;
        this._stored.Items.Add(shield);
        Assert.That(new InventoryStorage(this._stored, 0).EquippedItems, Is.EqualTo(new[] { twoHanded, shield }));
    }

    /// <summary>Every change of a worn item is told, but nothing about the bag.</summary>
    [Test]
    public async Task WornItemsAsync()
    {
        var inventory = new InventoryStorage(this._stored, 1);
        var changes = new List<Item>();
        inventory.EquippedItemsChanged += (_, e) => changes.Add(e.Item);
        var (arrows, bag, pentagram) = (Item(1, 1, 1), Item(), Item(1, 1, 236));
        arrows.Definition!.IsAmmunition = true;
        await inventory.AddItemAsync(1, arrows).ConfigureAwait(false);
        Assert.That(inventory.EquippedAmmunitionItem, Is.SameAs(arrows));
        await inventory.AddItemAsync(bag).ConfigureAwait(false);
        await inventory.AddItemAsync(236, pentagram).ConfigureAwait(false);
        await inventory.RemoveItemAsync(bag).ConfigureAwait(false);
        await inventory.RemoveItemAsync(arrows).ConfigureAwait(false);
        Assert.That(inventory.EquippedAmmunitionItem, Is.Null);
        await inventory.AddItemAsync(12, arrows).ConfigureAwait(false);
        Assert.That(inventory.EquippedAmmunitionItem, Is.Null);
        inventory.Clear();
        await inventory.AddItemAsync(1, arrows).ConfigureAwait(false);
        await new Storage(StorageLayout.Temporary, new TemporaryItemStorage()).TryTakeAllAsync(inventory).ConfigureAwait(false);
        Assert.That(changes, Is.EqualTo(new[] { arrows, pentagram, arrows, pentagram, arrows, arrows }));
    }

    /// <summary>A backup brings back the items, where they were, and the money.</summary>
    [Test]
    public async Task BackupAsync()
    {
        this._stored.Money = 70;
        var (worn, kept, lost) = (this.Stored(2), this.Stored(12), this.Stored(80));
        var inventory = new InventoryStorage(this._stored, 1);
        var backup = new BackupItemStorage(inventory);
        await inventory.RemoveItemAsync(lost).ConfigureAwait(false);
        await inventory.RemoveItemAsync(kept).ConfigureAwait(false);
        await inventory.AddItemAsync(20, kept).ConfigureAwait(false);
        await inventory.AddItemAsync(12, Item()).ConfigureAwait(false);
        kept.Durability = 0;
        inventory.TryAddMoney(5);
        await backup.RestoreAsync().ConfigureAwait(false);
        Assert.That(this._stored.Items, Is.EquivalentTo(new[] { worn, kept, lost }));
        Assert.That((worn.ItemSlot, kept.ItemSlot, lost.ItemSlot, kept.Durability, this._stored.Money), Is.EqualTo(((byte)2, (byte)12, (byte)80, 1.0, 70)));
    }

    /// <summary>When a kind of item got bigger meanwhile, no item is lost. One can go to another place or stay without one.</summary>
    /// <param name="width">The new width.</param>
    /// <param name="otherSlot">The expected slot of the other item.</param>
    [TestCase(2, 14)]
    [TestCase(9, 13)]
    public async Task BackupOfABiggerItemAsync(byte width, byte otherSlot)
    {
        var item = this.Stored(12);
        var other = this.Stored(13);
        var inventory = new InventoryStorage(this._stored, 0);
        var backup = new BackupItemStorage(inventory);
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await inventory.AddItemAsync(40, item).ConfigureAwait(false);
        item.Definition!.Width = width;
        Assert.That(await backup.RestoreAsync().ConfigureAwait(false), Is.False);
        Assert.That(this._stored.Items, Is.EquivalentTo(new[] { item, other }));
        Assert.That((item.ItemSlot, other.ItemSlot), Is.EqualTo(((byte)12, otherSlot)));
    }

    /// <summary>A listener which fails doesn't cost an item, and the others are told anyway.</summary>
    [Test]
    public void BackupWithAFailingListener()
    {
        var items = new[] { this.Stored(2), this.Stored(3), this.Stored(20) };
        var inventory = new InventoryStorage(this._stored, 0);
        var backup = new BackupItemStorage(inventory);
        var told = 0;
        inventory.EquippedItemsChanged += (_, _) =>
        {
            told++;
            throw new InvalidOperationException();
        };
        Assert.That(async () => await backup.RestoreAsync().ConfigureAwait(false), Throws.InstanceOf<AggregateException>());
        Assert.That((told, this._stored.Items.Count, inventory.Items.Count), Is.EqualTo((4, 3, 3)));
        Assert.That(items.Select(x => x.ItemSlot), Is.EqualTo(new byte[] { 2, 3, 20 }));
    }

    /// <summary>If a listener fails, the others are told of the same item too.</summary>
    [Test]
    public async Task SecondListenerAsync()
    {
        this.Stored(2);
        var inventory = new InventoryStorage(this._stored, 0);
        var backup = new BackupItemStorage(inventory);
        var told = new List<bool>();
        inventory.EquippedItemsChanged += (_, _) => throw new InvalidOperationException();
        inventory.EquippedItemsChanged += (_, e) => told.Add(e.IsEquipped);
        Assert.That(async () => await backup.RestoreAsync().ConfigureAwait(false), Throws.InstanceOf<AggregateException>());
        Assert.That(told, Is.EqualTo(new[] { false, true }));
    }

    /// <summary>An item which went to another part of the same list isn't stored twice.</summary>
    [Test]
    public async Task BackupOfASoldItemAsync()
    {
        var item = this.Stored(12);
        var inventory = new InventoryStorage(this._stored, 0);
        var backup = new BackupItemStorage(inventory);
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await new ShopStorage(this._stored).AddItemAsync(204, item).ConfigureAwait(false);
        await backup.RestoreAsync().ConfigureAwait(false);
        Assert.That((this._stored.Items.Single(), item.ItemSlot), Is.EqualTo((item, (byte)12)));
    }

    /// <summary>What was stored in both hands comes back, even if it couldn't be put there now.</summary>
    [Test]
    public async Task BackupOfBothHandsAsync()
    {
        var (twoHanded, shield) = (Item(2, 1, 0), Item(1, 1, 1));
        shield.Definition!.Group = 6;
        shield.ItemSlot = 1;
        this._stored.Items.Add(twoHanded);
        this._stored.Items.Add(shield);
        var inventory = new InventoryStorage(this._stored, 0);
        Assert.That(await new BackupItemStorage(inventory).RestoreAsync().ConfigureAwait(false), Is.True);
        Assert.That(inventory.EquippedItems, Is.EqualTo(new[] { twoHanded, shield }));
    }

    /// <summary>Nobody can change the money or take a place in the middle of a restore.</summary>
    [Test]
    public async Task BackupAtTheSameTimeAsync()
    {
        var item = this.Stored(12);
        this._stored.Money = 1000;
        var inventory = new InventoryStorage(this._stored, 0);
        var backup = new BackupItemStorage(inventory);
        using var ended = new CancellationTokenSource();
        var others = Task.Run(async () =>
        {
            while (!ended.IsCancellationRequested)
            {
                inventory.TryAddMoney(1);
                var other = Item();
                if (await inventory.AddItemAsync(12, other).ConfigureAwait(false))
                {
                    await inventory.RemoveItemAsync(other).ConfigureAwait(false);
                }
            }
        });
        for (var i = 0; i < 100_000; i++)
        {
            this._stored.Money = 1_000_000_000;
            await backup.RestoreAsync().ConfigureAwait(false);
            if (this._stored.Money > 500_000_000 || item.ItemSlot != 12)
            {
                break;
            }
        }

        await ended.CancelAsync().ConfigureAwait(false);
        await others.ConfigureAwait(false);
        Assert.That((this._stored.Money < 500_000_000, item.ItemSlot), Is.EqualTo((true, (byte)12)));
    }

    /// <summary>Two storages can take everything from each other at the same time.</summary>
    [Test]
    public async Task TakeFromEachOtherAsync()
    {
        var first = new Storage(StorageLayout.Temporary, this._stored);
        var second = new Storage(StorageLayout.Temporary, new TemporaryItemStorage());
        await first.AddItemAsync(Item()).ConfigureAwait(false);
        await second.AddItemAsync(Item()).ConfigureAwait(false);
        await Task.WhenAll(new[] { (first, second), (second, first) }.Select(x => Task.Run(async () =>
        {
            for (var i = 0; i < 50_000; i++)
            {
                await x.Item1.TryTakeAllAsync(x.Item2).ConfigureAwait(false);
            }
        }))).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        Assert.That(first.Items.Count + second.Items.Count, Is.EqualTo(2));
    }

    /// <summary>Taking everything from itself changes nothing.</summary>
    [Test]
    public async Task TakeFromItselfAsync()
    {
        var item = this.Stored(5);
        var storage = new Storage(StorageLayout.Vault, this._stored);
        Assert.That(await storage.TryTakeAllAsync(storage).ConfigureAwait(false), Is.True);
        Assert.That((storage.Items.Single(), item.ItemSlot), Is.EqualTo((item, (byte)5)));
    }

    /// <summary>There are at most four extensions of the bag, and never less than none.</summary>
    /// <param name="count">The stored number.</param>
    /// <param name="slots">The free slots.</param>
    [TestCase(-1, 64)]
    [TestCase(9, 192)]
    public void ExtensionCount(int count, int slots)
        => Assert.That(new InventoryStorage(this._stored, count).FreeSlots, Has.Count.EqualTo(slots));

    /// <summary>A listener learns whether an item was put on or taken off.</summary>
    [Test]
    public async Task PutOnAndTakenOffAsync()
    {
        var inventory = new InventoryStorage(this._stored, 0);
        var changes = new List<bool>();
        inventory.EquippedItemsChanged += (_, e) => changes.Add(e.IsEquipped);
        var item = Item(1, 1, 2);
        await inventory.AddItemAsync(2, item).ConfigureAwait(false);
        await inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(changes, Is.EqualTo(new[] { true, false }));
    }

    /// <summary>When many change the money at once, nothing gets lost.</summary>
    [Test]
    public async Task MoneyAtOnceAsync()
    {
        var storage = new Storage(StorageLayout.Vault, this._stored);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 50_000; i++)
            {
                storage.TryAddMoney(2);
                storage.TryRemoveMoney(1);
            }
        }))).ConfigureAwait(false);
        Assert.That(this._stored.Money, Is.EqualTo(200_000));
    }

    /// <summary>When many take and put at once, no item gets lost or doubled.</summary>
    [Test]
    public async Task AtOnceAsync()
    {
        var inventory = new InventoryStorage(this._stored, 0);
        var shop = new ShopStorage(this._stored);
        var items = Enumerable.Range(0, 20).Select(_ => Item(2, 1)).ToArray();
        foreach (var item in items)
        {
            await inventory.AddItemAsync(item).ConfigureAwait(false);
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(seed => Task.Run(async () =>
        {
            var random = new Random(seed);
            for (var i = 0; i < 2000; i++)
            {
                var item = items[random.Next(items.Length)];
                var (from, to) = random.Next(2) == 0 ? ((Storage)inventory, (Storage)shop) : (shop, inventory);
                if (await from.RemoveItemAsync(item).ConfigureAwait(false) && !await to.AddItemAsync(item).ConfigureAwait(false))
                {
                    Assert.That(await from.AddItemAsync(item).ConfigureAwait(false) || await inventory.AddItemAsync(item).ConfigureAwait(false), Is.True);
                }

                if (i % 200 == 0)
                {
                    await inventory.TryTakeAllAsync(shop).ConfigureAwait(false);
                }
            }
        }))).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        Assert.That(this._stored.Items, Is.EquivalentTo(items));
        Assert.That(inventory.Items.Concat(shop.Items), Is.EquivalentTo(items));
        Assert.That(inventory.FreeSlots.Count() + shop.FreeSlots.Count(), Is.EqualTo(64 + 32 - 40));
    }

    private static Model.Item Item(byte width = 1, byte height = 1, params int[] slots)
    {
        var definition = ModelBuilder.Definition(slots);
        (definition.Width, definition.Height) = (width, height);
        var item = ModelBuilder.Item(definition);
        item.Durability = 1;
        return item;
    }

    private Model.Item Stored(byte slot, byte width = 1, byte height = 1)
    {
        var item = Item(width, height);
        item.ItemSlot = slot;
        this._stored.Items.Add(item);
        return item;
    }
}
