// <copyright file="DropItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using System.Reflection;
using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for items which players throw on the ground.</summary>
[TestFixture]
internal class DropItemTests : ActionTestBase
{
    private static readonly Point Target = new(101, 101);

    private readonly DropItemAction _action = new();

    /// <summary>The item leaves the bag and lies on the ground, where everybody can take it.</summary>
    [Test]
    public async Task DropAsync()
    {
        this.World.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
        var item = await this.AddAsync(Bag, this.Kind(0), 7).ConfigureAwait(false);
        item.Level = 3;
        item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Luck), Level = 1 });
        await this.DropAsync(Bag, $"dropped {Bag} True").ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        var drop = (DroppedItem)this.Drops().Single();
        Assert.That((drop.Item.Definition, drop.Item.Level, drop.Item.Durability, drop.Item.ItemOptions.Count), Is.EqualTo((item.Definition, 3, 7d, 1)));
        Assert.That((drop.Position, drop.Owners), Is.EqualTo((Target, (object?)null)));
        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(this.Player.Inventory.GetItem(Bag)?.Level, Is.EqualTo(3));
    }

    /// <summary>It disappears after the time of the configuration.</summary>
    [Test]
    public async Task DurationAsync()
    {
        this.World.Configuration.ItemDropDuration = TimeSpan.FromSeconds(60);
        await this.AddAsync(Bag).ConfigureAwait(false);
        await this.DropAsync(Bag, $"dropped {Bag} True").ConfigureAwait(false);
        this.World.Clock.Advance(59999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Drops(), Has.Count.EqualTo(1));
        this.World.Clock.Advance(1);
        Assert.That(this.Drops, Is.Empty.After(2000, 5));
    }

    /// <summary>The reasons why an item stays in the bag.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="message">What the player is told.</param>
    [TestCase("arena", "realm", Description = "ITEM-DROP-ARENA-001")]
    [TestCase("locked", "locked")]
    [TestCase("bound", nameof(PlayerMessage.ItemCannotBeDropped))]
    [TestCase("not droppable", nameof(PlayerMessage.ItemCannotBeDropped))]
    [TestCase("worn", null)]
    [TestCase("pentagram", null)]
    [TestCase("nothing there", null)]
    [TestCase("backup", null)]
    [TestCase("dead", null)]
    [TestCase("talking", null)]
    [TestCase("blocked place", null)]
    [TestCase("no saves", null)]
    public async Task RefuseAsync(string reason, string? message)
    {
        var kind = this.Kind(0, EquipmentSlots.PentagramSlot);
        var slot = (byte)(reason == "worn" ? 0 : reason == "pentagram" ? EquipmentSlots.PentagramSlot : Bag);
        var item = await this.AddAsync(slot, kind).ConfigureAwait(false);
        var target = Target;
        switch (reason)
        {
            case "arena":
                this.Restrictions.Refused.Add(RestrictedAction.Drop);
                break;
            case "locked":
                this.Restrictions.Locked.Add(RestrictedAction.Drop);
                break;
            case "bound":
                this.Restrictions.Bound.Add(item);
                break;
            case "not droppable":
                kind.IsDroppable = false;
                break;
            case "nothing there":
                slot++;
                break;
            case "backup":
                this.Player.BackupInventory = new(this.Player.Inventory!);
                break;
            case "dead":
                await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "talking":
                await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
                break;
            case "blocked place":
                target = new(50, 100);
                break;
            case "no saves":
                await this.Player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
                break;
        }

        await Task.Delay(20).ConfigureAwait(false);
        this.Views.TakeLog();
        string[] expected = message is null ? [$"dropped {slot} False"]
            : [$"dropped {slot} False", $"BlueNormal: {(message == nameof(PlayerMessage.ItemCannotBeDropped) ? PlayerMessage.ItemCannotBeDropped : message)}"];
        await this._action.DropItemAsync(this.Player, slot, target).ConfigureAwait(false);
        await this.AssertViewsAsync(expected).ConfigureAwait(false);
        Assert.That(this.Drops(), Is.Empty);
        if (reason != "no saves")
        {
            Assert.That(this.Player.Inventory!.GetItem(item.ItemSlot), Is.SameAs(item));
        }
    }

    /// <summary>If the item can't be deleted from the database, it doesn't lie on the ground, but is in the bag again.</summary>
    /// <remarks>Otherwise it could exist twice after a restart of the server.</remarks>
    /// <param name="amount">The amount.</param>
    [Test]
    public async Task NotSavedAsync([Values(1, 3)] int amount)
    {
        var (player, views, provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        var item = ModelBuilder.Item(this.Kind());
        (item.Durability, item.Level) = (amount, 2);
        await player.Inventory!.AddItemAsync(Bag + 5, item).ConfigureAwait(false);
        provider.IsFailing = true;
        views.TakeLog();
        await this._action.DropItemAsync(player, Bag + 5, Target).ConfigureAwait(false);
        Assert.That(views.TakeLog, Has.Member($"dropped {Bag + 5} False").After(50));
        Assert.That(this.Drops(), Is.Empty);
        Assert.That((player.Inventory.GetItem(Bag + 5)?.Durability, player.Inventory.GetItem(Bag + 5)?.Level), Is.EqualTo(((double?)amount, (byte?)2)));
        provider.IsFailing = false;
        await player.DisposeAsync().ConfigureAwait(false);
        this.World.Logger.Errors.Clear();
    }

    /// <summary>If nothing more can lie on the ground, the item is in the bag again.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="isBox">Whether it's a box, of which one is opened.</param>
    [Test]
    public async Task FullGroundAsync([Values(1, 3)] int amount, [Values] bool isBox)
    {
        var kind = isBox ? this.Box(true).Kind : this.Kind();
        kind.Durability = 5;
        await this.AddAsync(Bag, kind, amount).ConfigureAwait(false);
        await this.FillGroundAsync().ConfigureAwait(false);
        await this.DropAsync(Bag, $"dropped {Bag} False").ConfigureAwait(false);
        Assert.That((this.Drops().Count, this.Player.Inventory!.Items.Single().Durability, this.Player.Inventory.GetItem(Bag)?.Definition), Is.EqualTo((512, (double)amount, (ItemDefinition?)kind)));
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(1));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Then it's in the same slot again, and that is saved.</summary>
    [Test]
    public async Task BackAndSavedAsync()
    {
        var (player, _, provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        var item = ModelBuilder.Item(this.Kind());
        item.Durability = 1;
        await player.Inventory!.AddItemAsync(20, item).ConfigureAwait(false);
        await this.FillGroundAsync().ConfigureAwait(false);
        var saved = new List<int>();
        provider.Saving = () => saved.Add(player.SelectedCharacter!.Inventory!.Items.Count);
        await this._action.DropItemAsync(player, 20, Target).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(20), Is.Not.Null);
        Assert.That(saved, Is.EqualTo(new[] { 0, 1 }));
        provider.Saving = null;
        this.World.Logger.Errors.Clear();
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>What is picked up goes on the stack with the lowest slot, whichever came first.</summary>
    [Test]
    public async Task FirstStackAsync()
    {
        var kind = this.Kind();
        kind.Durability = 10;
        await this.AddAsync(30, kind, 2).ConfigureAwait(false);
        await this.AddAsync(Bag, kind, 1).ConfigureAwait(false);
        await this.AddAsync(20, kind, 3).ConfigureAwait(false);
        await this.DropAsync(Bag, $"dropped {Bag} True").ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(this.Player, this.Drops().Single().Id).ConfigureAwait(false);
        Assert.That((this.Player.Inventory!.GetItem(20)?.Durability, this.Player.Inventory.GetItem(30)?.Durability), Is.EqualTo((4d, 2d)));
    }

    /// <summary>The item is deleted and saved before it lies on the ground.</summary>
    [Test]
    public async Task SavedFirstAsync()
    {
        var (player, _, provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        var item = ModelBuilder.Item(this.Kind());
        item.Durability = 1;
        await player.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false);
        var drops = -1;
        provider.Log.Clear();
        provider.Saving = () => drops = this.Drops().Count;
        await this._action.DropItemAsync(player, Bag, Target).ConfigureAwait(false);
        Assert.That((drops, this.Drops().Count), Is.EqualTo((0, 1)));
        Assert.That(provider.Log.Where(x => x.StartsWith("Delete", StringComparison.Ordinal) || x.StartsWith("Save", StringComparison.Ordinal)), Is.EqualTo(new[] { "DeleteAsync", "SaveChangesAsync" }));
        provider.Saving = null;
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A plug-in can do something else with the item.</summary>
    /// <param name="isSuccess">What it tells the client.</param>
    [Test]
    public async Task PlugInAsync([Values] bool isSuccess)
    {
        var plugIn = new DropPlugIn(isSuccess);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemDropPlugIn>(plugIn);
        var item = await this.AddAsync(Bag).ConfigureAwait(false);
        await this.DropAsync(Bag, $"dropped {Bag} {isSuccess}").ConfigureAwait(false);
        Assert.That(plugIn.Call, Is.EqualTo((this.Player, item, Target)));
        Assert.That((this.Drops().Count, this.Player.Inventory!.Items.Count()), Is.EqualTo((0, 1)));
    }

    /// <summary>A box gives its content where the player stands.</summary>
    /// <param name="isMoney">Whether there is money in it.</param>
    [Test]
    public async Task BoxAsync([Values] bool isMoney)
    {
        var (box, content) = this.Box(isMoney);
        await this.AddAsync(Bag, box).ConfigureAwait(false);
        await this.DropAsync(Bag, $"effect {ItemDropEffect.Fireworks} 100/100", $"dropped {Bag} True").ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        var drop = this.Drops().Single();
        Assert.That((drop.Position, (drop as DroppedItem)?.Item.Definition, (drop as DroppedMoney)?.Amount), Is.EqualTo((new Point(100, 100), isMoney ? null : content, isMoney ? 77u : (uint?)null)));
        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.Player.Inventory.Items.Count()), Is.EqualTo(isMoney ? (577, 0) : (500, 1)));
    }

    /// <summary>A box of another level is another box, or none.</summary>
    [Test]
    public async Task BoxOfOtherLevelAsync()
    {
        (await this.AddAsync(Bag, this.Box(true).Kind).ConfigureAwait(false)).Level = 1;
        await this.DropAsync(Bag, $"dropped {Bag} True").ConfigureAwait(false);
        Assert.That((this.Drops().Single() as DroppedItem)?.Item.Level, Is.EqualTo(1));
    }

    /// <summary>A box which needs a higher level stays closed.</summary>
    /// <param name="level">The needed level. The player has 10.</param>
    [Test]
    public async Task BoxNeedsLevelAsync([Values(10, 11)] short level)
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });
        var (player, views) = await this.EnterAsync("B").ConfigureAwait(false);
        var (box, _) = this.Box(true);
        box.DropItems.Single().RequiredCharacterLevel = level;
        var item = ModelBuilder.Item(box);
        item.Durability = 1;
        await player.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false);
        await this._action.DropItemAsync(player, Bag, Target).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        var isOpen = level == 10;
        Assert.That((this.Drops().Count, player.Inventory.Items.Count()), Is.EqualTo(isOpen ? (1, 0) : (0, 1)));
        Assert.That(views.TakeLog(), Has.Member(isOpen ? $"dropped {Bag} True" : $"BlueNormal: {string.Format(null, PlayerMessage.ItemBoxRequiresLevel, 11)}"));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>One box of a stack is opened, the others stay.</summary>
    [Test]
    public async Task BoxOfStackAsync()
    {
        var (box, _) = this.Box(true);
        box.Durability = 5;
        await this.AddAsync(Bag, box, 3).ConfigureAwait(false);
        await this.DropAsync(Bag, "durability 2 by use", $"effect {ItemDropEffect.Fireworks} 100/100", $"dropped {Bag} False").ConfigureAwait(false);
        Assert.That((this.Player.Inventory!.GetItem(Bag)?.Durability, this.Drops().Count), Is.EqualTo((2d, 1)));
    }

    /// <summary>A box can be empty. It's used up nevertheless.</summary>
    [Test]
    public async Task EmptyBoxAsync()
    {
        var (box, _) = this.Box(true);
        box.DropItems.Single().Chance = 0;
        await this.AddAsync(Bag, box).ConfigureAwait(false);
        await this.DropAsync(Bag, $"dropped {Bag} True").ConfigureAwait(false);
        Assert.That((this.Drops().Count, this.Player.Inventory!.Items.Count()), Is.EqualTo((0, 0)));
    }

    /// <summary>A box whose content is wrong stays in the bag.</summary>
    [Test]
    public async Task BrokenBoxAsync()
    {
        var (box, _) = this.Box(false);
        (box.DropItems.Single().MinimumLevel, box.DropItems.Single().MaximumLevel) = (5, 2);
        await this.AddAsync(Bag, box).ConfigureAwait(false);
        try
        {
            await this._action.DropItemAsync(this.Player, Bag, Target).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not AssertionException)
        {
            // Whoever handles the packets logs it.
        }

        Assert.That((this.Drops().Count, this.Player.Inventory!.GetItem(Bag)?.Definition), Is.EqualTo((0, (ItemDefinition?)box)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>What lies on the ground isn't in the bag too, though a listener has failed.</summary>
    /// <param name="isBox">Whether it's a box.</param>
    [Test]
    public async Task ListenerFailsAsync([Values] bool isBox)
    {
        this.World.FirstMap.ObjectAdded += _ => throw new InvalidOperationException("test");
        await this.AddAsync(Bag, isBox ? this.Box(true).Kind : null).ConfigureAwait(false);
        await this._action.DropItemAsync(this.Player, Bag, Target).ConfigureAwait(false);
        Assert.That((this.Drops().Count, this.Player.Inventory!.Items.Count()), Is.EqualTo((1, 0)));
        Assert.That(this.World.Logger.Errors, Is.Not.Empty);
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A box which can't be saved as opened stays closed.</summary>
    /// <param name="amount">The amount.</param>
    [Test]
    public async Task BoxNotSavedAsync([Values(1, 3)] int amount)
    {
        var (player, views, provider) = await this.EnterWithProviderAsync().ConfigureAwait(false);
        var (box, _) = this.Box(true);
        box.Durability = 5;
        var item = ModelBuilder.Item(box);
        item.Durability = amount;
        await player.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false);
        provider.IsFailing = true;
        await this._action.DropItemAsync(player, Bag, Target).ConfigureAwait(false);
        Assert.That(views.TakeLog, Has.Member($"dropped {Bag} False").After(50));
        Assert.That((this.Drops().Count, player.Inventory.GetItem(Bag)?.Durability), Is.EqualTo((0, (double?)amount)));
        provider.IsFailing = false;
        await player.DisposeAsync().ConfigureAwait(false);
        this.World.Logger.Errors.Clear();
    }

    private (Model.ItemDefinition Kind, ItemDefinition Content) Box(bool isMoney)
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemDropPlugIn>(new ItemBoxDroppedPlugIn());
        var (box, content) = (this.Kind(), this.Kind());
        this.World.Configuration.Items.Add(box);
        this.World.Configuration.Items.Add(content);
        var group = new Model.ItemDropItemGroup
        {
            Id = Guid.NewGuid(),
            Chance = 1,
            ItemType = isMoney ? SpecialItemType.Money : SpecialItemType.RandomItem,
            MoneyAmount = 77,
            DropEffect = ItemDropEffect.Fireworks,
        };
        if (!isMoney)
        {
            group.PossibleItems.Add(content);
        }

        box.DropItems.Add(group);
        return (box, content);
    }

    private IReadOnlyList<MapDrop> Drops() => [.. this.World.FirstMap.GetObjects().OfType<MapDrop>()];

    private async Task DropAsync(byte slot, params string[] expected)
    {
        await this._action.DropItemAsync(this.Player, slot, Target).ConfigureAwait(false);
        await this.AssertViewsAsync(expected).ConfigureAwait(false);
    }

    private async Task AssertViewsAsync(string[] expected)
    {
        await Task.Delay(50).ConfigureAwait(false);
        string[] kinds = ["dropped", "Blue", "effect", "durability"];
        Assert.That(this.Views.TakeLog().Where(x => kinds.Any(kind => x.StartsWith(kind, StringComparison.Ordinal))), Is.EqualTo(expected));
    }

    [Guid("6B0C4A53-5D0E-4C0B-9D0B-3C1C0B2A7E11")]
    private sealed class DropPlugIn(bool isSuccess) : IItemDropPlugIn
    {
        public (Player Player, Item Item, Point Target)? Call { get; private set; }

        public ValueTask HandleItemDropAsync(Player player, Item item, Point target, IItemDropPlugIn.ItemDropArguments cancelArgs)
        {
            this.Call = (player, item, target);
            (cancelArgs.Cancel, cancelArgs.Success) = (true, isSuccess);
            return default;
        }
    }
}
