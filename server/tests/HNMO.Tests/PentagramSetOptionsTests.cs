// <copyright file="PentagramSetOptionsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>The set options of the pentagrams: their conditions, and what each of them does in a hit.</summary>
[TestFixture]
internal class PentagramSetOptionsTests
{
    private const short Anger = 221;
    private const short Blessing = 231;
    private const short Integrity = 241;
    private const short Divinity = 251;

    /// <summary>The conditions are the ones of the client's file, the first pair of each line included.</summary>
    [Test]
    public void TheConditionsAreTheOnesOfTheClient()
    {
        var conditions = SeasonNineSystemsCatalog.PentagramComboOptions
            .Select(option => string.Join(' ', option.Requirements.Select(need => $"{need.ErrtelNumber}:{need.Rank}:{need.Level}")));
        Assert.That(conditions, Is.EqualTo(new[]
        {
            "221:2:3", "221:2:3", "221:2:3", "221:3:5 231:3:5", "221:3:5 231:3:5", "231:3:6 241:3:6", "231:3:6 241:3:6 251:3:6",
        }));
    }

    /// <summary>An option counts only with the right errtel, rank and level in a usable slot.</summary>
    [Test]
    public void AnOptionNeedsItsErrtelsRankAndLevel()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Met(207, Errtel(Anger, 0, 3)), Is.EqualTo(new[] { true }));
            Assert.That(Met(207, Errtel(Anger, 9, 2)), Is.EqualTo(new[] { false }), "the level of the rank counts, not the one of another rank");
            Assert.That(Met(207, Errtel(Anger, 10)), Is.EqualTo(new[] { false }), "the rank is missing");
            Assert.That(Met(207, Errtel(Blessing, 0, 3)), Is.EqualTo(new[] { false }), "another errtel");
            Assert.That(Met(207, null, null, Errtel(Anger, 0, 3)), Is.EqualTo(new[] { true }), "any usable slot");
            Assert.That(Met(207, null, null, null, Errtel(Anger, 0, 3)), Is.EqualTo(new[] { false }), "a slot which this pentagram doesn't have");
            Assert.That(Met(210, Errtel(Anger, 0, 0, 5), Errtel(Blessing, 0, 0, 5)), Is.EqualTo(new[] { true, false }));
            Assert.That(Met(210, Errtel(Blessing, 0, 0, 6), Errtel(Integrity, 0, 0, 6)), Is.EqualTo(new[] { false, true }));
            Assert.That(Met(200, Errtel(Anger, 10, 10, 10)), Is.Empty, "a pentagram without set options");
        });
    }

    /// <summary>More elemental attack, and the critical hits which some pentagrams have.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheAttackOptionsRaiseTheDamageAsync()
    {
        var (attacker, _, _) = await PentagramTests.CreateAsync(seasonNine: true, c => c.PentagramCriticalBonusPct = 50).ConfigureAwait(false);
        var monster = new Mock<IAttackable>().Object;
        int Hit(short pentagram, int damage, params ErrtelInfo?[] errtels)
        {
            Wear(attacker, pentagram, PentagramElement.Fire, errtels);
            return Pentagram.ElementalDamage(attacker, monster, isPvp: false, damage);
        }

        Assert.That(Hit(206, 1000, Errtel(Anger, 0, 3)), Is.EqualTo(30));
        Assert.That(Hit(207, 1000, Errtel(Anger, 0, 3)), Is.EqualTo(33), "10 % more attack");
        Assert.That(Hit(207, 1000, Errtel(Anger, 0, 2)), Is.EqualTo(30), "the condition isn't met");
        Assert.That(Hit(211, 1000, Errtel(Anger, 0, 0, 5), Errtel(Blessing, 0, 0, 5)), Is.EqualTo(40), "1 % of the hit");

        Wear(attacker, 205, PentagramElement.Fire, Errtel(Anger, 0, 3));
        var hits = Enumerable.Range(0, 4000).Select(_ => Pentagram.ElementalDamage(attacker, monster, isPvp: false)).ToList();
        Assert.That(hits.Distinct(), Is.EquivalentTo(new[] { 30, 45 }));
        Assert.That(hits.Count(hit => hit == 45), Is.InRange(280, 520), "about 10 % of the hits");
    }

    /// <summary>The options of the defender's pentagram: more defense, a part of the character's one, and the two resistances.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheDefenseOptionsLowerTheDamageAsync()
    {
        // A big table value makes the parts visible: 1000 attack and 100 defense.
        var (attacker, defender, _) = await PentagramTests.CreateAsync(seasonNine: true, c =>
        {
            c.PentagramElementalAdvantageBonusPct = 0;
            c.ErrtelOptions =
            [
                new ErrtelOptionSetting { Index = 0, ErrtelNumber = Anger, Rank = 1, Rate = 1, ValueLv0 = 1000, ValueLv5 = 1000, ValueLv10 = 1000, Name = "Elemental Dmg +%d" },
                new ErrtelOptionSetting { Index = 50, ErrtelNumber = Blessing, Rank = 1, Rate = 1, ValueLv0 = 100, ValueLv5 = 100, ValueLv10 = 100, Name = "Elemental Defense +%d" },
            ];
        }).ConfigureAwait(false);
        int Hit(PentagramElement element, short pentagram, params ErrtelInfo?[] errtels)
        {
            Wear(attacker, 206, element, Errtel(Anger, 0));
            Wear(defender, pentagram, PentagramElement.Fire, errtels);
            return Pentagram.ElementalDamage(attacker, defender, isPvp: true);
        }

        var blessing = new ErrtelInfo(Blessing, PentagramElement.Fire, [(50, 0), (999, 0), (999, 6)]);
        Assert.That(Hit(PentagramElement.Wind, 202, Errtel(Anger, 0, 3), blessing), Is.EqualTo(900));
        Assert.That(Hit(PentagramElement.Wind, 203, Errtel(Anger, 0, 3), blessing), Is.EqualTo(890), "10 % more defense");
        Assert.That(Hit(PentagramElement.Wind, 210, blessing, Errtel(Integrity, 0, 0, 6)), Is.EqualTo(900), "not the stronger element");
        Assert.That(Hit(PentagramElement.Water, 210, blessing, Errtel(Integrity, 0, 0, 6)), Is.EqualTo(855), "5 % less from the stronger element");
        Assert.That(Hit(PentagramElement.Wind, 212, blessing, Errtel(Integrity, 0, 0, 6), Errtel(Divinity, 0, 0, 6)), Is.EqualTo(855), "5 % less from every element");

        defender.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(1000, HNMO.AttributeSystem.AggregateType.AddRaw), HNMO.GameLogic.Attributes.Stats.DefensePvp);
        Assert.That(Hit(PentagramElement.Wind, 208, Errtel(Anger, 0, 0, 5), blessing), Is.EqualTo(850), "5 % of the character's defense");
    }

    /// <summary>The window is told the set options of the worn pentagram and whether they count.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStateNamesTheSetOptionsAsync()
    {
        var (player, _, _) = await PentagramTests.CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(player, 208, PentagramElement.Fire, Errtel(Anger, 0, 3));
        using var state = JsonDocument.Parse(PentagramStateWriter.Write(player));
        var set = state.RootElement.GetProperty("worn").GetProperty("set").EnumerateArray().ToList();
        Assert.That(set.Select(option => (option.GetProperty("option").GetInt32(), option.GetProperty("active").GetBoolean())), Is.EqualTo(new[] { (4, false), (3, true) }));
        Assert.That(set[0].GetProperty("needs").GetArrayLength(), Is.EqualTo(2));
        Assert.That(set[1].GetProperty("needs")[0].GetProperty("number").GetInt32(), Is.EqualTo(Anger));
    }

    // An errtel whose first rank is the elemental damage; the other ranks are options which do nothing in a hit.
    private static ErrtelInfo Errtel(short number, params int[] levels)
        => new(number, PentagramElement.Fire, levels.Select((level, rank) => (rank == 0 && number == Anger ? 0 : 999, (byte)level)).ToList());

    private static IEnumerable<bool> Met(short pentagramNumber, params ErrtelInfo?[] errtels)
    {
        var pentagram = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 12, Number = pentagramNumber } };
        Pentagram.WriteSlots(pentagram, errtels);
        return PentagramSetOptions.Of(pentagram).Select(option => PentagramSetOptions.IsMet(null, pentagram, option)).ToList();
    }

    private static void Wear(Player player, short number, PentagramElement element, params ErrtelInfo?[] errtels)
    {
        var inventory = player.SelectedCharacter!.Inventory!;
        foreach (var old in inventory.Items.Where(i => i.ItemSlot == InventoryConstants.PentagramSlot).ToList())
        {
            inventory.Items.Remove(old);
        }

        var pentagram = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 12, Number = number }, ItemSlot = InventoryConstants.PentagramSlot, Durability = 1, PentagramElement = (byte)element };
        Pentagram.WriteSlots(pentagram, errtels);
        inventory.Items.Add(pentagram);
    }
}
