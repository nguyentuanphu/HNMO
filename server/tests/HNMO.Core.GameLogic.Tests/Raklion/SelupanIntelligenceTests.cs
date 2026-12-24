// <copyright file="SelupanIntelligenceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Raklion;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for how Selupan and the Iron Knights fight. Selupan stands at 100/100.</summary>
[TestFixture]
internal class SelupanIntelligenceTests : RaklionTestBase
{
    private readonly List<int> _patterns = [];
    private readonly TestRandom _random = new();
    private int _summons;

    /// <summary>Forgets what was before.</summary>
    [SetUp]
    public void SetUpSelupan()
    {
        this._patterns.Clear();
        this._summons = 0;
        this._random.Draw = (min, _) => min;
    }

    /// <summary>RSS-29: with less health its damage grows by 300 for each level, and the state is told once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BerserkAsync()
    {
        var (player, _) = await this.ComeAsync(x: 120, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var damages = new List<float>();
        foreach (var health in new[] { 100, 80, 60, 50, 40, 20, 10 })
        {
            await selupan.TakeHitAsync(new HitResult(new HitInfo((uint)(selupan.CurrentHealth - (health * 10)), 0, 0)), player).ConfigureAwait(false);
            Assert.That(await intelligence.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromMilliseconds(1500)));
            await intelligence.ActAsync().ConfigureAwait(false);
            Assert.That(selupan.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(selupan.Attributes[Stats.MaximumPhysBaseDmg]));
            damages.Add(selupan.Attributes[Stats.MinimumPhysBaseDmg]);
        }

        Assert.That(this._patterns, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7 }));
        Assert.That(damages, Is.EqualTo(new[] { 10, 310, 610, 610, 910, 1210, 1210 }));
        selupan.Heal(1000);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns.Count, selupan.Attributes[Stats.MinimumPhysBaseDmg]), Is.EqualTo((7, 1210)));
    }

    /// <summary>It can lose several patterns at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SkipPatternsAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(700, 0, 0)), player).ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That((this._patterns.Single(), selupan.Attributes[Stats.MinimumPhysBaseDmg]), Is.EqualTo((5, 910)));
    }

    /// <summary>It uses a drawn skill of its pattern when somebody is in sight.</summary>
    /// <param name="column">Where the player stands.</param>
    /// <param name="isStunned">Whether Selupan can't act.</param>
    /// <param name="expected">The skill.</param>
    /// <returns>The task.</returns>
    [TestCase(110, false, "selupan uses IceStorm")]
    [TestCase(111, false, null)]
    [TestCase(110, true, null)]
    public async Task DrawAsync(byte column, bool isStunned, string? expected)
    {
        var (_, views) = await this.ComeAsync(x: column, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        if (isStunned)
        {
            selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(1), Stats.IsStunned);
        }

        var ranges = new List<(int, int)>();
        this._random.Draw = (min, max) =>
        {
            ranges.Add((min, max));
            return 1;
        };
        views.TakeLog();
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog().FirstOrDefault(x => x.StartsWith("selupan", StringComparison.Ordinal)), Is.EqualTo(expected));
        Assert.That(ranges, Is.EqualTo(expected is null ? [] : new[] { (0, 4) }));
    }

    /// <summary>Its skills hit everybody in reach and push some of them. RSS-31.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="distance">How far the player is away.</param>
    /// <param name="characterClass">The class of the player.</param>
    /// <param name="isHit">Whether it's hit.</param>
    /// <param name="push">How far it's pushed.</param>
    /// <returns>The task.</returns>
    [TestCase(SelupanSkill.Fall, 3, 4, true, 4)]
    [TestCase(SelupanSkill.Fall, 3, 1, true, 2)]
    [TestCase(SelupanSkill.Fall, 4, 4, false, 0)]
    [TestCase(SelupanSkill.IceStrike, 6, 17, true, 10)]
    [TestCase(SelupanSkill.IceStrike, 6, 1, true, 2)]
    [TestCase(SelupanSkill.IceStrike, 7, 17, false, 0)]
    [TestCase(SelupanSkill.Poison, 6, 17, true, 0)]
    [TestCase(SelupanSkill.Poison, 7, 17, false, 0)]
    [TestCase(SelupanSkill.IceStorm, 6, 17, true, 0)]
    [TestCase(SelupanSkill.IceStorm, 7, 17, false, 0)]
    public async Task HitAsync(SelupanSkill skill, byte distance, byte characterClass, bool isHit, int push)
    {
        this.World.Class.Number = characterClass;
        var (player, views) = await this.ComeAsync(x: (byte)(100 + distance), y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var health = player.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await intelligence.UseAsync(skill).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Does.Contain($"selupan uses {skill}"));
        Assert.That((player.Attributes[Stats.CurrentHealth] < health, player.Position), Is.EqualTo((isHit, new Point((byte)(100 + distance + push), 100))));
    }

    /// <summary>The dead aren't hit, nor pushed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeadPlayerAsync()
    {
        var (player, _) = await this.ComeAsync(x: 102, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(10_000), Stats.MinimumPhysBaseDmg);
        selupan.Attributes.AddElement(new AttributeSystem.ConstantElement(10_000), Stats.MaximumPhysBaseDmg);
        await intelligence.UseAsync(SelupanSkill.IceStrike).ConfigureAwait(false);
        Assert.That((player.IsAlive, player.Position), Is.EqualTo((false, new Point(102, 100))));
        var death = player.LastDeath;
        await intelligence.UseAsync(SelupanSkill.Poison).ConfigureAwait(false);
        Assert.That(player.LastDeath, Is.SameAs(death));
    }

    /// <summary>Frozen players can't move for 5 seconds.</summary>
    /// <param name="distance">How far the player is away.</param>
    /// <param name="isFrozen">Whether it's frozen.</param>
    /// <returns>The task.</returns>
    [TestCase(6, true)]
    [TestCase(7, false)]
    public async Task FreezeAsync(byte distance, bool isFrozen)
    {
        this.World.HasStoredStates = false;
        var (player, _) = await this.ComeAsync(x: (byte)(100 + distance), y: 100).ConfigureAwait(false);
        var (_, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Freeze).ConfigureAwait(false);
        Assert.That(player.Attributes![Stats.IsFrozen], Is.EqualTo(isFrozen ? 1 : 0));
        await this.PassAsync(4900, 7).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.IsFrozen], Is.EqualTo(isFrozen ? 1 : 0));
        await this.PassAsync(200, 2).ConfigureAwait(false);
        await this.UntilAsync(() => player.Attributes[Stats.IsFrozen] == 0).ConfigureAwait(false);
    }

    /// <summary>RSS-32: it heals a part of the health which it still has, rounded down.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HealAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync(1_200_000).ConfigureAwait(false);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(720_000, 0, 0)), player).ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Heal).ConfigureAwait(false);
        Assert.That(selupan.CurrentHealth, Is.EqualTo(504_000));
        await selupan.TakeHitAsync(new HitResult(new HitInfo(503_961, 0, 0)), player).ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Heal).ConfigureAwait(false);
        Assert.That(selupan.CurrentHealth, Is.EqualTo(40));
    }

    /// <summary>It calls others, and for 10 seconds nobody can hurt it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SummonAndInvincibilityAsync()
    {
        var (player, _) = await this.ComeAsync().ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        await intelligence.UseAsync(SelupanSkill.Summon).ConfigureAwait(false);
        Assert.That(this._summons, Is.EqualTo(1));
        await intelligence.UseAsync(SelupanSkill.Invincibility).ConfigureAwait(false);
        this.World.Clock.Advance(9_999);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(100, 0, 0)), player).ConfigureAwait(false);
        Assert.That(selupan.CurrentHealth, Is.EqualTo(1000));
        this.World.Clock.Advance(1);
        await selupan.TakeHitAsync(new HitResult(new HitInfo(100, 0, 0)), player).ConfigureAwait(false);
        Assert.That((selupan.CurrentHealth, this._summons), Is.EqualTo((900, 1)));
    }

    /// <summary>It goes to a free place 3 to 6 tiles away from a player.</summary>
    /// <param name="x">The first drawn column, from the player on.</param>
    /// <param name="y">The first drawn row.</param>
    /// <param name="column">The column where it comes out.</param>
    /// <returns>The task.</returns>
    [TestCase(3, 0, 108)]
    [TestCase(6, 0, 111)]
    [TestCase(2, 0, 101)]
    [TestCase(6, 1, 101)]
    [TestCase(5, 0, 101)]
    public async Task TeleportAsync(int x, int y, int column)
    {
        this.EventMap.TerrainData![3 + (100 * 256) + 110] = 4;
        await this.ComeAsync(x: 105, y: 100).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        var draws = new Queue<int>([0, x, y, -4, 0]);
        this._random.Draw = (min, max) =>
        {
            var result = draws.Dequeue();
            Assert.That((min, max), Is.EqualTo(draws.Count == 4 ? (0, 1) : (-6, 7)));
            return result;
        };
        await intelligence.UseAsync(SelupanSkill.Teleport).ConfigureAwait(false);
        Assert.That(selupan.Position, Is.EqualTo(new Point((byte)column, 100)));
    }

    /// <summary>Without a place, or without a player in sight, it stays.</summary>
    /// <param name="column">Where the player is.</param>
    /// <param name="row">Its row.</param>
    /// <param name="draw">Which number is always drawn.</param>
    /// <returns>The task.</returns>
    [TestCase(105, 100, 0)]
    [TestCase(130, 100, 4)]
    public async Task NoTeleportAsync(byte column, byte row, int draw)
    {
        await this.ComeAsync(x: column, y: row).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync().ConfigureAwait(false);
        this._random.Draw = (_, max) => max == 1 ? 0 : draw;
        await intelligence.UseAsync(SelupanSkill.Teleport).ConfigureAwait(false);
        Assert.That(selupan.Position, Is.EqualTo(new Point(100, 100)));
    }

    /// <summary>A place outside of the map isn't one.</summary>
    /// <param name="edge">The place of Selupan and the player.</param>
    /// <param name="draw">The first drawn number.</param>
    /// <returns>The task.</returns>
    [TestCase(1, -4)]
    [TestCase(254, 4)]
    public async Task TeleportAtEdgeAsync(byte edge, int draw)
    {
        await this.ComeAsync(x: edge, y: edge).ConfigureAwait(false);
        var (selupan, intelligence) = await this.MakeAsync(place: new Point(edge, edge)).ConfigureAwait(false);
        var draws = new Queue<int>([0, draw, 0, 0, draw, 0, -draw]);
        this._random.Draw = (_, _) => draws.Dequeue();
        await intelligence.UseAsync(SelupanSkill.Teleport).ConfigureAwait(false);
        Assert.That(selupan.Position, Is.EqualTo(new Point(edge, (byte)(edge - draw))));
    }

    /// <summary>An Iron Knight stabs in 31 of 100 cases, and hits either way.</summary>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="stabs">Whether it stabs.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true)]
    [TestCase(30, true)]
    [TestCase(31, false)]
    [TestCase(99, false)]
    public async Task IronKnightAsync(int drawn, bool stabs)
    {
        var (player, views) = await this.ComeAsync(x: 101, y: 100).ConfigureAwait(false);
        var map = player.CurrentMap!;
        var kind = this.Kind(1000);
        kind.AttackRange = 1;
        IronKnightIntelligence? intelligence = null;
        var knight = new Monster(Area(kind, this.EventMap, new(100, 100)), kind, map, RealmKind.SeasonSix, x => intelligence = new(x), this.World.Clock, this._random);
        await knight.SpawnAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? drawn : min;
        var health = player.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await intelligence!.ActAsync().ConfigureAwait(false);
        await this.UntilAsync(() => player.Attributes[Stats.CurrentHealth] < health).ConfigureAwait(false);
        Assert.That((views.Lines.Contains("stab"), knight.Rotation), Is.EqualTo((stabs, new Point(100, 100).GetDirectionTo(new Point(101, 100)))));
    }

    /// <summary>The stored behaviour of an Iron Knight is found.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoredIronKnightAsync()
    {
        this.Spawn(Summoned, SpawnTrigger.Automatic);
        var kind = this.EventMap.MonsterSpawns.Single().MonsterDefinition!;
        kind.IntelligenceTypeName = "HNMO.GameLogic.NPC.IronKnightIntelligence";
        await this.ComeAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    private static Model.MonsterSpawnArea Area(MonsterDefinition kind, GameMapDefinition map, Point place)
        => new() { Id = Guid.NewGuid(), GameMap = map, MonsterDefinition = kind, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = 1 };

    private Model.MonsterDefinition Kind(float health)
    {
        var result = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, health), (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 10));
        (result.Number, result.ObjectKind, result.ViewRange) = (Selupan, NpcObjectKind.Monster, 10);
        (result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    /// <summary>Makes Selupan, who only acts when the test wants it.</summary>
    private async Task<(Monster Selupan, SelupanIntelligence Intelligence)> MakeAsync(float health = 1000, Point? place = null)
    {
        this.Settings.SkillInterval = TimeSpan.FromMilliseconds(1500);
        var map = (await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!;
        var kind = this.Kind(health);
        SelupanIntelligence? intelligence = null;
        var selupan = new Monster(
            Area(kind, this.EventMap, place ?? new(100, 100)),
            kind,
            map,
            RealmKind.SeasonSix,
            x => intelligence = new(x, this.Settings, this.World.Clock, this.SetPatternAsync, this.SummonAsync),
            this.World.Clock,
            this._random);
        await selupan.SpawnAsync().ConfigureAwait(false);
        return (selupan, intelligence!);
    }

    private ValueTask SetPatternAsync(int pattern)
    {
        this._patterns.Add(pattern);
        return default;
    }

    private ValueTask SummonAsync()
    {
        this._summons++;
        return default;
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => 0;
    }
}
