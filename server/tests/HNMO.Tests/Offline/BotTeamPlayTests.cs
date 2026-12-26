// <copyright file="BotTeamPlayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Moq;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Tests of <see cref="BotTeamPlay"/>: a bot helps the player who leads its party.
/// </summary>
[TestFixture]
public class BotTeamPlayTests
{
    private static readonly Point LeaderPlace = new(100, 100);

    /// <summary>
    /// The bot leaves the nearer monster and fights the one the player attacks, unless the host switched it off.
    /// </summary>
    /// <param name="teamPlay">The setting of the host.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FightsTheTargetOfThePlayerAsync(bool teamPlay)
    {
        var (bot, leader, map) = await CreatePartyAsync(teamPlay).ConfigureAwait(false);
        var near = await AddMonsterAsync(bot.GameContext, map, new Point(97, 100)).ConfigureAwait(false);
        var shared = await AddMonsterAsync(bot.GameContext, map, new Point(100, 104)).ConfigureAwait(false);
        Assert.That(BotTeamPlay.GetSharedTarget(bot), Is.Null, "the player attacks nothing yet");

        await shared.AttackByAsync(leader, null, false).ConfigureAwait(false);
        Assert.That(BotTeamPlay.GetSharedTarget(bot), Is.EqualTo(teamPlay ? shared : null));

        // The first monster stays the target of an area skill.
        leader.RememberAttackedMonster(near);
        Assert.That(BotTeamPlay.GetSharedTarget(bot), Is.EqualTo(teamPlay ? shared : null));

        if (teamPlay)
        {
            var settings = new BotMuHelperSettings();
            bot.HuntingOrigin = bot.Position;
            for (var i = 0; i < 20; i++)
            {
                var handler = new CombatHandler(bot, settings, new MovementHandler(bot, settings));
                await handler.PerformAttackAsync().ConfigureAwait(false);
                Assert.That(bot.Rotation, Is.EqualTo(bot.GetDirectionTo(shared)), "it faces the monster of the player");
            }
        }
    }

    /// <summary>
    /// The bot holds the place where the player died, until the player is back or two minutes have passed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WaitsForTheDeadLeaderAsync()
    {
        var (bot, leader, map) = await CreatePartyAsync(true).ConfigureAwait(false);
        var time = new BotForbiddenHomeMapTests.ManualTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        var teamPlay = new BotTeamPlay(bot, time);
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null, "the leader is alive");

        leader.IsAlive = false;
        Assert.That(teamPlay.GetWaitingPlace(map), Is.EqualTo(LeaderPlace));
        time.Advance(BotTeamPlay.WaitDuration - TimeSpan.FromSeconds(1));
        Assert.That(teamPlay.GetWaitingPlace(map), Is.EqualTo(LeaderPlace));

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null, "it doesn't wait forever");

        leader.IsAlive = true;
        leader.Position = new Point(110, 100);
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null, "the leader is back");
        leader.IsAlive = false;
        Assert.That(teamPlay.GetWaitingPlace(map), Is.EqualTo(leader.Position), "the next death");
        leader.IsAlive = true;
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null, "it follows at once when the leader fights again");
    }

    /// <summary>
    /// Only a player is waited for, and only if the host wants it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoesNotWaitWhenSwitchedOffAsync()
    {
        var (bot, leader, map) = await CreatePartyAsync(false).ConfigureAwait(false);
        var teamPlay = new BotTeamPlay(bot, TimeProvider.System);
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null);
        leader.IsAlive = false;
        Assert.That(teamPlay.GetWaitingPlace(map), Is.Null);
    }

    /// <summary>
    /// The navigator walks back to the place of the death and doesn't look for another hunting ground.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HoldsThePlaceAsync()
    {
        var (bot, leader, map) = await CreatePartyAsync(true).ConfigureAwait(false);
        var navigator = new BotNavigator(bot);
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);
        leader.IsAlive = false;
        await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(bot.HuntingOrigin, Is.EqualTo(LeaderPlace));
        Assert.That(bot.HuntingSpot, Is.Null);
        Assert.That(bot.CurrentMap, Is.SameAs(map));
        Assert.That(bot.IsWalking, Is.False, "it's near enough");
    }

    /// <summary>
    /// A healer doesn't heal a member on another map, although the coordinates are near.
    /// </summary>
    /// <param name="isOnSameMap">Whether the member is on the map of the healer.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task HealsOnlyOnTheSameMapAsync(bool isOnSameMap)
    {
        var (bot, leader, map) = await CreatePartyAsync(true).ConfigureAwait(false);
        await bot.SkillList!.AddLearnedSkillAsync(new HealingSkill()).ConfigureAwait(false);
        leader.Attributes![Stats.CurrentHealth] = 1;
        if (!isOnSameMap)
        {
            leader.SetCurrentMapSilently(new GameMap(map.Definition, TimeSpan.FromMinutes(1), 8));
        }

        await new HealingHandler(bot, new BotMuHelperSettings()).PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(leader.Attributes[Stats.CurrentHealth], isOnSameMap ? Is.GreaterThan(1) : Is.EqualTo(1));
    }

    internal static async ValueTask<(OfflinePlayer Bot, Player Leader, GameMap Map)> CreatePartyAsync(bool teamPlay, bool carefulFighting = true)
    {
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { TeamPlay = teamPlay, CarefulFighting = carefulFighting }) },
        ]);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.IsAlive = true;
        bot.Attributes![Stats.Level] = 100;
        bot.Attributes[Stats.CurrentHealth] = bot.Attributes[Stats.MaximumHealth];
        bot.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(500, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        bot.Attributes.AddElement(new HNMO.AttributeSystem.SimpleElement(500, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);

        var leader = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        leader.IsAlive = true;
        var mapDefinition = new HNMO.Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, TerrainData = new byte[ushort.MaxValue + 3] };
        var map = new GameMap(mapDefinition, TimeSpan.FromMinutes(1), 8);
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(99, 100);
        leader.SetCurrentMapSilently(map);
        leader.Position = LeaderPlace;

        var party = gameContext.PartyManager.CreateParty();
        Assert.That(await party.AddAsync(leader).ConfigureAwait(false) && await party.AddAsync(bot).ConfigureAwait(false), Is.True);
        return (bot, leader, map);
    }

    internal static async ValueTask<Monster> AddMonsterAsync(IGameContext gameContext, GameMap map, Point position, float damage = 0)
    {
        var definition = new MonsterDefinition { Id = Guid.NewGuid(), Number = 30003, ObjectKind = NpcObjectKind.Monster };
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = damage });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = damage });
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.AttackRatePvm, Value = damage * 100 });
        var spawn = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var monster = new Monster(spawn, definition, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 1000;
        await map.AddAsync(monster).ConfigureAwait(false);
        return monster;
    }

    private sealed class HealingSkill : Skill
    {
        public HealingSkill()
        {
            this.Number = 26;
            this.Requirements = new List<HNMO.DataModel.Configuration.Items.AttributeRequirement>();
            this.ConsumeRequirements = new List<HNMO.DataModel.Configuration.Items.AttributeRequirement>();
            this.SkillType = SkillType.Regeneration;
            var effect = new HNMO.Persistence.BasicModel.MagicEffectDefinition();
            effect.PowerUpDefinitions.Add(new HNMO.Persistence.BasicModel.PowerUpDefinition
            {
                TargetAttribute = Stats.CurrentHealth,
                Boost = new HNMO.Persistence.BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 20 } },
            });
            this.MagicEffectDef = effect;
        }
    }
}
