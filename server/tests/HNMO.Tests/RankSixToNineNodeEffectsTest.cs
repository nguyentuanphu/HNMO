// <copyright file="RankSixToNineNodeEffectsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// What the rank 6-9 master nodes which used to be learnable without an effect do now (Swell Life, Soul Barrier, Berserker,
/// Critical Damage Increase, Fire Slash, Fire Scream and Drain Life Mastery, Weakness/Innovation Strengthener), and the
/// 10 second cool time of Blood Storm and Earth Prison (and their strengtheners).
/// </summary>
[TestFixture]
public class RankSixToNineNodeEffectsTest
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

    /// <summary>Restores the roll.</summary>
    [TearDown]
    public void TearDown() => MasterSkillProcs.Roll = chance => Rand.NextRandomBool(chance);

    /// <summary>
    /// Blood Storm, Earth Prison and their strengtheners can't be cast again for 10 seconds (the area skills' cast checks the
    /// skill delay when it spends mana and AG); a refused cast spends nothing.
    /// </summary>
    /// <param name="skillNumber">The skill number.</param>
    /// <param name="classNumber">The class number.</param>
    /// <returns>A task.</returns>
    [TestCase(344, 7)] // Blood Storm, Blade Master
    [TestCase(346, 13)] // Blood Storm Strengthener, Duel Master
    [TestCase(495, 3)] // Earth Prison, Grand Master
    [TestCase(497, 13)] // Earth Prison Strengthener, Duel Master
    public async Task AreaSkillCoolsDownForTenSecondsAsync(short skillNumber, byte classNumber)
    {
        var number = (SkillNumber)skillNumber;
        var skill = this._configuration.Skills.Single(s => s.Number == (short)number);
        Assert.That(skill.SkillType, Is.EqualTo(SkillType.AreaSkillAutomaticHits));
        Assert.That(SkillDelays.GetDelay((short)number), Is.EqualTo(TimeSpan.FromSeconds(10)));

        var player = await this.CreatePlayerAsync(classNumber, (number, number is SkillNumber.BloodStorm or SkillNumber.EarthPrison ? 10 : 20)).ConfigureAwait(false);
        var entry = player.SkillList!.GetSkill((ushort)number)!;

        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.True, "first cast");
        var manaAfterCast = player.Attributes![Stats.CurrentMana];
        var abilityAfterCast = player.Attributes[Stats.CurrentAbility];
        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.False, "cast again at once");
        player.SkillLastUses[(short)number] = DateTime.UtcNow - TimeSpan.FromSeconds(5);
        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.False, "cast again after 5 s");
        Assert.That(player.Attributes[Stats.CurrentMana], Is.EqualTo(manaAfterCast));
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(abilityAfterCast));

        player.SkillLastUses[(short)number] = DateTime.UtcNow - TimeSpan.FromSeconds(10);
        Assert.That(await player.TryConsumeForSkillAsync(entry).ConfigureAwait(false), Is.True, "cast again after 10 s");
    }

    /// <summary>The nodes have the target attribute of their tooltip, and applying the data again adds nothing.</summary>
    [Test]
    public void NodesHaveTheirTargetsAndApplyingAgainAddsNothing()
    {
        Assert.Multiple(() =>
        {
            Assert.That(this.Master(SkillNumber.SwellLifeMastery).TargetAttribute, Is.EqualTo(Stats.MaximumAbility));
            Assert.That(this.Master(SkillNumber.SoulBarrierMastery).TargetAttribute, Is.EqualTo(Stats.MaximumMana));
            Assert.That(this.Master(SkillNumber.BerserkerMastery).TargetAttribute, Is.EqualTo(Stats.BerserkerMasteryDamageBonus));
            Assert.That(this.Master(SkillNumber.CriticalDamageIncM).TargetAttribute, Is.EqualTo(Stats.ExcellentDamageChance));
            Assert.That(this.Master(SkillNumber.FireSlashMastery).TargetAttribute, Is.EqualTo(Stats.DefenseDecrement));
            Assert.That(this.Master(SkillNumber.WeaknessStrengthener).TargetAttribute, Is.EqualTo(Stats.WeaknessPhysDmgDecrement));
            Assert.That(this.Master(SkillNumber.InnovationStrengthener).TargetAttribute, Is.EqualTo(Stats.InnovationDefDecrement));
            var fireSlashMastery = new Persistence.BasicModel.SkillEntry { Skill = this._configuration.Skills.Single(s => s.Number == (short)SkillNumber.FireSlashMastery), Level = 20 };
            Assert.That(fireSlashMastery.CalculateValue(), Is.EqualTo(-0.1352f).Within(0.001f));
        });

        var powerUps = this._configuration.MagicEffects.Sum(e => e.PowerUpDefinitions.Count + e.PowerUpDefinitionsPvp.Count);
        var relationships = this._configuration.CharacterClasses.Sum(c => c.AttributeCombinations.Count);
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        new Persistence.Initialization.Updates.RankSixToNineNodeEffectsUpdatePlugIn().ApplyUpdateAsync(context, this._configuration).AsTask().GetAwaiter().GetResult();
        Assert.That(this._configuration.MagicEffects.Sum(e => e.PowerUpDefinitions.Count + e.PowerUpDefinitionsPvp.Count), Is.EqualTo(powerUps));
        Assert.That(this._configuration.CharacterClasses.Sum(c => c.AttributeCombinations.Count), Is.EqualTo(relationships));
    }

    /// <summary>A database whose Bless still takes the total energy gets the base energy from the update.</summary>
    [Test]
    public void UpdateMakesBlessTakeTheBaseEnergy()
    {
        var bless = this._configuration.MagicEffects.Single(e => e.Number == (short)MagicEffectNumber.Bless);
        var relations = bless.PowerUpDefinitions.SelectMany(p => p.Boost!.RelatedValues).Where(r => r.InputAttribute?.Id == Stats.BaseEnergy.Id).ToList();
        Assert.That(relations, Has.Count.EqualTo(5), "one per stat");
        var totalEnergy = this._configuration.Attributes.Single(a => a.Id == Stats.TotalEnergy.Id);
        relations.ForEach(r => r.InputAttribute = totalEnergy);

        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        new Persistence.Initialization.Updates.RankSixToNineNodeEffectsUpdatePlugIn().ApplyUpdateAsync(context, this._configuration).AsTask().GetAwaiter().GetResult();

        Assert.That(relations.Select(r => r.InputAttribute?.Id), Is.All.EqualTo(Stats.BaseEnergy.Id));
    }

    /// <summary>Swell Life Mastery raises the maximum AG by its value; Swell Life Proficiency doesn't.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwellLifeMasteryRaisesMaximumAbilityAsync()
    {
        var chain = new[] { (SkillNumber.SwellLife, 0), (SkillNumber.SwellLifeStrengt, 20), (SkillNumber.SwellLifeProficiency, 20), (SkillNumber.SwellLifeMastery, 20) };
        var withProficiency = await this.CreatePlayerAsync(7, chain).ConfigureAwait(false);
        var withMastery = await this.CreatePlayerAsync(7, chain).ConfigureAwait(false);
        var before = withMastery.Attributes![Stats.MaximumAbility];

        await withProficiency.ApplyMagicEffectAsync(withProficiency, withProficiency.SkillList!.GetSkill((ushort)SkillNumber.SwellLifeProficiency)!).ConfigureAwait(false);
        await withMastery.ApplyMagicEffectAsync(withMastery, withMastery.SkillList!.GetSkill((ushort)SkillNumber.SwellLifeMastery)!).ConfigureAwait(false);

        Assert.That(withProficiency.Attributes![Stats.MaximumAbility], Is.EqualTo(before).Within(0.5f));
        Assert.That(withMastery.Attributes[Stats.MaximumAbility], Is.EqualTo(before * 1.1352f).Within(1f));
        Assert.That(withMastery.Attributes[Stats.MaximumMana], Is.EqualTo(withProficiency.Attributes[Stats.MaximumMana]).Within(0.5f), "the proficiency's mana stays");
    }

    /// <summary>Soul Barrier Mastery raises the maximum mana by its value.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SoulBarrierMasteryRaisesMaximumManaAsync()
    {
        var chain = new[] { (SkillNumber.SoulBarrier, 0), (SkillNumber.SoulBarrierStrength, 20), (SkillNumber.SoulBarrierProficie, 20), (SkillNumber.SoulBarrierMastery, 20) };
        var withProficiency = await this.CreatePlayerAsync(3, chain).ConfigureAwait(false);
        var withMastery = await this.CreatePlayerAsync(3, chain).ConfigureAwait(false);
        var before = withMastery.Attributes![Stats.MaximumMana];

        await withProficiency.ApplyMagicEffectAsync(withProficiency, withProficiency.SkillList!.GetSkill((ushort)SkillNumber.SoulBarrierProficie)!).ConfigureAwait(false);
        await withMastery.ApplyMagicEffectAsync(withMastery, withMastery.SkillList!.GetSkill((ushort)SkillNumber.SoulBarrierMastery)!).ConfigureAwait(false);

        Assert.That(withProficiency.MagicEffectList.ContainsEffect((short)MagicEffectNumber.SoulBarrier), Is.True);
        Assert.That(withProficiency.Attributes![Stats.MaximumMana], Is.EqualTo(before).Within(0.5f));
        Assert.That(withMastery.Attributes[Stats.MaximumMana], Is.EqualTo(before * 1.1352f).Within(1f));
    }

    /// <summary>
    /// The mana toll of a strengthened Soul Barrier follows the caster's maximum mana; after a master point the effect is
    /// calculated anew, and the one before leaves nothing at the caster's attribute.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SoulBarrierStrengthenerLeavesNothingAfterAMasterPointAsync()
    {
        var player = await this.CreatePlayerAsync(3, (SkillNumber.SoulBarrier, 0), (SkillNumber.SoulBarrierStrength, 20)).ConfigureAwait(false);
        player.Attributes![Stats.CurrentMana] = player.Attributes[Stats.MaximumMana];
        player.Attributes[Stats.CurrentAbility] = player.Attributes[Stats.MaximumAbility];
        var entry = player.SkillList!.GetSkill((ushort)SkillNumber.SoulBarrierStrength)!;
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = false; // no cast in the safezone
        var toll = player.Attributes[Stats.SoulBarrierManaTollPerHit];
        await CastAsync().ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.SoulBarrierManaTollPerHit] - toll, Is.GreaterThanOrEqualTo(player.Attributes[Stats.MaximumMana] * 0.02f).Within(0.5f));
        var listeners = CountListeners();
        for (var i = 0; i < 5; i++)
        {
            // What a new master point does.
            entry.PowerUps = null;
            entry.PowerUpDuration = null;
            await CastAsync().ConfigureAwait(false);
        }

        Assert.That(CountListeners(), Is.EqualTo(listeners));

        async ValueTask CastAsync()
        {
            player.Attributes[Stats.CurrentMana] = player.Attributes[Stats.MaximumMana];
            player.Attributes[Stats.CurrentAbility] = player.Attributes[Stats.MaximumAbility];
            await new SoulBarrierStrengSkillAction().PerformSkillAsync(player, player, (ushort)SkillNumber.SoulBarrierStrength).ConfigureAwait(false);
            Assert.That(entry.PowerUps, Is.Not.Null, "cast");
        }

        int CountListeners()
        {
            var attribute = player.Attributes.GetOrCreateAttribute(Stats.MaximumMana);
            var field = typeof(BaseAttribute).GetField(nameof(IElement.ValueChanged), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            return ((EventHandler?)field.GetValue(attribute))?.GetInvocationList().Length ?? 0;
        }
    }

    /// <summary>Berserker Mastery adds its value to the wizardry, curse and physical damage bonuses of Berserker.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BerserkerMasteryAddsDamageAsync()
    {
        var chain = new[] { (SkillNumber.Berserker, 0), (SkillNumber.BerserkerStrengthener, 20), (SkillNumber.BerserkerProficiency, 20), (SkillNumber.BerserkerMastery, 20) };
        var withProficiency = await this.CreatePlayerAsync(23, chain).ConfigureAwait(false);
        var withMastery = await this.CreatePlayerAsync(23, chain).ConfigureAwait(false);

        await withProficiency.ApplyMagicEffectAsync(withProficiency, withProficiency.SkillList!.GetSkill((ushort)SkillNumber.BerserkerProficiency)!).ConfigureAwait(false);
        await withMastery.ApplyMagicEffectAsync(withMastery, withMastery.SkillList!.GetSkill((ushort)SkillNumber.BerserkerMastery)!).ConfigureAwait(false);

        Assert.That(withProficiency.Attributes![Stats.BerserkerMasteryDamageBonus], Is.Zero);
        Assert.That(withMastery.Attributes![Stats.BerserkerMasteryDamageBonus], Is.EqualTo(70.53f).Within(0.01f));
        Assert.Multiple(() =>
        {
            foreach (var bonus in new[] { Stats.BerserkerMinWizDmgBonus, Stats.BerserkerMaxWizDmgBonus, Stats.BerserkerMinCurseDmgBonus, Stats.BerserkerMaxCurseDmgBonus, Stats.BerserkerMinPhysDmgBonus, Stats.BerserkerMaxPhysDmgBonus })
            {
                Assert.That(withMastery.Attributes[bonus] - withProficiency.Attributes[bonus], Is.EqualTo(70.53f).Within(0.01f), bonus.Designation);
            }
        });
    }

    /// <summary>Critical Damage Increase Mastery adds its value to the excellent damage chance.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CriticalDamageIncreaseMasteryAddsExcellentChanceAsync()
    {
        var chain = new[] { (SkillNumber.IncreaseCriticalDamage, 0), (SkillNumber.CriticalDmgIncPowUp, 20), (SkillNumber.CritDmgIncPowUp2, 20), (SkillNumber.CritDmgIncPowUp3, 20), (SkillNumber.CriticalDamageIncM, 20) };
        var withStrengthener = await this.CreatePlayerAsync(17, chain).ConfigureAwait(false);
        var withMastery = await this.CreatePlayerAsync(17, chain).ConfigureAwait(false);
        var before = withMastery.Attributes![Stats.ExcellentDamageChance];

        await withStrengthener.ApplyMagicEffectAsync(withStrengthener, withStrengthener.SkillList!.GetSkill((ushort)SkillNumber.CritDmgIncPowUp3)!).ConfigureAwait(false);
        await withMastery.ApplyMagicEffectAsync(withMastery, withMastery.SkillList!.GetSkill((ushort)SkillNumber.CriticalDamageIncM)!).ConfigureAwait(false);

        Assert.That(withStrengthener.Attributes![Stats.ExcellentDamageChance], Is.EqualTo(before).Within(0.0001f));
        Assert.That(withMastery.Attributes[Stats.ExcellentDamageChance] - before, Is.EqualTo(0.0902f).Within(0.001f));
        Assert.That(withMastery.Attributes[Stats.CriticalDamageChance], Is.EqualTo(withStrengthener.Attributes[Stats.CriticalDamageChance]).Within(0.0001f));
    }

    /// <summary>Fire Slash Mastery lowers the defense of the target by its value more than Fire Slash's 10 %.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FireSlashMasteryReducesMoreDefenseAsync()
    {
        var gladiator = await this.CreatePlayerAsync(13, (SkillNumber.FireSlash, 0), (SkillNumber.BloodAttackStrengthen, 20), (SkillNumber.FireSlashMastery, 20)).ConfigureAwait(false);
        var strengthenerVictim = await this.CreatePlayerAsync(7).ConfigureAwait(false);
        var masteryVictim = await this.CreatePlayerAsync(7).ConfigureAwait(false);

        await ApplyUntilActiveAsync(strengthenerVictim, gladiator, SkillNumber.BloodAttackStrengthen, (short)MagicEffectNumber.DefenseReduction).ConfigureAwait(false);
        await ApplyUntilActiveAsync(masteryVictim, gladiator, SkillNumber.FireSlashMastery, (short)MagicEffectNumber.DefenseReduction).ConfigureAwait(false);

        Assert.That(strengthenerVictim.Attributes![Stats.DefenseDecrement], Is.EqualTo(0.9f).Within(0.001f));
        Assert.That(masteryVictim.Attributes![Stats.DefenseDecrement], Is.EqualTo(0.9f - 0.1352f).Within(0.001f));
    }

    /// <summary>
    /// Innovation Strengthener makes Innovation's defense reduction 6.32-53.2 % stronger and half a second per level longer;
    /// Weakness Strengthener does the same for Weakness' damage reduction.
    /// </summary>
    /// <param name="innovation">Whether it's Innovation (defense) rather than Weakness (damage).</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CurseStrengthenerStrengthensTheReductionAsync(bool innovation)
    {
        var baseSkill = innovation ? SkillNumber.Innovation : SkillNumber.Weakness;
        var strengthener = innovation ? SkillNumber.InnovationStrengthener : SkillNumber.WeaknessStrengthener;
        var effectNumber = innovation ? MagicEffectNumber.Innovation : MagicEffectNumber.Weakness;
        var attribute = innovation ? Stats.InnovationDefDecrement : Stats.WeaknessPhysDmgDecrement;
        var summoner = await this.CreatePlayerAsync(23, (baseSkill, 0), (strengthener, 20)).ConfigureAwait(false);
        var baseVictim = await this.CreatePlayerAsync(7).ConfigureAwait(false);
        var strengthenedVictim = await this.CreatePlayerAsync(7).ConfigureAwait(false);

        await ApplyUntilActiveAsync(baseVictim, summoner, baseSkill, (short)effectNumber).ConfigureAwait(false);
        await ApplyUntilActiveAsync(strengthenedVictim, summoner, strengthener, (short)effectNumber).ConfigureAwait(false);

        Assert.That(baseVictim.Attributes![attribute], Is.GreaterThan(0));
        Assert.That(strengthenedVictim.Attributes![attribute], Is.EqualTo(baseVictim.Attributes[attribute] * 1.532f).Within(0.002f));
        var baseDuration = summoner.SkillList!.GetSkill((ushort)baseSkill)!.PowerUpDurationPvp!.Value;
        var strengthenedDuration = summoner.SkillList.GetSkill((ushort)strengthener)!.PowerUpDurationPvp!.Value;
        Assert.That(strengthenedDuration - baseDuration, Is.EqualTo(10f).Within(0.01f));
    }

    /// <summary>
    /// Bless adds the caster's base energy / 100 to the stats, energy included: an elf can bless itself again, and two elves each
    /// other, without the energy bonus feeding itself (a casting loop which overflowed the stack and ended the game server).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BlessOnItselfAndBackDoesNotFeedItselfAsync()
    {
        var elf = await this.CreatePlayerAsync(11, (SkillNumber.Bless, 10), (SkillNumber.BlessStrengthener, 20)).ConfigureAwait(false);
        var other = await this.CreatePlayerAsync(11, (SkillNumber.Bless, 10), (SkillNumber.BlessStrengthener, 20)).ConfigureAwait(false);
        var energy = elf.Attributes![Stats.BaseEnergy];
        var bless = elf.SkillList!.GetSkill((ushort)SkillNumber.BlessStrengthener)!;
        var otherBless = other.SkillList!.GetSkill((ushort)SkillNumber.BlessStrengthener)!;

        await elf.ApplyMagicEffectAsync(elf, bless).ConfigureAwait(false);
        await elf.ApplyMagicEffectAsync(elf, bless).ConfigureAwait(false);
        await other.ApplyMagicEffectAsync(elf, bless).ConfigureAwait(false);
        await elf.ApplyMagicEffectAsync(other, otherBless).ConfigureAwait(false);

        var bonus = (energy / 100) + 70.53f;
        Assert.That(elf.Attributes[Stats.TotalEnergy], Is.EqualTo(energy + bonus).Within(0.5f));
        Assert.That(elf.Attributes[Stats.TotalStrength] - elf.Attributes[Stats.BaseStrength], Is.EqualTo(bonus).Within(0.5f));
        Assert.That(other.Attributes![Stats.TotalEnergy], Is.EqualTo(other.Attributes[Stats.BaseEnergy] + bonus).Within(0.5f));
    }

    /// <summary>Drain Life Mastery has a 30 % chance to drain its value from the target each second for 5 seconds.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DrainLifeMasteryDrainsTheTargetAsync()
    {
        var summoner = await this.CreatePlayerAsync(23, (SkillNumber.DrainLife, 0), (SkillNumber.DrainLifeStrengthener, 20), (SkillNumber.DrainLifeMastery, 20)).ConfigureAwait(false);
        var victim = await this.CreatePlayerAsync(7).ConfigureAwait(false);
        var entry = summoner.SkillList!.GetSkill((ushort)SkillNumber.DrainLifeMastery)!;
        var chances = new List<double>();
        MasterSkillProcs.Roll = chance =>
        {
            chances.Add(chance);
            return true;
        };

        var applied = await MasterSkillProcs.ApplyAsync(summoner, victim, entry).ConfigureAwait(false);

        Assert.That(applied, Does.Contain((short)SkillNumber.DrainLifeMastery));
        Assert.That(chances.Any(c => Math.Abs(c - 0.3) < 0.0001), Is.True);
        var effect = victim.MagicEffectList.GetActiveEffectsSnapshot().OfType<BleedingMagicEffect>().Single();
        Assert.That(effect.Attacker, Is.SameAs(summoner));
    }

    /// <summary>Fire Scream Mastery adds its value to the explosion's damage.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FireScreamMasteryAddsExplosionDamageAsync()
    {
        var lord = await this.CreatePlayerAsync(17, (SkillNumber.FireScream, 0), (SkillNumber.FireScreamStren, 20), (SkillNumber.FireScreamMastery, 20)).ConfigureAwait(false);

        Assert.That(FireScreamSkillPlugIn.GetExplosionDamage(lord, lord.SkillList!.GetSkill((ushort)SkillNumber.FireScreamStren)!, 1000), Is.EqualTo(100));
        Assert.That(FireScreamSkillPlugIn.GetExplosionDamage(lord, lord.SkillList.GetSkill((ushort)SkillNumber.FireScreamMastery)!, 1000), Is.EqualTo(189));
    }

    private static async ValueTask ApplyUntilActiveAsync(Player victim, Player caster, SkillNumber skill, short effectNumber)
    {
        var entry = caster.SkillList!.GetSkill((ushort)skill)!;
        for (var i = 0; i < 500 && !victim.MagicEffectList.ContainsEffect(effectNumber); i++)
        {
            await victim.ApplyMagicEffectAsync(caster, entry).ConfigureAwait(false);
        }

        Assert.That(victim.MagicEffectList.ContainsEffect(effectNumber), Is.True, $"{skill} applied");
    }

    private MasterSkillDefinition Master(SkillNumber number) => this._configuration.Skills.Single(s => s.Number == (short)number).MasterDefinition!;

    private async ValueTask<Player> CreatePlayerAsync(byte classNumber, params (SkillNumber Number, int Level)[] skills)
    {
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var characterClass = this._configuration.CharacterClasses.First(c => c.Number == classNumber);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = characterClass;
        character.Attributes.Clear();
        foreach (var definition in characterClass.StatAttributes)
        {
            var value = definition.Attribute == Stats.Level ? 400 : definition.IncreasableByPlayer ? 1000 : definition.BaseValue;
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, value));
        }

        foreach (var (number, level) in skills)
        {
            character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry { Skill = this._configuration.Skills.Single(s => s.Number == (short)number), Level = level });
        }

        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.IsAlive = true;
        player.Attributes![Stats.CurrentMana] = player.Attributes[Stats.MaximumMana];
        player.Attributes[Stats.CurrentAbility] = player.Attributes[Stats.MaximumAbility];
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
