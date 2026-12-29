// <copyright file="MonsterElementsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for Season 9 monster elemental attributes: 47-monster catalog, random element roll per spawn,
/// monster-to-player elemental hit/miss and damage (no pentagram, strong element, weak element),
/// monster elemental defense against player pentagrams, and isolation from Season 6.3, Arena, and Classic 0.97d.
/// </summary>
[TestFixture]
public class MonsterElementsTests
{

    /// <summary>Verifies the built-in catalog holds all 47 Season 9 elemental monsters with exact table values.</summary>
    [Test]
    public void CatalogHasAll47Season9ElementalMonsters()
    {
        (int Number, PentagramElement Element, int DamageMin, int DamageMax, int AttackRate, int DefenseRate, int Defense)[] expected =
        [
            (586, PentagramElement.Random, 318, 342, 587, 195, 216),
            (587, PentagramElement.Random, 345, 368, 550, 185, 245),
            (588, PentagramElement.Random, 365, 389, 590, 220, 277),
            (589, PentagramElement.Random, 385, 417, 750, 235, 306),
            (590, PentagramElement.Random, 422, 446, 830, 240, 336),
            (591, PentagramElement.Random, 456, 481, 860, 255, 351),
            (592, PentagramElement.Water, 472, 499, 950, 315, 240),
            (593, PentagramElement.Fire, 463, 486, 950, 315, 255),
            (594, PentagramElement.Wind, 495, 512, 950, 315, 275),
            (595, PentagramElement.Earth, 458, 485, 950, 315, 225),
            (596, PentagramElement.Darkness, 467, 483, 950, 315, 235),
            (608, PentagramElement.Random, 486, 511, 890, 270, 371),
            (609, PentagramElement.Random, 516, 541, 920, 285, 391),
            (610, PentagramElement.Random, 546, 571, 950, 300, 411),
            (611, PentagramElement.Fire, 495, 523, 997, 330, 252),
            (612, PentagramElement.Water, 486, 510, 997, 330, 267),
            (613, PentagramElement.Wind, 519, 537, 997, 330, 288),
            (614, PentagramElement.Earth, 480, 509, 997, 330, 236),
            (615, PentagramElement.Darkness, 490, 507, 997, 330, 246),
            (627, PentagramElement.Fire, 0, 0, 0, 0, 200),
            (628, PentagramElement.Water, 0, 0, 0, 0, 200),
            (629, PentagramElement.Earth, 0, 0, 0, 0, 200),
            (630, PentagramElement.Wind, 0, 0, 0, 0, 200),
            (631, PentagramElement.Darkness, 0, 0, 0, 0, 200),
            (632, PentagramElement.Water, 594, 627, 1196, 396, 302),
            (633, PentagramElement.Fire, 583, 612, 1196, 396, 320),
            (634, PentagramElement.Wind, 622, 644, 1196, 396, 345),
            (635, PentagramElement.Earth, 576, 610, 1196, 396, 283),
            (636, PentagramElement.Darkness, 588, 608, 1196, 396, 295),
            (637, PentagramElement.Fire, 712, 752, 1435, 475, 362),
            (638, PentagramElement.Water, 699, 734, 1435, 475, 384),
            (639, PentagramElement.Wind, 746, 772, 1435, 475, 414),
            (640, PentagramElement.Earth, 691, 732, 1435, 475, 339),
            (641, PentagramElement.Darkness, 705, 729, 1435, 475, 354),
            (652, PentagramElement.Random, 100, 200, 500, 300, 100),
            (653, PentagramElement.Random, 200, 500, 1000, 500, 300),
            (654, PentagramElement.Random, 400, 600, 1500, 700, 700),
            (655, PentagramElement.Random, 500, 650, 1500, 800, 700),
            (656, PentagramElement.Random, 550, 750, 1500, 1000, 800),
            (657, PentagramElement.Random, 650, 850, 1600, 1200, 1000),
            (670, PentagramElement.Random, 318, 342, 587, 195, 216),
            (671, PentagramElement.Random, 318, 342, 587, 195, 216),
            (672, PentagramElement.Random, 318, 342, 587, 195, 216),
            (673, PentagramElement.Random, 318, 342, 587, 195, 216),
            (678, PentagramElement.Random, 318, 342, 587, 195, 216),
            (679, PentagramElement.Random, 318, 342, 587, 195, 216),
            (680, PentagramElement.Random, 318, 342, 587, 195, 216),
        ];

        Assert.That(SeasonNineSystemsCatalog.MonsterElements, Has.Count.EqualTo(expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            var actual = SeasonNineSystemsCatalog.MonsterElements[i];
            var exp = expected[i];
            Assert.Multiple(() =>
            {
                Assert.That(actual.MonsterNumber, Is.EqualTo(exp.Number), $"Row {i} MonsterNumber");
                Assert.That(actual.Element, Is.EqualTo(exp.Element), $"Row {i} ({exp.Number}) Element");
                Assert.That(actual.DamageMin, Is.EqualTo(exp.DamageMin), $"Row {i} ({exp.Number}) DamageMin");
                Assert.That(actual.DamageMax, Is.EqualTo(exp.DamageMax), $"Row {i} ({exp.Number}) DamageMax");
                Assert.That(actual.AttackRate, Is.EqualTo(exp.AttackRate), $"Row {i} ({exp.Number}) AttackRate");
                Assert.That(actual.DefenseRate, Is.EqualTo(exp.DefenseRate), $"Row {i} ({exp.Number}) DefenseRate");
                Assert.That(actual.Defense, Is.EqualTo(exp.Defense), $"Row {i} ({exp.Number}) Defense");
            });
        }
    }

    /// <summary>Verifies a monster configured with Random (6) rolls 1..5 on spawn in Season 9.</summary>
    [Test]
    public async Task RandomElementRollsConcreteElementOnSpawnInSeason9Async()
    {
        var (context, player, _) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 586);

        using var _ = Rand.UseRandomForTests(new FixedRandom(2)); // NextInt(1, 6) -> 1 + 2 = 3 (Earth)
        monster.OnSpawn();

        Assert.That(monster.ActiveElement, Is.EqualTo(PentagramElement.Earth));
    }

    /// <summary>Verifies a player without a pentagram takes full monster elemental damage with 0% evade.</summary>
    [Test]
    public async Task PlayerWithoutPentagramTakesFullMonsterElementalDamageAsync()
    {
        var (context, player, _) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 586);
        monster.ActiveElement = PentagramElement.Fire;

        using var _ = Rand.UseRandomForTests(new FixedRandom(0)); // DamageMin = 318
        var damage = Pentagram.ElementalDamage(monster, player, isPvp: false);

        Assert.That(damage, Is.EqualTo(318));

        // Host switch off: monster has no element, deals 0 elemental damage, and has 0 elemental defense.
        var cfg = SeasonNineSystemsPlugIn.Get(context)!.Configuration!;
        cfg.PentagramMonstersHaveElements = false;
        monster.OnSpawn();
        Assert.Multiple(() =>
        {
            Assert.That(monster.ActiveElement, Is.EqualTo(PentagramElement.Undefined));
            Assert.That(Pentagram.ResolveMonsterElement(cfg, monster), Is.EqualTo(PentagramElement.Undefined));
            Assert.That(Pentagram.ElementalDamage(monster, player, isPvp: false), Is.EqualTo(0));
        });
    }

    /// <summary>The defensive set options of a pentagram count against monsters as they do against players.</summary>
    [Test]
    public async Task TheDefensiveSetOptionsCountAgainstMonstersAsync()
    {
        var (context, player, definitions) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 593); // Salamander: Fire, 463..486
        int Hit(short pentagram, PentagramElement element, params ErrtelInfo[] errtels)
        {
            definitions.Pentagram.Number = pentagram;
            Wear(player, definitions, element, errtels);
            using var _ = Rand.UseRandomForTests(new FixedRandom(0));
            return Pentagram.ElementalDamage(monster, player, isPvp: false);
        }

        var anger = new ErrtelInfo(221, PentagramElement.Wind, [(0, 0), (999, 3)]);
        var angerOfThree = new ErrtelInfo(221, PentagramElement.Wind, [(0, 0), (999, 0), (999, 5)]);
        var blessing = new ErrtelInfo(231, PentagramElement.Wind, [(50, 0), (999, 0), (999, 6)]); // 10 defense
        var integrity = new ErrtelInfo(241, PentagramElement.Wind, [(999, 0), (999, 0), (999, 6)]);
        var divinity = new ErrtelInfo(251, PentagramElement.Wind, [(999, 0), (999, 0), (999, 6)]);
        Assert.That(Hit(202, PentagramElement.Wind, anger, blessing), Is.EqualTo(453));
        Assert.That(Hit(203, PentagramElement.Wind, anger, blessing), Is.EqualTo(452), "10 % more defense");
        Assert.That(Hit(210, PentagramElement.Wind, blessing, integrity), Is.EqualTo(453), "not the stronger element");
        Assert.That(Hit(210, PentagramElement.Darkness, blessing, integrity), Is.EqualTo(495), "5 % less than 521 from the stronger element");
        Assert.That(Hit(212, PentagramElement.Wind, blessing, integrity, divinity), Is.EqualTo(430), "5 % less from every element");

        player.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(1000, HNMO.AttributeSystem.AggregateType.AddRaw), HNMO.GameLogic.Attributes.Stats.DefensePvm);
        var part = (int)Math.Round(10 + (player.Attributes[HNMO.GameLogic.Attributes.Stats.DefensePvm] * 0.05));
        Assert.That(Hit(208, PentagramElement.Wind, angerOfThree, blessing), Is.EqualTo(463 - part), "5 % of the character's defense");
    }

    /// <summary>Verifies strong vs weak pentagram elements scale monster-to-player elemental damage.</summary>
    [Test]
    public async Task PlayerWithStrongOrWeakElementScalesMonsterElementalDamageAsync()
    {
        var (context, player, definitions) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 593); // Salamander: Fire, 463..486, AttackRate 950

        // Fire > Darkness > Wind > Earth > Water > Fire.
        // Strong against Fire: Water. Weak against Fire: Darkness.
        // Errtel Blessing (231) option 50 at level 0 gives +10 defense.
        Wear(player, definitions, PentagramElement.Water, new ErrtelInfo(231, PentagramElement.Water, [(50, 0)]));
        int strongDamage;
        using (Rand.UseRandomForTests(new FixedRandom(0)))
        {
            strongDamage = Pentagram.ElementalDamage(monster, player, isPvp: false);
        }

        Wear(player, definitions, PentagramElement.Darkness, new ErrtelInfo(231, PentagramElement.Darkness, [(50, 0)]));
        int weakDamage;
        using (Rand.UseRandomForTests(new FixedRandom(0)))
        {
            weakDamage = Pentagram.ElementalDamage(monster, player, isPvp: false);
        }

        // Base attack = 463, defense = 10 -> 453.
        // Fire vs Water (disadvantage): 453 * 0.925 = 419.
        // Fire vs Darkness (advantage): 453 * 1.15 = 521.
        Assert.Multiple(() =>
        {
            Assert.That(strongDamage, Is.EqualTo(419));
            Assert.That(weakDamage, Is.EqualTo(521));
            Assert.That(strongDamage, Is.LessThan(weakDamage));
        });
    }

    /// <summary>Verifies monster elemental attack can miss based on monster attack_rate vs player elemental defense rate.</summary>
    [Test]
    public async Task MonsterElementalAttackMissesWhenEvadedByPlayerDefenseRateAsync()
    {
        var (context, player, definitions) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 586); // AttackRate = 587
        monster.ActiveElement = PentagramElement.Fire;

        Wear(player, definitions, PentagramElement.Water, new ErrtelInfo(231, PentagramElement.Water, [(150, 5)]));
        player.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.DefenseRatePvm);

        // First call Next(0, 587) returns 10 < defenseRate; second call Next(0, 100) returns 50 >= 5 => miss!
        using var _ = Rand.UseRandomForTests(new SequenceRandom(10, 50));
        var damage = Pentagram.ElementalDamage(monster, player, isPvp: false);

        Assert.That(damage, Is.EqualTo(0));
    }

    /// <summary>Verifies monster elemental defense reduces player pentagram damage and uses rolled Random element.</summary>
    [Test]
    public async Task PlayerAttackAgainstElementalMonsterUsesMonsterDefenseAndRolledElementAsync()
    {
        var (context, player, definitions) = await CreateContextAsync(seasonNine: true).ConfigureAwait(false);
        var monster = CreateMonster(context, player.CurrentMap!, 586); // Devilfairy: Defense = 216, Random element
        monster.ActiveElement = PentagramElement.Darkness;

        // Two Anger (221) errtels with option 0 at level 10 give 168 + 168 = 336 attack; Fire > Darkness gives 1.15x.
        Wear(
            player,
            definitions,
            PentagramElement.Fire,
            new ErrtelInfo(221, PentagramElement.Fire, [(0, 10)]),
            new ErrtelInfo(221, PentagramElement.Fire, [(0, 10)]));
        var dmgAgainstStrong = Pentagram.ElementalDamage(player, monster, isPvp: false);

        // (336 - 216) * 1.15 = 120 * 1.15 = 138.
        Assert.That(dmgAgainstStrong, Is.EqualTo(138));

        // Cursed Fire Tower (627): Defense = 200, Fire; Fire vs Fire = 1.0x -> (336 - 200) = 136.
        var tower = CreateMonster(context, player.CurrentMap!, 627);
        Assert.That(Pentagram.ElementalDamage(player, tower, isPvp: false), Is.EqualTo(136));

        // Monster DefenseRate dodge with 5% minimum hit floor:
        // 586 Devilfairy DefenseRate = 195; player AttackRatePvm = 500 -> roll 10 < 195 and 50 >= 5 => dodge (0 dmg).
        player.Attributes!.AddElement(new SimpleElement(500, AggregateType.AddRaw), Stats.AttackRatePvm);
        using (Rand.UseRandomForTests(new SequenceRandom(10, 50)))
        {
            Assert.That(Pentagram.ElementalDamage(player, monster, isPvp: false), Is.EqualTo(0));
        }

        // 5% minimum hit floor: roll 10 < 195, but second roll 2 < 5 => hits (138 dmg).
        using (Rand.UseRandomForTests(new SequenceRandom(10, 2)))
        {
            Assert.That(Pentagram.ElementalDamage(player, monster, isPvp: false), Is.EqualTo(138));
        }
    }

    /// <summary>Verifies Season 6.3, Arena, and Classic 0.97d realms remain unaffected by monster elements.</summary>
    /// <param name="realm">Realm name for clarity.</param>
    [TestCase("Season 6.3")]
    [TestCase("Arena")]
    [TestCase("Classic 0.97d")]
    public async Task NonSeasonNineRealmsDoNotApplyMonsterElementsAsync(string realm)
    {
        _ = realm;
        var (context, player, definitions) = await CreateContextAsync(seasonNine: false).ConfigureAwait(false);
        Wear(player, definitions, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 10)]));
        var monster = CreateMonster(context, player.CurrentMap!, 586);

        monster.OnSpawn();

        Assert.Multiple(() =>
        {
            Assert.That(monster.ActiveElement, Is.EqualTo(PentagramElement.Undefined));
            Assert.That(Pentagram.ElementalDamage(monster, player, isPvp: false), Is.EqualTo(0));
            Assert.That(Pentagram.ElementalDamage(player, monster, isPvp: false), Is.EqualTo(0));
        });
    }

    private static Monster CreateMonster(IGameContext context, GameMap map, short monsterNumber)
    {
        var definition = new BasicModel.MonsterDefinition { Number = monsterNumber, Designation = $"Monster {monsterNumber}" };
        var spawnArea = new BasicModel.MonsterSpawnArea { MonsterDefinition = definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, Quantity = 1 };
        return new Monster(spawnArea, definition, map, Mock.Of<IDropGenerator>(), Mock.Of<INpcIntelligence>(), context.PlugInManager, Mock.Of<HNMO.GameLogic.IObjectPool<PathFinder>>());
    }

    private static void Wear(Player player, (ItemDefinition Pentagram, ItemDefinition Anger, ItemDefinition Blessing) definitions, PentagramElement element, params ErrtelInfo[] errtels)
    {
        var inventory = player.SelectedCharacter!.Inventory!;
        foreach (var old in inventory.Items.Where(i => i.ItemSlot == InventoryConstants.PentagramSlot).ToList())
        {
            inventory.Items.Remove(old);
        }

        var pentagram = new BasicModel.Item { Definition = definitions.Pentagram, ItemSlot = InventoryConstants.PentagramSlot, Durability = 1, PentagramElement = (byte)element };
        Pentagram.WriteSlots(pentagram, errtels);
        inventory.Items.Add(pentagram);
    }

    private static async Task<(IGameContext Context, Player Player, (ItemDefinition Pentagram, ItemDefinition Anger, ItemDefinition Blessing) Definitions)> CreateContextAsync(bool seasonNine)
    {
        var settings = new SeasonNineSystemsConfiguration { Enabled = true, PentagramEnabled = true };
        var plugInConfiguration = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(settings),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([plugInConfiguration]);
        SeasonNineSystemsPlugIn.Get(gameContext)!.IsSeasonNineRealm = () => seasonNine;
        var pentagram = new BasicModel.ItemDefinition { Group = 12, Number = 210, Width = 3, Height = 3, Durability = 1 };
        var anger = new BasicModel.ItemDefinition { Group = 12, Number = 221, Width = 2, Height = 2, Durability = 1 };
        var blessing = new BasicModel.ItemDefinition { Group = 12, Number = 231, Width = 2, Height = 2, Durability = 1 };
        gameContext.Configuration.Items.Add(pentagram);
        gameContext.Configuration.Items.Add(anger);
        gameContext.Configuration.Items.Add(blessing);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        return (gameContext, player, (pentagram, anger, blessing));
    }

    private sealed class FixedRandom(int offset) : Random
    {
        public override int Next(int minValue, int maxValue) => Math.Clamp(minValue + offset, minValue, maxValue - 1);
    }

    private sealed class SequenceRandom(params int[] values) : Random
    {
        private int _index;

        public override int Next(int minValue, int maxValue)
        {
            var val = values[Math.Min(this._index++, values.Length - 1)];
            return Math.Clamp(val, minValue, maxValue - 1);
        }
    }
}
