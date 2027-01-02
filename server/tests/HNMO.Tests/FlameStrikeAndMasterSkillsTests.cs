// <copyright file="FlameStrikeAndMasterSkillsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Regression tests verifying MG Flame Strike (236) and MG/DL/SUM area master skills deal damage
/// and carry <see cref="SkillType.AreaSkillAutomaticHits"/> + <see cref="AreaSkillSettings"/>.
/// </summary>
[TestFixture]
public class FlameStrikeAndMasterSkillsTests
{
    private GameConfiguration _configuration = null!;

    [OneTimeSetUp]
    public async Task SetUpAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        this._configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }

    [TestCase((short)SkillNumber.FlameStrike)]
    [TestCase((short)SkillNumber.FlameStrikeStrengthen)]
    [TestCase((short)SkillNumber.FlameStrikeMastery)]
    [TestCase((short)SkillNumber.FireSlashMastery)]
    [TestCase((short)SkillNumber.GiganticStormStr)]
    [TestCase((short)SkillNumber.ElectricSparkStreng)]
    [TestCase((short)SkillNumber.FireScreamMastery)]
    [TestCase((short)SkillNumber.ChaoticDiseierStr)]
    public void AreaMasterAndBaseSkills_HaveAreaSkillAutomaticHits(short number)
    {
        var skill = this._configuration.Skills.FirstOrDefault(s => s.Number == number);
        Assert.That(skill, Is.Not.Null, $"Skill {number} missing.");
        Assert.That(skill!.SkillType, Is.EqualTo(SkillType.AreaSkillAutomaticHits), $"Skill {number} must be AreaSkillAutomaticHits.");
        if (number != (short)SkillNumber.GiganticStormStr)
        {
            Assert.That(skill.AreaSkillSettings, Is.Not.Null, $"Skill {number} must have AreaSkillSettings.");
        }
    }

    [TestCase((short)SkillNumber.FlameStrike)]
    [TestCase((short)SkillNumber.FlameStrikeStrengthen)]
    public async Task FlameStrikeAndStrengthener_DealDamageToTargetInFrontOfMagicGladiatorAsync(short skillNumber)
    {
        var mapInit = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._configuration, new InMemoryPersistenceContextProvider(), mapInit, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInit.PlugInManager = gameContext.PlugInManager;
        mapInit.PathFinderPool = gameContext.PathFinderPool;

        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        // The monsters of the map walk while this runs: read each place once, and use the place which was checked.
        var (spawnTemplate, place) = map.GetAttackablesInRange(new Point(185, 130), 80)
            .OfType<Monster>()
            .Select(m => (Monster: m, m.Position))
            .First(m => m.Position.Y >= 2
                && !map.Terrain.SafezoneMap[m.Position.X, m.Position.Y]
                && !map.Terrain.SafezoneMap[m.Position.X, m.Position.Y - 2]
                && map.Terrain.WalkMap[m.Position.X, m.Position.Y - 2]);
        // Use a stationary monster so background BasicMonsterIntelligence cannot walk it out of the Flame Strike frustum mid-test.
        var monster = new Monster(
            spawnTemplate.SpawnArea,
            spawnTemplate.Definition,
            map,
            NullDropGenerator.Instance,
            new NullMonsterIntelligence(),
            gameContext.PlugInManager,
            gameContext.PathFinderPool);
        monster.Position = place;
        monster.Initialize();
        await map.AddAsync(monster).ConfigureAwait(false);

        var characterClass = this._configuration.CharacterClasses.First(c => c.Number == 13); // Duel Master (MG)
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = characterClass;
        character.CurrentMap = map.Definition;
        character.PositionX = monster.Position.X;
        character.PositionY = (byte)(monster.Position.Y - 2);
        character.Attributes.Clear();
        foreach (var definition in characterClass.StatAttributes)
        {
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(definition.Attribute!, definition.BaseValue));
        }

        character.LearnedSkills.Add(new Persistence.BasicModel.SkillEntry
        {
            Skill = this._configuration.Skills.Single(s => s.Number == skillNumber),
            Level = 1,
        });

        var player = new TestPlayer(gameContext);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.IsAlive = true;
        player.Attributes![Stats.Level] = 220;
        player.Attributes[Stats.BaseStrength] = 400;
        player.Attributes[Stats.BaseAgility] = 100;
        player.Attributes[Stats.CurrentMana] = 500;
        player.Attributes[Stats.CurrentAbility] = 500;
        player.Attributes[Stats.MinimumPhysBaseDmg] = 120;
        player.Attributes[Stats.MaximumPhysBaseDmg] = 160;
        // The chance to miss is defence rate / attack rate; this rate leaves no room for a random miss.
        player.Attributes[Stats.AttackRatePvm] = 1_000_000_000;

        var swordDef = this._configuration.Items.First(i => i.Group == 0 && i.Number == 0);
        await player.Inventory!.AddItemAsync(InventoryConstants.RightHandSlot, new Persistence.BasicModel.Item { Definition = swordDef, Durability = 20 }).ConfigureAwait(false);

        var skillEntry = player.SkillList!.GetSkill((ushort)skillNumber);
        Assert.That(skillEntry, Is.Not.Null, "Skill must be in SkillList.");
        Assert.That(player.IsAtSafezone(), Is.False, "Player must not be in safezone.");
        Assert.That(SkillEquipmentValidator.HasRequiredEquipment(player, skillEntry!.Skill!), Is.True, "Equipment check must pass.");
        var targets = AreaSkillTargetSelector.GetTargets(player, monster.Position, skillEntry.Skill!, 0, monster.Id).ToList();
        Assert.That(targets, Is.Not.Empty, "GetTargets must return monster.");

        var hpBefore = monster.Attributes[Stats.CurrentHealth];
        var action = new AreaSkillAttackAction();
        await action.AttackAsync(player, monster.Id, (ushort)skillNumber, monster.Position, rotation: 0).ConfigureAwait(false);

        Assert.That(monster.Attributes[Stats.CurrentHealth], Is.LessThan(hpBefore), $"Skill {skillNumber} must deal > 0 damage.");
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
