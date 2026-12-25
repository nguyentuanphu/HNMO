// <copyright file="CrywolfArmyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the army of Balgass.</summary>
[TestFixture]
internal class CrywolfArmyTests : CrywolfTestBase
{
    private const short Soldier = 344;
    private readonly TestRandom _random = new();
    private CrywolfArmyStage _stage;

    /// <summary>Forgets what was before.</summary>
    [SetUp]
    public void SetUpArmy() => (this._stage, this._random.Draw) = (CrywolfArmyStage.Wait, (min, _) => min);

    /// <summary>
    /// A living dark elf brings back one dead soldier of its group with its next step in the fight, and then one every five seconds,
    /// each at its own place.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReviveAsync()
    {
        var place = new Point(200, 50);
        this.EventMap.MonsterSpawns.Add(Area(this.Kind(100, Soldier), this.EventMap, place, 2));
        this.EventMap.MonsterSpawns.First(x => x.MonsterDefinition!.Number == DarkElf).MonsterDefinition!.MoveDelay = TimeSpan.FromMilliseconds(100);
        this.StayAtTheAltar();
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        var leader = (Monster)this.Get(DarkElf);
        await leader.MoveAsync(new(AltarColumn, AltarRow + 5)).ConfigureAwait(false);
        foreach (var monster in this.Living(Soldier).Concat(this.Living(341)))
        {
            await KillAsync(monster, elf).ConfigureAwait(false);
        }

        await this.UpdateAsync(144).ConfigureAwait(false);
        await this.PassAsync(200, 2).ConfigureAwait(false);
        Assert.That(this.Living(Soldier), Is.Empty, "It doesn't happen before the fight.");
        views.TakeLog();
        await this.UpdateAsync(0.8).ConfigureAwait(false);
        await this.PassAsync(100, 1).ConfigureAwait(false);
        await this.UntilAsync(() => this.Living(Soldier).Count == 1).ConfigureAwait(false);
        var revived = this.Living(Soldier).Single();
        Assert.That(revived.Position, Is.EqualTo(place));
        await this.PassAsync(4_700, 47).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(1));
        Assert.That(views.TakeLog().Count(x => x == "crywolf skill 6"), Is.EqualTo(1));
        await this.PassAsync(500, 5).ConfigureAwait(false);
        await this.UntilAsync(() => this.Living(Soldier).Count == 2).ConfigureAwait(false);
        await this.PassAsync(6_000, 60).ConfigureAwait(false);
        Assert.That((this.Living(Soldier).Count, this.Living(341).Count), Is.EqualTo((2, 0)), "The other group has no leader.");

        // The time since the last one is over, so that the next one comes at once. This ends with the death of the leader.
        await KillAsync(revived, elf).ConfigureAwait(false);
        await this.PassAsync(200, 2).ConfigureAwait(false);
        await this.UntilAsync(() => this.Living(Soldier).Count == 2).ConfigureAwait(false);
        await KillAsync(leader, elf).ConfigureAwait(false);
        await KillAsync(this.Living(Soldier)[0], elf).ConfigureAwait(false);
        await this.PassAsync(6_000, 60).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(1));
    }

    /// <summary>The time until the next revival is over at its end already.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReviveIntervalAsync()
    {
        this.EventMap.MonsterSpawns.Add(Area(this.Kind(100, Soldier), this.EventMap, new Point(200, 50), 2));
        this.EventMap.MonsterSpawns.First(x => x.MonsterDefinition!.Number == DarkElf).MonsterDefinition!.MoveDelay = this.Settings.MemberReviveInterval;
        this.StayAtTheAltar();
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        await ((Monster)this.Get(DarkElf)).MoveAsync(new(AltarColumn, AltarRow + 5)).ConfigureAwait(false);
        foreach (var monster in this.Living(Soldier))
        {
            await KillAsync(monster, elf).ConfigureAwait(false);
        }

        await this.UpdateAsync(145).ConfigureAwait(false);
        for (var i = 0; i < 2; i++)
        {
            await this.UntilWaitingAsync(5_000).ConfigureAwait(false);
            this.World.Clock.Advance(5_000);
            await this.UntilAsync(() => this.Living(Soldier).Count == i + 1).ConfigureAwait(false);
        }
    }

    /// <summary>A leader which is stunned or asleep brings nobody back, but its next step does it if the time is over. A frozen one can do it.</summary>
    /// <param name="state">What keeps the leader from something.</param>
    /// <param name="isPossible">Whether it can bring somebody back nevertheless.</param>
    /// <returns>The task.</returns>
    [TestCase(nameof(Stats.IsStunned), false)]
    [TestCase(nameof(Stats.IsAsleep), false)]
    [TestCase(nameof(Stats.IsFrozen), true)]
    public async Task ReviveWithEffectAsync(string state, bool isPossible)
    {
        this.EventMap.MonsterSpawns.Add(Area(this.Kind(100, Soldier), this.EventMap, new Point(200, 50), 1));
        this.EventMap.MonsterSpawns.First(x => x.MonsterDefinition!.Number == DarkElf).MonsterDefinition!.MoveDelay = TimeSpan.FromMilliseconds(100);
        this.StayAtTheAltar();
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        var leader = (Monster)this.Get(DarkElf);
        await leader.MoveAsync(new(AltarColumn, AltarRow + 5)).ConfigureAwait(false);
        await this.UpdateAsync(145).ConfigureAwait(false);
        var attribute = state switch { nameof(Stats.IsStunned) => Stats.IsStunned, nameof(Stats.IsAsleep) => Stats.IsAsleep, _ => Stats.IsFrozen };
        var effect = new AttributeSystem.SimpleElement(1, AttributeSystem.AggregateType.AddRaw);
        leader.Attributes.AddElement(effect, attribute);
        await KillAsync(this.Living(Soldier).Single(), elf).ConfigureAwait(false);
        await this.PassAsync(6_000, 60).ConfigureAwait(false);
        Assert.That(this.Living(Soldier).Count, Is.EqualTo(isPossible ? 1 : 0));
        leader.Attributes.RemoveElement(effect, attribute);
        await this.PassAsync(200, 2).ConfigureAwait(false);
        await this.UntilAsync(() => this.Living(Soldier).Count == 1).ConfigureAwait(false);
    }

    /// <summary>During the fight a death at the fortress costs no experience, before it does. Money is lost in both cases.</summary>
    /// <param name="isFight">Whether the fight has begun.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DeathPenaltyAsync(bool isFight)
    {
        this.StayAtTheAltar();
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        await this.GetReadyAsync().ConfigureAwait(false);
        await this.ProtectAsync(elf).ConfigureAwait(false);
        await this.UpdateAsync(isFight ? 145 : 100).ConfigureAwait(false);
        var level = (int)elf.Attributes![Stats.Level];
        var start = this.Game.Leveling.GetExperienceOfNextLevel(level - 1);
        var share = (this.Game.Leveling.GetExperienceOfNextLevel(level) - start) / 100;
        elf.SelectedCharacter!.Experience = start + (5 * share);
        var money = elf.Money;
        elf.TryAddMoney(1000 - money);
        var killer = (Monster)this.Get(DarkElf);
        await new GameLogic.PlugIns.PlayerLosesExperienceAfterDeathPlugIn().AttackableGotKilledAsync(elf, killer).ConfigureAwait(false);
        await new GameLogic.PlugIns.PlayerLosesMoneyAfterDeathPlugIn().AttackableGotKilledAsync(elf, killer).ConfigureAwait(false);
        Assert.That((this.Event.State == CrywolfState.Start, elf.SelectedCharacter.Experience < start + (5 * share), elf.Money), Is.EqualTo((isFight, !isFight, 970)));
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

    /// <summary>A ballista shoots during the fight at its target. Players within ten fields of the impact see it, those within six are hurt.</summary>
    /// <param name="stage">What the army does.</param>
    /// <param name="drawn">What is drawn between -4 and 4.</param>
    /// <param name="column">The column of the target. The player is at 100.</param>
    /// <param name="isSeen">Whether the player sees it.</param>
    /// <param name="isHurt">Whether the player is hurt.</param>
    /// <returns>The task.</returns>
    [TestCase(CrywolfArmyStage.Wait, 0, 100, false, false)]
    [TestCase(CrywolfArmyStage.Advance, 0, 100, true, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 0, 106, true, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 0, 107, true, false)]
    [TestCase(CrywolfArmyStage.AttackGoal, 0, 110, true, false)]
    [TestCase(CrywolfArmyStage.AttackGoal, 0, 111, false, false)]
    [TestCase(CrywolfArmyStage.AttackGoal, -4, 114, true, false)]
    [TestCase(CrywolfArmyStage.AttackGoal, 4, 106, true, false)]
    public async Task BallistaAsync(CrywolfArmyStage stage, int drawn, byte column, bool isSeen, bool isHurt)
    {
        this._stage = stage;
        INpcIntelligence? intelligence = null;
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        var ballista = new CrywolfBallista { X = 200, Y = 50, TargetX = column, TargetY = AltarRow };
        await this.MakeAsync(x => intelligence = new CrywolfBallistaIntelligence(x, this.Settings, ballista, () => this._stage), new(200, 50)).ConfigureAwait(false);
        this._random.Draw = (min, max) => (min, max) == (-4, 5) ? drawn : min;
        var health = elf.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        var next = await intelligence!.ActAsync().ConfigureAwait(false);
        Assert.That(next, Is.EqualTo(stage == CrywolfArmyStage.Wait ? TimeSpan.FromHours(1) : TimeSpan.FromHours(2)));
        Assert.That(views.TakeLog().Count(x => x == "ballista"), Is.EqualTo(isSeen ? 1 : 0));
        Assert.That(elf.Attributes[Stats.CurrentHealth] < health, Is.EqualTo(isHurt));
    }

    /// <summary>A monster of a group on the place of a ballista shoots, and its leader can bring it back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BallistaOfGroupAsync()
    {
        var kind = this.Kind(100, 348);
        (kind.MoveDelay, kind.AttackDelay) = (TimeSpan.FromSeconds(0.7), TimeSpan.FromSeconds(1.7));
        this.EventMap.MonsterSpawns.Add(Area(kind, this.EventMap, new(122, 90), 1));
        this.EventMap.MonsterSpawns.First(x => x.MonsterDefinition!.Number == DarkElf).MonsterDefinition!.MoveDelay = TimeSpan.FromMilliseconds(100);
        this.StayAtTheAltar();
        this.Settings.Ballistas = [new() { X = 122, Y = 90, TargetX = AltarColumn, TargetY = AltarRow }];
        var (elf, views) = await this.FightAsync().ConfigureAwait(false);
        await this.UntilAsync(() => this.World.Clock.IsWaiting(700)).ConfigureAwait(false);
        views.TakeLog();
        this.World.Clock.Advance(700);
        await this.UntilAsync(() => views.Lines.Contains("ballista")).ConfigureAwait(false);
        await KillAsync(this.Living(348).Single(), elf).ConfigureAwait(false);
        await this.PassAsync(200, 2).ConfigureAwait(false);
        await this.UntilAsync(() => this.Living(348).Count == 1).ConfigureAwait(false);
        Assert.That(this.Living(348).Single().Position, Is.EqualTo(new Point(122, 90)));
    }

    /// <summary>Without anybody in reach a monster goes to its destination, unless the army waits.</summary>
    /// <param name="stage">What the army does.</param>
    /// <param name="column">The column of the destination. The monster is at 90.</param>
    /// <param name="walks">Whether it walks.</param>
    /// <returns>The task.</returns>
    [TestCase(CrywolfArmyStage.Wait, 70, false)]
    [TestCase(CrywolfArmyStage.Advance, 70, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 89, true)]
    [TestCase(CrywolfArmyStage.AttackGoal, 0, false)]
    public async Task WalkAsync(CrywolfArmyStage stage, byte column, bool walks)
    {
        this._stage = stage;
        INpcIntelligence? intelligence = null;
        Point? goal = column == 0 ? null : new(column, 120);
        var monster = await this.MakeAsync(x => intelligence = new CrywolfMonsterIntelligence(x, this.Settings, () => this._stage, _ => goal), new(90, 120)).ConfigureAwait(false);
        await intelligence!.ActAsync().ConfigureAwait(false);
        Assert.That(monster.IsWalking, Is.EqualTo(walks));
        if (walks)
        {
            Assert.That(monster.WalkTarget.X, Is.EqualTo(89));
        }
    }

    /// <summary>It only attacks players in its reach whom no wall hides: the last one who hit it first, or else the nearest.</summary>
    /// <param name="stage">What the army does.</param>
    /// <param name="hasWall">Whether a wall is before the nearest one.</param>
    /// <param name="isHit">Whether the farther one has hit it.</param>
    /// <param name="expected">Who is attacked; nobody if it's empty.</param>
    /// <returns>The task.</returns>
    [TestCase(CrywolfArmyStage.Wait, false, false, "")]
    [TestCase(CrywolfArmyStage.Advance, false, false, "Near")]
    [TestCase(CrywolfArmyStage.Advance, true, false, "Far")]
    [TestCase(CrywolfArmyStage.AttackGoal, false, true, "Far")]
    public async Task TargetAsync(CrywolfArmyStage stage, bool hasWall, bool isHit, string expected)
    {
        this._stage = stage;
        this.Settings.MonsterSkills = [];
        INpcIntelligence? intelligence = null;
        var (near, _) = await this.ComeAsync("Near").ConfigureAwait(false);
        var (far, _) = await this.ComeAsync("Far").ConfigureAwait(false);
        var (tooFar, _) = await this.ComeAsync("TooFar").ConfigureAwait(false);
        await GoAsync(near, this.EventMap, new Point(200, 52)).ConfigureAwait(false);
        await GoAsync(far, this.EventMap, new Point(203, 50)).ConfigureAwait(false);
        await GoAsync(tooFar, this.EventMap, new Point(196, 50)).ConfigureAwait(false);
        var monster = await this.MakeAsync(x => intelligence = new CrywolfMonsterIntelligence(x, this.Settings, () => this._stage, _ => null), new(200, 50), range: 3).ConfigureAwait(false);
        if (hasWall)
        {
            monster.CurrentMap.Terrain.ApplyTerrainAttribute(200, 51, 4, true);
        }

        if (isHit)
        {
            await monster.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), far).ConfigureAwait(false);
        }

        await monster.TakeHitAsync(new HitResult(new HitInfo(1, 0, 0)), isHit ? far : tooFar).ConfigureAwait(false);
        Player[] players = [near, far, tooFar];
        var health = players.Select(x => x.Attributes![Stats.CurrentHealth]).ToList();
        await intelligence!.ActAsync().ConfigureAwait(false);
        if (expected.Length > 0)
        {
            await this.UntilAsync(() => players.Zip(health).Any(x => x.First.Attributes![Stats.CurrentHealth] < x.Second)).ConfigureAwait(false);
        }

        Assert.That(string.Join(' ', players.Zip(health).Where(x => x.First.Attributes![Stats.CurrentHealth] < x.Second).Select(x => x.First.Name)), Is.EqualTo(expected));
    }

    /// <summary>Soldiers follow their leader if it's more than six fields away, and the leader goes to the goals of its group.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FollowAsync()
    {
        var elfKind = this.Kind(100, DarkElf);
        var soldierKind = this.Kind(100, Soldier);
        elfKind.MoveDelay = TimeSpan.FromSeconds(0.7);
        soldierKind.MoveDelay = TimeSpan.FromSeconds(0.8);
        this.EventMap.MonsterSpawns.Clear();
        this.EventMap.MonsterSpawns.Add(Area(elfKind, this.EventMap, new(128, 53), 1));
        this.EventMap.MonsterSpawns.Add(Area(soldierKind, this.EventMap, new(128, 58), 1));
        var settings = this.Settings;
        for (var i = 0; i < 5; i++)
        {
            this.AddNpc((short)(205 + i), (byte)(AltarColumn + (10 * i)));
        }

        await this.FightAsync().ConfigureAwait(false);
        var leader = (Monster)this.Get(DarkElf);
        var soldier = (Monster)this.Get(Soldier);
        Assert.That((leader.Position, soldier.Position), Is.EqualTo((new Point(128, 53), new Point(128, 58))), "They wait before the fight.");
        for (var i = 0; i < 40 && leader.Position != new Point(128, 45); i++)
        {
            await this.PassAsync(800).ConfigureAwait(false);
        }

        await this.PassAsync(8000, 20).ConfigureAwait(false);
        Assert.That(leader.Position, Is.EqualTo(new Point(settings.MonsterGroups[0].AdvanceGoalX, settings.MonsterGroups[0].AdvanceGoalY)));
        Assert.That(soldier.Position.EuclideanDistanceTo(leader.Position), Is.InRange(5, 6));
    }

    /// <summary>A monster uses a skill in 75 of 100 cases, each of its skills equally often. It hits either way.</summary>
    /// <param name="drawn">The drawn number for the chance.</param>
    /// <param name="index">The drawn index of the skill.</param>
    /// <param name="expected">The number of the skill; 0 for none.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 0, 8)]
    [TestCase(74, 1, 9)]
    [TestCase(75, 0, 0)]
    public async Task SkillAsync(int drawn, int index, int expected)
    {
        this.Settings.MonsterSkills = [new() { MonsterNumber = 1, SkillNumber = 7 }, new() { MonsterNumber = Balgass, SkillNumber = 8 }, new() { MonsterNumber = Balgass, SkillNumber = 9 }];
        var (elf, views, intelligence) = await this.MeetAsync().ConfigureAwait(false);
        this._random.Draw = (min, max) => max switch { 100 => drawn, 2 => index, _ => min };
        var health = elf.Attributes![Stats.CurrentHealth];
        views.TakeLog();
        await intelligence.ActAsync().ConfigureAwait(false);
        await this.UntilAsync(() => elf.Attributes[Stats.CurrentHealth] < health).ConfigureAwait(false);
        Assert.That(views.Lines.Where(x => x.StartsWith("crywolf skill", StringComparison.Ordinal)), Is.EqualTo(expected == 0 ? [] : new[] { $"crywolf skill {expected}" }));
    }

    /// <summary>A skill with a radius hits everybody around the monster, others only the target.</summary>
    /// <param name="radius">The radius.</param>
    /// <param name="column">The column of the second player. The monster is at 101, the third player at 108.</param>
    /// <param name="expected">Who is hit.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 102, "Elf")]
    [TestCase(1, 102, "Elf Second")]
    [TestCase(1, 103, "Elf")]
    [TestCase(6, 107, "Elf Second")]
    public async Task SkillRadiusAsync(int radius, byte column, string expected)
    {
        this.Settings.MonsterSkills = [new() { MonsterNumber = Balgass, SkillNumber = 8, Radius = radius }];
        var (elf, _, intelligence) = await this.MeetAsync().ConfigureAwait(false);
        var (second, _) = await this.ComeAsync("Second").ConfigureAwait(false);
        var (third, _) = await this.ComeAsync("Third").ConfigureAwait(false);
        await GoAsync(second, this.EventMap, column).ConfigureAwait(false);
        await GoAsync(third, this.EventMap, AltarColumn + 8).ConfigureAwait(false);
        Player[] players = [elf, second, third];
        var health = players.Select(x => x.Attributes![Stats.CurrentHealth]).ToList();
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(string.Join(' ', players.Zip(health).Where(x => x.First.Attributes![Stats.CurrentHealth] < x.Second).Select(x => x.First.Name)), Is.EqualTo(expected));
    }

    /// <summary>What a skill does besides the damage, each with its own exact chance.</summary>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="works">Whether it works.</param>
    /// <returns>The task.</returns>
    [TestCase(49, true)]
    [TestCase(50, false)]
    public async Task SkillEffectsAsync(int drawn, bool works)
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumMana)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumAbility)) { Id = Guid.NewGuid() });
        this.World.StoredValues.Add((Stats.CurrentMana, 9));
        this.World.StoredValues.Add((Stats.CurrentAbility, 6));
        this.Settings.MonsterSkills =
        [
            new() { MonsterNumber = Balgass, SkillNumber = 8, PushChance = 50, StunChance = 50, RemovedMagicEffectNumber = 2, RemoveEffectChance = 50, ManaDecreaseChance = 50, AbilityDecreaseChance = 50 },
        ];
        var (elf, _, intelligence) = await this.MeetAsync().ConfigureAwait(false);
        await elf.MagicEffectList.AddEffectAsync(new MagicEffect(new Model.MagicEffectDefinition { Number = 2, SubType = 2 }, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);
        elf.Attributes![Stats.CurrentMana] = 9;
        elf.Attributes[Stats.CurrentAbility] = 6;
        var (mana, ability) = (elf.Attributes[Stats.CurrentMana], elf.Attributes[Stats.CurrentAbility]);
        Assert.That((mana, ability), Is.EqualTo((9f, 6f)));
        this._random.Draw = (min, max) => max == 100 ? drawn : min;
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
        Assert.That(elf.Position, Is.EqualTo(new Point((byte)(works ? AltarColumn - 3 : AltarColumn), AltarRow)));
        Assert.That((elf.MagicEffectList.HasEffect(61), elf.MagicEffectList.HasEffect(2)), Is.EqualTo((works, !works)));
        Assert.That(elf.Attributes[Stats.IsStunned] > 0, Is.EqualTo(works));
        Assert.That((elf.Attributes[Stats.CurrentMana], elf.Attributes[Stats.CurrentAbility]), Is.EqualTo(works ? (mana * 0.5f, ability * 0.5f) : (mana, ability)));
        this.World.Clock.Advance(2_999);
        Assert.That(elf.MagicEffectList.HasEffect(61), Is.EqualTo(works));
        this.World.Clock.Advance(1);
        await this.UntilAsync(() => !elf.MagicEffectList.HasEffect(61)).ConfigureAwait(false);
    }

    /// <summary>Without the effect in the configuration nobody is stunned. That's logged once for each fight.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingStunAsync()
    {
        this.World.Configuration.MagicEffects.Clear();
        this.Settings.MonsterSkills = [new() { MonsterNumber = Balgass, SkillNumber = 8, StunChance = 100 }];
        var (elf, _, intelligence) = await this.MeetAsync().ConfigureAwait(false);
        await intelligence.ActAsync().ConfigureAwait(false);
        Assert.That(elf.Attributes![Stats.IsStunned], Is.Zero);
        await this.GetReadyAsync().ConfigureAwait(false);
        Assert.That(this.World.Logger.Messages.Single(), Does.Contain("can't stun"));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Balgass acts each second. Below 10,000 of health it runs five fields away in 70 of 100 cases, instead of an attack.</summary>
    /// <param name="health">The health.</param>
    /// <param name="drawn">The drawn number.</param>
    /// <param name="isFrozen">Whether it's frozen.</param>
    /// <param name="escapes">Whether it runs away.</param>
    /// <returns>The task.</returns>
    [TestCase(10_000, 0, false, false)]
    [TestCase(9_999, 0, false, true)]
    [TestCase(9_999, 69, false, true)]
    [TestCase(9_999, 70, false, false)]
    [TestCase(9_999, 0, true, false)]
    public async Task EscapeAsync(int health, int drawn, bool isFrozen, bool escapes)
    {
        this._stage = CrywolfArmyStage.AttackGoal;
        this.Settings.MonsterSkills = [];
        INpcIntelligence? intelligence = null;
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        var balgass = await this.MakeAsync(x => intelligence = new BalgassIntelligence(x, this.Settings, () => this._stage), new(AltarColumn + 1, AltarRow), health).ConfigureAwait(false);
        if (isFrozen)
        {
            balgass.Attributes.AddElement(new AttributeSystem.SimpleElement(1), Stats.IsFrozen);
        }

        this._random.Draw = (min, max) => max == 100 ? drawn : min;
        var life = elf.Attributes![Stats.CurrentHealth];
        Assert.That(await intelligence!.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(balgass.IsWalking, Is.EqualTo(escapes));
        if (escapes)
        {
            Assert.That(balgass.WalkTarget, Is.EqualTo(new Point(AltarColumn + 6, AltarRow)));
            Assert.That(await intelligence.ActAsync().ConfigureAwait(false), Is.EqualTo(TimeSpan.FromSeconds(1)));
            Assert.That(elf.Attributes[Stats.CurrentHealth], Is.EqualTo(life));
        }
        else
        {
            await this.UntilAsync(() => elf.Attributes[Stats.CurrentHealth] < life).ConfigureAwait(false);
        }
    }

    /// <summary>It runs up to the last field before a wall or a safe zone. If it can't go away at all, it attacks.</summary>
    /// <param name="kind">What is in the way.</param>
    /// <param name="distance">How far away that is.</param>
    /// <param name="expected">How far it runs.</param>
    /// <returns>The task.</returns>
    [TestCase("wall", 3, 2)]
    [TestCase("safe zone", 3, 2)]
    [TestCase("safe zone", 5, 4)]
    [TestCase("safe zone", 6, 5)]
    [TestCase("wall", 1, 0)]
    [TestCase("safe zone", 1, 0)]
    public async Task EscapeObstacleAsync(string kind, int distance, int expected)
    {
        this._stage = CrywolfArmyStage.AttackGoal;
        this.Settings.MonsterSkills = [];
        INpcIntelligence? intelligence = null;
        var (elf, _) = await this.ComeAsync().ConfigureAwait(false);
        var start = new Point(AltarColumn + 1, AltarRow);
        var balgass = await this.MakeAsync(x => intelligence = new BalgassIntelligence(x, this.Settings, () => this._stage), start, 9_999).ConfigureAwait(false);
        (kind == "wall" ? balgass.CurrentMap.Terrain.WalkMap : balgass.CurrentMap.Terrain.SafezoneMap)[start.X + distance, start.Y] = kind != "wall";
        var life = elf.Attributes![Stats.CurrentHealth];
        await intelligence!.ActAsync().ConfigureAwait(false);
        Assert.That(balgass.IsWalking, Is.EqualTo(expected > 0));
        if (expected > 0)
        {
            Assert.That(balgass.WalkTarget, Is.EqualTo(new Point((byte)(start.X + expected), start.Y)));
        }
        else
        {
            await this.UntilAsync(() => elf.Attributes[Stats.CurrentHealth] < life).ConfigureAwait(false);
        }
    }

    /// <summary>Without anybody in reach Balgass goes to its goal, and stands still there.</summary>
    /// <param name="column">Where it is.</param>
    /// <param name="walks">Whether it walks.</param>
    /// <returns>The task.</returns>
    [TestCase(125, true)]
    [TestCase(121, false)]
    public async Task BalgassGoalAsync(byte column, bool walks)
    {
        this._stage = CrywolfArmyStage.Advance;
        INpcIntelligence? intelligence = null;
        var balgass = await this.MakeAsync(x => intelligence = new BalgassIntelligence(x, this.Settings, () => this._stage), new(column, 36)).ConfigureAwait(false);
        await intelligence!.ActAsync().ConfigureAwait(false);
        Assert.That(balgass.IsWalking, Is.EqualTo(walks));
        if (walks)
        {
            Assert.That(balgass.WalkTarget.X, Is.EqualTo(124));
        }
    }

    private static Model.MonsterSpawnArea Area(MonsterDefinition kind, GameMapDefinition map, Point place, short quantity)
        => new() { Id = Guid.NewGuid(), GameMap = (Model.GameMapDefinition)map, MonsterDefinition = kind, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = quantity, SpawnTrigger = SpawnTrigger.OnceAtWaveStart, WaveNumber = 1 };

    /// <summary>Lets the first group stay before the first altar during the whole fight.</summary>
    private void StayAtTheAltar()
    {
        var group = this.Settings.MonsterGroups[0];
        (group.AdvanceGoalX, group.AdvanceGoalY) = (group.AttackGoalX, group.AttackGoalY) = (AltarColumn, AltarRow + 5);
    }

    private List<Monster> Living(short number) => [.. this.Fortress.GetObjects().OfType<Monster>().Where(x => x.IsAlive && x.Definition.Number == number)];

    private Model.MonsterDefinition Kind(float health, short number = Balgass)
    {
        var result = (Model.MonsterDefinition)NPC.MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, health), (Stats.AttackRatePvm, 1000), (Stats.MinimumPhysBaseDmg, 10), (Stats.MaximumPhysBaseDmg, 10));
        (result.Number, result.ObjectKind, result.ViewRange, result.AttackRange) = (number, NpcObjectKind.Monster, 10, 1);
        (result.MoveDelay, result.AttackDelay, result.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(1));
        return result;
    }

    /// <summary>Lets an elf and a monster with a skill meet.</summary>
    private async Task<(Player Elf, PlayerViews Views, INpcIntelligence Intelligence)> MeetAsync()
    {
        this._stage = CrywolfArmyStage.AttackGoal;
        INpcIntelligence? intelligence = null;
        var (elf, views) = await this.ComeAsync().ConfigureAwait(false);
        await this.MakeAsync(x => intelligence = new CrywolfMonsterIntelligence(x, this.Settings, () => this._stage, _ => null), new(AltarColumn + 1, AltarRow)).ConfigureAwait(false);
        return (elf, views, intelligence!);
    }

    /// <summary>Makes a monster which only acts when the test wants it.</summary>
    private async Task<Monster> MakeAsync(Func<Monster, INpcIntelligence> intelligence, Point place, float health = 1000, byte range = 1)
    {
        var map = (await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false))!;
        var kind = this.Kind(health);
        kind.AttackRange = range;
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
