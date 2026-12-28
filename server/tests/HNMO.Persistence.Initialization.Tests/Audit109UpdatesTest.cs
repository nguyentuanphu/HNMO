// <copyright file="Audit109UpdatesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.Initialization.VersionSeasonSix.Maps;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests 1.0.9 audit fixes for Medusa (561) addition/spawn, Valley of Loren Crown (216) deduplication,
/// and Poisoned (55) / Iced (56) magic effect deduplication.
/// </summary>
[TestFixture]
internal class Audit109UpdatesTest
{
    /// <summary>
    /// Verifies that Valley of Loren initializes with a single Crown (216) spawn at (176, 212)
    /// and that Swamp of Calmness initializes with Medusa (561) at (141, 45).
    /// </summary>
    [Test]
    public async Task NewDatabaseHasSingleLorenCrownAndMedusaSpawnAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        var loren = gameConfiguration.Maps.Single(m => m.Number == ValleyOfLoren.Number);
        var crownSpawns = loren.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == 216).ToList();
        Assert.That(crownSpawns, Has.Count.EqualTo(1));
        Assert.That(crownSpawns[0].X1, Is.EqualTo(176));
        Assert.That(crownSpawns[0].Y1, Is.EqualTo(212));

        var swamp = gameConfiguration.Maps.Single(m => m.Number == SwampOfCalmness.Number);
        var medusaSpawns = swamp.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == 561).ToList();
        Assert.That(medusaSpawns, Has.Count.EqualTo(1));
        Assert.That(medusaSpawns[0].X1, Is.EqualTo(141));
        Assert.That(medusaSpawns[0].Y1, Is.EqualTo(45));
    }

    /// <summary>
    /// Verifies that <see cref="SwampMedusaAndLorenCrownUpdatePlugIn"/> adds missing Medusa (561) and its spawn,
    /// removes duplicate Crown (216) spawns in Valley of Loren, and is idempotent.
    /// </summary>
    [Test]
    public async Task SwampMedusaAndLorenCrownUpdateMigratesAndIsIdempotentAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        var swamp = gameConfiguration.Maps.Single(m => m.Number == SwampOfCalmness.Number);
        foreach (var spawn in swamp.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == 561).ToList())
        {
            swamp.MonsterSpawns.Remove(spawn);
        }

        var oldMedusa = gameConfiguration.Monsters.Single(m => m.Number == 561);
        gameConfiguration.Monsters.Remove(oldMedusa);

        var loren = gameConfiguration.Maps.Single(m => m.Number == ValleyOfLoren.Number);
        var extraCrown = context.CreateNew<MonsterSpawnArea>();
        extraCrown.GameMap = loren;
        extraCrown.MonsterDefinition = gameConfiguration.Monsters.First(m => m.Number == 216);
        extraCrown.X1 = 176;
        extraCrown.X2 = 176;
        extraCrown.Y1 = 212;
        extraCrown.Y2 = 212;
        extraCrown.Quantity = 1;
        extraCrown.Direction = Direction.SouthWest;
        extraCrown.SpawnTrigger = SpawnTrigger.Automatic;
        loren.MonsterSpawns.Add(extraCrown);

        Assert.That(loren.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 216), Is.EqualTo(2));

        var update = new SwampMedusaAndLorenCrownUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        var addedMedusa = gameConfiguration.Monsters.SingleOrDefault(m => m.Number == 561);
        Assert.That(addedMedusa, Is.Not.Null);
        Assert.That(addedMedusa!.Attributes.Single(a => a.AttributeDefinition == Stats.Level).Value, Is.EqualTo(175f));
        var medusaSpawns = swamp.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == 561).ToList();
        Assert.That(medusaSpawns, Has.Count.EqualTo(1));
        Assert.That(medusaSpawns[0].X1, Is.EqualTo(141));
        Assert.That(medusaSpawns[0].Y1, Is.EqualTo(45));

        Assert.That(loren.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 216), Is.EqualTo(1));

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(gameConfiguration.Monsters.Count(m => m.Number == 561), Is.EqualTo(1));
        Assert.That(swamp.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 561), Is.EqualTo(1));
        Assert.That(loren.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 216), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that <see cref="DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6"/> deduplicates identical
    /// Poisoned (55) and Iced (56) magic effects, preserves distinct durations, and re-points skill/item references.
    /// </summary>
    [Test]
    public async Task DeduplicatePoisonAndIceEffectsMergesDuplicatesAndPreservesVariantsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();

        var poisonedAttr = context.CreateNew<AttributeDefinition>(Stats.IsPoisoned.Id, Stats.IsPoisoned.Designation, Stats.IsPoisoned.Description);
        var icedAttr = context.CreateNew<AttributeDefinition>(Stats.IsIced.Id, Stats.IsIced.Designation, Stats.IsIced.Description);
        gameConfiguration.Attributes.Add(poisonedAttr);
        gameConfiguration.Attributes.Add(icedAttr);

        MagicEffectDefinition CreateEffect(MagicEffectNumber number, byte subType, float duration, AttributeDefinition target)
        {
            var effect = context.CreateNew<MagicEffectDefinition>();
            effect.Number = (short)number;
            effect.SubType = subType;
            effect.Duration = context.CreateNew<PowerUpDefinitionValue>();
            effect.Duration.ConstantValue.Value = duration;
            var pu = context.CreateNew<PowerUpDefinition>();
            pu.TargetAttribute = target;
            effect.PowerUpDefinitions.Add(pu);
            gameConfiguration.MagicEffects.Add(effect);
            return effect;
        }

        var poison10 = CreateEffect(MagicEffectNumber.Poisoned, 0xFB, 10f, poisonedAttr);
        var poison20 = CreateEffect(MagicEffectNumber.Poisoned, 0xFB, 20f, poisonedAttr);
        var poison20Dup = CreateEffect(MagicEffectNumber.Poisoned, 0xFB, 20f, poisonedAttr);

        var iced2 = CreateEffect(MagicEffectNumber.Iced, 0xFC, 2f, icedAttr);
        var iced10 = CreateEffect(MagicEffectNumber.Iced, 0xFC, 10f, icedAttr);
        var iced10Dup = CreateEffect(MagicEffectNumber.Iced, 0xFC, 10f, icedAttr);

        var skill = context.CreateNew<Skill>();
        skill.MagicEffectDef = poison20Dup;
        gameConfiguration.Skills.Add(skill);

        var item = context.CreateNew<ItemDefinition>();
        item.ConsumeEffect = iced10Dup;
        gameConfiguration.Items.Add(item);

        var update = new DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.MagicEffects.Count(e => e.Number == (short)MagicEffectNumber.Poisoned), Is.EqualTo(2));
        Assert.That(gameConfiguration.MagicEffects.Count(e => e.Number == (short)MagicEffectNumber.Iced), Is.EqualTo(2));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(poison10));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(poison20));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(iced2));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(iced10));
        Assert.That(skill.MagicEffectDef, Is.SameAs(poison20));
        Assert.That(item.ConsumeEffect, Is.SameAs(iced10));
    }

    /// <summary>
    /// Verifies that host-customized Poisoned/Iced effects (different name, send flags, or power-up boost values)
    /// and host-customized Valley of Loren Crown spawns (different quantity, direction, or trigger) are preserved.
    /// </summary>
    [Test]
    public async Task HostCustomizedEffectsAndCrownSpawnArePreservedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();

        var poisonedAttr = context.CreateNew<AttributeDefinition>(Stats.IsPoisoned.Id, Stats.IsPoisoned.Designation, Stats.IsPoisoned.Description);
        gameConfiguration.Attributes.Add(poisonedAttr);

        MagicEffectDefinition CreateCustomEffect(string name, bool informObservers, float boostValue)
        {
            var effect = context.CreateNew<MagicEffectDefinition>();
            effect.Number = (short)MagicEffectNumber.Poisoned;
            effect.Name = name;
            effect.SubType = 0xFB;
            effect.InformObservers = informObservers;
            effect.Duration = context.CreateNew<PowerUpDefinitionValue>();
            effect.Duration.ConstantValue.Value = 10f;
            var pu = context.CreateNew<PowerUpDefinition>();
            pu.TargetAttribute = poisonedAttr;
            pu.Boost = context.CreateNew<PowerUpDefinitionValue>();
            pu.Boost.ConstantValue.Value = boostValue;
            effect.PowerUpDefinitions.Add(pu);
            gameConfiguration.MagicEffects.Add(effect);
            return effect;
        }

        var baseline = CreateCustomEffect("Poisoned", true, 1f);
        var baselineDup = CreateCustomEffect("Poisoned", true, 1f);
        var customName = CreateCustomEffect("Custom Poison", true, 1f);
        var customSend = CreateCustomEffect("Poisoned", false, 1f);
        var customBoost = CreateCustomEffect("Poisoned", true, 2f);

        var dedupUpdate = new DeduplicatePoisonAndIceEffectsUpdatePlugInSeason6();
        await dedupUpdate.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.MagicEffects, Does.Contain(baseline));
        Assert.That(gameConfiguration.MagicEffects, Does.Not.Contain(baselineDup));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(customName));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(customSend));
        Assert.That(gameConfiguration.MagicEffects, Does.Contain(customBoost));
        Assert.That(gameConfiguration.MagicEffects.Count(e => e.Number == (short)MagicEffectNumber.Poisoned), Is.EqualTo(4));

        var loren = context.CreateNew<GameMapDefinition>();
        loren.Number = VersionSeasonSix.Maps.ValleyOfLoren.Number;
        gameConfiguration.Maps.Add(loren);

        var crownDef = context.CreateNew<MonsterDefinition>();
        crownDef.Number = 216;
        gameConfiguration.Monsters.Add(crownDef);

        MonsterSpawnArea CreateCrownSpawn(short quantity, Direction direction, SpawnTrigger trigger)
        {
            var spawn = context.CreateNew<MonsterSpawnArea>();
            spawn.GameMap = loren;
            spawn.MonsterDefinition = crownDef;
            spawn.X1 = 176;
            spawn.X2 = 176;
            spawn.Y1 = 212;
            spawn.Y2 = 212;
            spawn.Quantity = quantity;
            spawn.Direction = direction;
            spawn.SpawnTrigger = trigger;
            loren.MonsterSpawns.Add(spawn);
            return spawn;
        }

        var crownOriginal = CreateCrownSpawn(1, Direction.SouthWest, SpawnTrigger.Automatic);
        var crownExactDup = CreateCrownSpawn(1, Direction.SouthWest, SpawnTrigger.Automatic);
        var crownCustomQty = CreateCrownSpawn(2, Direction.SouthWest, SpawnTrigger.Automatic);
        var crownCustomDir = CreateCrownSpawn(1, Direction.NorthEast, SpawnTrigger.Automatic);
        var crownCustomTrigger = CreateCrownSpawn(1, Direction.SouthWest, SpawnTrigger.OnceAtEventStart);

        var crownUpdate = new SwampMedusaAndLorenCrownUpdatePlugIn();
        await crownUpdate.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(loren.MonsterSpawns, Does.Contain(crownOriginal));
        Assert.That(loren.MonsterSpawns, Does.Not.Contain(crownExactDup));
        Assert.That(loren.MonsterSpawns, Does.Contain(crownCustomQty));
        Assert.That(loren.MonsterSpawns, Does.Contain(crownCustomDir));
        Assert.That(loren.MonsterSpawns, Does.Contain(crownCustomTrigger));
        Assert.That(loren.MonsterSpawns.Count, Is.EqualTo(4));
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeason6ConfigurationAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var context = provider.CreateNewContext();
        var init = new DataInitialization(provider, new NullLoggerFactory());
        await init.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        return (context, gameConfiguration);
    }
}
