// <copyright file="EarthPrisonAndPoisonArrowTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.MessageHandler;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;

/// <summary>
/// The control effects of two rank 8 master skills, with the Season 6 data: Earth Prison (495/497) freezes its targets, which
/// then can't walk or move until the effect ends; Poison Arrow (427/434) poisons, the poison damages every tick and stops
/// at its end. The timers are not waited for: the effect's end is what its own timer runs (<see cref="MagicEffect"/>
/// disposes itself), and a poison tick is what its damage timer runs.
/// </summary>
[TestFixture]
public class EarthPrisonAndPoisonArrowTest
{
    private static readonly Point Start = new(100, 100);

    private GameConfiguration _configuration = null!;

    /// <summary>Creates the Season 6 data once.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    /// <summary>Restores the roll of the master skill procs.</summary>
    [TearDown]
    public void TearDown()
    {
        MasterSkillProcs.Roll = chance => Rand.NextRandomBool(chance);
    }

    /// <summary>
    /// Earth Prison and its strengthener freeze a hit player for 5 seconds: walks and instant moves are rejected (the client
    /// is put back), and both are accepted again once the effect ended.
    /// </summary>
    /// <param name="skillNumber">The cast skill: Earth Prison (495) or its strengthener (497).</param>
    /// <returns>A task.</returns>
    [TestCase((short)495)]
    [TestCase((short)497)]
    public async Task EarthPrisonFreezesAPlayerUntilTheEffectEndsAsync(short skillNumber)
    {
        var skill = (SkillNumber)skillNumber;
        var caster = await this.CreateMasterAsync(3, skill).ConfigureAwait(false);
        var victim = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        victim.Position = Start;
        victim.IsAlive = true;

        var applied = await victim.TryApplyElementalEffectsAsync(caster, caster.SkillList!.GetSkill((ushort)skill)!, new HitInfo(0, 0, DamageAttributes.Undefined)).ConfigureAwait(false);

        var freeze = victim.MagicEffectList.GetActiveEffectsSnapshot().Single(e => e.Definition.Number == (short)MagicEffectNumber.Freeze);
        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.True);
            Assert.That(victim.Attributes![Stats.IsFrozen], Is.GreaterThan(0));
            Assert.That(freeze.Duration, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });

        // Frozen: a walk and an instant move are rejected; the client is put back each time.
        var movedBefore = InstantMovesOf(victim);
        await victim.WalkToAsync(new Point((byte)(Start.X + 3), Start.Y), StepsFrom(Start, 3)).ConfigureAwait(false);
        Assert.That(await victim.MoveByClientRequestAsync(new Point((byte)(Start.X + 5), Start.Y)).ConfigureAwait(false), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(victim.Position, Is.EqualTo(Start));
            Assert.That(victim.IsWalking, Is.False);
            Assert.That(InstantMovesOf(victim), Is.EqualTo(movedBefore + 2));
        });

        // The effect's end (what its timer does after the 5 seconds).
        await freeze.DisposeAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(victim.MagicEffectList.ContainsEffect((short)MagicEffectNumber.Freeze), Is.False);
            Assert.That(victim.Attributes![Stats.IsFrozen], Is.EqualTo(0));
        });

        Assert.That(await victim.MoveByClientRequestAsync(new Point((byte)(Start.X + 5), Start.Y)).ConfigureAwait(false), Is.True);
        Assert.That(victim.Position, Is.EqualTo(new Point((byte)(Start.X + 5), Start.Y)));
        var from = victim.Position;
        movedBefore = InstantMovesOf(victim);
        await victim.WalkToAsync(new Point((byte)(from.X + 3), from.Y), StepsFrom(from, 3)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(victim.IsWalking || victim.Position != from, Is.True, "the walk is applied");
            Assert.That(InstantMovesOf(victim), Is.EqualTo(movedBefore), "no put back");
        });

        await victim.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The instant move request (0x15) of a frozen player doesn't move it; after the freeze it does.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task InstantMoveRequestOfAFrozenPlayerIsRejectedAsync()
    {
        var caster = await this.CreateMasterAsync(3, SkillNumber.EarthPrison).ConfigureAwait(false);
        var victim = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        victim.Position = Start;
        victim.IsAlive = true;
        await victim.TryApplyElementalEffectsAsync(caster, caster.SkillList!.GetSkill((ushort)SkillNumber.EarthPrison)!, new HitInfo(0, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        var handler = new CharacterMoveHandlerPlugIn();
        var target = new Point((byte)(Start.X + 4), Start.Y);
        byte[] Packet() => [0xC1, 0x05, 0x15, target.X, target.Y];

        await handler.HandlePacketAsync(victim, Packet()).ConfigureAwait(false);
        Assert.That(victim.Position, Is.EqualTo(Start), "frozen");

        await victim.MagicEffectList.GetActiveEffectsSnapshot().Single(e => e.Definition.Number == (short)MagicEffectNumber.Freeze).DisposeAsync().ConfigureAwait(false);
        await handler.HandlePacketAsync(victim, Packet()).ConfigureAwait(false);
        Assert.That(victim.Position, Is.EqualTo(target), "the freeze ended");
    }

    /// <summary>
    /// A monster frozen by Earth Prison doesn't walk to its target; after the effect ended it does.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EarthPrisonHoldsAMonsterUntilTheEffectEndsAsync()
    {
        var caster = await this.CreateMasterAsync(3, SkillNumber.EarthPrison).ConfigureAwait(false);
        var (monster, ai, player) = await CreateMonsterWithTargetAsync(new Point(180, 130), new Point(186, 130)).ConfigureAwait(false);

        var applied = await monster.TryApplyElementalEffectsAsync(caster, caster.SkillList!.GetSkill((ushort)SkillNumber.EarthPrison)!, new HitInfo(0, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        Assert.That(applied, Is.True);
        Assert.That(monster.Attributes[Stats.IsFrozen], Is.GreaterThan(0));

        ai.RegisterHit(player);
        await InvokeTickAsync(ai).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(monster.Position, Is.EqualTo(new Point(180, 130)), "frozen: stays");
            Assert.That(monster.IsWalking, Is.False);
        });

        var freeze = monster.MagicEffectList.GetActiveEffectsSnapshot().Single(e => e.Definition.Number == (short)MagicEffectNumber.Freeze);
        Assert.That(freeze.Duration, Is.EqualTo(TimeSpan.FromSeconds(5)));
        await freeze.DisposeAsync().ConfigureAwait(false);
        Assert.That(monster.Attributes[Stats.IsFrozen], Is.EqualTo(0));

        await InvokeTickAsync(ai).ConfigureAwait(false);
        Assert.That(monster.Position.X > 180 || monster.IsWalking, Is.True, "walks to its target again");
    }

    /// <summary>
    /// Poison Arrow and its strengthener poison the target for 10 seconds; every tick of the poison takes 3 % of its health;
    /// once the effect ended, the poison is gone, its damage timer stopped, and a late tick does no damage.
    /// </summary>
    /// <param name="skillNumber">The cast skill: Poison Arrow (427) or its strengthener (434).</param>
    /// <returns>A task.</returns>
    [TestCase((short)427)]
    [TestCase((short)434)]
    public async Task PoisonArrowPoisonsTicksAndStopsAsync(short skillNumber)
    {
        var skill = (SkillNumber)skillNumber;
        var elf = await this.CreateMasterAsync(11, skill).ConfigureAwait(false);
        var victim = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        victim.Position = Start;
        victim.IsAlive = true;
        victim.Attributes![Stats.CurrentShield] = 0;
        victim.Attributes[Stats.CurrentHealth] = 100;
        Assert.That(victim.IsAtSafezone(), Is.False);

        var applied = await victim.TryApplyElementalEffectsAsync(elf, elf.SkillList!.GetSkill((ushort)skill)!, new HitInfo(0, 0, DamageAttributes.Undefined)).ConfigureAwait(false);

        var poison = victim.MagicEffectList.GetActiveEffectsSnapshot().Single(e => e.Definition.Number == (short)MagicEffectNumber.Poisoned);
        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.True);
            Assert.That(poison, Is.InstanceOf<PoisonMagicEffect>());
            Assert.That(poison.Duration, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(victim.Attributes[Stats.IsPoisoned], Is.GreaterThan(0));
            Assert.That(elf.Attributes![Stats.PoisonDamageMultiplier], Is.EqualTo(0.03f).Within(0.0001f));
        });

        var poisonEffect = (PoisonMagicEffect)poison;
        Assert.That(await poisonEffect.ApplyDamageTickAsync().ConfigureAwait(false), Is.EqualTo(3u));
        Assert.That(victim.Attributes[Stats.CurrentHealth], Is.EqualTo(97f).Within(0.01f));
        Assert.That(await poisonEffect.ApplyDamageTickAsync().ConfigureAwait(false), Is.EqualTo(2u), "3 % of 97");
        Assert.That(victim.Attributes[Stats.CurrentHealth], Is.EqualTo(95f).Within(0.01f));

        // The effect's end (what its timer does after the 10 seconds).
        await poison.DisposeAsync().ConfigureAwait(false);
        var damageTimer = (System.Timers.Timer)typeof(PoisonMagicEffect).GetField("_damageTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(poisonEffect)!;
        Assert.Multiple(() =>
        {
            Assert.That(victim.MagicEffectList.ContainsEffect((short)MagicEffectNumber.Poisoned), Is.False);
            Assert.That(victim.Attributes[Stats.IsPoisoned], Is.EqualTo(0));
            Assert.That(damageTimer.Enabled, Is.False, "the damage timer stopped");
        });

        Assert.That(await poisonEffect.ApplyDamageTickAsync().ConfigureAwait(false), Is.EqualTo(0u), "no damage after the end");
        Assert.That(victim.Attributes[Stats.CurrentHealth], Is.EqualTo(95f).Within(0.01f));
    }

    /// <summary>
    /// A poison resistance of 255 resists Poison Arrow's poison, as for the other poison skills.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FullPoisonResistanceResistsPoisonArrowAsync()
    {
        var elf = await this.CreateMasterAsync(11, SkillNumber.PoisonArrow).ConfigureAwait(false);
        var victim = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        victim.Position = Start;
        victim.IsAlive = true;
        victim.Attributes!.AddElement(new SimpleElement(255, AggregateType.AddRaw), Stats.PoisonResistance);
        Assert.That(victim.Attributes[Stats.PoisonResistance], Is.EqualTo(255));

        var applied = await victim.TryApplyElementalEffectsAsync(elf, elf.SkillList!.GetSkill((ushort)SkillNumber.PoisonArrow)!, new HitInfo(0, 0, DamageAttributes.Undefined)).ConfigureAwait(false);

        Assert.That(applied, Is.False);
        Assert.That(victim.MagicEffectList.ContainsEffect((short)MagicEffectNumber.Poisoned), Is.False);
    }

    private static async Task InvokeTickAsync(BasicMonsterIntelligence ai)
    {
        var method = typeof(BasicMonsterIntelligence).GetMethod("TickAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        await ((ValueTask)method.Invoke(ai, null)!).ConfigureAwait(false);
    }

    private static async Task<(Monster Monster, BasicMonsterIntelligence Ai, Player Player)> CreateMonsterWithTargetAsync(Point spawn, Point playerPosition)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var map = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var definition = new MonsterDefinition
        {
            // The stats are cached by the id of the definition: without one, it would share them with other tests.
            Id = Guid.NewGuid(),
            Number = 0,
            Designation = "Test monster",
            ViewRange = 4,
            AttackRange = 1,
            MoveRange = 5,
            AttackDelay = TimeSpan.FromMilliseconds(1500),
            MoveDelay = TimeSpan.FromMilliseconds(400),
        };
        definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = definition,
            GameMap = map.Definition,
            X1 = spawn.X,
            Y1 = spawn.Y,
            X2 = spawn.X,
            Y2 = spawn.Y,
            Quantity = 1,
        };

        var ai = new BasicMonsterIntelligence();
        var monster = new Monster(spawnArea, definition, map, NullDropGenerator.Instance, ai, context.PlugInManager, context.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();
        await map.AddAsync(monster).ConfigureAwait(false);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Position = playerPosition;
        await map.AddAsync(player).ConfigureAwait(false);
        await monster.AddObserverAsync(player).ConfigureAwait(false);
        return (monster, ai, player);
    }

    private static WalkingStep[] StepsFrom(Point from, int count)
    {
        var steps = new WalkingStep[count];
        for (var i = 0; i < count; i++)
        {
            steps[i] = new WalkingStep
            {
                From = new Point((byte)(from.X + i), from.Y),
                To = new Point((byte)(from.X + i + 1), from.Y),
                Direction = Direction.East,
            };
        }

        return steps;
    }

    private static int InstantMovesOf(Player player)
    {
        var plugIn = player.ViewPlugIns.GetPlugIn<IObjectMovedPlugIn>();
        Assert.That(plugIn, Is.Not.Null);
        return Mock.Get(plugIn!).Invocations.Count(i =>
            i.Method.Name == nameof(IObjectMovedPlugIn.ObjectMovedAsync)
            && ReferenceEquals(i.Arguments[0], player)
            && (MoveType)i.Arguments[1] == MoveType.Instant);
    }

    /// <summary>
    /// Creates a master of the Season 6 data with the active skill learned at its full level (and, for a strengthener, the
    /// skill it replaces).
    /// </summary>
    private async ValueTask<Player> CreateMasterAsync(byte classNumber, SkillNumber skill)
    {
        var gameContext = this.CreateGameContext();
        var characterClass = this._configuration.CharacterClasses.First(c => c.Number == classNumber);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = characterClass;
        character.Attributes.Clear();
        foreach (var definition in characterClass.StatAttributes)
        {
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        var definitionOfSkill = this._configuration.Skills.Single(s => s.Number == (short)skill);
        if (definitionOfSkill.MasterDefinition?.ReplacedSkill is { } replaced)
        {
            character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = replaced, Level = 10 });
        }

        character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = definitionOfSkill, Level = definitionOfSkill.MasterDefinition?.ReplacedSkill is null ? 10 : 20 });
        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.IsAlive = true;
        MasterSkillProcs.Roll = _ => false;
        return player;
    }

    private GameContext CreateGameContext()
    {
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private sealed class TestPlayer : Player
    {
        public TestPlayer(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
