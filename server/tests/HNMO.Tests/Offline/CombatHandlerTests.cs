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
using HNMO.GameLogic.PlugIns;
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

    /// <summary>
    /// Verifies that an in-range monster behind a wall (<see cref="TerrainAttributeType.Blocked"/>)
    /// is skipped during target selection using the server's <see cref="GameMapTerrain.HasLineOfSight"/> rule.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_SkipsInRangeTargetBehindWallAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        var map = player.CurrentMap!;
        var wallPos = new Point((byte)(this._origin.X + 2), this._origin.Y);

        var walledMonster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 4), this._origin.Y)).ConfigureAwait(false);
        var openMonster = await this.CreateMonsterAsync(new Point(this._origin.X, (byte)(this._origin.Y + 5))).ConfigureAwait(false);
        await map.AddAsync(walledMonster).ConfigureAwait(false);
        await map.AddAsync(openMonster).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 8 };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, true);
        try
        {
            Assert.That(player.HasLineOfSightTo(walledMonster), Is.False);
            Assert.That(player.HasLineOfSightTo(openMonster), Is.True);

            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(openMonster));

            await map.RemoveAsync(openMonster).ConfigureAwait(false);
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(walledMonster));
        }
        finally
        {
            map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, false);
        }
    }

    /// <summary>
    /// Verifies that when no visible target exists, a hidden-but-reachable target in attack range
    /// is approached rather than attacked through the wall, and attacked once line of sight opens.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_HiddenButReachableTarget_ApproachesThenAttacksAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        var map = player.CurrentMap!;
        var wallPos = new Point((byte)(this._origin.X + 2), this._origin.Y);

        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 4), this._origin.Y)).ConfigureAwait(false);
        await map.AddAsync(monster).ConfigureAwait(false);

        const short trackingSkillId = 9995;
        var trackingSkill = new TestSkill { Number = trackingSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(trackingSkill).ConfigureAwait(false);
        var attackCount = 0;
        var trackingPlugin = new Mock<ITargetedSkillPlugin>();
        trackingPlugin.Setup(p => p.Key).Returns(trackingSkillId);
        trackingPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns((Player p, IAttackable t, ushort _) =>
            {
                attackCount++;
                p.AttackAnswered?.Invoke(t.Id, true);
                return ValueTask.CompletedTask;
            });
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(trackingPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 8, BasicSkillId = trackingSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, true);
        try
        {
            Assert.That(player.HasLineOfSightTo(monster), Is.False);

            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(attackCount, Is.EqualTo(0));

            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(player.IsWalking, Is.True);
            Assert.That(attackCount, Is.EqualTo(0));

            await player.StopWalkingAsync().ConfigureAwait(false);
            player.Position = new Point((byte)(this._origin.X + 3), (byte)(this._origin.Y + 1));
            Assert.That(player.HasLineOfSightTo(monster), Is.True);

            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(attackCount, Is.EqualTo(1));
        }
        finally
        {
            map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, false);
        }
    }

    /// <summary>
    /// Verifies that a hidden-and-unreachable target in attack range is excluded for 10 seconds
    /// after 3 consecutive failed approach attempts.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_HiddenAndUnreachableTarget_ExcludesAfterThreeFailuresForTenSecondsAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        var map = player.CurrentMap!;

        var monsterPos = new Point((byte)(this._origin.X + 4), this._origin.Y);
        var monster = await this.CreateMonsterAsync(monsterPos).ConfigureAwait(false);
        await map.AddAsync(monster).ConfigureAwait(false);

        const short rangedSkillId = 9996;
        var rangedSkill = new TestSkill { Number = rangedSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(rangedSkill).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 8, BasicSkillId = rangedSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        var ring = new Point[]
        {
            new((byte)(monsterPos.X - 1), (byte)(monsterPos.Y - 1)),
            new(monsterPos.X, (byte)(monsterPos.Y - 1)),
            new((byte)(monsterPos.X + 1), (byte)(monsterPos.Y - 1)),
            new((byte)(monsterPos.X - 1), monsterPos.Y),
            new((byte)(monsterPos.X + 1), monsterPos.Y),
            new((byte)(monsterPos.X - 1), (byte)(monsterPos.Y + 1)),
            new(monsterPos.X, (byte)(monsterPos.Y + 1)),
            new((byte)(monsterPos.X + 1), (byte)(monsterPos.Y + 1)),
        };

        foreach (var tile in ring)
        {
            map.Terrain.ApplyTerrainAttribute(tile.X, tile.Y, TerrainAttributeType.Blocked, true);
        }

        try
        {
            Assert.That(player.HasLineOfSightTo(monster), Is.False);

            // Failure 1 and 2 keep the target.
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);
            clock.Advance(TimeSpan.FromSeconds(1));

            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);

            // Failure 3 excludes it for 10 seconds.
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.Null);
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

            clock.Advance(TimeSpan.FromSeconds(9));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.Null);
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(handler.ExcludedTargetCount, Is.EqualTo(0));
        }
        finally
        {
            foreach (var tile in ring)
            {
                map.Terrain.ApplyTerrainAttribute(tile.X, tile.Y, TerrainAttributeType.Blocked, false);
            }
        }
    }

    /// <summary>
    /// Verifies that when the unclaimed pool contains only hidden targets, target selection falls back
    /// to the full pool and picks a visible claimed monster instead of approaching the hidden one.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_UnclaimedHiddenAndClaimedVisible_PicksVisibleClaimedTargetAsync()
    {
        var bot = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.Position = this._origin;
        bot.HuntingOrigin = this._origin;
        bot.Attributes![Stats.Level] = 10;
        bot.Attributes[Stats.MaximumHealth] = 500;
        bot.Attributes[Stats.CurrentHealth] = 500;
        bot.Attributes[Stats.MinimumPhysBaseDmg] = 50;
        bot.Attributes[Stats.MaximumPhysBaseDmg] = 60;
        await bot.SkillList!.AddLearnedSkillAsync(new TestSkill { AttackDamage = 20 }).ConfigureAwait(false);
        var map = bot.CurrentMap!;

        var competitor = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        competitor.Account!.IsBot = true;
        competitor.Position = new Point((byte)(this._origin.X + 10), this._origin.Y);
        await map.AddAsync(competitor).ConfigureAwait(false);

        var unclaimedHidden = await this.CreateMonsterAsync(new Point((byte)(this._origin.X - 4), this._origin.Y), level: 1, minDamage: 1, maxDamage: 1, defense: 0, health: 100, attackRate: 10).ConfigureAwait(false);
        var claimedVisible = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 5), this._origin.Y), level: 1, minDamage: 1, maxDamage: 1, defense: 0, health: 100, attackRate: 10).ConfigureAwait(false);
        await map.AddAsync(unclaimedHidden).ConfigureAwait(false);
        await map.AddAsync(claimedVisible).ConfigureAwait(false);

        var config = new BotMuHelperSettings();
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(bot, config, new MovementHandler(bot, config), clock);

        var wallPos = new Point((byte)(this._origin.X - 2), this._origin.Y);
        map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, true);
        try
        {
            Assert.That(bot.HasLineOfSightTo(unclaimedHidden), Is.False);
            Assert.That(bot.HasLineOfSightTo(claimedVisible), Is.True);

            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(claimedVisible));
        }
        finally
        {
            map.Terrain.ApplyTerrainAttribute(wallPos.X, wallPos.Y, TerrainAttributeType.Blocked, false);
        }
    }

    /// <summary>
    /// Verifies that attacking a target for 20 seconds with only misses
    /// (<see cref="HitInfo.TotalDamage"/> == 0) excludes it for 15 seconds.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_TwentySecondsOfMisses_ExcludesTargetForFifteenSecondsAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        player.Attributes![Stats.MinimumPhysBaseDmg] = 0;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 0;
        player.Attributes[Stats.AttackRatePvm] = 1;

        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y), 100, 0, 0, 10000, 10000, 1000).ConfigureAwait(false);
        monster.Attributes[Stats.DefenseRatePvm] = 10000;
        monster.Attributes[Stats.DamageReceiveDecrement] = 0;
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        const short missSkillId = 9993;
        var missSkill = new TestSkill { Number = missSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(missSkill).ConfigureAwait(false);
        var missPlugin = new Mock<ITargetedSkillPlugin>();
        missPlugin.Setup(p => p.Key).Returns(missSkillId);
        missPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns((Player p, IAttackable t, ushort _) =>
            {
                p.AttackAnswered?.Invoke(t.Id, false);
                return ValueTask.CompletedTask;
            });
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(missPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = missSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));

        for (var second = 1; second <= 19; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

        // Still excluded just before 15 s expires.
        clock.Advance(TimeSpan.FromSeconds(14));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

        // Eligible again once the 15 s exclusion expires.
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.ExcludedTargetCount, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies that receiving no answer at all (neither hit nor miss) for 5 seconds
    /// excludes the target for 15 seconds.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_FiveSecondsNoAnswer_ExcludesTargetForFifteenSecondsAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;

        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        const short silentSkillId = 9999;
        var silentSkill = new TestSkill { Number = silentSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(silentSkill).ConfigureAwait(false);

        var silentPlugin = new Mock<ITargetedSkillPlugin>();
        silentPlugin.Setup(p => p.Key).Returns(silentSkillId);
        silentPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns(ValueTask.CompletedTask);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(silentPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = silentSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));

        for (var second = 1; second <= 4; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
            Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

        clock.Advance(TimeSpan.FromSeconds(14));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.ExcludedTargetCount, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies that multiple targets can be excluded simultaneously and expired entries are pruned.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_TracksMultipleExcludedTargetsSimultaneouslyAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;

        var monsterA = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        var monsterB = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), (byte)(this._origin.Y + 1))).ConfigureAwait(false);
        var monsterC = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), (byte)(this._origin.Y + 2))).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monsterA).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monsterB).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monsterC).ConfigureAwait(false);

        const short silentSkillId = 9998;
        var silentSkill = new TestSkill { Number = silentSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(silentSkill).ConfigureAwait(false);

        var silentPlugin = new Mock<ITargetedSkillPlugin>();
        silentPlugin.Setup(p => p.Key).Returns(silentSkillId);
        silentPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns(ValueTask.CompletedTask);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(silentPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = silentSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        // Exclude monsterA (5 s of no answers).
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monsterA));
        for (var second = 1; second <= 5; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
        }

        Assert.That(handler.IsTargetExcluded(monsterA.Id, clock.GetUtcNow().UtcDateTime), Is.True);

        // Next nearest target is monsterB; exclude it too while monsterA is still excluded.
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monsterB));
        for (var second = 1; second <= 5; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        Assert.That(handler.IsTargetExcluded(monsterA.Id, now), Is.True);
        Assert.That(handler.IsTargetExcluded(monsterB.Id, now), Is.True);
        Assert.That(handler.ExcludedTargetCount, Is.EqualTo(2));

        // Both monsterA and monsterB remain excluded, so monsterC is selected.
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monsterC));

        // After 15 s from monsterB's exclusion, both entries are pruned.
        clock.Advance(TimeSpan.FromSeconds(15));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.ExcludedTargetCount, Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies that landing a real damage hit resets both timers even on a high-HP boss
    /// whose health bar percentage barely moves, and that misses alone only exclude after 20 seconds.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_RealDamageHitResetsFiveSecondTimer_EvenOnHighHpBossAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        player.Attributes![Stats.MinimumPhysBaseDmg] = 0;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 0;
        player.Attributes[Stats.AttackRatePvm] = 1;

        var boss = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y), 100, 0, 0, 10000, 100_000_000, 1000).ConfigureAwait(false);
        boss.Attributes[Stats.MaximumHealth] = 100_000_000;
        boss.Attributes[Stats.CurrentHealth] = 100_000_000;
        boss.Attributes[Stats.DefenseRatePvm] = 10000;
        boss.Attributes[Stats.DamageReceiveDecrement] = 0;
        await player.CurrentMap!.AddAsync(boss).ConfigureAwait(false);

        const short missSkillId = 9994;
        var missSkill = new TestSkill { Number = missSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(missSkill).ConfigureAwait(false);
        var missPlugin = new Mock<ITargetedSkillPlugin>();
        missPlugin.Setup(p => p.Key).Returns(missSkillId);
        missPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns((Player p, IAttackable t, ushort _) =>
            {
                p.AttackAnswered?.Invoke(t.Id, false);
                return ValueTask.CompletedTask;
            });
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(missPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = missSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        // t=0s..10s: 10 seconds of deterministic misses keep the boss locked.
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(boss));

        for (var second = 1; second <= 10; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(boss));
        }

        // t=10s: a tiny real damage number lands (health bar barely changes on 100M HP).
        boss.Attributes[Stats.CurrentHealth] = 99_999_990;
        player.AttackAnswered?.Invoke(boss.Id, true);

        // t=11s: starts a fresh 20 s miss-only window after the real hit at t=10s.
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(boss));

        // t=12s..30s: 19 s since the first miss of the new window -> still targeted.
        for (var second = 1; second <= 19; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(boss));
        }

        // t=31s: 20 s with only misses -> excluded for 15 s.
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(boss.Id, clock.GetUtcNow().UtcDateTime), Is.True);
    }

    /// <summary>
    /// Verifies that attack attempts spaced 1.0 s and 2.0 s apart (within the 3 s gap reset)
    /// keep the no-answer timer running and still exclude the target at 5 seconds.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_AttemptsOneAndTwoSecondsApart_StillReachFiveSecondNoAnswerExclusionAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;

        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y)).ConfigureAwait(false);
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        const short silentSkillId = 9997;
        var silentSkill = new TestSkill { Number = silentSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(silentSkill).ConfigureAwait(false);

        var silentPlugin = new Mock<ITargetedSkillPlugin>();
        silentPlugin.Setup(p => p.Key).Returns(silentSkillId);
        silentPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns(ValueTask.CompletedTask);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(silentPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = silentSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        // t = 0.0 s
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));

        // t = 1.0 s (+1.0 s)
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);

        // t = 3.0 s (+2.0 s, still <= 3 s gap)
        clock.Advance(TimeSpan.FromSeconds(2));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);

        // t = 4.0 s (+1.0 s)
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);

        // t = 5.0 s (+1.0 s) -> 5 s without answer reached, excluded.
        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);
    }

    /// <summary>
    /// Verifies that a pause longer than 3 seconds between attacks resets both timers
    /// so the target is not dropped immediately upon resuming combat.
    /// </summary>
    [Test]
    public async ValueTask PerformAttackAsync_SixSecondPause_ResetsTimersAndKeepsTargetAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        player.Attributes![Stats.MinimumPhysBaseDmg] = 0;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 0;
        player.Attributes[Stats.AttackRatePvm] = 1;

        var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + 1), this._origin.Y), 100, 0, 0, 10000, 10000, 1000).ConfigureAwait(false);
        monster.Attributes[Stats.DefenseRatePvm] = 10000;
        monster.Attributes[Stats.DamageReceiveDecrement] = 0;
        await player.CurrentMap!.AddAsync(monster).ConfigureAwait(false);

        const short missSkillId = 9994;
        var missSkill = new TestSkill { Number = missSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(missSkill).ConfigureAwait(false);
        var missPlugin = new Mock<ITargetedSkillPlugin>();
        missPlugin.Setup(p => p.Key).Returns(missSkillId);
        missPlugin.Setup(p => p.PerformSkillAsync(It.IsAny<Player>(), It.IsAny<IAttackable>(), It.IsAny<ushort>()))
            .Returns((Player p, IAttackable t, ushort _) =>
            {
                p.AttackAnswered?.Invoke(t.Id, false);
                return ValueTask.CompletedTask;
            });
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint(missPlugin.Object);

        var config = new MuHelperSettings { HuntingRange = 6, BasicSkillId = missSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);

        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));

        for (var second = 1; second <= 15; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
        }

        // Pause for 6 seconds (> 3 s gap) -> timers reset fresh, target is kept.
        clock.Advance(TimeSpan.FromSeconds(6));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.False);

        // Fresh 20 s miss-only window starts after the pause.
        for (var second = 1; second <= 19; second++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.CurrentTarget, Is.SameAs(monster));
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        await handler.PerformAttackAsync().ConfigureAwait(false);
        Assert.That(handler.CurrentTarget, Is.Null);
        Assert.That(handler.IsTargetExcluded(monster.Id, clock.GetUtcNow().UtcDateTime), Is.True);
    }

    /// <summary>
    /// Verifies that inside a mini-game event, <see cref="BotNavigator.EvaluateInsideMiniGameAsync"/>
    /// skips a monster excluded by <see cref="CombatHandler"/> when checking whether any event target
    /// is within <c>TravelStopRange</c>, and travels toward another non-excluded event target instead.
    /// </summary>
    [Test]
    public async ValueTask EvaluateInsideMiniGameAsync_SkipsExcludedMonsterInTravelStopRangeAndTravelsToNextEventTargetAsync()
    {
        var player = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
        player.Position = this._origin;
        player.HuntingOrigin = this._origin;
        var map = player.CurrentMap!;

        // Place the excluded monster inside TravelStopRange (6 tiles) to the west, and the valid
        // event target outside TravelStopRange/HuntingRange but within MonsterSeekRadius (40 tiles) to the east.
        var excludedPos = new Point((byte)(this._origin.X - 4), this._origin.Y);
        var excludedMonster = await this.CreateMonsterAsync(excludedPos).ConfigureAwait(false);
        await map.AddAsync(excludedMonster).ConfigureAwait(false);

        var nextTargetPos = new Point((byte)(this._origin.X + 15), this._origin.Y);
        var nextTarget = await this.CreateMonsterAsync(nextTargetPos).ConfigureAwait(false);
        await map.AddAsync(nextTarget).ConfigureAwait(false);

        const short rangedSkillId = 9995;
        var rangedSkill = new TestSkill { Number = rangedSkillId, Range = 6, SkillType = SkillType.DirectHit };
        await player.SkillList!.AddLearnedSkillAsync(rangedSkill).ConfigureAwait(false);

        var config = new MuHelperSettings { HuntingRange = 8, BasicSkillId = rangedSkillId };
        var clock = new ManualTimeProvider();
        var handler = new CombatHandler(player, config, new MovementHandler(player, config), clock);
        var navigator = new BotNavigator(player, clock);

        var ring = new Point[]
        {
            new((byte)(excludedPos.X - 1), (byte)(excludedPos.Y - 1)),
            new(excludedPos.X, (byte)(excludedPos.Y - 1)),
            new((byte)(excludedPos.X + 1), (byte)(excludedPos.Y - 1)),
            new((byte)(excludedPos.X - 1), excludedPos.Y),
            new((byte)(excludedPos.X + 1), excludedPos.Y),
            new((byte)(excludedPos.X - 1), (byte)(excludedPos.Y + 1)),
            new(excludedPos.X, (byte)(excludedPos.Y + 1)),
            new((byte)(excludedPos.X + 1), (byte)(excludedPos.Y + 1)),
        };

        foreach (var tile in ring)
        {
            map.Terrain.ApplyTerrainAttribute(tile.X, tile.Y, TerrainAttributeType.Blocked, true);
        }

        try
        {
            // Three failed approach attempts exclude the nearby monster in CombatHandler.
            await handler.PerformAttackAsync().ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(1));
            await handler.PerformAttackAsync().ConfigureAwait(false);
            await handler.PerformAttackAsync().ConfigureAwait(false);
            Assert.That(handler.IsTargetExcluded(excludedMonster.Id, clock.GetUtcNow().UtcDateTime), Is.True);

            await navigator.EvaluateInsideMiniGameAsync(map, System.Threading.CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player.IsWalking, Is.True, "Bot must not stay waiting next to an excluded event target.");
                Assert.That(player.WalkTarget.X, Is.GreaterThan(player.Position.X), "Bot should travel toward the non-excluded event target to the east.");
            });
        }
        finally
        {
            foreach (var tile in ring)
            {
                map.Terrain.ApplyTerrainAttribute(tile.X, tile.Y, TerrainAttributeType.Blocked, false);
            }
        }
    }

    /// <summary>
    /// Lightweight measurement test for target-choice latency with 50 bots.
    /// Run with: <c>dotnet test --filter Benchmark_TargetSelectionWithFiftyBots_ReportsElapsedAsync</c>
    /// </summary>
    [Test]
    public async ValueTask Benchmark_TargetSelectionWithFiftyBots_ReportsElapsedAsync()
    {
        const int botCount = 50;
        const int iterationsPerBot = 200;
        const int monsterCount = 20;

        var map = (await this._gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        for (var i = 0; i < monsterCount; i++)
        {
            var monster = await this.CreateMonsterAsync(new Point((byte)(this._origin.X + (i % 5) + 1), (byte)(this._origin.Y + (i / 5)))).ConfigureAwait(false);
            await map.AddAsync(monster).ConfigureAwait(false);
        }

        var clock = new ManualTimeProvider();
        var handlers = new List<CombatHandler>(botCount);
        for (var i = 0; i < botCount; i++)
        {
            var bot = await this.CreateOfflinePlayerAsync().ConfigureAwait(false);
            bot.Account!.IsBot = true;
            bot.Position = this._origin;
            bot.HuntingOrigin = this._origin;
            var config = new BotMuHelperSettings();
            handlers.Add(new CombatHandler(bot, config, new MovementHandler(bot, config), clock));
        }

        var refreshMethod = typeof(CombatHandler).GetMethod("RefreshTarget", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var refresh = refreshMethod.CreateDelegate<Action<CombatHandler>>();

        // Warm-up pass
        for (var i = 0; i < handlers.Count; i++)
        {
            refresh(handlers[i]);
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var iter = 0; iter < iterationsPerBot; iter++)
        {
            for (var i = 0; i < handlers.Count; i++)
            {
                refresh(handlers[i]);
            }
        }

        sw.Stop();
        var totalChoices = botCount * iterationsPerBot;
        var avgMicroseconds = sw.Elapsed.TotalMilliseconds * 1000.0 / totalChoices;
        TestContext.Out.WriteLine($"50 bots x {iterationsPerBot} target choices ({totalChoices} total, {monsterCount} monsters): {sw.Elapsed.TotalMilliseconds:F2} ms total, {avgMicroseconds:F2} us/choice");
        Assert.That(totalChoices, Is.EqualTo(10_000));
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
