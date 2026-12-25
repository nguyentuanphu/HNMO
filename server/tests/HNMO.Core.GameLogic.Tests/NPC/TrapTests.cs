// <copyright file="TrapTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of the behaviours of traps, as they were described after the specification.</summary>
/// <remarks>The trap stands at 10/10.</remarks>
[TestFixture]
internal sealed class TrapTests
{
    private const int HeaderLength = 3;
    private const byte Wall = 4;
    private const int Delay = 1600;
    private const short SkillNumber = 50;

    private readonly List<IDisposable> _disposables = [];

    private ManualClock _clock = null!;

    private TestLogger _logger = null!;

    private byte[] _terrain = null!;

    private GameMap _map = null!;

    [SetUp]
    public void SetUp()
    {
        this._clock = new();
        this._logger = new();
        this._terrain = new byte[HeaderLength + (256 * 256)];
        this._map = null!;
    }

    [TearDown]
    public void TearDown()
    {
        this._disposables.ForEach(x => x.Dispose());
        this._disposables.Clear();
        Assert.That(this._logger.Errors, Is.Empty);
    }

    /// <summary>The first check comes after the attack delay and a random part of a second, and the others after one attack delay each.</summary>
    /// <param name="extra">The random part.</param>
    [TestCase(0)]
    [TestCase(999)]
    public async Task FirstCheckAsync(int extra)
    {
        var target = await this.AddAsync(10, 10).ConfigureAwait(false);
        var random = await this.SpawnAsync(x => new AttackSingleWhenPressedTrapIntelligence(x), 0, extra: extra).ConfigureAwait(false);
        Assert.That(random.Ranges, Is.EqualTo(new[] { (0, 1000) }));
        await this.PassAsync(Delay + extra - 1).ConfigureAwait(false);
        Assert.That(target.Hits, Is.Empty);
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(target.Hits, Has.Count.EqualTo(1));
        await this.PassAsync(Delay - 1).ConfigureAwait(false);
        Assert.That(target.Hits, Has.Count.EqualTo(1));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(target.Hits, Has.Count.EqualTo(2));
    }

    /// <summary>One target is kept, even if another one comes nearer, until it's gone.</summary>
    /// <param name="reason">Why the trap needs another one.</param>
    [TestCase("nothing")]
    [TestCase("dead")]
    [TestCase("teleport")]
    [TestCase("safe")]
    [TestCase("gone")]
    [TestCase("sight")]
    public async Task KeepOneTargetAsync(string reason)
    {
        this.SetWall(12, 11);
        this.SetWall(12, 12);
        var far = await this.AddAsync(12, 10).ConfigureAwait(false);
        await this.SpawnAsync(x => new RandomAttackInRangeTrapIntelligence(x), 2).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        var near = await this.AddAsync(10, 11).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That((far.Hits.Count, near.Hits.Count), Is.EqualTo((2, 0)));
        switch (reason)
        {
            case "dead":
                far.IsAlive = false;
                break;
            case "teleport":
                far.IsTeleporting = true;
                break;
            case "safe":
                far.IsInSafezone = true;
                break;
            case "gone":
                await this._map.RemoveAsync(far).ConfigureAwait(false);
                break;
            case "sight":
                far.Position = new Point(13, 13);
                break;
            default:
                break;
        }

        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That((far.Hits.Count, near.Hits.Count), Is.EqualTo(reason == "nothing" ? (3, 0) : (2, 1)));
    }

    /// <summary>It attacks up to one step more than its range, and keeps a target which is farther away.</summary>
    /// <param name="x">The place of the target.</param>
    /// <param name="hits">The hits.</param>
    [TestCase(12, 1)]
    [TestCase(13, 1)]
    [TestCase(14, 0)]
    public async Task RangeOfOneTargetAsync(byte x, int hits)
    {
        var target = await this.AddAsync(x, 10).ConfigureAwait(false);
        await this.SpawnAsync(trap => new RandomAttackInRangeTrapIntelligence(trap), 2).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        var near = await this.AddAsync(11, 10).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That((target.Hits.Count, near.Hits.Count), Is.EqualTo((hits * 2, 0)));
    }

    /// <summary>The nearest one in sight comes before one who is nearer and hidden. Without anybody in sight, nobody is hit.</summary>
    [Test]
    public async Task NearestInSightAsync()
    {
        this.SetWall(11, 9);
        this.SetWall(11, 10);
        this.SetWall(11, 11);
        var hidden = await this.AddAsync(12, 10).ConfigureAwait(false);
        await this.SpawnAsync(x => new RandomAttackInRangeTrapIntelligence(x), 3).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(hidden.Hits, Is.Empty);
        var farther = await this.AddAsync(10, 14).ConfigureAwait(false);
        var visible = await this.AddAsync(10, 13).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That((hidden.Hits.Count, farther.Hits.Count, visible.Hits.Count), Is.EqualTo((0, 0, 1)));
    }

    /// <summary>Nothing happens until somebody stands on the trap. Then everybody around is hit.</summary>
    /// <param name="hasSkill">Whether the trap has a skill.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task AreaWhenPressedAsync(bool hasSkill)
    {
        this.SetWall(10, 11);
        this.SetWall(9, 11);
        this.SetWall(11, 11);
        TestTarget[] targets =
        [
            await this.AddAsync(11, 10).ConfigureAwait(false),
            await this.AddAsync(12, 10, x => x.IsTeleporting = true).ConfigureAwait(false),
            await this.AddAsync(13, 10).ConfigureAwait(false),
            await this.AddAsync(10, 12).ConfigureAwait(false),
            await this.AddAsync(9, 10, x => x.IsInSafezone = true).ConfigureAwait(false),
        ];
        await this.SpawnAsync(x => new AttackAreaWhenPressedTrapIntelligence(x), 2, hasSkill).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.All.Zero);
        targets[0].Position = new Point(10, 10);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.EqualTo(new[] { 1, 1, 0, 0, 0 }));
        Assert.That(targets.Sum(x => x.Log.Count(line => line == $"skill {SkillNumber} me")), Is.EqualTo(hasSkill ? 1 : 0));
        Assert.That(targets[2].Log.Count(x => x.StartsWith("skill", StringComparison.Ordinal)), Is.EqualTo(hasSkill ? 1 : 0));
        if (hasSkill)
        {
            Assert.That(targets[2].Log.First(), Does.StartWith("skill"), "It's shown before the hits.");
        }
    }

    /// <summary>Only those who stand on the trap are hit, all of them, and even in a safezone.</summary>
    [Test]
    public async Task SingleWhenPressedAsync()
    {
        TestTarget[] targets =
        [
            await this.AddAsync(10, 10).ConfigureAwait(false),
            await this.AddAsync(10, 10, x => x.IsInSafezone = true).ConfigureAwait(false),
            await this.AddAsync(10, 11).ConfigureAwait(false),
            await this.AddAsync(10, 10, x => x.IsTeleporting = true).ConfigureAwait(false),
        ];
        await this.SpawnAsync(x => new AttackSingleWhenPressedTrapIntelligence(x), 4).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.EqualTo(new[] { 1, 1, 0, 1 }));
    }

    /// <summary>Everybody in the direction of the trap is hit. Its skill is shown once afterwards, on nobody.</summary>
    [Test]
    public async Task AreaInDirectionAsync()
    {
        var direction = new Point(10, 10).GetDirectionTo(new Point(12, 10));
        this.SetWall(13, 10);
        TestTarget[] targets =
        [
            await this.AddAsync(11, 10).ConfigureAwait(false),
            await this.AddAsync(12, 10, x => x.IsTeleporting = true).ConfigureAwait(false),
            await this.AddAsync(8, 10).ConfigureAwait(false),
            await this.AddAsync(10, 12).ConfigureAwait(false),
            await this.AddAsync(11, 10, x => x.IsInSafezone = true).ConfigureAwait(false),
            await this.AddAsync(14, 10).ConfigureAwait(false),
            await this.AddAsync(10, 10).ConfigureAwait(false),
        ];
        await this.SpawnAsync(x => new AttackAreaTargetInDirectionTrapIntelligence(x), 4, true, direction).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.EqualTo(new[] { 1, 1, 0, 0, 0, 0, 0 }));
        Assert.That(targets[2].Log, Has.Count.EqualTo(3));
        Assert.That(targets[2].Log.Last(), Is.EqualTo($"skill {SkillNumber} nobody"));
    }

    /// <summary>Without a hit, the skill isn't shown.</summary>
    [Test]
    public async Task NobodyInDirectionAsync()
    {
        var target = await this.AddAsync(8, 10).ConfigureAwait(false);
        await this.SpawnAsync(x => new AttackAreaTargetInDirectionTrapIntelligence(x), 4, true, new Point(10, 10).GetDirectionTo(new Point(12, 10))).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That((target.Hits.Count, target.Log.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>Who doesn't see the trap isn't hit by it.</summary>
    [Test]
    public async Task OnlyObserversAsync()
    {
        var targets = new[] { await this.AddAsync(10, 10).ConfigureAwait(false), await this.AddAsync(10, 10).ConfigureAwait(false) };
        var trap = new Trap(new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, CreateDefinition(1, false), this._map, RealmKind.SeasonSix, x => new AttackSingleWhenPressedTrapIntelligence(x), this._clock, new FixedRandom(0));
        this._disposables.Add(trap);
        await trap.SpawnAsync().ConfigureAwait(false);
        await trap.RemoveObserverAsync(targets[1]).ConfigureAwait(false);
        await this.PassAsync(Delay).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.EqualTo(new[] { 1, 0 }));
    }

    private static MonsterDefinition CreateDefinition(short range, bool hasSkill)
    {
        var result = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 20), (Stats.AttackRatePvm, 1000));
        (result.AttackRange, result.AttackDelay) = ((byte)range, TimeSpan.FromMilliseconds(Delay));
        result.AttackSkill = hasSkill ? new Model.Skill { Id = Guid.NewGuid(), Number = SkillNumber } : null;
        return result;
    }

    private void SetWall(int x, int y) => this._terrain[HeaderLength + (y * 256) + x] = Wall;

    private async Task<TestTarget> AddAsync(byte x, byte y, Action<TestTarget>? change = null)
    {
        this._map ??= new(new Model.GameMapDefinition { Id = Guid.NewGuid(), TerrainData = this._terrain }, logger: this._logger);
        var result = new TestTarget(x, y) { CurrentMap = this._map };
        change?.Invoke(result);
        await this._map.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private async Task<FixedRandom> SpawnAsync(Func<Trap, INpcIntelligence> intelligence, short range, bool hasSkill = false, Direction direction = Direction.South, int extra = 0)
    {
        var random = new FixedRandom(extra);
        var trap = new Trap(new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, Direction = direction }, CreateDefinition(range, hasSkill), this._map, RealmKind.SeasonSix, intelligence, this._clock, random);
        this._disposables.Add(trap);
        await trap.SpawnAsync().ConfigureAwait(false);
        return random;
    }

    /// <summary>Lets time pass, and what happens then end.</summary>
    private async Task PassAsync(int milliseconds)
    {
        this._clock.Advance(milliseconds);
        await Task.Delay(50).ConfigureAwait(false);
    }
}
