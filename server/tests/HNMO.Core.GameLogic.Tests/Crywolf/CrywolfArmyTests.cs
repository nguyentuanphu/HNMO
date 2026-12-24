// <copyright file="CrywolfArmyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the army of Balgass.</summary>
[TestFixture]
internal class CrywolfArmyTests : CrywolfTestBase
{
    private const short Soldier = 344;
    private static readonly Point Goal = new(70, 100);
    private readonly TestRandom _random = new();
    private CrywolfArmyStage _stage;

    /// <summary>Forgets what was before.</summary>
    [SetUp]
    public void SetUpArmy() => (this._stage, this._random.Draw) = (CrywolfArmyStage.Wait, (min, _) => min);

    /// <summary>A living dark elf brings back one dead soldier of its group every five seconds, next to it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReviveAsync()
    {
        this.Spawn(Soldier, SpawnTrigger.OnceAtWaveStart, 1, 2);
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        var leader = (Monster)this.Get(DarkElf);
        await GoAsync(elf, this.EventMap, leader.Position).ConfigureAwait(false);
        foreach (var monster in this.Living(Soldier).Concat(this.Living(341)))
        {
            await KillAsync(monster, elf).ConfigureAwait(false);
        }

        views.TakeLog();
        await this.UpdateAsync(4.9).ConfigureAwait(false);
        Assert.That(this.Living(Soldier), Is.Empty);
        await this.UpdateAsync(0.1).ConfigureAwait(false);
        var revived = this.Living(Soldier).Single();
        Assert.That(revived.Position.EuclideanDistanceTo(leader.Position), Is.LessThan(3));
        Assert.That(views.TakeLog().Count(x => x == "crywolf skill 6"), Is.EqualTo(1));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(1));
        await this.UpdateAsync(4).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(2));
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That((this.Living(Soldier).Count, this.Living(341).Count), Is.EqualTo((2, 0)));

        // The revived ones can come back, too, until their leader is dead.
        await KillAsync(revived, elf).ConfigureAwait(false);
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(2));
        await KillAsync(leader, elf).ConfigureAwait(false);
        await KillAsync(this.Living(Soldier)[0], elf).ConfigureAwait(false);
        await this.UpdateAsync(5).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(1));
    }

    /// <summary>The attack on the statue is told once, after five minutes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StatueAttackAsync()
    {
        var (_, views) = await this.FightAsync().ConfigureAwait(false);
        await this.UpdateAsync(299).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.Contains(PlayerMessage.CrywolfStatueAttack));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.Some.Contains(PlayerMessage.CrywolfStatueAttack));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.Contains(PlayerMessage.CrywolfStatueAttack));
    }

    /// <summary>A ballista shoots during the fight, at most four fields beside its target. It hurts those within six fields, and is seen within ten.</summary>
    /// <param name="distance">How far away from the target the player stands.</param>
    /// <param name="isSeen">Whether the player sees it.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true)]
    [TestCase(25, false)]
    public async Task BallistaAsync(byte distance, bool isSeen)
    {
        this.Settings.Ballistas = [new() { X = 200, Y = AltarRow, TargetX = (byte)(AltarColumn + distance), TargetY = AltarRow }, new() { X = 1, Y = 1 }];
        this.EventMap.MonsterSpawns.Single(x => x.MonsterDefinition!.Number == Merchant).MonsterDefinition!.Number = 406;
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.EqualTo("ballista"));
        await this.UpdateAsync(145).ConfigureAwait(false);
        Assert.That(views.TakeLog().Count(x => x == "ballista"), Is.EqualTo(isSeen ? 1 : 0));
        await this.UpdateAsync(4).ConfigureAwait(false);
        Assert.That(views.TakeLog(), Has.None.EqualTo("ballista"));
        await this.UpdateAsync(1).ConfigureAwait(false);
        Assert.That(views.TakeLog().Count(x => x == "ballista"), Is.EqualTo(isSeen ? 1 : 0));
    }

    /// <summary>A ballista which is a monster hurts players.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BallistaDamageAsync()
    {
        var kind = this.Kind(100);
        kind.Number = 350;
        this.EventMap.MonsterSpawns.Add(Area(kind, this.EventMap, new(220, AltarRow), 1));
        this.Settings.Ballistas = [new() { X = 220, Y = AltarRow, TargetX = AltarColumn, TargetY = AltarRow }];
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        var health = elf.Attributes![Stats.CurrentHealth];
        await this.UpdateAsync(145).ConfigureAwait(false);
        await this.UntilAsync(() => elf.Attributes[Stats.CurrentHealth] < health).ConfigureAwait(false);
    }

    /// <summary>Without anybody in sight the army waits, then goes near the statue, and then to it.</summary>
    /// <param name="stage">What the army does.</param>
    /// <param name="column">Where the monster stands.</param>
    /// <param name="walks">Whether it walks.</param>
    /// <returns>The task.</returns>
    [TestCase(CrywolfArmyStage.Wait, 90, false)]
    [TestCase(CrywolfArmyStage.Advance, 90, true)]
    [TestCase(CrywolfArmyStage.Advance, 81, true)]
    [TestCase(CrywolfArmyStage.Advance, 80, false)]
    [TestCase(CrywolfArmyStage.Advance, 250, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 80, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 71, false)]
    public async Task AdvanceAsync(CrywolfArmyStage stage, byte column, bool walks)
    {
        this._stage = stage;
        CrywolfMonsterIntelligence? intelligence = null;
        var monster = await this.MakeAsync(x => intelligence = new(x, this.Settings, () => this._stage, Goal), new(column, 100)).ConfigureAwait(false);
        await ((INpcIntelligence)intelligence!).ActAsync().ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.EqualTo(walks));
        if (walks)
        {
            Assert.That(monster.WalkTarget.X, Is.LessThan(column));
        }
    }

    /// <summary>A monster sometimes uses a skill, and hits either way.</summary>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="isUsed">Whether it uses the skill.</param>
    /// <returns>The task.</returns>
    [TestCase(0, true)]
    [TestCase(20, true)]
    [TestCase(21, false)]
    public async Task SkillAsync(int drawn, bool isUsed)
    {
        this.Settings.MonsterSkills = [new() { MonsterNumber = 1, SkillNumber = 8, Chance = 100 }, new() { MonsterNumber = Balgass, SkillNumber = 9, Chance = 20 }];
        CrywolfMonsterIntelligence? intelligence = null;
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.MakeAsync(x => intelligence = new(x, this.Settings, () => this._stage, null), new(AltarColumn + 1, AltarRow)).ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? drawn : min;
        var health = elf.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await ((INpcIntelligence)intelligence!).ActAsync().ConfigureAwait(false);
        await this.UntilAsync(() => elf.Attributes[Stats.CurrentHealth] < health).ConfigureAwait(false);
        Assert.That(views.Lines.Contains("crywolf skill 9"), Is.EqualTo(isUsed));
    }

    /// <summary>Balgass acts each second. Below 10,000 of health it escapes five fields in 71 of 100 cases.</summary>
    /// <param name="health">The health.</param>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="column">Where it is then.</param>
    /// <returns>The task.</returns>
    [TestCase(10_000, 0, 101)]
    [TestCase(9_999, 0, 106)]
    [TestCase(9_999, 70, 106)]
    [TestCase(9_999, 71, 101)]
    public async Task EscapeAsync(int health, int drawn, byte column)
    {
        BalgassIntelligence? intelligence = null;
        await this.ComeAsync().ConfigureAwait(false);
        var balgass = await this.MakeAsync(x => intelligence = new(x, this.Settings, () => this._stage, null), new(AltarColumn + 1, AltarRow), health).ConfigureAwait(false);
        this._random.Draw = (min, max) => max == 100 ? drawn : min;
        Assert.That(await ((INpcIntelligence)intelligence!).ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(balgass.Position, Is.EqualTo(new Point(AltarColumn + 1, AltarRow)), "Without a target it doesn't escape.");
        Assert.That(await ((INpcIntelligence)intelligence).ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(balgass.Position, Is.EqualTo(new Point(column, AltarRow)));
    }

    private static Model.MonsterSpawnArea Area(MonsterDefinition kind, GameMapDefinition map, Point place, short quantity)
        => new() { Id = Guid.NewGuid(), GameMap = (Model.GameMapDefinition)map, MonsterDefinition = kind, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = quantity, SpawnTrigger = SpawnTrigger.OnceAtWaveStart, WaveNumber = 1 };

    private List<Monster> Living(short number) => [.. this.Fortress.GetObjects().OfType<Monster>().Where(x => x.IsAlive && x.Definition.Number == number)];

    private Model.MonsterDefinition Kind(float health)
    {
        var result = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, health), (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 10));
        (result.Number, result.ObjectKind, result.ViewRange, result.AttackRange) = (Balgass, NpcObjectKind.Monster, 10, 1);
        (result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        return result;
    }

    /// <summary>Makes a monster which only acts when the test wants it.</summary>
    private async Task<Monster> MakeAsync(Func<Monster, INpcIntelligence> intelligence, Point place, float health = 1000)
    {
        var map = (await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!;
        var kind = this.Kind(health);
        var result = new Monster(Area(kind, this.EventMap, place, 1), kind, map, RealmKind.SeasonSix, intelligence, this.World.Clock, this._random);
        await result.SpawnAsync().ConfigureAwait(false);
        return result;
    }

    private sealed class TestRandom : RandomSourceBase
    {
        public Func<int, int, int> Draw { get; set; } = (min, _) => min;

        public override int NextInt(int min, int max) => this.Draw(min, max);

        public override double NextDouble() => 0;
    }
}
