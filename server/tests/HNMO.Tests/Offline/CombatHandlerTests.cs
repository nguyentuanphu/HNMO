// <copyright file="CombatHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameServer.RemoteView.MuHelper;
using HNMO.Pathfinding;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;

/// <summary>
/// Tests for <see cref="CombatHandler"/>.
/// </summary>
[TestFixture]
public class CombatHandlerTests
{
    private IGameContext _gameContext = null!;
    private readonly Point _origin = new(100, 100);

    /// <summary>
    /// Sets up a fresh game context before each test.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._gameContext = GameContextTestHelper.CreateGameContext();
    }

    /// <summary>
    /// Tests that <see cref="CombatHandler.PerformAttackAsync"/> moves closer to the target if out of range.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_MovesCloserToTargetAsync()
    {
        // Arrange
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;

        var monster = await this.CreateMonsterAsync(new Point(105, 105)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 10 };
        player.HuntingOrigin = this._origin;
        var movementHandler = new MovementHandler(player, config);

        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, movementHandler, clock);

        // Act
        // The first call only acquires the target and turns towards it: a fresh target gets a small
        // randomized human-like reaction delay (up to 900 ms) before the bot engages, so we advance
        // the clock deterministically instead of waiting on wall-clock Task.Delay.
        await handler.PerformAttackAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);

        // Assert
        // Should have initiated a walk closer to the monster
        Assert.That(player.IsWalking, Is.True);
    }

    /// <summary>
    /// Tests that <see cref="CombatHandler.PerformAttackAsync"/> does not pick a monster summoned by a
    /// player as its target: it belongs to its owner, and hitting it grants the owner self-defense
    /// against the attacker.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_IgnoresSummonedMonsterAsync()
    {
        // Arrange
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;

        var owner = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        var summon = await this.CreateMonsterAsync(new Point(105, 105), new SummonedMonsterIntelligence(owner)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(summon).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 10 };
        player.HuntingOrigin = this._origin;
        var movementHandler = new MovementHandler(player, config);

        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, movementHandler, clock);

        // Act
        // Same timing as in PerformAttackAsync_MovesCloserToTargetAsync, which walks towards a regular
        // monster at the same spot.
        await handler.PerformAttackAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);

        // Assert
        Assert.That(summon.SummonedBy, Is.SameAs(owner));
        Assert.That(player.IsWalking, Is.False);
        Assert.That(summon.Attributes[Stats.CurrentHealth], Is.EqualTo(100));
    }

    /// <summary>
    /// Tests that with the long range counter attack the auto play fights back against a monster
    /// which hit the player, although it stands outside of the hunting range (like the web client's
    /// auto play does).
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_LongRangeCounterAttack_TargetsAttackerOutsideHuntingRangeAsync()
    {
        var (player, monster, handler, clock) = await this.CreateCounterAttackSetupAsync(longRangeCounterAttack: true, monsterPosition: new Point(105, 100)).ConfigureAwait(false);

        await player.ApplyBleedingDamageAsync(monster, 1).ConfigureAwait(false);
        await handler.PerformAttackAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(player.IsWalking, Is.True);
    }

    /// <summary>
    /// Tests that without the long range counter attack a monster outside of the hunting range is
    /// ignored, even if it hit the player.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_WithoutLongRangeCounterAttack_IgnoresAttackerOutsideHuntingRangeAsync()
    {
        var (player, monster, handler, clock) = await this.CreateCounterAttackSetupAsync(longRangeCounterAttack: false, monsterPosition: new Point(105, 100)).ConfigureAwait(false);

        await player.ApplyBleedingDamageAsync(monster, 1).ConfigureAwait(false);
        await handler.PerformAttackAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(player.IsWalking, Is.False);
    }

    /// <summary>
    /// Tests that the long range counter attack only reaches twice the hunting range: a monster
    /// further away is not chased across the map.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_LongRangeCounterAttack_IgnoresAttackerBeyondTwiceTheHuntingRangeAsync()
    {
        var (player, monster, handler, clock) = await this.CreateCounterAttackSetupAsync(longRangeCounterAttack: true, monsterPosition: new Point(110, 100)).ConfigureAwait(false);

        await player.ApplyBleedingDamageAsync(monster, 1).ConfigureAwait(false);
        await handler.PerformAttackAsync().ConfigureAwait(false);
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);

        Assert.That(player.IsWalking, Is.False);
    }

    /// <summary>
    /// Tests that <see cref="CombatHandler.PerformDrainLifeRecoveryAsync"/> uses Drain Life when HP is low.
    /// </summary>
    [Test]
    public async ValueTask PerformDrainLifeRecoveryAsync_UsesDrainLifeWhenLowHpAsync()
    {
        // Arrange
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.Attributes![Stats.CurrentHealth] = 10; // Low HP
        player.Attributes[Stats.MaximumHealth] = 100;

        // Place monster slightly away from player so GetDirectionTo doesn't return Undefined
        var monsterPosition = new Point((byte)(this._origin.X + 1), this._origin.Y);
        var monster = await this.CreateMonsterAsync(monsterPosition).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        var config = new MuHelperSettings
        {
            UseDrainLife = true,
            HealThresholdPercent = 50,
            HuntingRange = 10
        };

        // Add Drain Life skill to player
        var drainSkill = new TestSkill
        {
            Number = 214,
        };
        await player.SkillList!.AddLearnedSkillAsync(drainSkill).ConfigureAwait(false);

        player.HuntingOrigin = this._origin;
        var movementHandler = new MovementHandler(player, config);

        var handler = new CombatHandler(player, config, movementHandler);

        // Act
        await handler.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);

        // Assert
        // We verify that rotation was updated, which happens during ExecuteAttackAsync
        Assert.That(player.Rotation, Is.Not.EqualTo(default(Direction)));
    }

    /// <summary>
    /// A chosen skill which still has to wait isn't tried again: the character goes on with its next skill.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_TakesAnotherSkillWhileTheChosenOneWaitsAsync()
    {
        const short waiting = 705; // Meteor Rain, 5 seconds
        const short free = 17; // Energy Ball
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);
        foreach (var number in new[] { waiting, free })
        {
            await player.SkillList!.AddLearnedSkillAsync(new TestSkill { Number = number, Range = 6, AttackDamage = number == waiting ? 50 : 10, SkillType = SkillType.DirectHit, DamageType = DamageType.Wizardry }).ConfigureAwait(false);
        }

        player.HuntingOrigin = this._origin;
        var select = typeof(CombatHandler).GetMethod("SelectAttackSkill", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        // A new handler each time: it keeps its choice for one round.
        short? Selected(IMuHelperSettings config) => (select.Invoke(new CombatHandler(player, config, new MovementHandler(player, config)), null) as SkillEntry)?.Skill?.Number;
        var bot = new HNMO.GameLogic.Bots.BotMuHelperSettings();
        var ownChoice = new MuHelperSettings { HuntingRange = 5, BasicSkillId = waiting };

        Assert.That(Selected(bot), Is.EqualTo(waiting));
        Assert.That(Selected(ownChoice), Is.EqualTo(waiting));
        Assert.That(await player.TryConsumeForSkillAsync(player.SkillList!.GetSkill((ushort)waiting)!).ConfigureAwait(false), Is.True);
        Assert.That(Selected(bot), Is.EqualTo(free));
        Assert.That(Selected(ownChoice), Is.Null, "the chosen skill waits: the normal attack");

        player.SkillLastUses[waiting] = DateTime.UtcNow - TimeSpan.FromSeconds(5);
        Assert.That(Selected(bot), Is.EqualTo(waiting));
        Assert.That(Selected(ownChoice), Is.EqualTo(waiting));
    }

    /// <summary>
    /// Tests that <see cref="CombatHandler.IsSafeTarget"/> lets a fresh level-1 character engage a
    /// monster a few levels above it: without the level headroom every monster is above the fresh
    /// bot's effective level, so it could never acquire a target and just wandered.
    /// </summary>
    [Test]
    public async ValueTask IsSafeTarget_LevelOnePlayer_MayEngageLevelSixMonster()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 1;
        await player.SkillList!.AddLearnedSkillAsync(new TestSkill { AttackDamage = 20 }).ConfigureAwait(false);

        var monster = await this.CreateMonsterAsync(default, 6, 2, 2, 5, 300, 28).ConfigureAwait(false);

        Assert.That(CombatHandler.IsSafeTarget(player, monster.Definition), Is.True);
    }

    /// <summary>
    /// Tests that the level headroom of <see cref="CombatHandler.IsSafeTarget"/> does not open the
    /// floodgates: a level-1 character still rejects a monster far above its tier.
    /// </summary>
    [Test]
    public async ValueTask IsSafeTarget_LevelOnePlayer_RejectsLevelThirtyMonster()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 1;

        var monster = await this.CreateMonsterAsync(default, 30, 2, 2, 5, 300, 28).ConfigureAwait(false);

        Assert.That(CombatHandler.IsSafeTarget(player, monster.Definition), Is.False);
    }

    private async ValueTask<(OfflinePlayer Player, Monster Monster, CombatHandler Handler, ManualTimeProvider Clock)> CreateCounterAttackSetupAsync(bool longRangeCounterAttack, Point monsterPosition)
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        var monster = await this.CreateMonsterAsync(monsterPosition).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        // Hunting range 3: the monster is outside of it (5 or 10 tiles away).
        var config = new MuHelperSettings { HuntingRange = 3, LongRangeCounterAttack = longRangeCounterAttack };
        player.HuntingOrigin = this._origin;
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);
        return (player, monster, handler, clock);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan delta) => this._utcNow = this._utcNow.Add(delta);
    }

    private async ValueTask<OfflinePlayer> CreateOfflinePlayerAsync()
    {
        return await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(this._gameContext).ConfigureAwait(false);
    }

    private async ValueTask<Monster> CreateMonsterAsync(Point position, INpcIntelligence? intelligence = null)
    {
        return await this.CreateMonsterAsync(position, 6, minDamage: 2, maxDamage: 2, defense: 5, health: 300, attackRate: 28, intelligence).ConfigureAwait(false);
    }

    private async ValueTask<Monster> CreateMonsterAsync(Point position, int level, float minDamage, float maxDamage, float defense, float health, float attackRate, INpcIntelligence? intelligence = null)
    {
        var monsterDefinition = new MonsterDefinition
        {
            Id = Guid.NewGuid(),
            ObjectKind = NpcObjectKind.Monster,
        };
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = level });
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = minDamage });
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = maxDamage });
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.DefenseBase, Value = defense });
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = health });
        monsterDefinition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.AttackRatePvm, Value = attackRate });

        var map = await this._gameContext.GetMapAsync(0).ConfigureAwait(false)!;
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = monsterDefinition,
            GameMap = map!.Definition,
            X1 = position.X,
            Y1 = position.Y,
            X2 = position.X,
            Y2 = position.Y,
            Quantity = 1,
        };

        var monster = new Monster(
            spawnArea,
            monsterDefinition,
            map,
            NullDropGenerator.Instance,
            intelligence ?? new Mock<INpcIntelligence>().Object,
            this._gameContext.PlugInManager,
            this._gameContext.PathFinderPool);

        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 100;

        return monster;
    }

    private class TestSkill : Skill
    {
        public TestSkill()
        {
            this.Requirements = new List<AttributeRequirement>();
            this.ConsumeRequirements = new List<AttributeRequirement>();
            this.Range = 1;
            this.SkillType = SkillType.DirectHit;
            this.DamageType = DamageType.Curse;
        }
    }
}
