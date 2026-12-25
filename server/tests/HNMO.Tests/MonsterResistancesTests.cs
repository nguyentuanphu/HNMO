// <copyright file="MonsterResistancesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies that monster elemental resistances stored divided by 255 are multiplied by 255 (with rounding
/// so 255/255 reaches 255 exactly) when read on a monster, while player ring/skill resistances remain undivided.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MonsterResistancesTests
{
    /// <summary>
    /// Verifies Spider, Nightmare, Devil Lord, Jerry, and Illusion of Kundun 7 resistances and real
    /// <see cref="AttackableExtensions.TryApplyElementalEffectsAsync(IAttackable, IAttacker, HitInfo?, SkillEntry?)"/> immunity checks.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task KeyMonsters_ResistancesAndImmunity_MatchUndividedValuesAsync()
    {
        var config = await CreateRealmConfigurationAsync("Season 6.3").ConfigureAwait(false);
        var (gameContext, map, attacker) = await CreateContextAndAttackerAsync(config).ConfigureAwait(false);

        var spider = CreateMonster(config, map, gameContext, "Spider");
        var nightmare = CreateMonster(config, map, gameContext, "Nightmare");
        var devilLord = CreateMonster(config, map, gameContext, "Devil Lord");
        var jerry = CreateMonster(config, map, gameContext, "Jerry");
        var kundun7 = CreateMonster(config, map, gameContext, "Illusion of Kundun 7");

        Assert.That(spider.Attributes[Stats.PoisonResistance], Is.Zero);
        Assert.That(spider.Attributes[Stats.IceResistance], Is.Zero);

        Assert.That(nightmare.Attributes[Stats.PoisonResistance], Is.EqualTo(255f));
        Assert.That(nightmare.Attributes[Stats.IceResistance], Is.EqualTo(150f));

        Assert.That(devilLord.Attributes[Stats.IceResistance], Is.EqualTo(255f));
        Assert.That(jerry.Attributes[Stats.IceResistance], Is.EqualTo(255f));

        Assert.That(kundun7.Attributes[Stats.PoisonResistance], Is.EqualTo(254f));
        Assert.That(kundun7.Attributes[Stats.IceResistance], Is.EqualTo(100f));
        Assert.That(kundun7.Attributes[Stats.LightningResistance], Is.EqualTo(100f));
        Assert.That(kundun7.Attributes[Stats.FireResistance], Is.EqualTo(100f));

        var poisonSkill = CreateSkillEntry(config, Stats.PoisonResistance, 1);
        var iceSkill = CreateSkillEntry(config, Stats.IceResistance, 7);
        var hit = new HitInfo(100, 0, DamageAttributes.Undefined);

        // Even with Rand.NextDouble() == 0.0, 255 resistance is immune (returns false).
        using (UseThreadRandom(new FixedDoubleRandom(0.0)))
        {
            Assert.That(await nightmare.TryApplyElementalEffectsAsync(attacker, poisonSkill, hit).ConfigureAwait(false), Is.False, "Nightmare must be immune to Poison (255).");
            Assert.That(await devilLord.TryApplyElementalEffectsAsync(attacker, iceSkill, hit).ConfigureAwait(false), Is.False, "Devil Lord must be immune to Ice (255).");
            Assert.That(await jerry.TryApplyElementalEffectsAsync(attacker, iceSkill, hit).ConfigureAwait(false), Is.False, "Jerry must be immune to Ice (255).");

            Assert.That(await spider.TryApplyElementalEffectsAsync(attacker, poisonSkill, hit).ConfigureAwait(false), Is.True, "Spider (0 resistance) must be affected.");
            Assert.That(await kundun7.TryApplyElementalEffectsAsync(attacker, poisonSkill, hit).ConfigureAwait(false), Is.True, "Kundun 7 (254 < 255) is not immune at roll 0.0.");
        }

        // At roll 0.5, Kundun 7 (chance 1/255) resists.
        var kundun7Fresh = CreateMonster(config, map, gameContext, "Illusion of Kundun 7");
        using (UseThreadRandom(new FixedDoubleRandom(0.5)))
        {
            Assert.That(await kundun7Fresh.TryApplyElementalEffectsAsync(attacker, poisonSkill, hit).ConfigureAwait(false), Is.False);
        }
    }

    /// <summary>
    /// Verifies one monster per realm (Season 6.3, Season 9, Arena, Classic 0.97d) reads undivided resistance
    /// and that a player with a resistance ring keeps its undivided value (not multiplied by 255).
    /// </summary>
    /// <param name="realm">The realm name.</param>
    /// <returns>A task.</returns>
    [TestCase("Season 6.3")]
    [TestCase("Season 9")]
    [TestCase("Arena")]
    [TestCase("Classic 0.97d")]
    public async Task AllFourRealms_MonsterReadsScaledAndPlayerRingUnchangedAsync(string realm)
    {
        var config = await CreateRealmConfigurationAsync(realm).ConfigureAwait(false);
        var (gameContext, map, player) = await CreateContextAndAttackerAsync(config).ConfigureAwait(false);

        // Ice Monster / Gorgon / Poison Bull Fighter: pick a monster with non-zero PoisonResistance in every realm.
        var monsterDef = config.Monsters.First(m => m.Attributes.Any(a => a.AttributeDefinition == Stats.PoisonResistance && a.Value > 0));
        var storedPoison = monsterDef.Attributes.First(a => a.AttributeDefinition == Stats.PoisonResistance).Value;
        var spawnArea = new Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = map.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        var monster = new Monster(spawnArea, monsterDef, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();

        Assert.That(monster.Attributes[Stats.PoisonResistance], Is.EqualTo(MathF.Round(storedPoison * 255f)), $"{realm} monster {monsterDef.Designation}");

        // Player with a +10 Poison Resistance ring: must stay 10 (not 2550).
        var before = player.Attributes![Stats.PoisonResistance];
        player.Attributes.AddElement(new ConstantElement(10), Stats.PoisonResistance);
        Assert.That(player.Attributes[Stats.PoisonResistance], Is.EqualTo(before + 10f), $"{realm} player ring resistance must stay undivided.");
    }

    private static Monster CreateMonster(GameConfiguration config, GameMap map, GameContext gameContext, string neutralName)
    {
        var def = config.Monsters.First(m => string.Equals(m.Designation.ValueInNeutralLanguage, neutralName, StringComparison.OrdinalIgnoreCase));
        var spawnArea = new Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = def, GameMap = map.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        var monster = new Monster(spawnArea, def, map, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        return monster;
    }

    private static SkillEntry CreateSkillEntry(GameConfiguration config, AttributeDefinition resistanceAttr, short skillNumber)
    {
        var skill = config.Skills.FirstOrDefault(s => s.Number == skillNumber)
            ?? config.Skills.First(s => s.ElementalModifierTarget == resistanceAttr && s.MagicEffectDef is not null);
        return new Persistence.BasicModel.SkillEntry { Skill = skill };
    }

    private static async Task<(GameContext Context, GameMap Map, Player Attacker)> CreateContextAndAttackerAsync(GameConfiguration config)
    {
        var provider = new InMemoryPersistenceContextProvider();
        var mapInit = new MapInitializer(config, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(config, provider, mapInit, NullLoggerFactory.Instance, new PlugInManager(null, NullLoggerFactory.Instance, null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var attacker = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(attacker, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
        var map = new GameMap(config.Maps.First(), TimeSpan.FromMinutes(1), 8);
        return (gameContext, map, attacker);
    }

    private static async Task<GameConfiguration> CreateRealmConfigurationAsync(string realm)
    {
        var provider = new InMemoryPersistenceContextProvider();
        if (realm == "Classic 0.97d")
        {
            await new Persistence.Initialization.Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
                .CreateInitialDataAsync(1, createTestAccounts: false)
                .ConfigureAwait(false);
            using var ctx = provider.CreateNewContext();
            return (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        }

        await new DataInitialization(provider, NullLoggerFactory.Instance)
            .CreateInitialDataAsync(1, createTestAccounts: false)
            .ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        if (realm == "Season 9")
        {
            var seasonNineUpdates = typeof(SeasonNineUpdatePlugInBase).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && typeof(SeasonNineUpdatePlugInBase).IsAssignableFrom(t))
                .Select(t => (IConfigurationUpdatePlugIn)Activator.CreateInstance(
                    t,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                    binder: null,
                    args: [(Func<bool>)(() => true)],
                    culture: null)!)
                .OrderBy(u => u.UpdatedAt)
                .ToList();
            foreach (var update in seasonNineUpdates)
            {
                await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }
        else if (realm == "Arena")
        {
            IConfigurationUpdatePlugIn[] arenaUpdates =
            [
                new AddArenaHeraldUpdatePlugIn(),
                new ArenaGuardShopUpdatePlugIn(),
                new ArenaTitlesUpdatePlugIn(),
                new FixDuelArenaSafezoneMapUpdate(),
            ];
            foreach (var update in arenaUpdates)
            {
                await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        return config;
    }

    private static IDisposable UseThreadRandom(Random random)
    {
        var field = typeof(Rand).GetField("_randomInstance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var previous = field.GetValue(null);
        field.SetValue(null, random);
        return new RestoreAction(() => field.SetValue(null, previous));
    }

    private sealed class RestoreAction(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private sealed class FixedDoubleRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }

    private sealed class TestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
