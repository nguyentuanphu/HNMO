// <copyright file="JewelBundleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the bundles of jewels.</summary>
[TestFixture]
internal class JewelBundleTests : ActionTestBase
{
    private Model.ItemDefinition _single = null!;
    private Model.ItemDefinition _mixed = null!;

    /// <summary>Adds the kinds of jewels.</summary>
    [SetUp]
    public void SetUp()
    {
        (this._single, this._mixed) = (this.Kind(), this.Kind());
        (this._single.Durability, this._mixed.Durability) = (1, 1);
        this.World.Configuration.JewelMixes.Add(new Model.JewelMix { Id = Guid.NewGuid(), Number = 1, SingleJewel = this._single, MixedJewel = this._mixed });
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
    }

    /// <summary>LAHAP-STACK-001: jewels become a bundle whose level tells their number.</summary>
    /// <param name="size">The number of jewels.</param>
    /// <param name="price">The price.</param>
    /// <param name="level">The level of the bundle.</param>
    [TestCase(10, 500_000, 0)]
    [TestCase(20, 1_000_000, 1)]
    [TestCase(30, 1_500_000, 2)]
    public async Task StackAsync(byte size, int price, byte level)
    {
        await this.AddJewelsAsync(size + 4).ConfigureAwait(false);
        this.Money = 5_000_000;
        await this.TalkAsync(NpcWindow.Lahap).ConfigureAwait(false);
        await this.StackAsync(size).ConfigureAwait(false);
        var bundle = this.Player.Inventory!.Items.Single(x => x.Definition == this._mixed);
        Assert.That((bundle.Level, bundle.Durability, bundle.ItemSlot), Is.EqualTo((level, 1.0, Bag)));
        Assert.That((this.Player.Money, this.CountJewels()), Is.EqualTo((5_000_000 - price, 4)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(Enumerable.Range(Bag, size).Select(x => $"removed {x}").Prepend($"money {5_000_000 - price}").Append($"new {Bag} x1")));
    }

    /// <summary>Jewels which lie on each other count too. Only what is needed is taken.</summary>
    [Test]
    public async Task StacksOfJewelsAsync()
    {
        this._single.Durability = 40;
        await this.AddAsync(Bag, this._single, 7).ConfigureAwait(false);
        var second = await this.AddAsync(Bag + 1, this._single, 25).ConfigureAwait(false);
        this.Money = 1_000_000;
        await this.TalkAsync(NpcWindow.Lahap).ConfigureAwait(false);
        await this.StackAsync(20).ConfigureAwait(false);
        Assert.That((second.Durability, this.Player.Inventory!.GetItem(Bag)?.Definition, this.Player.Money), Is.EqualTo((12.0, (ItemDefinition?)this._mixed, 0)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "money 0", $"removed {Bag}", "durability 12", $"new {Bag} x1" }));
    }

    /// <summary>The first jewels in the bag are taken, no matter in which order they came, but no worn ones. They are deleted for good.</summary>
    [Test]
    public async Task OrderOfJewelsAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        this._single = this.Kind(0);
        this.World.Configuration.JewelMixes.Single().SingleJewel = this._single;
        for (var i = 11; i >= 0; i--)
        {
            await this.AddAsync((byte)(Bag + i), this._single).ConfigureAwait(false);
        }

        await this.AddAsync(0, this._single).ConfigureAwait(false);
        this.Money = 500_000;
        await this.TalkAsync(NpcWindow.Lahap).ConfigureAwait(false);
        provider.Log.Clear();
        await this.StackAsync(10).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items.Where(x => x.Definition == this._single).Select(x => x.ItemSlot), Is.EquivalentTo(new[] { 0, Bag + 10, Bag + 11 }));
        Assert.That(provider.Log.Count(x => x == nameof(IContext.DeleteAsync)), Is.EqualTo(10));
    }

    /// <summary>Nothing happens if something is wrong. LAHAP-INVALID-STACK-001 is the size 0.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="size">The number of jewels.</param>
    [TestCase("size", 0)]
    [TestCase("size", 40)]
    [TestCase("size", 15)]
    [TestCase("jewels", 10)]
    [TestCase("bound", 10)]
    [TestCase("money", 10)]
    [TestCase("space", 10)]
    [TestCase("kind", 10)]
    [TestCase("npc", 10)]
    [TestCase("dead", 10)]
    public async Task NotStackedAsync(string reason, byte size)
    {
        if (reason == "space")
        {
            (this._single.Durability, this._mixed.Width) = (40, 9);
            await this.AddAsync(Bag, this._single, 10).ConfigureAwait(false);
        }
        else
        {
            await this.AddJewelsAsync(reason == "jewels" ? 9 : 10).ConfigureAwait(false);
        }

        this.Money = reason == "money" ? 499_999 : 500_000;
        await this.TalkAsync(reason == "npc" ? NpcWindow.VaultStorage : NpcWindow.Lahap).ConfigureAwait(false);
        if (reason == "bound")
        {
            this.Restrictions.Bound.Add(this.Player.Inventory!.Items[3]);
        }
        else if (reason == "dead")
        {
            await this.KillAsync().ConfigureAwait(false);
            this.Views.TakeLog();
        }

        var (money, count) = (this.Player.Money, this.CountJewels());
        await this.StackAsync(size, (byte)(reason == "kind" ? 2 : 1)).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.CountJewels(), this.Player.Inventory!.Items.Any(x => x.Definition == this._mixed)), Is.EqualTo((money, count, false)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(reason switch
        {
            "jewels" or "bound" => new[] { $"BlueNormal: {PlayerMessage.YouLackOfJewels}" },
            "money" => [$"BlueNormal: {PlayerMessage.NotEnoughMoney}"],
            "space" => [$"BlueNormal: {PlayerMessage.InventoryFull}"],
            _ => [],
        }));
        this.AssertWarned(reason is "size" or "kind" or "npc" or "dead");
    }

    /// <summary>LAHAP-UNSTACK-001: a bundle becomes single jewels again.</summary>
    /// <param name="level">The level of the bundle.</param>
    /// <param name="count">The number of jewels.</param>
    [TestCase(0, 10)]
    [TestCase(1, 20)]
    [TestCase(2, 30)]
    public async Task UnstackAsync(byte level, int count)
    {
        await this.FillAsync(64 - 1 - count).ConfigureAwait(false);
        await this.AddBundleAsync(level).ConfigureAwait(false);
        this.Money = 2_500_000;
        await this.TalkAsync(NpcWindow.Lahap).ConfigureAwait(false);
        await this.UnstackAsync().ConfigureAwait(false);
        Assert.That((this.Player.Money, this.CountJewels()), Is.EqualTo((1_500_000, count)));
        Assert.That(this.Player.Inventory!.Items.Where(x => x.Definition == this._single).Select(x => x.Durability), Is.All.EqualTo(1));
        Assert.That(this.Player.Inventory.Items.Any(x => x.Definition == this._mixed), Is.False);
        Assert.That(this.Views.TakeLog().Take(3), Is.EqualTo(new[] { "money 1500000", "removed 75", $"new {Bag + 64 - 1 - count} x1" }));
    }

    /// <summary>The bundle stays if something is wrong.</summary>
    /// <param name="reason">What is wrong.</param>
    [Test]
    public async Task NotUnstackedAsync([Values("money", "space", "level", "other item", "empty", "bound", "npc", "kind")] string reason)
    {
        await this.FillAsync(reason == "space" ? 54 : 53).ConfigureAwait(false);
        await this.AddBundleAsync((byte)(reason == "level" ? 3 : 0)).ConfigureAwait(false);
        this.Money = reason == "money" ? 999_999 : 1_000_000;
        await this.TalkAsync(reason == "npc" ? NpcWindow.VaultStorage : NpcWindow.Lahap).ConfigureAwait(false);
        if (reason == "bound")
        {
            this.Restrictions.Bound.Add(this.Player.Inventory!.GetItem(75)!);
        }

        var (inventory, money) = (this.Player.Inventory!, this.Player.Money);
        var count = inventory.Items.Count;
        await this.UnstackAsync((byte)(reason == "other item" ? Bag : reason == "empty" ? 74 : 75), (byte)(reason == "kind" ? 2 : 1)).ConfigureAwait(false);
        Assert.That((inventory.ItemStorage.Money, inventory.Items.Count), Is.EqualTo((money, count)));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(reason switch
        {
            "money" => new[] { $"BlueNormal: {PlayerMessage.NotEnoughMoney}" },
            "space" => [$"BlueNormal: {PlayerMessage.InventoryNotEnoughSpace}"],
            "empty" => [$"BlueNormal: {PlayerMessage.StackedJewelNotFound}"],
            "level" or "other item" or "bound" => [$"BlueNormal: {PlayerMessage.SelectedItemIsNotStackedJewel}"],
            _ => [],
        }));
        this.AssertWarned(reason is "kind" or "npc");
        Assert.That(this.Player.PlayerState.CurrentState == PlayerState.NpcDialogOpened, Is.EqualTo(reason != "npc"), "A usual client can't do it at another NPC.");
    }

    /// <summary>Without any dialog, whoever opens a bundle is disconnected, but not whoever makes one.</summary>
    [Test]
    public async Task WithoutADialogAsync()
    {
        await this.StackAsync(10).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await this.UnstackAsync().ConfigureAwait(false);
        Assert.That(() => this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected).Or.EqualTo(PlayerState.Finished).After(2000, 5));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Jewels which need more than one place have to fit too.</summary>
    /// <param name="isPossible">Whether there's enough space.</param>
    [Test]
    public async Task BigJewelsAsync([Values] bool isPossible)
    {
        this._single.Width = 2;
        await this.FillAsync(isPossible ? 24 : 44).ConfigureAwait(false);
        await this.AddBundleAsync(0).ConfigureAwait(false);
        this.Money = 1_000_000;
        await this.TalkAsync(NpcWindow.Lahap).ConfigureAwait(false);
        await this.UnstackAsync().ConfigureAwait(false);
        Assert.That((this.CountJewels(), this.Player.Money), Is.EqualTo(isPossible ? (10, 0) : (0, 1_000_000)));
    }

    /// <summary>What a usual client never asks for is written into the log.</summary>
    private void AssertWarned(bool isExpected)
    {
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(isExpected ? 1 : 0));
        this.World.Logger.Errors.Clear();
    }

    private async Task AddJewelsAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            await this.AddAsync((byte)(Bag + i), this._single).ConfigureAwait(false);
        }
    }

    private async Task FillAsync(int count)
    {
        var kind = this.Kind();
        for (var i = 0; i < count; i++)
        {
            await this.AddAsync((byte)(Bag + i), kind).ConfigureAwait(false);
        }
    }

    private async Task AddBundleAsync(byte level) => (await this.AddAsync(Bag + 63, this._mixed).ConfigureAwait(false)).Level = level;

    private int CountJewels() => this.Player.Inventory!.Items.Count(x => x.Definition == this._single);

    private async Task StackAsync(byte size, byte kind = 1) => await new ItemStackAction().StackItemsAsync(this.Player, kind, size).ConfigureAwait(false);

    private async Task UnstackAsync(byte slot = Bag + 63, byte kind = 1) => await new ItemStackAction().UnstackItemsAsync(this.Player, kind, slot).ConfigureAwait(false);
}
