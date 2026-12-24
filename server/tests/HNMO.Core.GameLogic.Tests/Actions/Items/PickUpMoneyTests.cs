// <copyright file="PickUpMoneyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.PlugIns;
using HNMO.Pathfinding;

/// <summary>Tests for money on the ground, and how it's split.</summary>
[TestFixture]
internal class PickUpMoneyTests : ActionTestBase
{
    private const string Failure = "pick up failed General";

    private readonly PickupItemAction _action = new();
    private readonly List<(Player Player, PlayerViews Views)> _all = [];

    /// <summary>Makes two more players.</summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._all.Clear();
        this._all.Add((this.Player, this.Views));
        this._all.Add(await this.EnterAsync("B").ConfigureAwait(false));
        this._all.Add(await this.EnterAsync("C").ConfigureAwait(false));
        this._all.ForEach(x => x.Views.TakeLog());
    }

    /// <summary>Lets them leave.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all.Skip(1))
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What is left after rounding down goes to the ones with the greatest rest, and to the first ones of equal rests.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="weights">The weights.</param>
    /// <param name="expected">The expected parts.</param>
    [TestCase(100u, new long[] { 1, 1, 1 }, new uint[] { 34, 33, 33 }, Description = "GL-EXP-018")]
    [TestCase(1000u, new long[] { 0, 0, 0, 0 }, new uint[] { 250, 250, 250, 250 }, Description = "GL-EXP-019")]
    [TestCase(10u, new long[] { 0, 0, 0, 0 }, new uint[] { 3, 3, 2, 2 })]
    [TestCase(10u, new long[] { 1, 5, 0 }, new uint[] { 2, 8, 0 })]
    [TestCase(7u, new long[] { -4, 3, 3 }, new uint[] { 0, 4, 3 })]
    [TestCase(uint.MaxValue, new[] { long.MaxValue, long.MaxValue }, new[] { 2147483648u, 2147483647u })]
    public void Split(uint amount, long[] weights, uint[] expected) => Assert.That(MoneyDistribution.Instance.Split(amount, weights), Is.EqualTo(expected));

    /// <summary>The parts always give the whole amount, and none differs by one or more from the exact part.</summary>
    /// <param name="seed">The seed.</param>
    [Test]
    public void SplitAnything([Range(1, 20)] int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < 50; i++)
        {
            var amount = (uint)random.NextInt64(uint.MaxValue);
            var weights = Enumerable.Range(0, random.Next(1, 6)).Select(_ => random.NextInt64(1L << random.Next(1, 40))).ToArray();
            var parts = MoneyDistribution.Instance.Split(amount, weights);
            var sum = weights.Sum(x => (decimal)x);
            Assert.That(parts.Sum(x => x), Is.EqualTo(amount));
            Assert.That(parts.Zip(weights).All(x => sum == 0 || Math.Abs(x.First - ((decimal)amount * x.Second / sum)) < 1), Is.True);
        }
    }

    /// <summary>One player takes the money.</summary>
    [Test]
    public async Task TakeAsync()
    {
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        var drop = await this.DropAsync(70, new(103, 100), [this.Player], new GainedExperience(this.Player, 5)).ConfigureAwait(false);
        await this._action.PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.EqualTo(570));
        Assert.That(this.World.FirstMap.GetDrop(drop.Id), Is.Null);
        this.AssertViews(0, "money 570");
        await this._action.PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.EqualTo(570));
        this.AssertViews(0, Failure);
        Assert.That(events.Log, Is.EqualTo(new[] { $"{this.Player.Name} picked up 70" }));
    }

    /// <summary>The reasons why money stays where it is.</summary>
    /// <param name="reason">The reason.</param>
    [TestCase("far")]
    [TestCase("other owner")]
    [TestCase("dead")]
    [TestCase("backup")]
    [TestCase("arena")]
    [TestCase("too much")]
    [TestCase("rate")]
    public async Task RefuseAsync(string reason)
    {
        var drop = await this.DropAsync(501, new((byte)(reason == "far" ? 104 : 103), 100), [this._all[reason == "other owner" ? 1 : 0].Player]).ConfigureAwait(false);
        switch (reason)
        {
            case "dead":
                await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "backup":
                this.Player.BackupInventory = new(this.Player.Inventory!);
                break;
            case "arena":
                this.Restrictions.Refused.Add(RestrictedAction.PickUp);
                break;
            case "rate":
                this.Player.Attributes!.AddElement(new SimpleElement(-1, AggregateType.AddRaw), Stats.MoneyAmountRate);
                break;
        }

        if (reason != "too much" && reason != "rate")
        {
            this.Player.TryRemoveMoney(400);
        }

        var money = this.Player.Money;
        await Task.Delay(20).ConfigureAwait(false);
        this.Views.TakeLog();
        await this._action.PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.World.FirstMap.GetDrop(drop.Id)), Is.EqualTo((money, drop)));
        this.AssertViews(0, Failure);
        Assert.That(drop.TryTake(), Is.True, "Somebody else can still take it.");
    }

    /// <summary>With the setting, everything above the maximum is lost.</summary>
    /// <remarks>GL-EXP-021, with other amounts.</remarks>
    [Test]
    public async Task ClampAsync()
    {
        this.World.Configuration.ClampMoneyOnPickup = true;
        await this.PickUpAsync(this.Player, await this.DropAsync(501, new(100, 100), null).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.EqualTo(1000));
        var drop = await this.DropAsync(1, new(100, 100), null).ConfigureAwait(false);
        await this.PickUpAsync(this.Player, drop).ConfigureAwait(false);
        Assert.That(this.World.FirstMap.GetDrop(drop.Id), Is.EqualTo(drop), "Nobody got anything.");

        this.Player.Inventory!.ItemStorage.Money = 1100;
        await this.PickUpAsync(this.Player, drop).ConfigureAwait(false);
        Assert.That(this.Player.Money, Is.EqualTo(1100), "The maximum was lowered. Nothing is taken away.");
    }

    /// <summary>The party shares by the experience which each one got. What one can't take isn't given to the others.</summary>
    /// <remarks>GL-EXP-020, with other amounts.</remarks>
    [Test]
    public async Task ShareAsync()
    {
        this.JoinAll();
        this._all[0].Player.TryAddMoney(300);
        this._all.ForEach(x => x.Views.TakeLog());
        var drop = await this.DropAsync(1000, new(100, 100), null, this.Gained(5, 3, 2)).ConfigureAwait(false);
        await this.PickUpAsync(this.Player, drop).ConfigureAwait(false);
        Assert.That(this._all.Select(x => x.Player.Money), Is.EqualTo(new[] { 800, 800, 700 }));
        Assert.That(this.World.FirstMap.GetDrop(drop.Id), Is.Null);
    }

    /// <summary>While others work with the stored data of a member, it gets its part after them.</summary>
    /// <param name="isPossible">Whether the member can take it.</param>
    /// <param name="isClamped">Whether the member could also take a part of it.</param>
    [Test]
    public async Task BusyMemberAsync([Values] bool isPossible, [Values] bool isClamped)
    {
        this.JoinAll();
        this.World.Configuration.ClampMoneyOnPickup = isClamped;
        var (picker, member) = (this._all[1].Player, this._all[0].Player);
        picker.Inventory!.ItemStorage.Money = 1000;
        var before = member.Inventory!.ItemStorage.Money = isPossible ? 900 : 1000;
        var drop = await this.DropAsync(200, new(100, 100), null, this.Gained(1, 1)).ConfigureAwait(false);
        await member.RunPersistenceExclusiveAsync(async () =>
        {
            Task picking;
            using (System.Threading.ExecutionContext.SuppressFlow())
            {
                picking = Task.Run(() => this.PickUpAsync(picker, drop));
            }

            await picking.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(member.Money, Is.EqualTo(before));
        }).ConfigureAwait(false);
        Assert.That((member.Money, this.World.FirstMap.GetDrop(drop.Id) is null), Is.EqualTo((1000, isPossible)));
    }

    /// <summary>Who can't have a part gives it to the others, by the parts which they have already.</summary>
    /// <remarks>
    /// 101 by 3, 5 and 2 is 30, 51 and 20. Then 20 by 30 and 51 is 7 and 13. By the experience it would be 8 and 12.
    /// </remarks>
    /// <param name="reason">Why the third one can't have it.</param>
    /// <param name="expected">What the second one gets.</param>
    [TestCase("map", 64)]
    [TestCase("safezone", 64)]
    [TestCase("party", 64)]
    [TestCase("left", 64)]
    [TestCase("none", 51)]
    public async Task ForfeitAsync(string reason, int expected)
    {
        this.JoinAll();
        var third = this._all[2].Player;
        var drop = await this.DropAsync(101, new(100, 100), null, this.Gained(3, 5, 2)).ConfigureAwait(false);
        switch (reason)
        {
            case "map":
                Assert.That(await third.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false), Is.True);
                await third.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                break;
            case "safezone":
                await third.MoveAsync(new(5, 100)).ConfigureAwait(false);
                break;
            case "party":
                third.Party!.Remove(third);
                break;
            case "left":
                await third.RemoveFromGameAsync().ConfigureAwait(false);
                break;
        }

        await this.PickUpAsync(this.Player, drop).ConfigureAwait(false);
        Assert.That(this._all[1].Player.Money, Is.EqualTo(500 + expected));
        Assert.That(this._all.Take(2).Sum(x => x.Player.Money), Is.EqualTo(1101 - (reason == "none" ? 20 : 0)));
    }

    /// <summary>Whoever picks it up gets its part even in a safezone, and also a player who got no experience can pick it up for the others.</summary>
    /// <param name="hasPart">Whether the player has a part.</param>
    [Test]
    public async Task PickerAsync([Values] bool hasPart)
    {
        this.JoinAll();
        await this.Player.MoveAsync(new(5, 100)).ConfigureAwait(false);
        var drop = await this.DropAsync(100, new(5, 100), null, hasPart ? this.Gained(1, 1) : [new(this._all[1].Player, 1)]).ConfigureAwait(false);
        await this.PickUpAsync(this.Player, drop).ConfigureAwait(false);
        Assert.That(this._all.Take(2).Select(x => x.Player.Money), Is.EqualTo(hasPart ? new[] { 550, 550 } : [500, 600]));
    }

    /// <summary>The own rate counts for the own part.</summary>
    [Test]
    public async Task RateAsync()
    {
        this.JoinAll();
        this._all[1].Player.Attributes!.AddElement(new SimpleElement(0.55f, AggregateType.AddRaw), Stats.MoneyAmountRate);
        await this.PickUpAsync(this.Player, await this.DropAsync(200, new(100, 100), null, this.Gained(1, 1)).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.That(this._all.Take(2).Select(x => x.Player.Money), Is.EqualTo(new[] { 600, 654 }));
    }

    /// <summary>Only one of many gets it.</summary>
    [Test]
    public async Task ManyAtOnceAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            var drop = await this.DropAsync(1, new(100, 100), null).ConfigureAwait(false);
            await Task.WhenAll(this._all.Select(x => Task.Run(() => this._action.PickupItemAsync(x.Player, drop.Id).AsTask()))).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        Assert.That(this._all.Sum(x => x.Player.Money), Is.EqualTo(1520));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._all.Sum(x => x.Views.TakeLog().Count(text => text == Failure)), Is.EqualTo(40));
    }

    private GainedExperience[] Gained(params long[] experience) => [.. experience.Select((x, i) => new GainedExperience(this._all[i].Player, x))];

    private void JoinAll()
    {
        this.World.PartyManager.CreateParty(this._all[0].Player, this._all[1].Player);
        this._all[0].Player.Party!.Add(this._all[2].Player);
        Assert.That(this._all.Select(x => x.Player.Party), Is.All.SameAs(this.Player.Party));
    }

    private async Task<DroppedMoney> DropAsync(uint amount, Point position, IReadOnlyCollection<object>? owners, params GainedExperience[] shares)
    {
        var result = new DroppedMoney(amount, position, this.World.FirstMap, TimeSpan.FromHours(1), owners, this.World.Clock) { Shares = shares };
        await this.World.FirstMap.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private async Task PickUpAsync(Player player, MapDrop drop) => await this._action.PickupItemAsync(player, drop.Id).ConfigureAwait(false);

    private void AssertViews(int index, params string[] expected)
        => Assert.That(() => this._all[index].Views.TakeLog().Where(x => x.StartsWith("money", StringComparison.Ordinal) || x.StartsWith("pick", StringComparison.Ordinal)), Is.EqualTo(expected).After(50));
}
