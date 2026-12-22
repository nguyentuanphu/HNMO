// <copyright file="StorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Items;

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
