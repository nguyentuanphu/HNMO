// <copyright file="PentagramTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The Season 9 pentagram and errtels: option values from HNMO's errtel data, the elemental damage of a hit (against a
/// monster and in PvP, with the element advantage), wearing and taking off, putting errtels in and out, a full bag,
/// a failed save, and no effect outside Season 9 realms.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PentagramTests
{
    internal const byte FirstBagSlot = 12;

    private Func<int, int> _random = null!;

    /// <summary>Keeps the random source.</summary>
    [SetUp]
    public void KeepRandom() => this._random = PentagramActions.NextRandom;

    /// <summary>Puts the random source back.</summary>
    [TearDown]
    public void RestoreRandom() => PentagramActions.NextRandom = this._random;

    /// <summary>Option values follow the exact 11-level errtel curve in the catalog.</summary>
    [Test]
    public void OptionValuesFollowTheErrtelData()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Pentagram.OptionValue(0, 0), Is.EqualTo(30));
            Assert.That(Pentagram.OptionValue(0, 3), Is.EqualTo(45));
            Assert.That(Pentagram.OptionValue(0, 5), Is.EqualTo(65));
            Assert.That(Pentagram.OptionValue(0, 10), Is.EqualTo(168));
            Assert.That(Pentagram.OptionValue(999, 3), Is.Zero);
            Assert.That(PentagramData.LevelUpZen(null, 2), Is.EqualTo(150_000));
            Assert.That(PentagramData.LevelUpZen(null, 9), Is.EqualTo(500_000));
            Assert.That(PentagramData.LevelUpRatePct(null, 0, 10), Is.EqualTo(50));
        });
    }

    /// <summary>The errtel slots of a pentagram are written and read back unchanged.</summary>
    [Test]
    public void SlotsAreWrittenAndReadBack()
    {
        var pentagram = new BasicModel.Item();
        var slots = new ErrtelInfo?[] { new(221, PentagramElement.Fire, [(0, 3), (10, 1)]), null, new(231, PentagramElement.Fire, [(50, 0)]), null, null };
        Pentagram.WriteSlots(pentagram, slots);

        var read = Pentagram.ReadSlots(pentagram);
        Assert.Multiple(() =>
        {
            Assert.That(read[0]!.Number, Is.EqualTo(221));
            Assert.That(read[0]!.Options, Is.EqualTo(new[] { (0, (byte)3), (10, (byte)1) }));
            Assert.That(read[1], Is.Null);
            Assert.That(read[2]!.Element, Is.EqualTo(PentagramElement.Fire));
        });
    }

    /// <summary>Against a monster (no element), the errtels' elemental damage counts without advantage.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AHitOnAMonsterGetsTheElementalDamageAsync()
    {
        var (attacker, _, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(attacker, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 0)]));

        Assert.That(Pentagram.ElementalDamage(attacker, new Mock<IAttackable>().Object, isPvp: false), Is.EqualTo(30));
    }

    /// <summary>In PvP, the defender's elemental defense comes off and fire beats darkness by the advantage (15 %).</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APvpHitHasTheDefenseAndTheAdvantageAsync()
    {
        var (attacker, defender, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(attacker, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 0)]));
        Wear(defender, PentagramElement.Darkness, new ErrtelInfo(231, PentagramElement.Darkness, [(50, 0)]));

        // (30 - 10) * 1.15
        Assert.That(Pentagram.ElementalDamage(attacker, defender, isPvp: true), Is.EqualTo(23));

        // The other way round darkness is weaker against fire: (30 - 0) * 0.925 with no defense of the fire side.
        Wear(defender, PentagramElement.Darkness, new ErrtelInfo(221, PentagramElement.Darkness, [(0, 0)]));
        Assert.That(Pentagram.ElementalDamage(defender, attacker, isPvp: true), Is.EqualTo(28));
    }

    /// <summary>Outside Season 9 realms a pentagram adds nothing, and can't be worn.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NothingOutsideSeasonNineAsync()
    {
        var (attacker, _, definitions) = await CreateAsync(seasonNine: false).ConfigureAwait(false);
        Wear(attacker, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 10)]));
        Assert.That(Pentagram.ElementalDamage(attacker, new Mock<IAttackable>().Object, isPvp: false), Is.Zero);

        var (other, _, _) = await CreateAsync(seasonNine: false).ConfigureAwait(false);
        await AddAsync(other, definitions.Pentagram, FirstBagSlot, PentagramElement.Fire).ConfigureAwait(false);
        Assert.That(await PentagramActions.EquipAsync(other, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Disabled));
    }

    /// <summary>
    /// A pentagram is worn and taken off; an errtel of its element goes into a slot and back into the bag; one of
    /// another element is refused.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WearAttachRemoveAndTakeOffAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        await AddAsync(player, definitions.Pentagram, FirstBagSlot, PentagramElement.Water).ConfigureAwait(false);
        var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Water).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Water, [(0, 2)]));
        var wrong = await AddAsync(player, definitions.Anger, FirstBagSlot + 5, PentagramElement.Fire).ConfigureAwait(false);

        Assert.That(await PentagramActions.EquipAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(Pentagram.Worn(player), Is.Not.Null);
        Assert.That(player.Inventory!.GetItem(FirstBagSlot), Is.Null);

        Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 5), 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.ElementMismatch));
        Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 3), 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(player.Inventory.GetItem((byte)(FirstBagSlot + 3)), Is.Null);
        Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0]!.Options, Is.EqualTo(new[] { (0, (byte)2) }));
        Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 5), 0).ConfigureAwait(false), Is.Not.EqualTo(PentagramActionResult.Ok));

        Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        var back = player.Inventory.Items.Single(i => i.Definition == definitions.Anger && i != wrong);
        Assert.That(Pentagram.ReadErrtel(back).Options, Is.EqualTo(new[] { (0, (byte)2) }));
        Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0], Is.Null);

        Assert.That(await PentagramActions.UnequipAsync(player).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(Pentagram.Worn(player), Is.Null);
        Assert.That(player.Inventory.Items.Count(i => i.Definition == definitions.Pentagram), Is.EqualTo(1));
    }

    /// <summary>K4: an errtel taken out of a pentagram gets a Pentagram origin.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnErrtelTakenOutGetsAPentagramOriginAsync()
    {
        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        try
        {
            var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
            await AddAsync(player, definitions.Pentagram, FirstBagSlot, PentagramElement.Water).ConfigureAwait(false);
            var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Water).ConfigureAwait(false);
            Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Water, [(0, 2)]));
            Assert.That(await PentagramActions.EquipAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 3), 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));

            Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));

            var back = player.Inventory!.Items.Single(i => i.Definition == definitions.Anger);
            Assert.That((await K4Trace.OriginAsync(back).ConfigureAwait(false))?.SourceKind, Is.EqualTo(HNMO.Interfaces.ItemOriginKinds.Pentagram));
        }
        finally
        {
            HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>Taking an errtel out with a full bag changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagKeepsTheErrtelInItsSlotAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(player, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 1)]));
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            await AddAsync(player, filler, (byte)slot, PentagramElement.Undefined).ConfigureAwait(false);
        }

        Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.BagFull));
        Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0], Is.Not.Null);
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == definitions.Anger), Is.Zero);
    }

    /// <summary>When the save of an attach fails, the errtel is back in its bag slot and the pentagram's slot is empty.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedSaveUndoesTheAttachAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(player, PentagramElement.Earth);
        var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Earth).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Earth, [(0, 4)]));
        CashShopActionsTest.SaveFailingContext.Install(player, () => true);

        Assert.That(await PentagramActions.AttachErrtelAsync(player, FirstBagSlot, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.SaveFailed));

        var back = player.Inventory!.GetItem(FirstBagSlot);
        Assert.That(back?.Definition, Is.SameAs(definitions.Anger));
        Assert.That(Pentagram.ReadErrtel(back!).Options, Is.EqualTo(new[] { (0, (byte)4) }));
        Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0], Is.Null);
    }

    /// <summary>Copying an item (as moving it between storages does) keeps its element and errtels.</summary>
    [Test]
    public void ACopyKeepsTheElementAndTheErrtels()
    {
        var pentagram = new BasicModel.Item { PentagramElement = 4 };
        Pentagram.WriteSlots(pentagram, [new ErrtelInfo(221, PentagramElement.Wind, [(0, 7)])]);
        var copy = new BasicModel.Item();
        copy.AssignValues(pentagram);

        Assert.That(copy.PentagramElement, Is.EqualTo(4));
        Assert.That(copy.PentagramErrtels, Is.EqualTo(pentagram.PentagramErrtels));
    }

    /// <summary>Taking an errtel out costs its Zen; with a failed extraction roll it breaks, the Zen is gone.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TakingAnErrtelOutCanBreakItAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var money = player.Money;
        Wear(player, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 9)]), new ErrtelInfo(221, PentagramElement.Fire, [(0, 9)]));

        PentagramActions.NextRandom = max => max - 1; // the highest roll: fails every rate below 100 %
        Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Broken));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == definitions.Anger), Is.Zero);
        Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0], Is.Null);
        Assert.That(player.Money, Is.EqualTo(money - 100_000));

        PentagramActions.NextRandom = _ => 0;
        Assert.That(await PentagramActions.RemoveErrtelAsync(player, 1).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == definitions.Anger), Is.EqualTo(1));
    }

    /// <summary>With a mix NPC set, the mixes need the player next to that NPC; without enough Zen nothing happens.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MixesNeedTheirPlaceAndTheirZenAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true, c => c.PentagramMixNpcNumber = 543).ConfigureAwait(false);
        var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Fire).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Fire, [(0, 0)]));
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.WrongPlace));
        var spawn = new MonsterSpawnArea { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y, Quantity = 1 };
        var npc = new HNMO.GameLogic.NPC.NonPlayerCharacter(spawn, new BasicModel.MonsterDefinition { Number = 543, Designation = "NPC" }, player.CurrentMap!) { Position = player.Position };
        await player.CurrentMap!.AddAsync(npc).ConfigureAwait(false);
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot).ConfigureAwait(false), Is.Not.EqualTo(PentagramActionResult.WrongPlace));

        var (poor, _, poorDefinitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        poor.TryRemoveMoney(poor.Money);
        var poorErrtel = await AddAsync(poor, poorDefinitions.Anger, FirstBagSlot, PentagramElement.Fire).ConfigureAwait(false);
        Pentagram.WriteErrtel(poorErrtel, new ErrtelInfo(221, PentagramElement.Fire, [(0, 0)]));
        Assert.That(await PentagramActions.LevelUpErrtelAsync(poor, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.NotEnoughZen));
        Assert.That(Pentagram.ReadErrtel(poorErrtel).Options, Is.EqualTo(new[] { (0, (byte)0) }));
    }

    /// <summary>A level-up raises the errtel by one and costs the Zen of the new level; a failed one keeps the level.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALevelUpRaisesOrKeepsTheLevelAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Fire).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Fire, [(0, 2)]));
        var money = player.Money;

        PentagramActions.NextRandom = _ => 0;
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(Pentagram.ReadErrtel(errtel).Options, Is.EqualTo(new[] { (0, (byte)3) }));
        Assert.That(player.Money, Is.EqualTo(money - 150_000));

        PentagramActions.NextRandom = max => max - 1;
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Failed));
        Assert.That(Pentagram.ReadErrtel(errtel).Options, Is.EqualTo(new[] { (0, (byte)3) }));
    }

    /// <summary>A rank-up uses a second errtel of the same kind and rank and adds an option of the next rank.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARankUpAddsAnOptionOfTheNextRankAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var first = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(first, new ErrtelInfo(221, PentagramElement.Wind, [(0, 4)]));
        var second = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(second, new ErrtelInfo(221, PentagramElement.Wind, [(0, 0)]));

        PentagramActions.NextRandom = _ => 0;
        Assert.That(await PentagramActions.RankUpErrtelAsync(player, FirstBagSlot, (byte)(FirstBagSlot + 3)).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));

        var options = Pentagram.ReadErrtel(first).Options;
        Assert.That(options, Has.Count.EqualTo(2));
        Assert.That(PentagramData.Option(null, options[1].Index)!.Rank, Is.EqualTo(2));
        Assert.That(player.Inventory!.GetItem((byte)(FirstBagSlot + 3)), Is.Null, "the second errtel is used up");
    }

    /// <summary>
    /// Without a chance of the host, the monsters of the table drop their pentagrams with its chances; the host can turn
    /// it off, and a chance of the host replaces it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MonstersDropTheirPentagramsAsync()
    {
        var (player, _, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var items = player.GameContext.Configuration.Items;
        foreach (var number in Enumerable.Range(200, 12).Where(n => !items.Any(i => i.Group == 12 && i.Number == n)))
        {
            items.Add(new BasicModel.ItemDefinition { Group = 12, Number = (short)number, Width = 3, Height = 3, Durability = 1 });
        }

        var configuration = SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!;
        Dictionary<int, int> Count(short monster)
        {
            // One kill for each possible number of the roll, so the counts are exact.
            var counts = new Dictionary<int, int>();
            for (var roll = 0; roll < 10000; roll++)
            {
                if (PentagramDrops.Roll(player.GameContext, configuration, monster, max => roll % max) is { } drop)
                {
                    Assert.That(drop.PentagramElement, Is.InRange(1, 5));
                    counts[drop.Definition!.Number] = counts.GetValueOrDefault(drop.Definition.Number) + 1;
                }
            }

            return counts;
        }

        Assert.Multiple(() =>
        {
            Assert.That(Count(25), Is.EquivalentTo(new Dictionary<int, int> { [200] = 5000, [201] = 1000 }), "Ice Queen");
            Assert.That(Count(592), Is.EquivalentTo(new Dictionary<int, int> { [203] = 100 }), "Undine");
            Assert.That(Count(608), Is.EquivalentTo(new Dictionary<int, int> { [202] = 50, [203] = 20, [204] = 50, [205] = 20, [206] = 50, [207] = 20 }), "Debenter");
            Assert.That(Count(3), Is.Empty, "another monster");
            Assert.That(PentagramDrops.DropTable.Values.Max(drops => drops.Sum(drop => drop.Chance)), Is.LessThan(10000));
            Assert.That(PentagramDrops.DropTable, Has.Count.EqualTo(28));
        });

        configuration.PentagramDropsOfMonsters = false;
        Assert.That(Count(25), Is.Empty);
        configuration.PentagramDropsOfMonsters = true;
        configuration.PentagramDropChance = 1;
        Assert.That(Count(25).Values.Sum(), Is.EqualTo(1), "the chance of the host replaces the table");
    }

    /// <summary>With a chance set, a pentagram with an element drops from any monster.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DropsAreOffByDefaultAndFollowTheChanceAsync()
    {
        var (player, _, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var configuration = SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!;
        PentagramActions.NextRandom = _ => 0;
        Assert.That(PentagramDrops.Roll(player.GameContext, configuration, 3, PentagramActions.NextRandom), Is.Null);

        configuration.PentagramDropChance = 10;
        var drop = PentagramDrops.Roll(player.GameContext, configuration, 3, PentagramActions.NextRandom);
        Assert.That(Pentagram.IsPentagram(drop?.Definition), Is.True);
        Assert.That(drop!.PentagramElement, Is.InRange(1, 5));

        configuration.PentagramDropChance = 0;
        configuration.ErrtelDropChance = 10;
        var errtel = PentagramDrops.Roll(player.GameContext, configuration, 3, PentagramActions.NextRandom);
        Assert.That(Pentagram.IsErrtel(errtel?.Definition), Is.True);
        Assert.That(Pentagram.ReadErrtel(errtel!).Options, Has.Count.EqualTo(1));
    }

    /// <summary>A pentagram or an errtel which the host switched off doesn't drop.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwitchedOffPiecesDontDropAsync()
    {
        var (player, _, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var configuration = SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!;
        var first = player.GameContext.Configuration.Items.First(Pentagram.IsPentagram);
        first.IsActive = false;
        configuration.PentagramDropChance = 10;
        Assert.That(PentagramDrops.Roll(player.GameContext, configuration, 3, _ => 0)?.Definition, Is.Not.SameAs(first));

        // Monster 611 drops the pentagram 210 with a roll of 100 (208 and 209 come before it with 50 each).
        configuration.PentagramDropChance = 0;
        configuration.PentagramDropsOfMonsters = true;
        var ofTheTable = player.GameContext.Configuration.Items.First(i => i.Group == 12 && i.Number == 210);
        ofTheTable.IsActive = true;
        Assert.That(PentagramDrops.Roll(player.GameContext, configuration, 611, max => 100 % max)?.Definition, Is.SameAs(ofTheTable));
        ofTheTable.IsActive = false;
        Assert.That(PentagramDrops.Roll(player.GameContext, configuration, 611, max => 100 % max), Is.Null);

        configuration.ErrtelDropChance = 10;
        foreach (var errtel in player.GameContext.Configuration.Items.Where(Pentagram.IsErrtel))
        {
            errtel.IsActive = false;
        }

        Assert.That(PentagramDrops.Roll(player.GameContext, configuration, 3, _ => 0), Is.Null);
    }

    /// <summary>Muun monster drops use the host's MuunDropRatePermille in Season 9 only, and stay off when Muun, rate, or season disables them.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MuunMonsterDropRespectsSeasonNineAndRateAsync()
    {
        var (player, _, _) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var plugIn = SeasonNineSystemsPlugIn.Get(player.GameContext)!;
        var configuration = plugIn.Configuration!;
        var spec = SeasonNineSystemsCatalog.Muuns[0];
        var muunDef = new BasicModel.ItemDefinition
        {
            Group = (byte)spec.ItemGroup,
            Number = (short)spec.ItemNumber,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
        };
        player.GameContext.Configuration.Items.Add(muunDef);

        configuration.MuunEnabled = false;
        configuration.MuunDropRatePermille = 10000;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, _ => 0), Is.Null);

        configuration.MuunEnabled = true;
        configuration.MuunDropRatePermille = 0;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, _ => 0), Is.Null);

        // Untouched legacy default (50 without MuunDropRateDefaultCleared) clears to 0 on first read.
        configuration.MuunDropRateDefaultCleared = false;
        configuration.MuunDropRatePermille = 50;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, _ => 0), Is.Null);
        Assert.That(configuration.MuunDropRatePermille, Is.Zero);
        Assert.That(configuration.MuunDropRateDefaultCleared, Is.True);

        // Host explicitly setting 50 (0.5%) after clearing keeps 50.
        configuration.MuunDropRatePermille = 50;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, max => max == 10000 ? 49 : 0)?.Definition, Is.SameAs(muunDef));

        configuration.MuunDropRatePermille = 250;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, max => max == 10000 ? 249 : 0)?.Definition, Is.SameAs(muunDef));
        Assert.That(plugIn.RollMuunDrop(player.GameContext, max => max == 10000 ? 250 : 0), Is.Null);

        plugIn.IsSeasonNineRealm = () => false;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, _ => 0), Is.Null);
        plugIn.IsSeasonNineRealm = () => true;
        Assert.That(plugIn.RollMuunDrop(player.GameContext, _ => 0)?.Definition, Is.SameAs(muunDef));
    }

    /// <summary>The admin's tables replace the built-in ones: an option's values and a monster's element.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheAdminTablesReplaceTheDefaultsAsync()
    {
        var (attacker, _, _) = await CreateAsync(seasonNine: true, c =>
        {
            c.ErrtelOptions = [new ErrtelOptionSetting { Index = 0, ErrtelNumber = 221, Rank = 1, Rate = 1, ValueLv0 = 100, ValueLv5 = 200, ValueLv10 = 300, Name = "Elemental Dmg +%d" }];
            c.MonsterElements = [new PentagramMonsterElement { MonsterNumber = 7, Element = PentagramElement.Darkness }];
        }).ConfigureAwait(false);
        var configuration = SeasonNineSystemsPlugIn.Get(attacker.GameContext)!.Configuration!;
        Assert.That(Pentagram.OptionValue(configuration, 0, 5), Is.EqualTo(200));
        Assert.That(PentagramData.MonsterElement(configuration, 7), Is.EqualTo(PentagramElement.Darkness));
        Assert.That(PentagramData.MonsterElement(configuration, 8), Is.EqualTo(PentagramElement.Undefined));

        Wear(attacker, PentagramElement.Fire, new ErrtelInfo(221, PentagramElement.Fire, [(0, 0)]));
        Assert.That(Pentagram.ElementalDamage(attacker, new Mock<IAttackable>().Object, isPvp: false), Is.EqualTo(100));
    }

    /// <summary>The state the web client gets names the worn pentagram, its slots and the bag's errtels.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStateNamesTheWornPentagramAndTheBagAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        Wear(player, PentagramElement.Earth, new ErrtelInfo(221, PentagramElement.Earth, [(0, 5)]));
        var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Earth).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Earth, [(0, 1)]));

        using var json = JsonDocument.Parse(PentagramStateWriter.Write(player, PentagramActionResult.Ok));
        var root = json.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(root.GetProperty("worn").GetProperty("element").GetInt32(), Is.EqualTo(3));
            Assert.That(root.GetProperty("worn").GetProperty("errtels")[0].GetProperty("options")[0].GetProperty("value").GetInt32(), Is.EqualTo(65));
            Assert.That(root.GetProperty("items")[0].GetProperty("slot").GetInt32(), Is.EqualTo(FirstBagSlot));
            Assert.That(root.GetProperty("result").GetString(), Is.EqualTo("Ok"));
        });

        var (s6, _, _) = await CreateAsync(seasonNine: false).ConfigureAwait(false);
        Assert.That(PentagramStateWriter.Write(s6), Is.EqualTo(PentagramStateWriter.DisabledState));
    }

    /// <summary>The Zen and chance of a level-up, a rank-up and an extraction come from one place and match the defaults.</summary>
    [Test]
    public void TheSharedTermsMatchTheDefaults()
    {
        var anger8 = new ErrtelInfo(221, PentagramElement.Fire, [(0, 8)]);
        var levelUp = PentagramData.LevelUpTerms(null, FirstBagSlot, anger8)!.Value;
        Assert.That((levelUp.Zen, levelUp.SuccessRate), Is.EqualTo((450_000, 5000)), "+8 to +9");
        var extract = PentagramData.ExtractTerms(null, 0, anger8);
        Assert.That((extract.Zen, extract.SuccessRate), Is.EqualTo((100_000, 9000)), "rank 1, +8");
        var rankUp = PentagramData.RankUpTerms(null, FirstBagSlot, anger8, FirstBagSlot + 1, anger8)!.Value;
        Assert.That((rankUp.Zen, rankUp.SuccessRate), Is.EqualTo((1_000_000, 6000)));
        Assert.That(PentagramData.LevelUpTerms(null, FirstBagSlot, new ErrtelInfo(221, PentagramElement.Fire, [(0, 10)])), Is.Null, "the highest level");

        var otherSlot = PentagramData.LevelUpTerms(null, FirstBagSlot + 1, anger8)!.Value;
        Assert.That(otherSlot.Token, Is.Not.EqualTo(levelUp.Token), "the token names what is acted on");
    }

    /// <summary>The state gives the terms of each action the window offers, from the real configuration.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStateCarriesTheTermsOfEachActionAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true, c =>
        {
            c.ErrtelRankUpZen = 2_000_000;
            c.ErrtelRankUpRatePct = 35;
            c.ErrtelExtractZen = 70_000;
        }).ConfigureAwait(false);
        var configuration = SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!;
        Wear(player, PentagramElement.Wind, new ErrtelInfo(221, PentagramElement.Wind, [(0, 8)]));
        var first = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(first, new ErrtelInfo(221, PentagramElement.Wind, [(0, 8)]));
        var second = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(second, new ErrtelInfo(221, PentagramElement.Wind, [(0, 1)]));
        var other = await AddAsync(player, definitions.Blessing, FirstBagSlot + 6, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(other, new ErrtelInfo(231, PentagramElement.Wind, [(0, 10)]));

        using var json = JsonDocument.Parse(PentagramStateWriter.Write(player));
        var root = json.RootElement;
        var firstEntry = root.GetProperty("items").EnumerateArray().First(i => i.GetProperty("slot").GetInt32() == FirstBagSlot);
        var levelUp = firstEntry.GetProperty("levelUp");
        var rankUp = firstEntry.GetProperty("rankUp");
        var extract = root.GetProperty("worn").GetProperty("extract")[0];
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("details").GetInt32(), Is.EqualTo(1));
            Assert.That(levelUp.GetProperty("zen").GetInt32(), Is.EqualTo(450_000));
            Assert.That(levelUp.GetProperty("successRate").GetInt32(), Is.EqualTo(5000));
            Assert.That(levelUp.GetProperty("toLevel").GetInt32(), Is.EqualTo(9));
            Assert.That(rankUp.GetProperty("zen").GetInt32(), Is.EqualTo(2_000_000), "the admin's setting, not a constant");
            Assert.That(rankUp.GetProperty("successRate").GetInt32(), Is.EqualTo(3500));
            Assert.That(rankUp.GetProperty("partnerSlot").GetInt32(), Is.EqualTo(FirstBagSlot + 3));
            Assert.That(rankUp.GetProperty("toRank").GetInt32(), Is.EqualTo(2));
            Assert.That(extract.GetProperty("slot").GetInt32(), Is.Zero);
            Assert.That(extract.GetProperty("zen").GetInt32(), Is.EqualTo(70_000));
            Assert.That(extract.GetProperty("successRate").GetInt32(), Is.EqualTo(PentagramData.ExtractionRate(configuration, 1, 8)));
            var maxed = root.GetProperty("items").EnumerateArray().First(i => i.GetProperty("slot").GetInt32() == FirstBagSlot + 6);
            Assert.That(maxed.GetProperty("levelUp").ValueKind, Is.EqualTo(JsonValueKind.Null), "at its highest level");
            Assert.That(maxed.GetProperty("rankUp").ValueKind, Is.EqualTo(JsonValueKind.Null), "no partner");
        });

        // What the state shows is exactly what the action checks.
        PentagramActions.NextRandom = _ => 0;
        var money = player.Money;
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot, levelUp.GetProperty("terms").GetUInt32()).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(player.Money, Is.EqualTo(money - 450_000));
    }

    /// <summary>A changed setting or a moved item refuses the confirmation and takes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AChangedConfigurationOrMovedItemRefusesTheConfirmationAsync()
    {
        var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
        var configuration = SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!;
        Wear(player, PentagramElement.Wind, new ErrtelInfo(221, PentagramElement.Wind, [(0, 8)]));
        var first = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(first, new ErrtelInfo(221, PentagramElement.Wind, [(0, 2)]));
        var second = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Wind).ConfigureAwait(false);
        Pentagram.WriteErrtel(second, new ErrtelInfo(221, PentagramElement.Wind, [(0, 0)]));

        uint Token(string entry)
        {
            using var json = JsonDocument.Parse(PentagramStateWriter.Write(player));
            var root = json.RootElement;
            return entry == "extract"
                ? root.GetProperty("worn").GetProperty("extract")[0].GetProperty("terms").GetUInt32()
                : root.GetProperty("items").EnumerateArray().First(i => i.GetProperty("slot").GetInt32() == FirstBagSlot).GetProperty(entry).GetProperty("terms").GetUInt32();
        }

        var levelUp = Token("levelUp");
        var rankUp = Token("rankUp");
        var extract = Token("extract");
        var money = player.Money;
        PentagramActions.NextRandom = _ => 0;

        // The admin changes the Zen, the rate and the place after the window was opened.
        configuration.ErrtelLevelUpZenPerLevel += 1;
        configuration.ErrtelRankUpZen += 1;
        configuration.ErrtelExtractZen += 1;
        {
            Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot, levelUp).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged));
            Assert.That(await PentagramActions.RankUpErrtelAsync(player, FirstBagSlot, FirstBagSlot + 3, rankUp).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged));
            Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0, extract).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged));
            Assert.That(player.Money, Is.EqualTo(money));
            Assert.That(Pentagram.ReadErrtel(first).Options, Is.EqualTo(new[] { (0, (byte)2) }));
            Assert.That(player.Inventory!.GetItem(FirstBagSlot + 3), Is.Not.Null, "the second errtel is kept");
            Assert.That(Pentagram.ReadSlots(Pentagram.Worn(player)!)[0], Is.Not.Null);
        }

        // The new terms, shown again, are accepted; the old ones stay refused after another item takes the slot.
        configuration.ErrtelLevelUpZenPerLevel -= 1;
        configuration.ErrtelRankUpZen -= 1;
        configuration.ErrtelExtractZen -= 1;
        Assert.That(Token("rankUp"), Is.EqualTo(rankUp), "back to the same terms, the same token");
        Pentagram.WriteErrtel(second, new ErrtelInfo(221, PentagramElement.Wind, [(0, 3)]));
        Assert.That(await PentagramActions.RankUpErrtelAsync(player, FirstBagSlot, FirstBagSlot + 3, rankUp).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged), "another second errtel");
        Pentagram.WriteErrtel(first, new ErrtelInfo(221, PentagramElement.Wind, [(0, 5)]));
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot, levelUp).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged), "another errtel in the slot");
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, FirstBagSlot, Token("levelUp")).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(player.Money, Is.EqualTo(money - PentagramData.LevelUpZen(configuration, 5)));
    }

    /// <summary>
    /// K3: a bound errtel put into a pentagram makes the pentagram bound, and the errtel taken out again is bound; an
    /// unbound errtel leaves both free.
    /// </summary>
    /// <param name="bound">Whether the errtel is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundErrtelBindsThePentagramAndComesOutBoundAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
            await AddAsync(player, definitions.Pentagram, FirstBagSlot, PentagramElement.Water).ConfigureAwait(false);
            var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Water).ConfigureAwait(false);
            Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Water, [(0, 2)]));
            if (bound)
            {
                BindForTest(errtel);
            }

            Assert.That(await PentagramActions.EquipAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 3), 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(Pentagram.Worn(player)!.Serial), Is.EqualTo(bound), "the pentagram");

            PentagramActions.NextRandom = _ => 0;
            Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            var back = player.Inventory!.Items.Single(i => i.Definition == definitions.Anger);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(back.Serial), Is.EqualTo(bound), "the errtel taken out");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026, only the bound part is bound): an errtel keeps its own status. A free errtel put
    /// into a bound pentagram comes out free; the pentagram stays bound.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFreeErrtelComesOutOfABoundPentagramFreeAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
            var pentagram = await AddAsync(player, definitions.Pentagram, FirstBagSlot, PentagramElement.Water).ConfigureAwait(false);
            BindForTest(pentagram);
            var errtel = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Water).ConfigureAwait(false);
            Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Water, [(0, 2)]));

            Assert.That(await PentagramActions.EquipAsync(player, FirstBagSlot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(await PentagramActions.AttachErrtelAsync(player, (byte)(FirstBagSlot + 3), 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            PentagramActions.NextRandom = _ => 0;
            Assert.That(await PentagramActions.RemoveErrtelAsync(player, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));

            var back = player.Inventory!.Items.Single(i => i.Definition == definitions.Anger);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(back.Serial), Is.False, "the errtel keeps its own status");
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(Pentagram.Worn(player)!.Serial), Is.True, "the pentagram stays bound");
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>K3: a bound second errtel used in a rank-up binds the ranked-up errtel; an unbound one doesn't.</summary>
    /// <param name="bound">Whether the second errtel is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundSecondErrtelBindsTheRankedUpErrtelAsync(bool bound)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            var (player, _, definitions) = await CreateAsync(seasonNine: true).ConfigureAwait(false);
            var first = await AddAsync(player, definitions.Anger, FirstBagSlot, PentagramElement.Wind).ConfigureAwait(false);
            Pentagram.WriteErrtel(first, new ErrtelInfo(221, PentagramElement.Wind, [(0, 4)]));
            var second = await AddAsync(player, definitions.Anger, FirstBagSlot + 3, PentagramElement.Wind).ConfigureAwait(false);
            Pentagram.WriteErrtel(second, new ErrtelInfo(221, PentagramElement.Wind, [(0, 0)]));
            if (bound)
            {
                BindForTest(second);
            }

            PentagramActions.NextRandom = _ => 0;
            Assert.That(await PentagramActions.RankUpErrtelAsync(player, FirstBagSlot, (byte)(FirstBagSlot + 3)).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(first.Serial), Is.EqualTo(bound));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    internal static void BindForTest(Item item)
        => HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));

    private static void Wear(Player player, PentagramElement element, params ErrtelInfo[] errtels)
    {
        var inventory = player.SelectedCharacter!.Inventory!;
        foreach (var old in inventory.Items.Where(i => i.ItemSlot == InventoryConstants.PentagramSlot).ToList())
        {
            inventory.Items.Remove(old);
        }

        var definition = player.GameContext.Configuration.Items.First(d => d.Group == 12 && d.Number == 210);
        var pentagram = new BasicModel.Item { Definition = definition, ItemSlot = InventoryConstants.PentagramSlot, Durability = 1, PentagramElement = (byte)element };
        Pentagram.WriteSlots(pentagram, errtels);
        inventory.Items.Add(pentagram);
    }

    internal static async Task<Item> AddAsync(Player player, ItemDefinition definition, int slot, PentagramElement element)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        item.PentagramElement = (byte)element;
        Assert.That(await player.Inventory!.AddItemAsync((byte)slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    // The tests of this class are about the actions without materials; PentagramMaterialsTests covers them.
    internal static async Task<(Player Attacker, Player Defender, (ItemDefinition Pentagram, ItemDefinition Anger, ItemDefinition Blessing) Definitions)> CreateAsync(bool seasonNine, Action<SeasonNineSystemsConfiguration>? tweak = null)
    {
        var settings = new SeasonNineSystemsConfiguration { Enabled = true, PentagramEnabled = true, PentagramMaterialsEnabled = false };
        tweak?.Invoke(settings);
        var configuration = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(settings),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([configuration]);
        SeasonNineSystemsPlugIn.Get(gameContext)!.IsSeasonNineRealm = () => seasonNine;
        var pentagram = new BasicModel.ItemDefinition { Group = 12, Number = 210, Width = 3, Height = 3, Durability = 1 };
        var anger = new BasicModel.ItemDefinition { Group = 12, Number = 221, Width = 2, Height = 2, Durability = 1 };
        var blessing = new BasicModel.ItemDefinition { Group = 12, Number = 231, Width = 2, Height = 2, Durability = 1 };
        gameContext.Configuration.Items.Add(pentagram);
        gameContext.Configuration.Items.Add(anger);
        gameContext.Configuration.Items.Add(blessing);
        var attacker = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var defender = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var characterClass = new BasicModel.CharacterClass { Number = 0 };
        attacker.SelectedCharacter!.CharacterClass = characterClass;
        defender.SelectedCharacter!.CharacterClass = characterClass;
        pentagram.QualifiedCharacters.Add(characterClass);
        foreach (var player in new[] { attacker, defender })
        {
            player.TryAddMoney(10_000_000);
            player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        }

        return (attacker, defender, (pentagram, anger, blessing));
    }
}
