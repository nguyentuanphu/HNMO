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
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameServer.RemoteView.MuHelper;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging.Abstractions;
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

    /// <summary>
    /// N132: non-leader human party member within 14 cells qualifies; beyond 14 cells or all-bot party does not.
    /// </summary>
    [Test]
    public async ValueTask IsAssistingHumanPartyMember_UsesCommonRuleForAllMembersAsync()
    {
        var bot = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.Position = this._origin;

        var botLeader = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        botLeader.Account!.IsBot = true;
        botLeader.Position = new Point((byte)(this._origin.X + 1), this._origin.Y);

        var party = new Party(new PartyManager(0, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(botLeader).ConfigureAwait(false);
        await party.AddAsync(bot).ConfigureAwait(false);
        Assert.That(BotFairnessRules.IsAssistingHumanPartyMember(bot), Is.False);

        var humanMember = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        humanMember.CurrentMap = bot.CurrentMap;
        humanMember.Position = new Point((byte)(this._origin.X + 20), this._origin.Y);
        await party.AddAsync(humanMember).ConfigureAwait(false);
        Assert.That(BotFairnessRules.IsAssistingHumanPartyMember(bot), Is.False);

        humanMember.Position = new Point((byte)(this._origin.X + 12), this._origin.Y);
        Assert.That(BotFairnessRules.IsAssistingHumanPartyMember(bot), Is.True);
    }

    /// <summary>
    /// Verifies a party bot assisting a nearby human party member relaxes the solo safe-level cap
    /// and attacks higher-level monsters instead of standing idle only casting buffs.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_PartyBotAssistingHumanLeader_RelaxesSafeLevelCapAsync()
    {
        var bot = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.Attributes![Stats.Level] = 1;
        bot.Position = this._origin;
        bot.HuntingOrigin = this._origin;

        var human = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        human.Position = new Point((byte)(this._origin.X + 1), this._origin.Y);
        var party = new Party(new PartyManager(0, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(human).ConfigureAwait(false);
        await party.AddAsync(bot).ConfigureAwait(false);

        var strongMonster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), (byte)(this._origin.Y + 1)), 30, 2, 2, 5, 300, 28).ConfigureAwait(false);
        await bot.CurrentMap!.AddAsync(strongMonster).ConfigureAwait(false);
        await bot.SkillList!.AddLearnedSkillAsync(new TestSkill { AttackDamage = 50 }).ConfigureAwait(false);

        var config = new BotMuHelperSettings();
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(bot, config, new MovementHandler(bot, config), clock);

        Assert.That(BotFairnessRules.IsAssistingHumanPartyMember(bot), Is.True);

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(strongMonster));
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(strongMonster));
    }

    /// <summary>
    /// Verifies smart target stickiness: finishes off a distant target at &lt;= 30% HP,
    /// but switches to a melee monster within 1-2 tiles when the distant target (&gt;= 5 tiles) has &gt; 30% HP.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_SwitchesToMeleeThreatOnlyWhenFarTargetAboveThirtyPercentHpAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        player.Attributes![Stats.MinimumPhysBaseDmg] = 100;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 120;
        player.Attributes[Stats.AttackRatePvm] = 500;

        var farMonster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 5), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(farMonster).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 6 };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        // Lock onto farMonster (>= 5 tiles away).
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(farMonster));
        clock.Advance(TimeSpan.FromSeconds(1));

        // Step 1: farMonster is at <= 30% HP -> keep finishing farMonster even when meleeMonster closes in.
        farMonster.Attributes![Stats.CurrentHealth] = 80; // 80 / 300 = 26.7%
        var meleeMonster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(meleeMonster).ConfigureAwait(false);

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(farMonster));

        // Step 2: farMonster is > 30% HP -> switch immediately to meleeMonster within <= 2 tiles.
        await player.StopWalkingAsync().ConfigureAwait(false);
        player.Position = this._origin;
        farMonster.Attributes[Stats.CurrentHealth] = 250; // 250 / 300 = 83.3%
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(meleeMonster));
    }

    /// <summary>
    /// Verifies survival-first looting defers walking for ground items while HP is below 35%.
    /// </summary>
    [Test]
    public async ValueTask IsLowHealthForLooting_ReturnsTrueBelowThirtyFivePercentAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        var maxHp = player.Attributes![Stats.MaximumHealth];
        player.Attributes[Stats.CurrentHealth] = (float)(maxHp * 0.34);
        Assert.That(OfflinePlayerMuHelper.IsLowHealthForLooting(player), Is.True);

        player.Attributes[Stats.CurrentHealth] = (float)(maxHp * 0.36);
        Assert.That(OfflinePlayerMuHelper.IsLowHealthForLooting(player), Is.False);
    }

    /// <summary>
    /// Verifies AutoPlay keeps attacking the currently locked monster even when another monster steps closer,
    /// switching only after the locked target dies or leaves range.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_PreservesTargetStickiness_WhenAnotherMonsterStepsCloserAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        player.Attributes![Stats.MinimumPhysBaseDmg] = 100;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 120;
        player.Attributes[Stats.AttackRatePvm] = 500;

        var monsterA = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        var monsterB = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 2), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monsterA).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monsterB).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 6 };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        // Lock onto monsterA (initially closer).
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monsterA));

        // Move monsterA further away (still inside hunting range, < 5 tiles) and monsterB right next to player.
        monsterA.Position = new Point((byte)(this._origin.X + 2), (byte)(this._origin.Y + 1));
        monsterB.Position = this._origin;

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monsterA));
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
