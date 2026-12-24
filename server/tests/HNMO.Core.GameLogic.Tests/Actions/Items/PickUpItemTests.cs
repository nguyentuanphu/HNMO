// <copyright file="PickUpItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for items on the ground.</summary>
[TestFixture]
internal class PickUpItemTests : ActionTestBase
{
    private const string Failure = "pick up failed General";

    private readonly PickupItemAction _action = new();

    /// <summary>The item comes into the first free place, as a new stored item with the same values.</summary>
    [Test]
    public async Task TakeAsync()
    {
        await this.AddAsync(Bag).ConfigureAwait(false);
        var option = ModelBuilder.Option(ItemOptionTypes.Luck);
        var serial = Guid.NewGuid();
        var drop = await this.DropAsync(this.Kind(0), 7, x =>
        {
            (x.Level, x.HasSkill, x.Serial) = (3, true, serial);
            x.ItemOptions.Add(new ItemOptionLink { ItemOption = option, Level = 2 });
        }).ConfigureAwait(false);
        await this.PickUpAsync(drop, $"new {Bag + 1} x7").ConfigureAwait(false);
        var item = this.Player.Inventory!.GetItem(Bag + 1)!;
        Assert.That((item.Definition, item.Level, item.HasSkill, item.Serial), Is.EqualTo((drop.Item.Definition, 3, true, serial)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { (option, 2) }));
        Assert.That(item, Is.InstanceOf<Model.Item>().And.Not.SameAs(drop.Item));
        Assert.That(((Model.Item)item).Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(this.World.FirstMap.GetDrop(drop.Id), Is.Null);
    }

    /// <summary>The reasons why an item stays on the ground.</summary>
    /// <remarks>ITEM-PICKUP-001 is the first one.</remarks>
    /// <param name="reason">The reason.</param>
    [TestCase("far")]
    [TestCase("other owner")]
    [TestCase("dead")]
    [TestCase("no space")]
    [TestCase("limit")]
    [TestCase("no quest")]
    public async Task RefuseAsync(string reason)
    {
        var kind = this.Kind();
        var drop = await this.DropAsync(kind, 1, null, (byte)(reason == "far" ? 104 : 103), reason == "other owner" ? ["B"] : null).ConfigureAwait(false);
        string[] expected = [Failure];
        switch (reason)
        {
            case "dead":
                await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "no space":
                kind.Width = 9;
                expected = [$"BlueNormal: {PlayerMessage.InventoryFull}", Failure];
                break;
            case "limit":
                kind.StorageLimitPerCharacter = 1;
                await this.AddAsync(Bag, kind).ConfigureAwait(false);
                expected = [$"BlueNormal: {string.Format(null, PlayerMessage.PickupLimitReached, kind.Name)}", Failure];
                break;
            case "no quest":
                kind.IsQuestItem = true;
                expected = [$"BlueNormal: {PlayerMessage.QuestItemNotNeeded}", Failure];
                break;
        }

        await Task.Delay(20).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.PickUpAsync(drop, expected).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(reason == "limit" ? 1 : 0));
        Assert.That(drop.TryTake(), Is.True, "Somebody else can still take it.");
    }

    /// <summary>Below the limit, one more can be taken.</summary>
    [Test]
    public async Task BelowLimitAsync()
    {
        var kind = this.Kind();
        (kind.StorageLimitPerCharacter, kind.Durability) = (2, 1);
        await this.AddAsync(Bag, kind).ConfigureAwait(false);
        await this.PickUpAsync(await this.DropAsync(kind).ConfigureAwait(false), $"new {Bag + 1} x1").ConfigureAwait(false);
        await this.PickUpAsync(await this.DropAsync(kind).ConfigureAwait(false), $"BlueNormal: {string.Format(null, PlayerMessage.PickupLimitReached, kind.Name)}", Failure).ConfigureAwait(false);
    }

    /// <summary>The item of a quest can only be taken while the quest is active and needs more of them.</summary>
    /// <param name="isActive">Whether the quest is active.</param>
    /// <param name="level">The level which the quest needs.</param>
    /// <param name="own">How many the player has.</param>
    /// <param name="isExpected">Whether the player gets it.</param>
    /// <param name="slot">Where the first one is.</param>
    [TestCase(true, null, 0, true)]
    [TestCase(true, null, 1, true)]
    [TestCase(true, null, 1, true, 76)]
    [TestCase(true, null, 2, false, 76)]
    [TestCase(true, null, 2, false)]
    [TestCase(true, 1, 0, true)]
    [TestCase(true, 2, 0, false)]
    [TestCase(false, null, 0, false)]
    public async Task QuestAsync(bool isActive, int? level, int own, bool isExpected, byte slot = Bag)
    {
        await this.ExtendInventoryAsync().ConfigureAwait(false);
        var kind = this.Kind();
        (kind.IsQuestItem, kind.Durability) = (true, 1);
        var quest = new Model.QuestDefinition { Id = Guid.NewGuid() };
        quest.RequiredItems.Add(new Model.QuestItemRequirement
        {
            Id = Guid.NewGuid(),
            Item = kind,
            MinimumNumber = 2,
            DropItemGroup = level is null ? null : new Model.DropItemGroup { Id = Guid.NewGuid(), ItemLevel = (byte)level },
        });
        this.Player.SelectedCharacter!.QuestStates.Add(new Model.CharacterQuestState { Id = Guid.NewGuid(), ActiveQuest = isActive ? quest : null, LastFinishedQuest = quest });
        for (var i = 0; i < own; i++)
        {
            (await this.AddAsync((byte)(slot + i), kind).ConfigureAwait(false)).Level = 1;
        }

        var drop = await this.DropAsync(kind, 1, x => x.Level = 1).ConfigureAwait(false);
        await this.PickUpAsync(drop, isExpected ? [$"new {(slot == Bag ? Bag + own : Bag)} x1"] : [$"BlueNormal: {PlayerMessage.QuestItemNotNeeded}", Failure]).ConfigureAwait(false);
    }

    /// <summary>An item goes on the first stack of its kind on which all of it fits.</summary>
    [Test]
    public async Task StackAsync()
    {
        var kind = this.Kind();
        kind.Durability = 10;
        var plugIn = new StackPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemStackedPlugIn>(plugIn);
        await this.AddAsync(Bag, kind, 8).ConfigureAwait(false);
        await this.AddAsync(Bag + 2, kind, 1).ConfigureAwait(false);
        var stack = await this.AddAsync(Bag + 1, kind, 7).ConfigureAwait(false);
        await this.PickUpAsync(await this.DropAsync(kind, 3).ConfigureAwait(false), "pick up failed ItemStacked", "durability 10").ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items.Select(x => x.Durability), Is.EqualTo(new[] { 8, 10, 1 }));
        Assert.That(plugIn.Target, Is.EqualTo(stack));
    }

    /// <summary>A stack in another part of the bag is found too, even if everything else is full.</summary>
    [Test]
    public async Task StackInTheExtensionAsync()
    {
        await this.ExtendInventoryAsync().ConfigureAwait(false);
        var (kind, big) = (this.Kind(), this.Kind());
        (kind.Durability, big.Width, big.Height) = (10, 8, 8);
        await this.AddAsync(Bag, big).ConfigureAwait(false);
        var stack = await this.AddAsync(76, kind, 5).ConfigureAwait(false);
        var other = this.Kind();
        for (byte slot = 77; slot < 108; slot++)
        {
            await this.AddAsync(slot, other).ConfigureAwait(false);
        }

        await this.PickUpAsync(await this.DropAsync(kind, 2).ConfigureAwait(false), "pick up failed ItemStacked", "durability 7").ConfigureAwait(false);
        await this.PickUpAsync(await this.DropAsync(kind, 4).ConfigureAwait(false), $"BlueNormal: {PlayerMessage.InventoryFull}", Failure).ConfigureAwait(false);
        Assert.That(stack.Durability, Is.EqualTo(7));
    }

    /// <summary>Items with options, of another level or bound differently aren't put on a stack.</summary>
    /// <param name="difference">What is different.</param>
    [TestCase("level")]
    [TestCase("options")]
    [TestCase("own options")]
    [TestCase("bound")]
    [TestCase("own bound")]
    public async Task NoStackAsync(string difference)
    {
        var kind = this.Kind();
        kind.Durability = 10;
        var own = await this.AddAsync(Bag, kind).ConfigureAwait(false);
        var drop = await this.DropAsync(kind).ConfigureAwait(false);
        switch (difference)
        {
            case "level":
                drop.Item.Level = 1;
                break;
            case "options" or "own options":
                (difference == "options" ? drop.Item : own).ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Luck) });
                break;
            default:
                this.Restrictions.Bound.Add(difference == "bound" ? drop.Item : own);
                break;
        }

        await this.PickUpAsync(drop, $"new {Bag + 1} x1").ConfigureAwait(false);
    }

    /// <summary>Only one of many gets an item.</summary>
    [Test]
    public async Task ManyAtOnceAsync()
    {
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        var kind = this.Kind();
        kind.Durability = 200;
        for (var i = 0; i < 30; i++)
        {
            var drop = await this.DropAsync(kind).ConfigureAwait(false);
            await Task.WhenAll(new[] { this.Player, other }.Select(x => Task.Run(() => this._action.PickupItemAsync(x, drop.Id).AsTask()))).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        Assert.That(this.Player.Inventory!.Items.Concat(other.Inventory!.Items).Sum(x => x.Durability), Is.EqualTo(30));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    private async Task<DroppedItem> DropAsync(ItemDefinition kind, double durability = 1, Action<TemporaryItem>? change = null, byte x = 103, IReadOnlyCollection<object>? owners = null)
    {
        var item = new TemporaryItem { Definition = kind, Durability = durability };
        change?.Invoke(item);
        var result = new DroppedItem(item, new Point(x, 100), this.World.FirstMap, TimeSpan.FromHours(1), owners, this.World.Clock);
        await this.World.FirstMap.AddAsync(result).ConfigureAwait(false);
        await Task.Delay(10).ConfigureAwait(false);
        this.Views.TakeLog();
        return result;
    }

    private async Task PickUpAsync(DroppedItem drop, params string[] expected)
    {
        await this._action.PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("new", StringComparison.Ordinal) || x.StartsWith("pick", StringComparison.Ordinal) || x.StartsWith("dur", StringComparison.Ordinal) || x.StartsWith("Blue", StringComparison.Ordinal)), Is.EqualTo(expected));
    }

    [Guid("0F4C8B0E-6B57-4F0B-8A0D-5B1C7E9D2A34")]
    private sealed class StackPlugIn : IItemStackedPlugIn
    {
        public Item? Target { get; private set; }

        public ValueTask ItemStackedAsync(Player player, Item source, Item target)
        {
            this.Target = target;
            return default;
        }
    }
}
