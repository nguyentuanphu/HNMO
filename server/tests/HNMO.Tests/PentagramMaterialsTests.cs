// <copyright file="PentagramMaterialsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The materials of the pentagram system: which monsters drop them, the 18 mixes at the mix NPC, and what a level-up and a
/// rank-up of an errtel take. For each action: what is taken, what is given, and what stays when it's refused or not saved.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PentagramMaterialsTests
{
    private const byte Slot = PentagramTests.FirstBagSlot;
    private const int Money = 10_000_000;

    private Func<int, int> _random = null!;
    private Func<bool> _isSeasonNine = null!;

    /// <summary>Keeps the random source and forgets the bound items of other tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._random = PentagramActions.NextRandom;
        this._isSeasonNine = ElementMasterTalkPlugIn.IsSeasonNineRealm;
        ElementMasterTalkPlugIn.IsSeasonNineRealm = () => true;
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Puts both back.</summary>
    [TearDown]
    public void TearDown()
    {
        PentagramActions.NextRandom = this._random;
        ElementMasterTalkPlugIn.IsSeasonNineRealm = this._isSeasonNine;
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>The 18 mixes take and give what the table of the season says.</summary>
    [Test]
    public void TheMixesAreComplete()
    {
        var mixes = PentagramMixes.Mixes(null);
        Assert.That(mixes.Select(m => (int)m.Number), Is.EqualTo(Enumerable.Range(1, 18)));
        Assert.Multiple(() =>
        {
            Assert.That(mixes.Select(m => m.Zen), Is.All.EqualTo(100_000));
            Assert.That(mixes.Select(m => m.SuccessRate), Is.EqualTo(new[] { 8000, 6000 }.Concat(Enumerable.Repeat(5000, 16))));
            Assert.That(mixes.Select(m => m.Results.Sum(r => r.Chance)), Is.All.EqualTo(10000));
            Assert.That(Text(mixes[0]), Is.EqualTo("0: 12/148x1 12/15x1 > 145:10000"));
            Assert.That(Text(mixes[1]), Is.EqualTo("0: 12/149x1 12/15x1 > 147:10000"));
            Assert.That(Text(mixes[2]), Is.EqualTo("0: 12/145x1 12/147x1 14/13x1 > 221:4000 231:3000 241:2000 251:1000"));
            for (var i = 3; i < 18; i++)
            {
                Assert.That(Text(mixes[i]), Is.EqualTo($"{197 + i}: 14/42x1 > 144:5000 145:1500 146:2500 147:500 150:500"));
            }
        });

        static string Text(PentagramMixSetting mix)
            => $"{mix.PentagramNumber}: {string.Join(' ', mix.Materials.Select(m => $"{m.Group}/{m.Number}x{m.Count}"))} > {string.Join(' ', mix.Results.Select(r => $"{r.Number}:{r.Chance}"))}";
    }

    /// <summary>Each material of a monster drops with its own chance, next to the pentagram.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MonstersDropMaterialsAsync()
    {
        var (player, configuration) = await CreateAsync().ConfigureAwait(false);
        Dictionary<int, int> Count(short monster)
        {
            // One kill for each possible number of the roll, so the counts are exact.
            var counts = new Dictionary<int, int>();
            for (var roll = 0; roll < 10000; roll++)
            {
                foreach (var drop in PentagramDrops.RollAll(player.GameContext, configuration, monster, max => roll % max))
                {
                    counts[drop.Definition!.Number] = counts.GetValueOrDefault(drop.Definition.Number) + 1;
                }
            }

            return counts;
        }

        Assert.Multiple(() =>
        {
            Assert.That(Count(586), Is.EquivalentTo(new Dictionary<int, int> { [144] = 5000, [146] = 2500, [150] = 500, [200] = 1000, [201] = 1000 }));
            Assert.That(Count(592), Is.EquivalentTo(new Dictionary<int, int> { [145] = 5000, [147] = 2500, [151] = 300, [144] = 10000, [146] = 5000, [203] = 100 }));
            Assert.That(Count(670), Is.EquivalentTo(new Dictionary<int, int> { [144] = 5000, [146] = 2500, [150] = 500, [203] = 20, [205] = 20, [207] = 20 }));
            Assert.That(Count(25), Is.EquivalentTo(new Dictionary<int, int> { [200] = 5000, [201] = 1000 }), "a boss without materials");
            Assert.That(Count(3), Is.Empty);
        });

        configuration.PentagramMaterialsEnabled = false;
        Assert.That(Count(586), Is.EquivalentTo(new Dictionary<int, int> { [200] = 1000, [201] = 1000 }), "off: only the pentagrams");
        configuration.PentagramMaterialsEnabled = true;
        configuration.PentagramMaterialDrops = [new PentagramMaterialDropSetting { MonsterNumber = 3, ItemNumber = 151, Chance = 7 }];
        Assert.That(Count(3), Is.EquivalentTo(new Dictionary<int, int> { [151] = 7 }), "the table of the host");
    }

    /// <summary>A mix takes its materials (the right pieces of a stack) and the Zen, and gives one of its results.</summary>
    /// <param name="roll">The part of the full range each roll gives.</param>
    /// <param name="expected">The item which comes out.</param>
    /// <returns>A task.</returns>
    [TestCase(0.0, 221)]
    [TestCase(0.41, 231)]
    public async Task AMixGivesOneOfItsResultsAsync(double roll, int expected)
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddAsync(player, 12, 145, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 147, 1).ConfigureAwait(false);
        var bless = await AddAsync(player, 14, 13, 2, pieces: 3).ConfigureAwait(false);

        PentagramActions.NextRandom = max => (int)(max * roll);
        Assert.That(await PentagramActions.MixAsync(player, 3, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));

        var created = player.Inventory!.Items.Single(i => i.Definition!.Number is >= 221 and <= 261 && i.Definition.Group == 12);
        Assert.Multiple(() =>
        {
            Assert.That(created.Definition!.Number, Is.EqualTo(expected));
            Assert.That(Pentagram.ReadErrtel(created).Element, Is.Not.EqualTo(default(PentagramElement)));
            Assert.That(Pentagram.ReadErrtel(created).Options, Has.Count.EqualTo(1));
            Assert.That(Count(player, 12, 145) + Count(player, 12, 147), Is.Zero);
            Assert.That(bless.Durability, Is.EqualTo(2), "one of the three");
            Assert.That(player.Money, Is.EqualTo(Money - 100_000));
        });
    }

    /// <summary>A failed mix takes everything and gives nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFailedMixTakesTheMaterialsAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddAsync(player, 12, 148, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 15, 1).ConfigureAwait(false);

        PentagramActions.NextRandom = max => max - 1;
        Assert.That(await PentagramActions.MixAsync(player, 1, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Failed));
        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(player.Money, Is.EqualTo(Money - 100_000));
    }

    /// <summary>A pentagram is used up with a Jewel of Harmony; one which holds errtels is refused, and so is a wrong one.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APentagramIsUsedUpUnlessItHoldsErrtelsAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        var pentagram = await AddAsync(player, 12, 203, 0).ConfigureAwait(false);
        await AddAsync(player, 14, 42, 6).ConfigureAwait(false);
        Pentagram.WriteSlots(pentagram, [new ErrtelInfo(221, PentagramElement.Fire, [(0, 4)])]);
        PentagramActions.NextRandom = _ => 0;

        Assert.That(await PentagramActions.MixAsync(player, 7, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.ErrtelsInside));
        Assert.That(await PentagramActions.MixAsync(player, 8, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.InvalidItem), "the mix of another pentagram");
        Assert.That(await PentagramActions.MixAsync(player, 7, Slot + 6).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.InvalidItem), "not a pentagram");
        Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(2));
        Assert.That(player.Money, Is.EqualTo(Money));

        Pentagram.WriteSlots(pentagram, []);
        Assert.That(await PentagramActions.MixAsync(player, 7, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(player.Inventory.Items.Select(i => i.Definition!.Number), Is.EqualTo(new[] { 144 }));
    }

    /// <summary>Without the NPC, a material, the Zen, room in the bag, or with an open trade, a mix changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARefusedMixTakesNothingAsync()
    {
        var (player, configuration) = await CreateAsync().ConfigureAwait(false);
        await AddAsync(player, 12, 145, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 147, 1).ConfigureAwait(false);
        PentagramActions.NextRandom = _ => 0;
        async Task RefusedAsync(PentagramActionResult reason, byte mix = 3)
        {
            var before = player.Inventory!.Items.Select(i => (i, i.ItemSlot, i.Durability)).ToList();
            var money = player.Money;
            Assert.That(await PentagramActions.MixAsync(player, mix, 0).ConfigureAwait(false), Is.EqualTo(reason));
            Assert.That(player.Inventory.Items.Select(i => (i, i.ItemSlot, i.Durability)), Is.EquivalentTo(before));
            Assert.That(player.Money, Is.EqualTo(money));
        }

        await RefusedAsync(PentagramActionResult.WrongPlace).ConfigureAwait(false);
        AddNpc(player, 582);
        await RefusedAsync(PentagramActionResult.MissingMaterials).ConfigureAwait(false);
        await RefusedAsync(PentagramActionResult.InvalidItem, mix: 19).ConfigureAwait(false);
        var bless = await AddAsync(player, 14, 13, 2).ConfigureAwait(false);

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        await RefusedAsync(PentagramActionResult.Busy).ConfigureAwait(false);
        player.BackupInventory = null;

        configuration.PentagramMaterialsEnabled = false;
        await RefusedAsync(PentagramActionResult.Disabled).ConfigureAwait(false);
        configuration.PentagramMaterialsEnabled = true;

        // The bag is full except of the places of the three materials: an errtel of 2x2 has no room.
        for (var slot = 3; slot < 64; slot++)
        {
            await AddAsync(player, 14, 42, slot).ConfigureAwait(false);
        }

        await RefusedAsync(PentagramActionResult.BagFull).ConfigureAwait(false);
        Assert.That(bless.ItemSlot, Is.EqualTo(Slot + 2));
        player.TryRemoveMoney(player.Money - 99_999);
        await RefusedAsync(PentagramActionResult.NotEnoughZen).ConfigureAwait(false);
    }

    /// <summary>When a mix, a level-up or a rank-up can't be saved, everything is as before.</summary>
    /// <param name="action">The action.</param>
    /// <returns>A task.</returns>
    [TestCase("mix")]
    [TestCase("level")]
    [TestCase("rank")]
    public async Task AFailedSaveGivesEverythingBackAsync(string action)
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        var errtel = await AddErrtelAsync(player, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 145, 2).ConfigureAwait(false);
        await AddAsync(player, 12, 147, 3).ConfigureAwait(false);
        await AddAsync(player, 14, 13, 4, pieces: 4).ConfigureAwait(false);
        await AddAsync(player, 14, 14, 5).ConfigureAwait(false);
        await AddAsync(player, 12, 150, 6).ConfigureAwait(false);
        await AddAsync(player, 12, 151, 20).ConfigureAwait(false);
        var before = player.Inventory!.Items.Select(i => (i, i.ItemSlot, i.Durability)).ToList();
        CashShopActionsTest.SaveFailingContext.Install(player, () => true);
        PentagramActions.NextRandom = _ => 0;

        var result = action switch
        {
            "mix" => await PentagramActions.MixAsync(player, 3, 0).ConfigureAwait(false),
            "level" => await PentagramActions.LevelUpErrtelAsync(player, Slot).ConfigureAwait(false),
            _ => await PentagramActions.RankUpErrtelAsync(player, Slot, 0).ConfigureAwait(false),
        };

        Assert.That(result, Is.EqualTo(PentagramActionResult.SaveFailed));
        Assert.That(player.Inventory.Items.Select(i => (i, i.ItemSlot, i.Durability)), Is.EquivalentTo(before));
        Assert.That(Pentagram.ReadErrtel(errtel).Options, Is.EqualTo(new[] { (0, (byte)2) }));
        Assert.That(player.Money, Is.EqualTo(Money));
    }

    /// <summary>A level-up takes one frame and one Bless, whether it works or not.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ALevelUpTakesItsMaterialsAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        var errtel = await AddErrtelAsync(player, 0).ConfigureAwait(false);
        PentagramActions.NextRandom = _ => 0;
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.MissingMaterials));
        Assert.That(player.Money, Is.EqualTo(Money));

        await AddAsync(player, 12, 150, 2, pieces: 3).ConfigureAwait(false);
        await AddAsync(player, 14, 13, 4, pieces: 2).ConfigureAwait(false);
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        Assert.That(Pentagram.ReadErrtel(errtel).Options, Is.EqualTo(new[] { (0, (byte)3) }));
        Assert.That((Count(player, 12, 150), Count(player, 14, 13), player.Money), Is.EqualTo((2, 1, Money - 150_000)));

        PentagramActions.NextRandom = max => max - 1;
        Assert.That(await PentagramActions.LevelUpErrtelAsync(player, Slot).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Failed));
        Assert.That(Pentagram.ReadErrtel(errtel).Options, Is.EqualTo(new[] { (0, (byte)3) }));
        Assert.That((Count(player, 12, 150), Count(player, 14, 13)), Is.EqualTo((1, 0)));
    }

    /// <summary>Each rank takes one more of each material and its own Zen, and needs no second errtel.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARankUpTakesItsMaterialsAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        var errtel = await AddErrtelAsync(player, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 151, 2, pieces: 20).ConfigureAwait(false);
        await AddAsync(player, 14, 13, 4, pieces: 20).ConfigureAwait(false);
        await AddAsync(player, 14, 14, 5, pieces: 20).ConfigureAwait(false);
        PentagramActions.NextRandom = _ => 0;

        var left = 20;
        var money = Money;
        foreach (var (rank, zen) in new[] { (2, 100_000), (3, 100_000), (4, 150_000), (5, 200_000) })
        {
            Assert.That(await PentagramActions.RankUpErrtelAsync(player, Slot, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
            left -= rank - 1;
            money -= zen;
            Assert.That(Pentagram.ReadErrtel(errtel).Options, Has.Count.EqualTo(rank));
            Assert.That((Count(player, 12, 151), Count(player, 14, 13), Count(player, 14, 14), player.Money), Is.EqualTo((left, left, left, money)), $"rank {rank}");
        }

        Assert.That(Pentagram.ReadErrtel(errtel).Options.Select(o => (int)PentagramData.Option(null, o.Index)!.Rank), Is.Unique, "one option for each place");
        Assert.That(await PentagramActions.RankUpErrtelAsync(player, Slot, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.MaximumReached));
    }

    /// <summary>The new option opens a place by the chances of the rank; a taken place doesn't count.</summary>
    [Test]
    public void ARankOpensAPlaceByItsChances()
    {
        int[] Chances(params int[] indexes)
        {
            var info = new ErrtelInfo(221, PentagramElement.Fire, indexes.Select(i => (i, (byte)0)).ToList());
            var result = new int[4];
            foreach (var (chance, options) in PentagramData.RankUpCandidates(null, info))
            {
                Assert.That(options.Select(o => o.Rank).Distinct().Count(), Is.EqualTo(1));
                result[options[0].Rank - 2] = chance;
            }

            return result;
        }

        int OptionOf(int place) => PentagramData.Options(null).First(o => o.ErrtelNumber == 221 && o.Rank == place).Index;
        Assert.Multiple(() =>
        {
            Assert.That(Chances(OptionOf(1)), Is.EqualTo(new[] { 7000, 3000, 0, 0 }));
            Assert.That(Chances(OptionOf(1), OptionOf(3)), Is.EqualTo(new[] { 5000, 0, 0, 0 }));
            Assert.That(Chances(OptionOf(1), OptionOf(3), OptionOf(2)), Is.EqualTo(new[] { 0, 0, 2000, 2000 }));
            Assert.That(Chances(OptionOf(1), OptionOf(3), OptionOf(2), OptionOf(5)), Is.EqualTo(new[] { 0, 0, 3000, 0 }));
        });
    }

    /// <summary>A Zen or a chance which the host set for all ranks counts before the table.</summary>
    [Test]
    public void TheHostsPriceOfARankIsKept()
    {
        var step = PentagramMixes.RankUpTo(new SeasonNineSystemsConfiguration { ErrtelRankUpZen = 5, ErrtelRankUpRatePct = 90 }, 4)!;
        Assert.That((step.Zen, step.SuccessRatePct, step.Materials[0].Count), Is.EqualTo((5, 90, 3)));
        Assert.That(PentagramMixes.RankUpTo(new SeasonNineSystemsConfiguration(), 4)!.Zen, Is.EqualTo(150_000));
        Assert.That(PentagramMixes.RankUpTo(new SeasonNineSystemsConfiguration { PentagramMaterialsEnabled = false }, 4), Is.Null);
    }

    /// <summary>K3: a bound material makes the result bound; free ones are taken first.</summary>
    /// <param name="hasFreeOne">Whether a free piece is there as well.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ABoundMaterialBindsTheResultAsync(bool hasFreeOne)
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddAsync(player, 12, 148, 0).ConfigureAwait(false);
        PentagramTests.BindForTest(await AddAsync(player, 12, 15, 1).ConfigureAwait(false));
        if (hasFreeOne)
        {
            await AddAsync(player, 12, 15, 2).ConfigureAwait(false);
        }

        PentagramActions.NextRandom = _ => 0;
        Assert.That(await PentagramActions.MixAsync(player, 1, 0).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
        var created = player.Inventory!.Items.Single(i => i.Definition!.Number == 145);
        Assert.That(GiftItemRegistry.IsBound(created.Serial), Is.EqualTo(!hasFreeOne));
    }

    /// <summary>A click at Adniel makes bunches of full stacks and opens the window; what is no full stack stays.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AClickAtTheNpcPacksFragmentsAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddAsync(player, 12, 144, 0, pieces: 5).ConfigureAwait(false);
        await AddAsync(player, 12, 144, 1, pieces: 4).ConfigureAwait(false);
        await AddAsync(player, 12, 146, 2, pieces: 5).ConfigureAwait(false);
        string? json = null;
        Moq.Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IHnmoPentagramViewPlugIn>()!)
            .Setup(p => p.ShowPentagramAsync(Moq.It.IsAny<string>())).Callback((string j) => json = j).Returns(ValueTask.CompletedTask);

        var args = new NpcTalkEventArgs();
        await new ElementMasterTalkPlugIn().PlayerTalksToNpcAsync(player, Npc(player, 1), args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.False, "another NPC");
        await new ElementMasterTalkPlugIn().PlayerTalksToNpcAsync(player, Npc(player, 582), args).ConfigureAwait(false);

        Assert.That(args.HasBeenHandled, Is.True);
        Assert.That((Count(player, 12, 144), Count(player, 12, 146), Count(player, 12, 148), Count(player, 12, 149)), Is.EqualTo((4, 0, 1, 1)));
        using var state = JsonDocument.Parse(json!);
        Assert.That(state.RootElement.GetProperty("open").GetBoolean(), Is.True);
        Assert.That(player.Money, Is.EqualTo(Money));
    }

    /// <summary>Fragments stay when the bunch can't be saved.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FragmentsStayWhenTheBunchIsNotSavedAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddAsync(player, 12, 144, 0, pieces: 5).ConfigureAwait(false);
        CashShopActionsTest.SaveFailingContext.Install(player, () => true);

        Assert.That(await PentagramActions.PackFragmentsAsync(player).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.SaveFailed));
        Assert.That((Count(player, 12, 144), player.Inventory!.Items.Count()), Is.EqualTo((5, 1)));
    }

    /// <summary>The state names what each action needs and what is there, and its terms are the ones the action checks.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheStateNamesTheMaterialsAsync()
    {
        var (player, configuration) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        await AddErrtelAsync(player, 0).ConfigureAwait(false);
        await AddAsync(player, 12, 203, 2).ConfigureAwait(false);
        await AddAsync(player, 14, 42, 7, pieces: 3).ConfigureAwait(false);
        await AddAsync(player, 12, 150, 23).ConfigureAwait(false);

        using var json = JsonDocument.Parse(PentagramStateWriter.Write(player));
        var entry = json.RootElement.GetProperty("items").EnumerateArray().First(i => i.GetProperty("slot").GetInt32() == Slot);
        static string Text(JsonElement action)
            => string.Join(' ', action.GetProperty("materials").EnumerateArray().Select(m => $"{m.GetProperty("group").GetInt32()}/{m.GetProperty("number").GetInt32()}:{m.GetProperty("have").GetInt32()}/{m.GetProperty("need").GetInt32()}"));
        var mixes = json.RootElement.GetProperty("mixes").EnumerateArray().ToList();
        var ofPentagram = mixes.Single(m => m.GetProperty("mix").GetInt32() == 7);
        Assert.Multiple(() =>
        {
            Assert.That(Text(entry.GetProperty("levelUp")), Is.EqualTo("12/150:1/1 14/13:0/1"));
            Assert.That(Text(entry.GetProperty("rankUp")), Is.EqualTo("12/151:0/1 14/13:0/1 14/14:0/1"));
            Assert.That(entry.GetProperty("rankUp").GetProperty("successRate").GetInt32(), Is.EqualTo(5000));
            Assert.That(mixes.Select(m => m.GetProperty("mix").GetInt32()), Is.EqualTo(new[] { 1, 2, 3, 7 }), "only the pentagram of the bag");
            Assert.That(Text(ofPentagram), Is.EqualTo("14/42:3/1"));
            Assert.That(ofPentagram.GetProperty("slot").GetInt32(), Is.EqualTo(Slot + 2));
        });

        PentagramActions.NextRandom = _ => 0;
        var terms = ofPentagram.GetProperty("terms").GetUInt32();
        configuration.PentagramMixes = PentagramMixes.Mixes(null).Select(m => new PentagramMixSetting { Number = m.Number, PentagramNumber = m.PentagramNumber, Materials = m.Materials, Results = m.Results, SuccessRate = m.SuccessRate, Zen = m.Zen + 1 }).ToList();
        Assert.That(await PentagramActions.MixAsync(player, 7, Slot + 2, terms).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.TermsChanged));
        configuration.PentagramMixes = [];
        Assert.That(await PentagramActions.MixAsync(player, 7, Slot + 2, terms).ConfigureAwait(false), Is.EqualTo(PentagramActionResult.Ok));
    }

    /// <summary>The desktop game's window reads this answer: a worn pentagram, errtels with their upgrades, and the mixes.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheDesktopWindowReadsTheStateAsync()
    {
        var (player, _) = await CreateAsync().ConfigureAwait(false);
        AddNpc(player, 582);
        foreach (var (group, number, name) in new[] { (14, 13, "Jewel of Bless"), (14, 14, "Jewel of Soul"), (14, 42, "Jewel of Harmony"), (12, 15, "Jewel of Chaos"), (12, 150, "Elemental Rune"), (12, 203, "Frozen Pentagram") })
        {
            player.GameContext.Configuration.Items.First(d => d.Group == group && d.Number == number).Name = name;
        }

        ErrtelInfo Errtel(short number, params int[] levels) => new(number, PentagramElement.Fire, levels.Select((level, rank) => (rank == 0 ? 0 : 14, (byte)level)).ToList());
        var worn = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 12, Number = 208 }, ItemSlot = InventoryConstants.PentagramSlot, Durability = 1, PentagramElement = (byte)PentagramElement.Fire };
        Pentagram.WriteSlots(worn, [Errtel(221, 3, 2), null]);
        player.SelectedCharacter!.Inventory!.Items.Add(worn);
        await AddErrtelAsync(player, 0).ConfigureAwait(false);
        await AddAsync(player, 14, 13, 7).ConfigureAwait(false);
        await AddAsync(player, 12, 150, 23).ConfigureAwait(false);
        Pentagram.WriteSlots(await AddAsync(player, 12, 203, 2).ConfigureAwait(false), [Errtel(221, 0)]);

        DesktopAnswerFiles.Check("pentagram", PentagramStateWriter.Write(player, PentagramActionResult.TermsChanged, openWindow: true));
    }

    private static int Count(Player player, byte group, short number)
        => player.Inventory!.Items.Where(i => i.Definition!.Group == group && i.Definition.Number == number).Sum(i => (int)i.Durability);

    private static NonPlayerCharacter Npc(Player player, short number)
        => new(new BasicModel.MonsterSpawnArea { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y, Quantity = 1 }, new BasicModel.MonsterDefinition { Number = number, Designation = "Npc", ObjectKind = HNMO.DataModel.Configuration.NpcObjectKind.PassiveNpc }, player.CurrentMap!);

    private static void AddNpc(Player player, short number)
    {
        var npc = Npc(player, number);
        npc.Initialize();
        player.CurrentMap!.AddAsync(npc).AsTask().GetAwaiter().GetResult();
    }

    private static async Task<Item> AddErrtelAsync(Player player, int slot)
    {
        var errtel = await AddAsync(player, 12, 221, slot).ConfigureAwait(false);
        Pentagram.WriteErrtel(errtel, new ErrtelInfo(221, PentagramElement.Fire, [(0, 2)]));
        return errtel;
    }

    private static async Task<Item> AddAsync(Player player, byte group, short number, int slot, int pieces = 1)
    {
        var item = await PentagramTests.AddAsync(player, player.GameContext.Configuration.Items.First(d => d.Group == group && d.Number == number), Slot + slot, default(PentagramElement)).ConfigureAwait(false);
        item.Durability = pieces;
        return item;
    }

    private static async Task<(Player Player, SeasonNineSystemsConfiguration Configuration)> CreateAsync()
    {
        var (player, _, _) = await PentagramTests.CreateAsync(seasonNine: true, c => c.PentagramMaterialsEnabled = true).ConfigureAwait(false);
        var items = player.GameContext.Configuration.Items;
        void Add(byte group, short number, byte size = 1, byte stack = 1)
        {
            if (!items.Any(i => i.Group == group && i.Number == number))
            {
                items.Add(new BasicModel.ItemDefinition { Group = group, Number = number, Width = size, Height = size, Durability = stack });
            }
        }

        // The stacks of the frame, the powder and the jewels: as with an unlocked stack (ItemStackRules).
        Add(12, 15, stack: 20);
        Add(14, 13, stack: 20);
        Add(14, 14, stack: 20);
        Add(14, 42, stack: 20);
        Add(12, 144, stack: 5);
        Add(12, 145);
        Add(12, 146, stack: 5);
        Add(12, 147);
        Add(12, 148);
        Add(12, 149);
        Add(12, 150, stack: 20);
        Add(12, 151, stack: 20);
        Add(12, 241, 2);
        Add(12, 251, 2);
        for (short number = 200; number <= 214; number++)
        {
            Add(12, number, 3);
        }

        return (player, SeasonNineSystemsPlugIn.Get(player.GameContext)!.Configuration!);
    }
}
