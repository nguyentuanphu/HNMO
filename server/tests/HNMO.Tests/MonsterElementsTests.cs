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

    /// <summary>Verifies the built-in catalog holds all 47 Season 9 elemental monsters with expected attributes.</summary>
    [Test]
    public void CatalogHasAll47Season9ElementalMonsters()
    {
        Assert.That(SeasonNineSystemsCatalog.MonsterElements, Has.Count.EqualTo(47));

        var devilFairy = SeasonNineSystemsCatalog.MonsterElements.Single(m => m.MonsterNumber == 586);
        Assert.Multiple(() =>
        {
            Assert.That(devilFairy.Element, Is.EqualTo(PentagramElement.Random));
            Assert.That(devilFairy.DamageMin, Is.EqualTo(318));
            Assert.That(devilFairy.DamageMax, Is.EqualTo(342));
            Assert.That(devilFairy.AttackRate, Is.EqualTo(587));
            Assert.That(devilFairy.DefenseRate, Is.EqualTo(195));
            Assert.That(devilFairy.Defense, Is.EqualTo(216));
        });

        var tower = SeasonNineSystemsCatalog.MonsterElements.Single(m => m.MonsterNumber == 627);
        Assert.Multiple(() =>
        {
            Assert.That(tower.Element, Is.EqualTo(PentagramElement.Fire));
            Assert.That(tower.DamageMin, Is.EqualTo(0));
            Assert.That(tower.DamageMax, Is.EqualTo(0));
            Assert.That(tower.Defense, Is.EqualTo(200));
        });

        var silvester = SeasonNineSystemsCatalog.MonsterElements.Single(m => m.MonsterNumber == 673);
        Assert.That(silvester.Element, Is.EqualTo(PentagramElement.Random));
        Assert.That(silvester.DamageMax, Is.EqualTo(2300));
        Assert.That(silvester.Defense, Is.EqualTo(700));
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

        // Host switch off: monster deals 0 elemental damage even in Season 9.
        SeasonNineSystemsPlugIn.Get(context)!.Configuration!.PentagramMonstersDealElementalDamage = false;
        Assert.That(Pentagram.ElementalDamage(monster, player, isPvp: false), Is.EqualTo(0));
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
