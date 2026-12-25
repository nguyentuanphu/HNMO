// <copyright file="AreaSkillTargetSelectorTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Pathfinding;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the area skill query center selection.
/// </summary>
[TestFixture]
internal class AreaSkillTargetSelectorTest
{
    /// <summary>
    /// Tests that a frustum skill is queried around the caster, not the aimed point.
    /// </summary>
    [Test]
    public void FrustumSkill_QueryCenteredOnCaster()
    {
        var skill = new Skill
        {
            Range = 6,
            AreaSkillSettings = new AreaSkillSettings { UseFrustumFilter = true, FrustumDistance = 6f },
        };

        var (center, range) = AreaSkillTargetSelector.GetQueryCenterAndRange(new Point(10, 10), new Point(13, 10), skill);

        Assert.Multiple(() =>
        {
            Assert.That(center, Is.EqualTo(new Point(10, 10)));
            Assert.That(range, Is.EqualTo(6));
        });
    }

    /// <summary>
    /// Tests that a target area skill is queried around the aimed point.
    /// </summary>
    [Test]
    public void TargetAreaSkill_QueryCenteredOnAimedPoint()
    {
        var skill = new Skill
        {
            Range = 7,
            AreaSkillSettings = new AreaSkillSettings { UseTargetAreaFilter = true, TargetAreaDiameter = 2f },
        };

        var (center, range) = AreaSkillTargetSelector.GetQueryCenterAndRange(new Point(10, 10), new Point(14, 12), skill);

        Assert.Multiple(() =>
        {
            Assert.That(center, Is.EqualTo(new Point(14, 12)));
            Assert.That(range, Is.EqualTo(7));
        });
    }

    /// <summary>
    /// Tests that an unshaped skill is queried around the caster, so the aimed
    /// point cannot extend its reach.
    /// </summary>
    [Test]
    public void UnshapedSkill_QueryCenteredOnCaster()
    {
        var skill = new Skill { Range = 2, AreaSkillSettings = new AreaSkillSettings() };

        var (center, range) = AreaSkillTargetSelector.GetQueryCenterAndRange(new Point(10, 10), new Point(14, 12), skill);

        Assert.Multiple(() =>
        {
            Assert.That(center, Is.EqualTo(new Point(10, 10)));
            Assert.That(range, Is.EqualTo(2));
        });
    }

    /// <summary>
    /// Tests that the effect range wins over the skill range when it is set.
    /// </summary>
    [Test]
    public void EffectRangeSet_EffectRangeWins()
    {
        var skill = new Skill
        {
            Range = 6,
            AreaSkillSettings = new AreaSkillSettings { EffectRange = 2 },
        };

        var (_, range) = AreaSkillTargetSelector.GetQueryCenterAndRange(new Point(10, 10), new Point(14, 12), skill);

        Assert.That(range, Is.EqualTo(2));
    }

    /// <summary>
    /// Tests that a direction angle is rounded to the nearest rotation byte instead of
    /// being truncated: truncation drops up to one full step (about 1.4 degrees), which
    /// can push a diagonally adjacent target out of a side projectile lane.
    /// </summary>
    [Test]
    public void ConvertAngleToRotation_RoundsInsteadOfTruncating()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AreaSkillTargetSelector.ConvertAngleToRotation(0f), Is.EqualTo(0));
            Assert.That(AreaSkillTargetSelector.ConvertAngleToRotation(1f), Is.EqualTo(1), "truncation would give 0");
            Assert.That(AreaSkillTargetSelector.ConvertAngleToRotation(90f), Is.EqualTo(64), "63.75 rounds up, truncation gives 63");
            Assert.That(AreaSkillTargetSelector.ConvertAngleToRotation(359.9f), Is.EqualTo(255));
        });
    }

    /// <summary>
    /// Tests that area skills hit the opponent of a started duel, but neither spectators nor bystanders,
    /// when <see cref="GameConfiguration.AreaSkillHitsPlayer"/> is <c>false</c>.
    /// </summary>
    [Test]
    public async Task AreaSkillsHitTheDuelOpponentOnlyAsync()
    {
        var requester = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = requester.GameContext;
        var opponent = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var spectator = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var bystander = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        gameContext.Configuration.AreaSkillHitsPlayer = false;

        var duelRoom = new DuelRoom(new BasicModel.DuelArea { Index = 0 }, requester, opponent)
        {
            State = DuelState.DuelStarted,
        };
        requester.DuelRoom = duelRoom;
        opponent.DuelRoom = duelRoom;
        duelRoom.Spectators.Add(spectator);
        spectator.DuelRoom = duelRoom;

        Assert.Multiple(() =>
        {
            Assert.That(GetHitTargets(requester, requester, opponent, spectator, bystander), Is.EquivalentTo(new[] { opponent }));
            Assert.That(GetHitTargets(spectator, requester, opponent, spectator, bystander), Is.Empty);
        });

        duelRoom.State = DuelState.DuelFinished;
        Assert.That(GetHitTargets(requester, requester, opponent, spectator, bystander), Is.Empty);
    }

    /// <summary>
    /// Tests that area skills hit the enemies of a started guild war, but neither the own guild nor bystanders,
    /// when <see cref="GameConfiguration.AreaSkillHitsPlayer"/> is <c>false</c>.
    /// </summary>
    [Test]
    public async Task AreaSkillsHitTheGuildWarEnemiesOnlyAsync()
    {
        var attacker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = attacker.GameContext;
        var guildMate = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var enemy = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var bystander = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        gameContext.Configuration.AreaSkillHitsPlayer = false;

        // Like in the game, each guild has its own context, and both share the score.
        var score = new GuildWarScore { MaximumScore = 20 };
        var ownContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.First, null) { State = GuildWarState.Started };
        var enemyContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.Second, null) { State = GuildWarState.Started };
        attacker.GuildWarContext = ownContext;
        guildMate.GuildWarContext = ownContext;
        enemy.GuildWarContext = enemyContext;

        Assert.That(GetHitTargets(attacker, attacker, guildMate, enemy, bystander), Is.EquivalentTo(new[] { enemy }));

        enemyContext.State = GuildWarState.Ended;
        ownContext.State = GuildWarState.Ended;
        Assert.That(GetHitTargets(attacker, attacker, guildMate, enemy, bystander), Is.Empty);
    }

    private static List<IAttackable> GetHitTargets(Player attacker, params Player[] candidates)
    {
        return AreaSkillTargetSelector.WhereAttackableByDefault(candidates, attacker, new Skill { SkillType = SkillType.AreaSkillAutomaticHits }).ToList();
    }
}
