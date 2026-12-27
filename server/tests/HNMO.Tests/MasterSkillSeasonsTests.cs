// <copyright file="MasterSkillSeasonsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies Q048 season split for Rage Fighter master skills 561, 562, and 563 across
/// Season 9, Season 6.3, Arena, and Classic 0.97d, plus <see cref="DarkSideMasteryRangeUpdatePlugIn"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class MasterSkillSeasonsTests
{
    private Func<bool> _previousProcSeasonCheck = null!;

    /// <summary>Saves the default season predicate.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousProcSeasonCheck = MasterSkillProcs.IsSeasonNineRealm;
    }

    /// <summary>Restores the default season predicate and roll.</summary>
    [TearDown]
    public void TearDown()
    {
        MasterSkillProcs.IsSeasonNineRealm = this._previousProcSeasonCheck;
        MasterSkillProcs.Roll = chance => Rand.NextRandomBool(chance);
    }

    /// <summary>Verifies skills 561 and 562 deal 200/s in Season 9 and 100/s in Season 6.3 and Arena.</summary>
    /// <param name="season">The season name.</param>
    /// <param name="isSeasonNine">Whether the realm is Season 9.</param>
    /// <param name="expectedDps">Expected damage per second.</param>
    [TestCase("Season 9", true, 200f)]
    [TestCase("Season 6.3", false, 100f)]
    [TestCase("Arena", false, 100f)]
    public void DragonRoarAndChainDriveMasteryDamagePerSecondMatchesSeason(string season, bool isSeasonNine, float expectedDps)
    {
        _ = season;
        MasterSkillProcs.IsSeasonNineRealm = () => isSeasonNine;

        Assert.Multiple(() =>
        {
            Assert.That(MasterSkillProcs.DamagePerSecondForSkill((short)SkillNumber.DragonRoarMastery), Is.EqualTo(expectedDps));
            Assert.That(MasterSkillProcs.DamagePerSecondForSkill((short)SkillNumber.ChainDriveMastery), Is.EqualTo(expectedDps));
        });
    }

    /// <summary>Verifies skill 563 (Dark Side Mastery) gets range 5 in Season 9, 6 in Season 6.3/Arena, and does not exist in Classic 0.97d.</summary>
    [Test]
    public async Task DarkSideMasteryRangeMatchesSeasonAndClassicHasNoMasterSkillsAsync()
    {
        var previous = Persistence.Initialization.VersionSeasonSix.SkillsInitializer.IsSeasonNineRealm;
        try
        {
            Persistence.Initialization.VersionSeasonSix.SkillsInitializer.IsSeasonNineRealm = () => true;
            var s9Provider = new InMemoryPersistenceContextProvider();
            await new Persistence.Initialization.VersionSeasonSix.DataInitialization(s9Provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var s9Ctx = s9Provider.CreateNewContext();
            var s9Config = (await s9Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(s9Config.Skills.Single(s => s.Number == (short)SkillNumber.DarkSideMastery).Range, Is.EqualTo(5));

            Persistence.Initialization.VersionSeasonSix.SkillsInitializer.IsSeasonNineRealm = () => false;
            var s6Provider = new InMemoryPersistenceContextProvider();
            await new Persistence.Initialization.VersionSeasonSix.DataInitialization(s6Provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var s6Ctx = s6Provider.CreateNewContext();
            var s6Config = (await s6Ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(s6Config.Skills.Single(s => s.Number == (short)SkillNumber.DarkSideMastery).Range, Is.EqualTo(6));

            // Arena uses Season 6 data/client.
            var arenaProvider = new InMemoryPersistenceContextProvider();
            await new Persistence.Initialization.VersionSeasonSix.DataInitialization(arenaProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var arenaCtx = arenaProvider.CreateNewContext();
            var arenaConfig = (await arenaCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.That(arenaConfig.Skills.Single(s => s.Number == (short)SkillNumber.DarkSideMastery).Range, Is.EqualTo(6));

            var classicProvider = new InMemoryPersistenceContextProvider();
            await new Persistence.Initialization.Version097d.DataInitialization(classicProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            using var classicCtx = classicProvider.CreateNewContext();
            var classicConfig = (await classicCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            Assert.Multiple(() =>
            {
                Assert.That(classicConfig.MaximumMasterLevel, Is.Zero, "Classic 0.97d has no master levels");
                Assert.That(classicConfig.CharacterClasses.Where(c => c.IsActive).Any(c => c.Number is 24 or 25), Is.False, "Classic 0.97d has no Rage Fighter / Fist Master");
                Assert.That(classicConfig.Skills.Where(s => s.Number is 561 or 562 or 563).SelectMany(s => s.QualifiedCharacters).Any(c => c.IsActive), Is.False, "No active Classic class can learn 561-563");
            });
        }
        finally
        {
            Persistence.Initialization.VersionSeasonSix.SkillsInitializer.IsSeasonNineRealm = previous;
        }
    }

    /// <summary>Verifies DarkSideMasteryRangeUpdatePlugIn updates only old default 5 to 6 in Season 6.3/Arena, preserves custom ranges, and skips Season 9.</summary>
    [Test]
    public async Task DarkSideMasteryRangeUpdatePlugInUpdatesOnlyOldDefaultOutsideSeason9Async()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var mastery = config.Skills.Single(s => s.Number == (short)SkillNumber.DarkSideMastery);

        // Simulate old default (5) in Season 9 -> stays 5.
        mastery.Range = 5;
        await new DarkSideMasteryRangeUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(mastery.Range, Is.EqualTo(5));

        // Simulate old default (5) in Season 6.3 / Arena -> updated to 6.
        await new DarkSideMasteryRangeUpdatePlugIn(() => false).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(mastery.Range, Is.EqualTo(6));

        // Simulate host-customized range (7) -> preserved.
        mastery.Range = 7;
        await new DarkSideMasteryRangeUpdatePlugIn(() => false).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.That(mastery.Range, Is.EqualTo(7));
    }

    /// <summary>Verifies <see cref="MasterSkillProcs.ApplyAsync"/> applies 200/s in Season 9 and 100/s in Season 6.3/Arena for 561 and 562.</summary>
    /// <param name="skillNumber">The skill number (561 or 562).</param>
    /// <param name="isSeasonNine">Whether the realm is Season 9.</param>
    /// <param name="expectedTickDamage">Expected damage per 1-second bleeding tick.</param>
    /// <returns>A task.</returns>
    [TestCase((short)SkillNumber.DragonRoarMastery, true, 200)]
    [TestCase((short)SkillNumber.DragonRoarMastery, false, 100)]
    [TestCase((short)SkillNumber.ChainDriveMastery, true, 200)]
    [TestCase((short)SkillNumber.ChainDriveMastery, false, 100)]
    public async Task DragonRoarAndChainDriveMasteryApplyBleedingBySeasonAsync(short skillNumber, bool isSeasonNine, int expectedTickDamage)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var mapInit = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var rfClass = config.CharacterClasses.First(c => c.Number == 25);
        var attackerChar = PlayerTestHelper.CreateCharacter(gameContext);
        attackerChar.CharacterClass = rfClass;
        attackerChar.Attributes.Clear();
        foreach (var definition in rfClass.StatAttributes)
        {
            attackerChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        attackerChar.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = config.Skills.Single(s => s.Number == skillNumber), Level = 10 });
        var attacker = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(attacker, attackerChar).ConfigureAwait(false);
        attacker.IsAlive = true;

        var targetChar = PlayerTestHelper.CreateCharacter(gameContext);
        targetChar.CharacterClass = rfClass;
        targetChar.Attributes.Clear();
        foreach (var definition in rfClass.StatAttributes)
        {
            targetChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        var target = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(target, targetChar).ConfigureAwait(false);
        attacker.Position = new Pathfinding.Point(185, 128);
        target.Position = new Pathfinding.Point(185, 128);
        target.IsAlive = true;
        target.Attributes![HNMO.GameLogic.Attributes.Stats.MaximumHealth] = 5000;
        target.Attributes[HNMO.GameLogic.Attributes.Stats.CurrentHealth] = 5000;
        target.Attributes[HNMO.GameLogic.Attributes.Stats.CurrentShield] = 0;

        try
        {
            MasterSkillProcs.IsSeasonNineRealm = () => isSeasonNine;
            MasterSkillProcs.Roll = _ => true;
            var skill = attacker.SkillList!.GetSkill((ushort)skillNumber);
            Assert.That(skill, Is.Not.Null);
            var applied = await MasterSkillProcs.ApplyAsync(attacker, target, skill!).ConfigureAwait(false);

            Assert.That(applied, Is.EquivalentTo(new[] { skillNumber }));
            Assert.That(target.MagicEffectList.ContainsEffect(0x4B), Is.True);
            var bleeding = target.MagicEffectList.VisibleEffects.OfType<BleedingMagicEffect>().Single();
            Assert.That(bleeding.DamagePerTick, Is.EqualTo(expectedTickDamage));
        }
        finally
        {
            await target.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        }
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
