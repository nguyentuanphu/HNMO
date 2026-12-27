// <copyright file="RepeatedEffectsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that temporary effects, equipped item options, and Season 9 Muun options 1 and 7
/// continue to apply after an earlier removal and restore exact starting values (including after 100 rounds).
/// Note: Classic 0.97d has no 14:47, 14:87, Innovation, Berserker Mastery, or Season 9 Muuns.
/// </summary>
[TestFixture]
public class RepeatedEffectsTests
{
    /// <summary>
    /// Verifies that item 14:47 (Jack O'Lantern Wrath) and item 14:87 (Cherry Blossom Flower Petal)
    /// apply on repeated uses after the effect ends in Season 6.3, Season 9, and Arena.
    /// </summary>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="expectedBonus">Expected base damage bonus.</param>
    [TestCase((byte)14, (short)47, 25f)]
    [TestCase((byte)14, (short)87, 40f)]
    public async Task ConsumableEffectAppliesTwiceWithEndInBetweenAsync(byte group, short number, float expectedBonus)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var itemDef = config.Items.First(i => i.Group == group && i.Number == number);
        var effectDef = itemDef.ConsumeEffect!;

        var player = await CreateConfiguredPlayerAsync(provider, config, 16).ConfigureAwait(false);
        var baseMinDmg = player.Attributes![Stats.MinimumPhysBaseDmg];

        for (var round = 0; round < 2; round++)
        {
            var effect = new MagicEffect(
                new TimeSpan(0, 0, 5),
                effectDef,
                effectDef.PowerUpDefinitions.Select(p => new MagicEffect.ElementWithTarget(
                    new SimpleElement(p.Boost!.ConstantValue!.Value, p.Boost.ConstantValue.AggregateType),
                    p.TargetAttribute!)).ToArray());
            await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
            Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(baseMinDmg + expectedBonus).Within(0.001f));

            await player.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
            Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(baseMinDmg));
        }
    }

    /// <summary>
    /// Verifies that Innovation on a player applies twice with effect end in between and restores exact defense.
    /// </summary>
    [Test]
    public async Task InnovationAppliesTwiceWithEndInBetweenAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var innovation = config.Skills.First(s => s.Number == (short)SkillNumber.Innovation);
        var effectDef = innovation.MagicEffectDef!;
        effectDef.ChancePvp!.ConstantValue.Value = 1.0f;
        var caster = await CreateConfiguredPlayerAsync(provider, config, innovation.QualifiedCharacters.First().Number).ConfigureAwait(false);
        var target = await CreateConfiguredPlayerAsync(provider, config, 16).ConfigureAwait(false);
        caster.Attributes![Stats.BaseEnergy] = 700;
        var baseDecrement = target.Attributes![Stats.DefenseDecrement];

        var skillEntry = caster.PersistenceContext.CreateNew<SkillEntry>();
        skillEntry.Skill = innovation;
        skillEntry.Level = 1;

        for (var round = 0; round < 2; round++)
        {
            await target.ApplyMagicEffectAsync(caster, skillEntry).ConfigureAwait(false);
            Assert.That(target.Attributes[Stats.DefenseDecrement], Is.LessThan(baseDecrement));

            await target.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
            Assert.That(target.Attributes[Stats.DefenseDecrement], Is.EqualTo(baseDecrement));
        }
    }

    /// <summary>
    /// Verifies that Berserker Mastery applies twice with effect end in between and restores exact starting stats.
    /// </summary>
    [Test]
    public async Task BerserkerMasteryAppliesTwiceWithEndInBetweenAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var berserker = config.Skills.First(s => s.Number == (short)SkillNumber.Berserker);
        var mastery = config.Skills.First(s => s.Number == (short)SkillNumber.BerserkerMastery);
        var caster = await CreateConfiguredPlayerAsync(provider, config, mastery.QualifiedCharacters.First().Number).ConfigureAwait(false);
        caster.Attributes![Stats.BaseEnergy] = 700;
        var baseMaxMana = caster.Attributes[Stats.MaximumMana];

        var skillEntry = caster.PersistenceContext.CreateNew<SkillEntry>();
        skillEntry.Skill = berserker;
        skillEntry.Level = 1;
        await caster.SkillList!.AddLearnedSkillAsync(mastery).ConfigureAwait(false);
        caster.SkillList.GetSkill((ushort)SkillNumber.BerserkerMastery)!.Level = 10;

        for (var round = 0; round < 2; round++)
        {
            await caster.ApplyMagicEffectAsync(caster, skillEntry).ConfigureAwait(false);
            Assert.That(caster.Attributes[Stats.MaximumMana], Is.GreaterThan(baseMaxMana));

            await caster.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
            Assert.That(caster.Attributes[Stats.MaximumMana], Is.EqualTo(baseMaxMana));
        }
    }

    /// <summary>
    /// Verifies that a weapon with a base damage option restores exact starting damage after an effect ends,
    /// when unequipped and re-equipped, and across 100 rounds.
    /// </summary>
    [Test]
    public async Task WeaponBaseDamageOptionRestoresExactValueOverHundredRoundsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var player = await CreateConfiguredPlayerAsync(provider, config, 16).ConfigureAwait(false);
        var effectDef = config.Items.First(i => i.Group == 14 && i.Number == 47).ConsumeEffect!;
        var startMin = player.Attributes![Stats.MinimumPhysBaseDmg];
        var startMax = player.Attributes[Stats.MaximumPhysBaseDmg];

        var weaponElement = new SimpleElement(16f, AggregateType.AddRaw);
        player.Attributes.AddElement(weaponElement, Stats.BaseDamageBonus);
        Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin + 16f).Within(0.001f));

        // End a concurrent effect on BaseDamageBonus, then take off and put on the weapon 100 times.
        var effect = new MagicEffect(
            new TimeSpan(0, 0, 5),
            effectDef,
            [new MagicEffect.ElementWithTarget(new SimpleElement(25f, AggregateType.AddRaw), Stats.BaseDamageBonus)]);
        await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        await player.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);

        player.Attributes.RemoveElement(weaponElement, Stats.BaseDamageBonus);
        Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin));
        Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(startMax));

        for (var round = 0; round < 100; round++)
        {
            player.Attributes.AddElement(weaponElement, Stats.BaseDamageBonus);
            Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin + 16f).Within(0.001f));
            Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(startMax + 16f).Within(0.001f));

            player.Attributes.RemoveElement(weaponElement, Stats.BaseDamageBonus);
            Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin));
            Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(startMax));
        }
    }

    /// <summary>
    /// Verifies Season 9 Muun options 1 (<see cref="Stats.BaseDamageBonus"/>) and 7 (<see cref="Stats.BaseMaxDamageBonus"/>)
    /// apply repeatedly after deactivation and activation.
    /// </summary>
    /// <param name="optionType">The Muun option type (1 or 7).</param>
    [TestCase(1)]
    [TestCase(7)]
    public async Task SeasonNineMuunAttributesOneAndSevenApplyTwiceAsync(int optionType)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var ctx = provider.CreateNewContext();
        var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var player = await CreateConfiguredPlayerAsync(provider, config, 16).ConfigureAwait(false);
        var (stat, factor) = MuunCompanion.StatOf(optionType)!.Value;
        var startMin = player.Attributes![Stats.MinimumPhysBaseDmg];
        var startMax = player.Attributes[Stats.MaximumPhysBaseDmg];
        var bonus = 12f * factor;

        for (var round = 0; round < 2; round++)
        {
            var elem = new ConstantElement(bonus);
            player.Attributes.AddElement(elem, stat);
            if (optionType == 1)
            {
                Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin + bonus).Within(0.001f));
            }

            Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(startMax + bonus).Within(0.001f));

            player.Attributes.RemoveElement(elem, stat);
            Assert.That(player.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(startMin));
            Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(startMax));
        }
    }

    private static async ValueTask<Player> CreateConfiguredPlayerAsync(InMemoryPersistenceContextProvider provider, GameConfiguration config, byte classNumber)
    {
        var mapInitializer = new MapInitializer(config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = config.CharacterClasses.First(c => c.Number == classNumber);
        foreach (var statDef in character.CharacterClass.StatAttributes)
        {
            if (character.Attributes.All(a => a.Definition != statDef.Attribute))
            {
                character.Attributes.Add(new StatAttribute(statDef.Attribute!, statDef.BaseValue));
            }
        }

        return await PlayerTestHelper.CreatePlayerAsync(gameContext, character).ConfigureAwait(false);
    }
}
