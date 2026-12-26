// <copyright file="PvpSwitchTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The PvP switch of a game server: off, players can't hurt each other in any way, except in the fights which are meant for it.
/// Monsters are never held back by it.
/// </summary>
[TestFixture]
public sealed class PvpSwitchTest
{
    private static readonly Guid CastleSiegePlugInId = new("B7F62FA9-59E6-49E9-B499-0358A14957CF");

    /// <summary>A normal hit, a raven and a summoned monster of another player are refused, and no self-defense begins.</summary>
    [Test]
    public async Task NoPlayerIsHitAsync()
    {
        var (_, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        await using var summon = CreateMonster(attacker, new SummonedMonsterIntelligence(attacker));
        var raven = new AttackerSurrogate(attacker, attacker.Attributes!);

        Assert.That(await victim.AttackByAsync(attacker, null, false).ConfigureAwait(false), Is.Null, "normal hit");
        Assert.That(await victim.AttackByAsync(raven, null, false).ConfigureAwait(false), Is.Null, "raven");
        Assert.That(await victim.AttackByAsync(summon, null, false).ConfigureAwait(false), Is.Null, "summoned monster");
        Assert.That(victim.IsSelfDefenseActive(attacker), Is.False);
        Assert.That(BotPvpRules.IsLegalPvpTarget(attacker, victim), Is.False, "bots don't try it");
    }

    /// <summary>With the switch on, nothing is held back.</summary>
    [Test]
    public async Task EverythingHitsWithTheSwitchOnAsync()
    {
        var (_, attacker, victim) = await CreateAsync(true).ConfigureAwait(false);
        await using var summon = CreateMonster(attacker, new SummonedMonsterIntelligence(attacker));

        Assert.That(victim.MayBeHitBy(attacker), Is.True);
        Assert.That(victim.MayBeHitBy(new AttackerSurrogate(attacker, attacker.Attributes!)), Is.True);
        Assert.That(victim.MayBeHitBy(summon), Is.True);
        Assert.That(victim.CheckSkillTargetRestrictions(attacker, new BasicModel.Skill { SkillType = SkillType.DirectHit }), Is.True);
    }

    /// <summary>Attacks and weakening skills are refused, helpful ones aren't.</summary>
    /// <param name="type">The type of the skill.</param>
    /// <param name="effect">The number of its effect, if any.</param>
    /// <param name="allowed">Whether it may reach another player.</param>
    [TestCase(SkillType.DirectHit, null, false)]
    [TestCase(SkillType.AreaSkillAutomaticHits, null, false)]
    [TestCase(SkillType.AreaSkillExplicitHits, null, false)]
    [TestCase(SkillType.AreaSkillExplicitTarget, null, false)]
    [TestCase(SkillType.Buff, (short)0x48, false, Description = "Sleep")]
    [TestCase(SkillType.Buff, (short)-4, false, Description = "Weakness of the summoner")]
    [TestCase(SkillType.Buff, (short)0x4D, false, Description = "Innovation")]
    [TestCase(SkillType.Buff, (short)1, true, Description = "Greater Damage")]
    [TestCase(SkillType.Regeneration, null, true)]
    public async Task HarmfulSkillsAreRefusedAsync(SkillType type, short? effect, bool allowed)
    {
        var (_, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        var skill = new BasicModel.Skill
        {
            SkillType = type,
            MagicEffectDef = effect is { } number ? new BasicModel.MagicEffectDefinition { Number = number } : null,
        };

        Assert.That(victim.CheckSkillTargetRestrictions(attacker, skill), Is.EqualTo(allowed));
        Assert.That(attacker.CheckSkillTargetRestrictions(attacker, skill), Is.True, "on oneself");
    }

    /// <summary>An area skill leaves the players out, and still reaches the monsters between them.</summary>
    /// <param name="pvp">The switch.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AreaSkillsStillReachMonstersAsync(bool pvp)
    {
        var (context, attacker, victim) = await CreateAsync(pvp).ConfigureAwait(false);
        context.Configuration.AreaSkillHitsPlayer = true;
        await using var monster = CreateMonster(attacker);
        var skill = new BasicModel.Skill { SkillType = SkillType.AreaSkillAutomaticHits };

        var targets = AreaSkillTargetSelector.WhereAttackableByDefault([victim, monster], attacker, skill).ToList();

        Assert.That(targets, Does.Contain(monster));
        Assert.That(targets.Contains(victim), Is.EqualTo(pvp));
    }

    /// <summary>A weakening skill which also reaches those next to its target leaves the players there out.</summary>
    /// <param name="pvp">The switch.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PlayersNextToTheTargetAreLeftOutAsync(bool pvp)
    {
        var (_, attacker, victim) = await CreateAsync(pvp).ConfigureAwait(false);
        await using var monster = CreateMonster(attacker);
        var skill = new SkillEntry
        {
            Skill = new BasicModel.Skill { SkillType = SkillType.Buff, MagicEffectDef = new BasicModel.MagicEffectDefinition { Number = 0x48 } },
            PowerUps = [],
            PowerUpsPvp = [],
            PowerUpChance = new ConstantElement(1),
            PowerUpChancePvp = new ConstantElement(1),
            PowerUpDuration = new ConstantElement(60),
            PowerUpDurationPvp = new ConstantElement(60),
        };

        var apply = typeof(TargetedSkillDefaultPlugin).GetMethod("ApplySkillAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await (ValueTask<(bool, Skill, IAttackable)>)apply.Invoke(new SkillWithNeighbours(victim, monster), [attacker, monster, skill])!;

        Assert.That(monster.MagicEffectList.GetActiveEffectsSnapshot().Select(e => e.Id), Does.Contain((short)0x48));
        Assert.That(victim.MagicEffectList.GetActiveEffectsSnapshot().Any(e => e.Id == 0x48), Is.EqualTo(pvp));
    }

    /// <summary>Monsters hit players, also in an event without fights between players.</summary>
    /// <param name="inEvent">Whether the player is in such an event.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MonstersStillHitAsync(bool inEvent)
    {
        var (_, player, _) = await CreateAsync(false).ConfigureAwait(false);
        await using var monster = CreateMonster(player);
        if (inEvent)
        {
            player.CurrentMiniGame = Event<BloodCastleContext>();
        }

        Assert.That(player.MayBeHitBy(monster), Is.True);
    }

    /// <summary>In the events between players they may fight, but only those who are in the same one.</summary>
    /// <param name="type">The type of the event.</param>
    /// <param name="allowed">Whether fights belong to it.</param>
    [TestCase(typeof(ChaosCastleContext), true)]
    [TestCase(typeof(IllusionTempleContext), true)]
    [TestCase(typeof(BloodCastleContext), false)]
    public async Task EventsBetweenPlayersStayAsync(Type type, bool allowed)
    {
        var (_, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        victim.CurrentMiniGame = Event(type);
        Assert.That(victim.MayBeHitBy(attacker), Is.False, "from outside");

        attacker.CurrentMiniGame = victim.CurrentMiniGame;
        Assert.That(victim.MayBeHitBy(attacker), Is.EqualTo(allowed));
    }

    /// <summary>The two of a running duel may fight, a third one may not join.</summary>
    /// <param name="started">Whether the duel has started.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DuelsStayAsync(bool started)
    {
        var (context, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        var third = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var room = new DuelRoom(new BasicModel.DuelArea(), attacker, victim);
        typeof(DuelRoom).GetProperty(nameof(DuelRoom.State))!.SetValue(room, started ? DuelState.DuelStarted : DuelState.DuelRequested);
        attacker.DuelRoom = victim.DuelRoom = room;

        Assert.That(victim.MayBeHitBy(attacker), Is.EqualTo(started));
        Assert.That(victim.MayBeHitBy(third), Is.False);
    }

    /// <summary>The two sides of a running guild war may fight, members of the same side may not.</summary>
    [Test]
    public async Task GuildWarsStayAsync()
    {
        var (_, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        var score = new GuildWarScore();
        attacker.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.First, null) { State = GuildWarState.Started };
        victim.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.Second, null) { State = GuildWarState.Started };
        Assert.That(victim.MayBeHitBy(attacker), Is.True);

        victim.GuildWarContext = new GuildWarContext(GuildWarType.Normal, score, GuildWarTeam.First, null) { State = GuildWarState.Started };
        Assert.That(victim.MayBeHitBy(attacker), Is.False, "same side");

        victim.GuildWarContext = new GuildWarContext(GuildWarType.Normal, new GuildWarScore(), GuildWarTeam.Second, null) { State = GuildWarState.Started };
        Assert.That(victim.MayBeHitBy(attacker), Is.False, "another war");
    }

    /// <summary>On the map of the soccer ground and in the Arena players may fight.</summary>
    [Test]
    public async Task SoccerGroundAndArenaStayAsync()
    {
        var (_, attacker, victim) = await CreateAsync(false).ConfigureAwait(false);
        victim.CurrentMap!.Definition.BattleZone = new BasicModel.BattleZoneDefinition();
        Assert.That(victim.MayBeHitBy(attacker), Is.True, "soccer ground");

        victim.CurrentMap.Definition.BattleZone = null;
        Assert.That(victim.MayBeHitBy(attacker), Is.False);
        ArenaRules.ActiveForTests.Value = true;
        Assert.That(victim.MayBeHitBy(attacker), Is.True, "Arena");
    }

    /// <summary>During the castle siege its sides may fight, before it nobody.</summary>
    [Test]
    public async Task CastleSiegeStaysAsync()
    {
        var (context, attacker, victim) = await CreateAsync(false, new PlugInConfiguration { TypeId = CastleSiegePlugInId, IsActive = true }).ConfigureAwait(false);
        var siegeMap = new BasicModel.GameMapDefinition { Number = 30, TerrainData = new byte[ushort.MaxValue + 3] };
        context.Configuration.Maps.Add(siegeMap);
        var configuration = new BasicModel.CastleSiegeConfiguration { Enabled = true, CastleSiegeMapDefinition = siegeMap };
        configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Ready, DayOfWeek = DayOfWeek.Monday });
        configuration.StateSchedule.Add(new BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Tuesday });
        context.Configuration.CastleSiegeConfiguration = configuration;
        var plugIn = context.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CastleSiegePlugIn>().Single();
        await plugIn.ExecuteTaskAsync(context).ConfigureAwait(false);
        var siege = plugIn.GetContext(context)!;
        var map = new GameMap(siegeMap, TimeSpan.FromMinutes(1), 8);
        foreach (var (player, side, guild) in new[] { (attacker, CastleSiegeJoinSide.Attack1, 1u), (victim, CastleSiegeJoinSide.Defense, 2u) })
        {
            player.SelectedCharacter!.Id = Guid.NewGuid();
            player.GuildStatus = new GuildMemberStatus(guild, GuildPosition.NormalMember);
            player.SetCurrentMapSilently(map);
            siege.PlayerJoinSides[player.SelectedCharacter.Id] = side;
        }

        siege.CurrentState = CastleSiegeState.Ready;
        Assert.That(victim.MayBeHitBy(attacker), Is.False, "before the battle");
        siege.CurrentState = CastleSiegeState.Start;
        Assert.That(victim.MayBeHitBy(attacker), Is.True);
    }

    private static MiniGameContext Event<T>()
        where T : MiniGameContext => Event(typeof(T));

    private static MiniGameContext Event(Type type)
    {
        // Only the rule of the event is asked, so it doesn't need to run.
        var game = (MiniGameContext)RuntimeHelpers.GetUninitializedObject(type);
        GC.SuppressFinalize(game);
        return game;
    }

    private static async Task<(IGameContext Context, Player Attacker, Player Victim)> CreateAsync(bool pvp, params PlugInConfiguration[] plugIns)
    {
        ArenaRules.ActiveForTests.Value = false;
        var template = GameContextTestHelper.CreateGameContext(plugIns);
        var mapInitializer = new MapInitializer(template.Configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null)
        {
            PlugInManager = template.PlugInManager,
            PathFinderPool = template.PathFinderPool,
        };
        var context = new SwitchedContext(template.Configuration, mapInitializer, template.PlugInManager, pvp);
        var attacker = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var victim = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        attacker.Position = new Point(100, 100);
        victim.Position = new Point(101, 100);
        return (context, attacker, victim);
    }

    private static Monster CreateMonster(Player near, INpcIntelligence? intelligence = null)
    {
        var definition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 2, ObjectKind = NpcObjectKind.Monster, AttackDelay = TimeSpan.FromMinutes(10) };
        definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var map = near.CurrentMap!;
        var area = new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = 100, X2 = 100, Y1 = 101, Y2 = 101, Quantity = 1 };
        var monster = new Monster(area, definition, map, NullDropGenerator.Instance, intelligence ?? Mock.Of<INpcIntelligence>(), near.GameContext.PlugInManager, near.GameContext.PathFinderPool);
        monster.Initialize();
        return monster;
    }

    private sealed class SkillWithNeighbours(params IAttackable[] targets) : TargetedSkillDefaultPlugin
    {
        protected override IEnumerable<IAttackable> DetermineTargets(Player player, IAttackable targetedTarget, Skill skill) => targets;
    }

    private sealed class SwitchedContext(GameConfiguration configuration, IMapInitializer mapInitializer, PlugInManager plugInManager, bool pvp)
        : GameContext(configuration, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator())
    {
        public override bool PvpEnabled => pvp;
    }
}
