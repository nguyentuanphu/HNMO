// <copyright file="RankSixToNineMasterEffectsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.Views;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// What the rank 6-9 class nodes do in game: the chances of the proficiencies and masteries, the combo damage, the dark
/// raven's double damage and defense ignore chances and the summoned monster's attack.
/// </summary>
[TestFixture]
public class RankSixToNineMasterEffectsTest
{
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

    /// <summary>Restores the random roll.</summary>
    [TearDown]
    public void TearDown()
    {
        MasterSkillProcs.Roll = chance => Rand.NextRandomBool(chance);
    }

    /// <summary>
    /// Death Stab Mastery stuns, and the Death Stab Proficiency it builds on makes the target bleed, each with the chance of
    /// its level.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DeathStabMasteryStunsAndProficiencyBleedsAsync()
    {
        var gameContext = this.CreateGameContext();
        var attacker = await this.CreatePlayerAsync(gameContext, 7, (SkillNumber.DeathStab, 0), (SkillNumber.DeathStabStrengthener, 10), (SkillNumber.DeathStabProficiency, 10), (SkillNumber.DeathStabMastery, 20)).ConfigureAwait(false);
        var target = await this.CreatePlayerAsync(gameContext, 7).ConfigureAwait(false);
        var chances = new List<double>();
        MasterSkillProcs.Roll = chance =>
        {
            chances.Add(chance);
            return true;
        };

        var mastery = attacker.SkillList!.GetSkill((ushort)SkillNumber.DeathStabMastery)!;
        var applied = await MasterSkillProcs.ApplyAsync(attacker, target, mastery).ConfigureAwait(false);

        Assert.That(applied, Is.EquivalentTo(new short[] { (short)SkillNumber.DeathStabMastery, (short)SkillNumber.DeathStabProficiency }));
        Assert.That(chances[0], Is.EqualTo(0.1352).Within(0.0001), "Death Stab Mastery level 20: 13.52 %");
        Assert.That(chances[1], Is.EqualTo(0.1002).Within(0.0001), "Death Stab Proficiency level 10: 10.02 %");
        Assert.That(target.MagicEffectList.ContainsEffect(0x3D), Is.True, "stunned");
        Assert.That(target.Attributes![Stats.IsStunned], Is.GreaterThan(0));
        Assert.That(target.MagicEffectList.ContainsEffect(0x4B), Is.True, "bleeding");
    }

    /// <summary>Without the roll, nothing happens; Strike of Destruction Proficiency immobilizes, its mastery slows.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task StrikeOfDestructionNodesImmobilizeAndSlowAsync()
    {
        var gameContext = this.CreateGameContext();
        var attacker = await this.CreatePlayerAsync(gameContext, 7, (SkillNumber.StrikeofDestruction, 0), (SkillNumber.StrikeofDestrStr, 10), (SkillNumber.StrikeofDestrProf, 10), (SkillNumber.StrikeofDestrMast, 10)).ConfigureAwait(false);
        var target = await this.CreatePlayerAsync(gameContext, 7).ConfigureAwait(false);
        var mastery = attacker.SkillList!.GetSkill((ushort)SkillNumber.StrikeofDestrMast)!;

        MasterSkillProcs.Roll = _ => false;
        Assert.That(await MasterSkillProcs.ApplyAsync(attacker, target, mastery).ConfigureAwait(false), Is.Empty);

        MasterSkillProcs.Roll = _ => true;
        await MasterSkillProcs.ApplyAsync(attacker, target, mastery).ConfigureAwait(false);
        Assert.That(target.Attributes![Stats.IsFrozen], Is.GreaterThan(0), "immobile");
        Assert.That(target.Attributes[Stats.IsIced], Is.GreaterThan(0), "slowed");
    }

    /// <summary>The passives of the right tree and Combo Strengthener reach their attributes.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PassivesReachTheirAttributesAsync()
    {
        var gameContext = this.CreateGameContext();
        var lord = await this.CreatePlayerAsync(gameContext, 17, (SkillNumber.DarkSpiritStr4, 20), (SkillNumber.DarkSpiritStr5, 20), (SkillNumber.SpiritLord, 20)).ConfigureAwait(false);
        var raven = new RavenAttributeSystem(lord);
        Assert.That(raven[Stats.DoubleDamageChance], Is.EqualTo(0.0902).Within(0.0001));
        Assert.That(raven[Stats.DefenseIgnoreChance], Is.EqualTo(lord.Attributes![Stats.DefenseIgnoreChance] + 0.0334f).Within(0.0001));
        Assert.That(lord.Attributes[Stats.RavenAttackSpeed], Is.GreaterThanOrEqualTo(20));

        var knight = await this.CreatePlayerAsync(gameContext, 7, (SkillNumber.ComboStrengthener, 20)).ConfigureAwait(false);
        Assert.That(knight.Attributes![Stats.ComboDamageIncrease], Is.EqualTo(0.1352).Within(0.0001));

        var elf = await this.CreatePlayerAsync(gameContext, 11, (SkillNumber.SummonedMonsterStr3, 1)).ConfigureAwait(false);
        Assert.That(elf.Attributes![Stats.SummonedMonsterAttackIncrease], Is.EqualTo(0.602).Within(0.001));
    }

    private GameContext CreateGameContext()
    {
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private async ValueTask<Player> CreatePlayerAsync(GameContext gameContext, byte classNumber, params (SkillNumber Number, int Level)[] skills)
    {
        var characterClass = this._configuration.CharacterClasses.First(c => c.Number == classNumber);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = characterClass;
        character.Attributes.Clear();
        foreach (var definition in characterClass.StatAttributes)
        {
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        foreach (var (number, level) in skills)
        {
            character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = this._configuration.Skills.Single(s => s.Number == (short)number), Level = level });
        }

        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.IsAlive = true;
        return player;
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
