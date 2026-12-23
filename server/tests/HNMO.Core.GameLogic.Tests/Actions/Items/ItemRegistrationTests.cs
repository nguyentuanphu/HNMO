// <copyright file="ItemRegistrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for registering Renas at the Golden Archer.</summary>
[TestFixture]
internal sealed class ItemRegistrationTests : ActionTestBase
{
    private const short Archer = 236;

    private readonly ItemRegistrationAction _action = new();
    private ItemRegistrationFeaturePlugIn _feature = null!;

    private NpcItemRegistrationRule Rule => this._feature.Configuration!.Rules.Single();

    /// <summary>Registers the plug-ins, and lets the player have much money.</summary>
    [SetUp]
    public void RegisterPlugIns()
    {
        this._feature = new();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._feature);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemRegistrationStrategy>(new GoldenArcherRegistrationStrategy());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new ItemRegistrationNpcTalkPlugIn());
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
    }

    /// <summary>By default, one Rena is worth 5,000,000 Zen.</summary>
    [Test]
    public async Task RegisterAsync()
    {
        Assert.That(((ItemRegistrationConfiguration)this._feature.CreateDefaultConfig()).Rules.Single(), Has.Property("NpcNumber").EqualTo(236)
            .And.Property("AcceptedItemGroup").EqualTo(14).And.Property("AcceptedItemNumber").EqualTo(21)
            .And.Property("RequiredItemsCount").EqualTo(1).And.Property("RewardZen").EqualTo(5_000_000).And.Property("RewardDropItemGroup").Null);
        await this.AddAsync(20, this.Rena()).ConfigureAwait(false);
        var first = this.Player.PersistenceContext.CreateNew<Item>();
        (first.Definition, first.Durability) = (this.Rena(), 1);
        Assert.That(await this.Player.Inventory!.AddItemAsync(14, first).ConfigureAwait(false), Is.True);
        Assert.That(await this.FindStoredAsync(first).ConfigureAwait(false), Is.Not.Null);
        await this.TalkToArcherAsync().ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "236 OpenRegistrationDialog" }));
        Assert.That((await this._action.RegisterAsync(this.Player).ConfigureAwait(false), this.Player.PlayerState.CurrentState), Is.EqualTo((true, PlayerState.NpcDialogOpened)));
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(new[] { "money 5000500", "removed 14", "236 RegistrationCompleted" }));
        Assert.That(await this.FindStoredAsync(first).ConfigureAwait(false), Is.Null);
        await this._action.RegisterAsync(this.Player).ConfigureAwait(false);
        this.Views.TakeLog();
        await this._action.RegisterAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "236 MissingItem" }));
        Assert.That((this.Player.Money, this.Count(Stats.RegisteredRenas), this.Count(Stats.TotalRegisteredRenas)), Is.EqualTo((10_000_500, 0f, 2f)));
    }

    /// <summary>If somebody else has answered the player already, no dialog opens.</summary>
    [Test]
    public async Task AnsweredAlreadyAsync()
    {
        var args = new NpcTalkEventArgs { HasBeenHandled = true };
        await new ItemRegistrationNpcTalkPlugIn().PlayerTalksToNpcAsync(this.Player, this.Npc(NpcWindow.VaultStorage, Archer), args).ConfigureAwait(false);
        Assert.That((this.Views.TakeLog().Length, args.LeavesDialogOpen), Is.EqualTo((0, false)));
    }

    /// <summary>If more items are needed, they are counted. A stack loses one piece.</summary>
    [Test]
    public async Task CountAsync()
    {
        (this.Rule.RequiredItemsCount, this.Rule.RewardZen) = (3, 100);
        var item = await this.AddAsync(20, this.Rena(), 5).ConfigureAwait(false);
        await this.TalkToArcherAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        var expected = new[] { (500, 1f, 1f), (500, 2f, 2f), (600, 0f, 3f), (600, 1f, 4f) };
        for (var i = 0; i < expected.Length; i++)
        {
            await this._action.RegisterAsync(this.Player).ConfigureAwait(false);
            Assert.That((this.Player.Money, this.Count(Stats.RegisteredRenas), this.Count(Stats.TotalRegisteredRenas)), Is.EqualTo(expected[i]));
            Assert.That(item.Durability, Is.EqualTo(4 - i));
        }

        Assert.That(this.Views.TakeLog().Take(2), Is.EqualTo(new[] { "durability 4", "236 RegistrationCompleted" }));
        Assert.That(this.Player.SelectedCharacter!.Attributes.Count(x => x.Definition == Stats.RegisteredRenas), Is.EqualTo(1));
    }

    /// <summary>An item of the group is given too. It's bound if the registered one was, and falls to the ground if the bag is full.</summary>
    /// <param name="isBound">Whether the Rena is bound.</param>
    /// <param name="isFull">Whether the bag is full.</param>
    [Test]
    public async Task ItemAsync([Values] bool isBound, [Values] bool isFull)
    {
        var reward = this.Kind();
        (reward.Name, reward.MaximumItemLevel) = ("reward", 0);
        var group = new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.RandomItem };
        group.PossibleItems.Add(reward);
        this.Rule.RewardDropItemGroup = group;
        var item = await this.AddAsync(20, this.Rena(), isFull ? 2 : 1).ConfigureAwait(false);
        if (isBound)
        {
            this.Restrictions.Bound.Add(item);
        }

        for (byte i = 12; isFull && i < 76; i++)
        {
            if (i != 20)
            {
                await this.AddAsync(i).ConfigureAwait(false);
            }
        }

        await this.TalkToArcherAsync().ConfigureAwait(false);
        await this._action.RegisterAsync(this.Player).ConfigureAwait(false);
        var inBag = this.Player.Inventory!.Items.SingleOrDefault(x => x.Definition == reward);
        var onGround = this.World.FirstMap.GetObjects().OfType<DroppedItem>().SingleOrDefault();
        Assert.That((inBag is null, onGround is null), Is.EqualTo((isFull, !isFull)));
        Assert.That(this.Restrictions.IsBound(inBag ?? onGround!.Item), Is.EqualTo(isBound));
        Assert.That(this.Views.TakeLog().Contains("new 12 x1"), Is.EqualTo(!isFull));
    }

    /// <summary>When nothing is taken.</summary>
    /// <param name="reason">Why not.</param>
    /// <param name="isKnown">Whether the NPC registers items.</param>
    [TestCase("worn", true)]
    [TestCase("locked", true)]
    [TestCase("money", true)]
    [TestCase("dead", false)]
    [TestCase("no talk", false)]
    [TestCase("other NPC", false)]
    [TestCase("switched off", false)]
    public async Task RefusedAsync(string reason, bool isKnown)
    {
        var kind = reason == "worn" ? this.Rena(0) : this.Rena();
        var item = await this.AddAsync((byte)(reason == "worn" ? 0 : 20), kind).ConfigureAwait(false);
        if (reason != "no talk")
        {
            await this.TalkToArcherAsync(reason == "other NPC" ? (short)7 : Archer).ConfigureAwait(false);
        }

        switch (reason)
        {
            case "locked":
                this.Restrictions.Locked.Add(RestrictedAction.Sell);
                break;
            case "money":
                this.Money = 1_995_000_001;
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "switched off":
                this._feature.Configuration!.Rules.Clear();
                break;
        }

        var money = this.Player.Money;
        Assert.That(await this._action.RegisterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(isKnown));
        Assert.That((this.Player.Inventory!.Items.Single(), item.Durability, this.Player.Money, this.Count(Stats.TotalRegisteredRenas)), Is.EqualTo((item, 1.0, money, 0f)));
    }

    private ValueTask<Item?> FindStoredAsync(Item item) => this.Player.PersistenceContext.GetByIdAsync<Item>(((Model.Item)item).Id);

    private float Count(AttributeDefinition stat) => this.Player.SelectedCharacter!.Attributes.FirstOrDefault(x => x.Definition == stat)?.Value ?? 0;

    private Model.ItemDefinition Rena(params int[] slots)
    {
        var result = this.Kind(slots);
        (result.Group, result.Number) = (14, 21);
        return result;
    }

    private ValueTask TalkToArcherAsync(short number = Archer) => new TalkNpcAction().TalkToNpcAsync(this.Player, this.Npc(NpcWindow.VaultStorage, number));
}
