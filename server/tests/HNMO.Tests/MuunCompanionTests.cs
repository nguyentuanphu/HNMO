// <copyright file="MuunCompanionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using Moq;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The Season 9 Muun companions (<see cref="MuunCompanion"/>): the active Muun's bonus applies while its condition holds,
/// never twice, is kept across a restart, and nothing applies outside a Season 9 realm.
/// </summary>
/// <remarks>
/// Luki (13/212): Defense +22 at level 1 from 18:00 to 24:00, doubled by its add option (type 1, value 10): +44.
/// Its evolved form (13/213): +38, doubled: +76. Luki evolves at level 4 (its option has no level 5 value).
/// </remarks>
[TestFixture]
public class MuunCompanionTests
{
    private static readonly byte FirstBagSlot = InventoryConstants.EquippableSlotsCount;

    // 20:00 and 10:00 in Sydney (AEDT, UTC+11) on 27 Nov 2026.
    private static readonly DateTime Evening = new(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Morning = new(2026, 11, 26, 23, 0, 0, DateTimeKind.Utc);

    private string _stateFile = string.Empty;

    /// <summary>Gives each test its own state file.</summary>
    [SetUp]
    public void SetUp() => this._stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-muun-{Guid.NewGuid():N}.json");

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._stateFile))
        {
            File.Delete(this._stateFile);
        }
    }

    /// <summary>The active Muun's bonus applies once, however often it is equipped, and goes when it is put away.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheBonusAppliesOnceAndGoesWhenPutAwayAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];

        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);
        await plugIn.Muuns.RecomputeAsync(player).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before + 44));

        await plugIn.Muuns.UnequipAsync(player).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before));
    }

    /// <summary>Outside its hours the bonus goes, and it comes back when the hour does.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheBonusFollowsTheHourAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

        plugIn.Muuns.UtcNow = () => Morning;
        await plugIn.Muuns.RefreshAsync(player).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before), "10:00 is outside 18:00-24:00");
        using (var state = JsonDocument.Parse(plugIn.Muuns.WriteState(player)))
        {
            Assert.That(state.RootElement.GetProperty("active").GetProperty("applies").GetBoolean(), Is.False);
        }

        plugIn.Muuns.UtcNow = () => Evening;
        await plugIn.Muuns.RefreshAsync(player).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before + 44));
    }

    /// <summary>A Muun which leaves the bag stops giving its bonus.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AMuunWhichLeavesTheBagStopsAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

        await player.Inventory!.RemoveItemAsync(luki).ConfigureAwait(false);
        await plugIn.Muuns.RefreshAsync(player).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before));
    }

    /// <summary>The active Muun is kept in the state: after a restart it applies again, once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheActiveMuunIsKeptAcrossARestartAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

        // The old process ends (its bonus goes with it); a new plug-in reads the same state.
        plugIn.Configuration!.Enabled = false;
        await plugIn.Muuns.RecomputeAsync(player).ConfigureAwait(false);
        var restarted = new SeasonNineSystemsPlugIn { Configuration = new SeasonNineSystemsConfiguration { Enabled = true }, IsSeasonNineRealm = () => true };
        restarted.Muuns.StateFile = this._stateFile;
        restarted.Muuns.UtcNow = () => Evening;
        await restarted.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.That(restarted.Muuns.LoadState(player).ActiveItemId, Is.EqualTo(luki.GetId()));
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before + 44));
    }

    /// <summary>Outside a Season 9 realm, nothing can be equipped and no bonus applies.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NothingAppliesOutsideASeasonNineRealmAsync()
    {
        var (plugIn, player) = await this.CreateAsync(seasonNine: false).ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];

        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);
        await plugIn.Muuns.RecomputeAsync(player).ConfigureAwait(false);

        Assert.That(plugIn.Muuns.LoadState(player).ActiveItemId, Is.Null);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before));
        using var state = JsonDocument.Parse(plugIn.Muuns.WriteState(player));
        Assert.That(state.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
    }

    /// <summary>
    /// A Muun converts into energy with a converter; the energy levels the active Muun up; at its highest level it
    /// evolves with a stone, and the evolved bonus applies.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConvertLevelUpAndEvolveAsync()
    {
        var (plugIn, player) = await this.CreateAsync(levelUpCost: 2).ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var tony = await AddAsync(player, 214, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.EnergyConverterNumber, (byte)(FirstBagSlot + 2), level: 0).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.EvolutionStoneNumber, (byte)(FirstBagSlot + 3), level: 0).ConfigureAwait(false);
        var before = player.Attributes![Stats.DefenseBase];
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

        // Tony (rank 3) at level 1: (3 + 1 * 3) = 6 energy.
        await plugIn.Muuns.ConvertAsync(player, tony.ItemSlot).ConfigureAwait(false);
        Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.EqualTo(6));
        Assert.That(player.Inventory!.GetItem(tony.ItemSlot), Is.Null);

        // Levels 1 -> 2 -> 3 -> 4 cost 2, 4 and 6 at 2 per level: 6 energy reaches level 3, then it runs out.
        await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
        await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
        await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
        Assert.That(luki.Level, Is.EqualTo(3));
        Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.EqualTo(0));
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before + 60), "level 3: 30, doubled");

        await plugIn.Muuns.EvolveAsync(player).ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(luki.ItemSlot), Is.SameAs(luki), "not yet: Luki evolves at level 4");

        luki.Level = 4;
        await plugIn.Muuns.EvolveAsync(player).ConfigureAwait(false);
        var evolved = player.Inventory.GetItem(luki.ItemSlot);
        Assert.That(evolved?.Definition?.Number, Is.EqualTo((short)213));
        Assert.That(player.Inventory.Items.Any(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber), Is.False, "the stone is taken");
        Assert.That(plugIn.Muuns.LoadState(player).ActiveItemId, Is.EqualTo(evolved!.GetId()));
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(before + 76));
    }

    /// <summary>The active Muun can't be converted.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheActiveMuunCantBeConvertedAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.EnergyConverterNumber, (byte)(FirstBagSlot + 2), level: 0).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

        await plugIn.Muuns.ConvertAsync(player, luki.ItemSlot).ConfigureAwait(false);

        Assert.That(player.Inventory!.GetItem(luki.ItemSlot), Is.SameAs(luki));
        Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.Zero);
    }

    /// <summary>Duplicate-feed leveling levels up the active Muun without consuming energy; AddOptionType=3 multiplies by AddOptionValue when period holds or toggle is off.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task FeedDuplicateAndAddOptionType3AndDatePeriodWorkAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var active = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var dup = await AddAsync(player, 212, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, active.ItemSlot).ConfigureAwait(false);

        await plugIn.Muuns.FeedDuplicateAsync(player, dup.ItemSlot).ConfigureAwait(false);
        Assert.That(active.Level, Is.EqualTo(2));
        Assert.That(player.Inventory!.GetItem(dup.ItemSlot), Is.Null);

        var lycan = SeasonNineSystemsEngine.FindMuunByItem(13, 243)!.Value;
        Assert.That(lycan.AddOptionType, Is.EqualTo(3));
        Assert.That(SeasonNineSystemsEngine.EvaluateMuunBonus(lycan, 1, false, 0, 100, Evening, strictConditions: false, enforceDatePeriod: false), Is.EqualTo(8));
        Assert.That(SeasonNineSystemsEngine.EvaluateMuunBonus(lycan, 1, false, 0, 100, new DateTime(2026, 11, 27), strictConditions: false, enforceDatePeriod: true), Is.EqualTo(4));
        Assert.That(MuunCompanion.IsPvmOnlyOption(53), Is.True);
        Assert.That(MuunCompanion.IsPvmOnlyOption(50), Is.False);
    }

    /// <summary>2 Wizardry Stones become Scolpy and an Evolution Stone; the other stones stay.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task WizardryStonesExchangeForAMuunAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 5;

        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);

        Assert.That(stones.Durability, Is.EqualTo(3));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(1));
        var evolution = player.Inventory.Items.Single(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber);
        Assert.That(evolution.Durability, Is.EqualTo(1));
    }

    /// <summary>Stones spread over two stacks are all used; a stack taken whole goes.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheExchangeTakesStonesFromSeveralStacksAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var first = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        var second = await AddAsync(player, MuunCompanion.WizardryStoneNumber, (byte)(FirstBagSlot + 1), level: 0).ConfigureAwait(false);
        second.Durability = 2;

        await plugIn.Muuns.ExchangeAsync(player, 2).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Any(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber), Is.False);
        Assert.That(player.Inventory.Items.Any(i => i.Definition?.Number == 278), Is.True, "Mantis costs 3");
        _ = first;
    }

    /// <summary>Without enough stones, with the exchange off or an unknown exchange, nothing changes.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnExchangeWithoutStonesOrWhileOffChangesNothingAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;
        var count = player.Inventory!.Items.Count();

        await plugIn.Muuns.ExchangeAsync(player, 2).ConfigureAwait(false);
        await plugIn.Muuns.ExchangeAsync(player, 9).ConfigureAwait(false);
        Assert.That(stones.Durability, Is.EqualTo(2), "Mantis needs 3; 9 doesn't exist");
        Assert.That(player.Inventory.Items.Count(), Is.EqualTo(count));

        plugIn.Configuration!.MuunExchangeEnabled = false;
        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.That(stones.Durability, Is.EqualTo(2));
        Assert.That(player.Inventory.Items.Count(), Is.EqualTo(count));
    }

    /// <summary>A full bag stops the exchange and the stones come back untouched.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AFullBagStopsTheExchangeAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;
        var filler = player.GameContext.Configuration.Items.First(d => d.Number == 212);
        while (true)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            if (player.Inventory!.CheckInvSpace(item) is not { } free)
            {
                break;
            }

            Assert.That(await player.Inventory.AddItemAsync(free, item).ConfigureAwait(false), Is.True);
        }

        var count = player.Inventory!.Items.Count();
        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);

        Assert.That(player.Inventory.Items.Count(), Is.EqualTo(count));
        var back = player.Inventory.GetItem(FirstBagSlot);
        Assert.That(back?.Definition?.Number, Is.EqualTo(MuunCompanion.WizardryStoneNumber), "the stack is back in its slot");
        Assert.That(back!.Durability, Is.EqualTo(2));
    }

    /// <summary>Two requests at once, with stones for one: only one exchange happens.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoExchangesAtOnceSpendTheStonesOnceAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 3;

        await Task.WhenAll(
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false)),
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false))).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(1));
        Assert.That(stones.Durability, Is.EqualTo(1));
    }

    /// <summary>The Evolution Stones of an exchange are the configured number, at least 1 and at most 255.</summary>
    /// <param name="configured">The configured number.</param>
    /// <param name="expected">What the offer and the exchange use.</param>
    [TestCase(-1, 1)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [TestCase(255, 255)]
    [TestCase(256, 255)]
    public void TheRewardCountIsClampedTheSameEverywhere(int configured, int expected)
    {
        Assert.That(MuunCompanion.ClampRewardCount(configured), Is.EqualTo(expected));
    }

    /// <summary>The offer in the state and the exchange itself use the same clamped count.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheOfferAndTheExchangeShareTheClampAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        plugIn.Configuration!.MuunExchangeEvolutionStones = 999;
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;

        using var state = JsonDocument.Parse(plugIn.Muuns.WriteState(player));
        Assert.That(state.RootElement.GetProperty("exchange")[0].GetProperty("evolutionStones").GetInt32(), Is.EqualTo(255));
        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Single(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber).Durability, Is.EqualTo(255));
    }

    /// <summary>A reward bigger than one stack hides the offer and refuses before consuming anything.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARewardAboveOneStackHidesTheOfferAndConsumesNothingAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        player.GameContext.Configuration.Items.First(d => d.Number == MuunCompanion.EvolutionStoneNumber).Durability = 10;
        plugIn.Configuration!.MuunExchangeEvolutionStones = 20;
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 5;

        using var state = JsonDocument.Parse(plugIn.Muuns.WriteState(player));
        Assert.That(state.RootElement.GetProperty("exchange").GetArrayLength(), Is.EqualTo(0));
        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);

        Assert.That(stones.Durability, Is.EqualTo(5));
        Assert.That(player.Inventory!.Items.Count(), Is.EqualTo(1));
    }

    /// <summary>The reward joins a stack it fits into, else it becomes a new stack.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheRewardMergesIntoAFittingStackElseMakesANewOneAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 6;
        var almostFull = await AddAsync(player, MuunCompanion.EvolutionStoneNumber, (byte)(FirstBagSlot + 1), level: 0).ConfigureAwait(false);
        almostFull.Durability = 254;

        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.That(almostFull.Durability, Is.EqualTo(255), "it fit");
        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber), Is.EqualTo(1));

        await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);
        Assert.That(almostFull.Durability, Is.EqualTo(255), "it no longer fit");
        var stacks = player.Inventory.Items.Where(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber).ToList();
        Assert.That(stacks, Has.Count.EqualTo(2));
        Assert.That(stacks.Single(i => i != almostFull).Durability, Is.EqualTo(1));
    }

    /// <summary>With every slot taken and no stack to join, nothing is consumed and the items keep their ids, slots and durability.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARefusedExchangeKeepsTheItemsAsTheyWereAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        // One stack of two stones: taking it frees one slot, the Muun uses it and the stack of 255 Evolution Stones is full.
        var first = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        first.Durability = 2;
        var full = await AddAsync(player, MuunCompanion.EvolutionStoneNumber, (byte)(FirstBagSlot + 1), level: 0).ConfigureAwait(false);
        full.Durability = 255;
        await FillBagAsync(player).ConfigureAwait(false);
        var before = Snapshot(player);

        await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false);

        Assert.That(Snapshot(player), Is.EqualTo(before));
        Assert.That(player.Inventory!.GetItem(FirstBagSlot), Is.SameAs(first));
        Assert.That(first.Durability, Is.EqualTo(2));
        Assert.That(LastResult(player), Is.EqualTo("NoSpace"));
    }

    /// <summary>A commit which is refused takes everything back: the same objects, ids, slots, levels and durability.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ARollbackKeepsIdsSlotsLevelsAndDurabilityAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var first = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        var second = await AddAsync(player, MuunCompanion.WizardryStoneNumber, (byte)(FirstBagSlot + 1), level: 0).ConfigureAwait(false);
        second.Durability = 5;
        var before = Snapshot(player);
        plugIn.Muuns.ExchangeCommitHook = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused);

        await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false);

        Assert.That(Snapshot(player), Is.EqualTo(before));
        Assert.That(player.Inventory!.GetItem(FirstBagSlot), Is.SameAs(first));
        Assert.That(player.Inventory.GetItem((byte)(FirstBagSlot + 1)), Is.SameAs(second));
        Assert.That(second.Durability, Is.EqualTo(5));
    }

    /// <summary>The same intent twice: 3 stones become 1 stone, 1 Muun, 1 Evolution Stone, and a replay changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AReplayOfTheSameIntentChangesNothingAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 3;
        var intent = Guid.NewGuid();

        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        var once = Snapshot(player);
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);

        Assert.That(stones.Durability, Is.EqualTo(1));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(1));
        Assert.That(player.Inventory.Items.Single(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber).Durability, Is.EqualTo(1));
        Assert.That(Snapshot(player), Is.EqualTo(once));
        Assert.That(await player.PersistenceContext.GetAssetOperationAsync(intent).ConfigureAwait(false), Is.Not.Null);
        Assert.That(LastEvent(player, "replayed"), Is.True);
    }

    /// <summary>A replay is answered from the receipt even when the stones are gone.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AReplayIsAnsweredBeforeTheStoneCheckAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;
        var intent = Guid.NewGuid();

        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items.Any(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber), Is.False);
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);

        Assert.That(LastResult(player), Is.EqualTo("Exchanged"), "not NotEnoughStones");
    }

    /// <summary>The same identifier for another offer is refused and changes nothing.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSameIdForAnotherOfferIsRefusedAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 6;
        var intent = Guid.NewGuid();
        await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false);
        var once = Snapshot(player);

        await plugIn.Muuns.ExchangeAsync(player, 1, intent).ConfigureAwait(false);

        Assert.That(LastResult(player), Is.EqualTo("IntentConflict"));
        Assert.That(Snapshot(player), Is.EqualTo(once));
    }

    /// <summary>Two deliberate clicks (two identifiers) both go through.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TwoIdsBothSucceedAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 4;

        await Task.WhenAll(
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false)),
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false))).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items.Any(i => i.Definition?.Number == MuunCompanion.WizardryStoneNumber), Is.False);
        Assert.That(player.Inventory.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(2));
        Assert.That(player.Inventory.Items.Single(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber).Durability, Is.EqualTo(2));
    }

    /// <summary>The same intent sent twice at once is done once.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheSameIntentAtOnceIsDoneOnceAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 4;
        var intent = Guid.NewGuid();

        await Task.WhenAll(
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false)),
            Task.Run(async () => await plugIn.Muuns.ExchangeAsync(player, 0, intent).ConfigureAwait(false))).ConfigureAwait(false);

        Assert.That(stones.Durability, Is.EqualTo(2));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(1));
    }

    /// <summary>The player sees the changes and the success only after the commit.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TheViewsComeAfterTheDurableResultAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;
        var appear = Mock.Get(player.ViewPlugIns.GetPlugIn<IItemAppearPlugIn>()!);
        appear.Invocations.Clear();
        var seenAtCommit = -1;
        plugIn.Muuns.ExchangeCommitHook = async (p, request) =>
        {
            seenAtCommit = appear.Invocations.Count;
            return await AssetOperationCommitter.CommitAsync(p, request).ConfigureAwait(false);
        };

        await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false);

        Assert.That(seenAtCommit, Is.EqualTo(0), "nothing was shown before the commit");
        Assert.That(appear.Invocations.Count, Is.EqualTo(2), "the Muun and the Evolution Stones were shown after it");
        Assert.That(LastResult(player), Is.EqualTo("Exchanged"));
    }

    /// <summary>An unknown outcome blocks the saves; a receipt found settles it as done.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnUnknownOutcomeWithAReceiptIsSettledAsDoneAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 3;
        plugIn.Muuns.ExchangeCommitHook = async (p, request) =>
        {
            // The database took it, the answer was lost.
            await p.PersistenceContext.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
            return null;
        };

        await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(LastResult(player), Is.EqualTo("Uncertain"));
        Assert.That(player.SuspectReconciler, Is.Not.Null);

        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "the receipt is read, the context settled, the save goes on");
        Assert.That(player.SuspectReconciler, Is.Null);
        Assert.That(stones.Durability, Is.EqualTo(1));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition?.Number == 280), Is.EqualTo(1));
        Assert.That(LastResult(player), Is.EqualTo("Exchanged"));
    }

    /// <summary>An unknown outcome without a receipt takes the exchange back, with the same items.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnUnknownOutcomeWithoutAReceiptIsTakenBackAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
        stones.Durability = 2;
        var before = Snapshot(player);
        var reachable = false;
        plugIn.Muuns.ExchangeCommitHook = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(null);

        await plugIn.Muuns.ExchangeAsync(player, 0, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(player.SuspectReconciler, Is.Not.Null);
        reachable = await player.SuspectReconciler!().ConfigureAwait(false);

        Assert.That(reachable, Is.True);
        Assert.That(player.SuspectReconciler, Is.Null);
        Assert.That(Snapshot(player), Is.EqualTo(before));
        Assert.That(LastResult(player), Is.EqualTo("SaveFailed"));
    }

    /// <summary>
    /// K3 round 9 (MF-2): while an outcome of the account is unknown, a Muun action's commit
    /// (<c>CommitStateAndSaveAsync</c>) is refused by the central gate and nothing changes; with the flag lifted, it goes on.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AMuunActionWhileUncertainIsRefusedAsync()
    {
        var (plugIn, player) = await this.CreateAsync(levelUpCost: 2).ConfigureAwait(false);
        var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
        var tony = await AddAsync(player, 214, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
        await AddAsync(player, MuunCompanion.EnergyConverterNumber, (byte)(FirstBagSlot + 2), level: 0).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);
        var accountId = player.Account!.GetId();
        var operation = Guid.NewGuid();
        AssetOperationCommitter.SetUncertainForTests(accountId, operation, DateTime.UtcNow);
        try
        {
            await plugIn.Muuns.ConvertAsync(player, tony.ItemSlot).ConfigureAwait(false);
            Assert.That(LastResult(player), Is.EqualTo("SaveFailed"));
            Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.Zero, "refused while uncertain");
        }
        finally
        {
            AssetOperationCommitter.ClearUncertain(accountId, operation);
        }

        // Negative control: the same action with the flag lifted.
        var tonyBack = player.Inventory!.Items.Single(i => i.Definition?.Number == 214);
        await plugIn.Muuns.ConvertAsync(player, tonyBack.ItemSlot).ConfigureAwait(false);
        Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.EqualTo(6));
    }

    /// <summary>Talking to Monica opens the exchange while it is on, and does nothing while it is off.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task MonicaOpensTheExchangeOnlyWhileItIsOnAsync()
    {
        var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
        var monica = new NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { Number = 682 }, null!);
        var other = new NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { Number = 1 }, null!);
        var talk = new MuunExchangeNpcPlugIn();

        var args = new HNMO.GameLogic.PlugIns.NpcTalkEventArgs();
        await talk.PlayerTalksToNpcAsync(player, other, args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.False);

        await talk.PlayerTalksToNpcAsync(player, monica, args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.True);
        Assert.That(LastState(player).GetProperty("openExchange").GetBoolean(), Is.True);

        plugIn.Configuration!.MuunExchangeEnabled = false;
        var off = new HNMO.GameLogic.PlugIns.NpcTalkEventArgs();
        await talk.PlayerTalksToNpcAsync(player, monica, off).ConfigureAwait(false);
        Assert.That(off.HasBeenHandled, Is.False);
    }

    private static string Snapshot(Player player) => string.Join(
        ";",
        player.Inventory!.Items
            .OrderBy(i => i.ItemSlot)
            .Select(i => $"{i.GetId():N}@{i.ItemSlot}:{i.Definition?.Number}:L{i.Level}:D{i.Durability}"));

    private static async Task FillBagAsync(Player player)
    {
        var filler = player.GameContext.Configuration.Items.First(d => d.Number == 212);
        while (true)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            if (player.Inventory!.CheckInvSpace(item) is not { } free)
            {
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                break;
            }

            Assert.That(await player.Inventory.AddItemAsync(free, item).ConfigureAwait(false), Is.True);
        }
    }

    private static JsonElement LastState(Player player)
    {
        var plugIn = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoMuunViewPlugIn>()!);
        var json = (string)plugIn.Invocations.Last(i => i.Method.Name == nameof(IHnmoMuunViewPlugIn.ShowMuunAsync)).Arguments[0];
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static string? LastResult(Player player) => LastState(player).GetProperty("event").GetProperty("result").GetString();

    private static bool LastEvent(Player player, string name) => LastState(player).GetProperty("event").GetProperty(name).GetBoolean();

    /// <summary>K3: bound Wizardry Stones make a bound Muun and bound Evolution Stones; free stones make free ones.</summary>
    /// <param name="bound">Whether the stones are bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task BoundWizardryStonesMakeABoundMuunAsync(bool bound)
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync(exchange: true).ConfigureAwait(false);
            var stones = await AddAsync(player, MuunCompanion.WizardryStoneNumber, FirstBagSlot, level: 0).ConfigureAwait(false);
            stones.Durability = 5;
            BindIf(bound, stones);

            await plugIn.Muuns.ExchangeAsync(player, 0).ConfigureAwait(false);

            var muun = player.Inventory!.Items.Single(i => i.Definition?.Number == 280);
            var evolution = player.Inventory.Items.Single(i => i.Definition?.Number == MuunCompanion.EvolutionStoneNumber);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(muun.Serial), Is.EqualTo(bound));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(evolution.Serial), Is.EqualTo(bound));
        }).ConfigureAwait(false);
    }

    /// <summary>K3: a bound Evolution Stone makes the evolved Muun bound.</summary>
    /// <param name="bound">Whether the stone is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ABoundEvolutionStoneMakesABoundEvolvedMuunAsync(bool bound)
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
            var luki = await AddAsync(player, 212, FirstBagSlot, level: 4).ConfigureAwait(false);
            var stone = await AddAsync(player, MuunCompanion.EvolutionStoneNumber, (byte)(FirstBagSlot + 3), level: 0).ConfigureAwait(false);
            BindIf(bound, stone);
            await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

            await plugIn.Muuns.EvolveAsync(player).ConfigureAwait(false);

            var evolved = player.Inventory!.GetItem(luki.ItemSlot);
            Assert.That(evolved?.Definition?.Number, Is.EqualTo((short)213));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(evolved!.Serial), Is.EqualTo(bound));
        }).ConfigureAwait(false);
    }

    /// <summary>K3: a bound duplicate fed to the active Muun makes it bound.</summary>
    /// <param name="bound">Whether the duplicate is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FeedingABoundDuplicateBindsTheActiveMuunAsync(bool bound)
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
            var active = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
            var dup = await AddAsync(player, 212, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
            BindIf(bound, dup);
            await plugIn.Muuns.EquipAsync(player, active.ItemSlot).ConfigureAwait(false);

            await plugIn.Muuns.FeedDuplicateAsync(player, dup.ItemSlot).ConfigureAwait(false);

            Assert.That(active.Level, Is.EqualTo(2));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(active.Serial), Is.EqualTo(bound));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// K3: a feed with a bound duplicate whose save fails leaves the active Muun as it was: free when it was free, bound
    /// when it was bound. Before, it stayed bound by a feed that didn't happen.
    /// </summary>
    /// <param name="activeWasBound">Whether the active Muun was bound before.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AFailedFeedLeavesTheActiveMuunAsItWasAsync(bool activeWasBound)
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
            var active = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
            var dup = await AddAsync(player, 212, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
            BindIf(true, dup);
            BindIf(activeWasBound, active);
            await plugIn.Muuns.EquipAsync(player, active.ItemSlot).ConfigureAwait(false);
            CashShopActionsTest.SaveFailingContext.Install(player, () => true);

            await plugIn.Muuns.FeedDuplicateAsync(player, dup.ItemSlot).ConfigureAwait(false);

            Assert.That(active.Level, Is.EqualTo(1), "nothing changed");
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(active.Serial), Is.EqualTo(activeWasBound));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// K3: energy from a bound Muun binds the Muun it levels up; once that energy is spent, energy from a free Muun
    /// levels up another Muun without binding it.
    /// </summary>
    /// <param name="bound">Whether the converted Muun is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EnergyFromABoundMuunBindsTheMuunItLevelsAsync(bool bound)
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync(levelUpCost: 2).ConfigureAwait(false);
            var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
            var tony = await AddAsync(player, 214, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
            var converter = await AddAsync(player, MuunCompanion.EnergyConverterNumber, (byte)(FirstBagSlot + 2), level: 0).ConfigureAwait(false);
            converter.Durability = 2;
            BindIf(bound, tony);
            await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);

            await plugIn.Muuns.ConvertAsync(player, tony.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
            await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
            Assert.That(plugIn.Muuns.LoadState(player).Energy, Is.EqualTo(0), "all the energy is spent");
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(luki.Serial), Is.EqualTo(bound));

            // A second, free Muun is converted; it levels up another active Muun, which stays free.
            var free = await AddAsync(player, 214, (byte)(FirstBagSlot + 4), level: 1).ConfigureAwait(false);
            var other = await AddAsync(player, 212, (byte)(FirstBagSlot + 5), level: 1).ConfigureAwait(false);
            await plugIn.Muuns.EquipAsync(player, other.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.ConvertAsync(player, free.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
            Assert.That(other.Level, Is.EqualTo(2));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(other.Serial), Is.False);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// K3 (owner decision 12 Dec 2026, only the bound part is bound): bound and free energy are kept apart and bound
    /// energy is spent first. A level-up which spends only free energy leaves the Muun free, even while free energy
    /// from the same pool is left.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OnlyALevelUpSpendingBoundEnergyBindsAsync()
    {
        await WithCleanTagsAsync(async () =>
        {
            var (plugIn, player) = await this.CreateAsync(levelUpCost: 6).ConfigureAwait(false);
            var luki = await AddAsync(player, 212, FirstBagSlot, level: 1).ConfigureAwait(false);
            var bound = await AddAsync(player, 214, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);
            var free = await AddAsync(player, 214, (byte)(FirstBagSlot + 2), level: 1).ConfigureAwait(false);
            var converter = await AddAsync(player, MuunCompanion.EnergyConverterNumber, (byte)(FirstBagSlot + 3), level: 0).ConfigureAwait(false);
            converter.Durability = 4;
            BindIf(true, bound);
            await plugIn.Muuns.EquipAsync(player, luki.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.ConvertAsync(player, free.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.ConvertAsync(player, bound.ItemSlot).ConfigureAwait(false);
            var state = plugIn.Muuns.LoadState(player);
            Assert.That(state.BoundEnergy, Is.EqualTo(6), "one Muun's energy is bound");
            Assert.That(state.Energy, Is.EqualTo(12), "the other's is free");

            // The bound energy goes first: this level-up binds luki.
            await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(luki.Serial), Is.True);
            Assert.That(plugIn.Muuns.LoadState(player).BoundEnergy, Is.Zero);

            // What is left is free energy: another Muun levelled with it stays free.
            var other = await AddAsync(player, 212, (byte)(FirstBagSlot + 5), level: 1).ConfigureAwait(false);
            await plugIn.Muuns.EquipAsync(player, other.ItemSlot).ConfigureAwait(false);
            await plugIn.Muuns.LevelUpAsync(player).ConfigureAwait(false);
            Assert.That(other.Level, Is.EqualTo(2));
            Assert.That(HNMO.Interfaces.GiftItemRegistry.IsBound(other.Serial), Is.False);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Options 50 and 53 report <c>applies = true</c> in <see cref="MuunCompanion.WriteState"/> when their condition
    /// holds and <c>false</c> when strict conditions fail.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOptionsWriteAppliesCorrectlyAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        var lycan = await AddAsync(player, 243, FirstBagSlot, level: 1).ConfigureAwait(false);
        var hound = await AddAsync(player, 260, (byte)(FirstBagSlot + 1), level: 1).ConfigureAwait(false);

        await plugIn.Muuns.EquipAsync(player, lycan.ItemSlot).ConfigureAwait(false);
        using (var activeState = JsonDocument.Parse(plugIn.Muuns.WriteState(player)))
        {
            Assert.That(activeState.RootElement.GetProperty("active").GetProperty("applies").GetBoolean(), Is.True);
        }

        plugIn.Muuns.UtcNow = () => Morning;
        using (var unmetHourState = JsonDocument.Parse(plugIn.Muuns.WriteState(player)))
        {
            Assert.That(unmetHourState.RootElement.GetProperty("active").GetProperty("applies").GetBoolean(), Is.False);
        }

        // Hound (option 53) requires total level 201..750.
        plugIn.Muuns.UtcNow = () => Evening;
        await plugIn.Muuns.EquipAsync(player, hound.ItemSlot).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 50;
        using (var lowLevelState = JsonDocument.Parse(plugIn.Muuns.WriteState(player)))
        {
            Assert.That(lowLevelState.RootElement.GetProperty("active").GetProperty("applies").GetBoolean(), Is.False);
        }

        player.Attributes[Stats.Level] = 250;
        using (var metLevelState = JsonDocument.Parse(plugIn.Muuns.WriteState(player)))
        {
            Assert.That(metLevelState.RootElement.GetProperty("active").GetProperty("applies").GetBoolean(), Is.True);
        }
    }

    /// <summary>
    /// Option 50 casts on nearby monsters with a 10s cooldown and never damages a player, even when actively attacked.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOption50HitsMonstersAndPlayersWith10sCooldownAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: 100);

        var lycan = await AddAsync(player, 243, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, lycan.ItemSlot).ConfigureAwait(false);

        var monster = await SpawnMonsterAsync(player).ConfigureAwait(false);
        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: 100).ConfigureAwait(false);

        // Periodic tick casts option 50 on the nearby monster.
        var hpBefore = monster.Health;
        await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
        Assert.That(monster.Health, Is.LessThan(hpBefore), "option 50 should hit monster on periodic tick");

        // Cooldown (SkillDelayMs = 10000) blocks a second cast 5s later.
        now = now.AddSeconds(5);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, monster).ConfigureAwait(false), Is.False);

        // After 10 000 ms, option 50 still refuses a rival player even while the owner is actively attacking them.
        now = now.AddSeconds(5);
        var rivalHpBefore = rival.Attributes![Stats.CurrentHealth];
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False);
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));

        player.RecordAttackOn(rival);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False, "option 50 must never hit a player");
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, monster).ConfigureAwait(false), Is.True, "option 50 still hits monsters");
    }

    /// <summary>
    /// Option 53 (<see cref="MuunCompanion.IsPvmOnlyOption"/>) hits monsters but refuses PvP targets.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOption53HitsMonstersOnlyAndRefusesPvpTargetsAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: 250);

        var hound = await AddAsync(player, 260, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, hound.ItemSlot).ConfigureAwait(false);

        var monster = await SpawnMonsterAsync(player).ConfigureAwait(false);
        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: 250).ConfigureAwait(false);

        var monsterHpBefore = monster.Health;
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, monster).ConfigureAwait(false), Is.True);
        Assert.That(monster.Health, Is.LessThan(monsterHpBefore), "option 53 hits monsters");

        // Advance past 10 000 ms and point LastAttackedTarget at a PvP player.
        now = now.AddSeconds(11);
        player.LastAttackedTarget.SetTarget(rival);
        var rivalHpBefore = rival.Attributes![Stats.CurrentHealth];
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False, "explicit PvP target is refused for option 53");
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
    }

    /// <summary>
    /// Option 50 never targets the owner's summon, a party member's summon, a rival player's summon, or a rival player,
    /// even when the owner is actively attacking them.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOption50FallbackScansNearbyPlayersAndProtectsSummonsAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Owner";
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: 100);

        var lycan = await AddAsync(player, 243, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, lycan.ItemSlot).ConfigureAwait(false);

        var ally = await CreateCombatTargetPlayerAsync(player.GameContext, level: 100, name: "Ally").ConfigureAwait(false);
        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: 100, name: "Rival").ConfigureAwait(false);

        await using var party = player.GameContext.PartyManager.CreateParty();
        Assert.That(await party.AddAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(await party.AddAsync(ally).ConfigureAwait(false), Is.True);

        var map = player.CurrentMap!;
        await using var ownSummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(player)).ConfigureAwait(false);
        await using var partySummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(ally)).ConfigureAwait(false);
        await using var enemySummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(rival)).ConfigureAwait(false);

        // Place rival in safezone while rival's summon stands next to owner.
        map.Terrain.ApplyTerrainAttribute(3, 3, TerrainAttributeType.Safezone, true);
        rival.Position = new Point(3, 3);

        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "must not auto-target own, party, or safezone-owned enemy summons");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, ownSummon).ConfigureAwait(false), Is.False, "own summon refused");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, partySummon).ConfigureAwait(false), Is.False, "party summon refused");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, enemySummon).ConfigureAwait(false), Is.False, "safezone-owned enemy summon refused");
        Assert.That(ownSummon.Health, Is.EqualTo(100_000));
        Assert.That(partySummon.Health, Is.EqualTo(100_000));
        Assert.That(enemySummon.Health, Is.EqualTo(100_000));

        // Alive enemy summoner outside safezone and active owner attack still never allow option 50 to hit summons or players.
        rival.Position = new Point(1, 0);
        rival.IsAlive = true;
        var enemySummonHpBefore = enemySummon.Health;
        var rivalHpBefore = rival.Attributes![Stats.CurrentHealth];
        player.RecordAttackOn(enemySummon);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, enemySummon).ConfigureAwait(false), Is.False, "option 50 must refuse hostile summon");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "option 50 fallback must ignore summons");
        Assert.That(enemySummon.Health, Is.EqualTo(enemySummonHpBefore));

        await map.RemoveAsync(enemySummon).ConfigureAwait(false);
        now = now.AddSeconds(11);
        player.RecordAttackOn(rival);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "option 50 fallback scan must never hit rival player");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False, "option 50 explicit target must never hit rival player");
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
        Assert.That(ownSummon.Health, Is.EqualTo(100_000));
        Assert.That(partySummon.Health, Is.EqualTo(100_000));
    }

    /// <summary>
    /// Option 53 (<see cref="MuunCompanion.IsPvmOnlyOption"/>) never attacks own, party, or rival player summons.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOption53RefusesOwnPartyAndEnemySummonsAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "Owner53";
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: 250);

        var hound = await AddAsync(player, 260, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, hound.ItemSlot).ConfigureAwait(false);

        var ally = await CreateCombatTargetPlayerAsync(player.GameContext, level: 250, name: "Ally53").ConfigureAwait(false);
        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: 250, name: "Rival53").ConfigureAwait(false);
        rival.Position = new Point(10, 10);

        await using var party = player.GameContext.PartyManager.CreateParty();
        Assert.That(await party.AddAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(await party.AddAsync(ally).ConfigureAwait(false), Is.True);

        await using var ownSummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(player)).ConfigureAwait(false);
        await using var partySummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(ally)).ConfigureAwait(false);
        await using var enemySummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(rival)).ConfigureAwait(false);

        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "option 53 fallback scan must skip summons");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, ownSummon).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, partySummon).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, enemySummon).ConfigureAwait(false), Is.False, "option 53 must refuse hostile player's summon");
        Assert.That(ownSummon.Health, Is.EqualTo(100_000));
        Assert.That(partySummon.Health, Is.EqualTo(100_000));
        Assert.That(enemySummon.Health, Is.EqualTo(100_000));
    }

    /// <summary>
    /// Option 50 targets wild monsters only and never hits a rival player or their summon, even while the owner is
    /// actively attacking them via <see cref="HNMO.GameLogic.PlayerActions.HitAction"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AttackSkillOption50AttacksMonstersOnlyUntilOwnerAttacksPlayerAsync()
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: 100);

        var lycan = await AddAsync(player, 243, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, lycan.ItemSlot).ConfigureAwait(false);

        var monster = await SpawnMonsterAsync(player).ConfigureAwait(false);
        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: 100, name: "Bystander").ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(rival).ConfigureAwait(false);
        await using var enemySummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(rival)).ConfigureAwait(false);

        // Fallback scan attacks wild monsters and leaves rival player + summon alone.
        var monsterHpBefore = monster.Health;
        var rivalHpBefore = rival.Attributes![Stats.CurrentHealth];
        var summonHpBefore = enemySummon.Health;
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(monster.Health, Is.LessThan(monsterHpBefore));
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
        Assert.That(enemySummon.Health, Is.EqualTo(summonHpBefore));

        // Once no wild monster remains, neither fallback scan nor direct call hits rival player or summon.
        await player.CurrentMap!.RemoveAsync(monster).ConfigureAwait(false);
        now = now.AddSeconds(11);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "option 50 fallback must ignore rival players and summons");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False, "option 50 must not hit rival");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, enemySummon).ConfigureAwait(false), Is.False, "option 50 must not hit rival summon");
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
        Assert.That(enemySummon.Health, Is.EqualTo(summonHpBefore));

        // Even while the owner attacks the rival via melee HitAction, option 50 must not assist against the rival.
        await rival.AddObserverAsync(player).ConfigureAwait(false);
        var hitAction = new HNMO.GameLogic.PlayerActions.HitAction();
        await hitAction.HitAsync(player, rival, attackAnimation: 0, lookingDirection: Direction.East).ConfigureAwait(false);
        var rivalHpAfterOwnerHit = rival.Attributes[Stats.CurrentHealth];
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False, "option 50 must never hit rival even while owner attacks rival");
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False);
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpAfterOwnerHit));

        // With a wild monster present while LastAttackedTarget still points at rival, fallback scan hits the wild monster only.
        var secondMonster = await SpawnMonsterAsync(player).ConfigureAwait(false);
        var secondMonsterHpBefore = secondMonster.Health;
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(secondMonster.Health, Is.LessThan(secondMonsterHpBefore));
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpAfterOwnerHit));
    }

    /// <summary>
    /// Regression test: no Muun attack skill option (50 or 53) ever targets or damages a player or their summon,
    /// including under periodic ticks, explicit targeting, or active PvP combat, while still damaging monsters.
    /// </summary>
    /// <param name="muunNumber">The Muun item number (243 = Lycan option 50, 260 = Hound option 53).</param>
    /// <param name="requiredLevel">The attacker level needed for the Muun condition.</param>
    /// <returns>A task.</returns>
    [TestCase((short)243, 100)]
    [TestCase((short)260, 250)]
    public async Task MuunNeverDamagesPlayerAsync(short muunNumber, int requiredLevel)
    {
        var (plugIn, player) = await this.CreateAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var now = Evening;
        plugIn.Muuns.UtcNow = () => now;
        PrepareCombatAttacker(player, level: requiredLevel);

        var muun = await AddAsync(player, muunNumber, FirstBagSlot, level: 1).ConfigureAwait(false);
        await plugIn.Muuns.EquipAsync(player, muun.ItemSlot).ConfigureAwait(false);

        var rival = await CreateCombatTargetPlayerAsync(player.GameContext, level: requiredLevel, name: "TargetPlayer").ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(rival).ConfigureAwait(false);
        await using var rivalSummon = await SpawnMonsterAsync(player, new SummonedMonsterIntelligence(rival)).ConfigureAwait(false);

        var rivalHpBefore = rival.Attributes![Stats.CurrentHealth];
        var rivalShieldBefore = rival.Attributes[Stats.CurrentShield];
        var summonHpBefore = rivalSummon.Health;

        // 1. Periodic task tick, fallback scan, and explicit target must not damage the player or their summon.
        await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rivalSummon).ConfigureAwait(false), Is.False);

        // 2. Active PvP attack state (LastAttackedTarget + RecordAttackOn) must still never allow Muun to damage a player.
        player.RecordAttackOn(rival);
        player.LastAttackedTarget.SetTarget(rival);
        now = now.AddSeconds(11);
        await plugIn.ExecuteTaskAsync((GameContext)player.GameContext).ConfigureAwait(false);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rival).ConfigureAwait(false), Is.False);
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player, rivalSummon).ConfigureAwait(false), Is.False);

        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
        Assert.That(rival.Attributes[Stats.CurrentShield], Is.EqualTo(rivalShieldBefore));
        Assert.That(rivalSummon.Health, Is.EqualTo(summonHpBefore));

        // 3. The same Muun still damages a wild monster.
        var monster = await SpawnMonsterAsync(player).ConfigureAwait(false);
        var monsterHpBefore = monster.Health;
        Assert.That(await plugIn.Muuns.TryPerformAttackSkillAsync(player).ConfigureAwait(false), Is.True);
        Assert.That(monster.Health, Is.LessThan(monsterHpBefore));
        Assert.That(rival.Attributes[Stats.CurrentHealth], Is.EqualTo(rivalHpBefore));
    }

    private static async Task WithCleanTagsAsync(Func<Task> test)
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        try
        {
            await test().ConfigureAwait(false);
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        }
    }

    private static void BindIf(bool bound, Item item)
    {
        if (bound)
        {
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));
        }
    }

    private static async Task<Item> AddAsync(Player player, short number, byte slot, byte level)
    {
        var definition = player.GameContext.Configuration.Items.First(d => d.Group == MuunCompanion.MuunGroup && d.Number == number);
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private async Task<(SeasonNineSystemsPlugIn PlugIn, Player Player)> CreateAsync(bool seasonNine = true, int levelUpCost = 10, bool exchange = false)
    {
        var configuration = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, MuunExchangeEnabled = exchange, MuunLevelUpEnergyCosts = [levelUpCost, levelUpCost * 2, levelUpCost * 3] }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([configuration]);
        foreach (var number in new short[] { MuunCompanion.EvolutionStoneNumber, 212, 213, 214, 215, MuunCompanion.EnergyConverterNumber, MuunCompanion.WizardryStoneNumber, 243, 260, 278, 280, 282 })
        {
            gameContext.Configuration.Items.Add(new BasicModel.ItemDefinition { Group = MuunCompanion.MuunGroup, Number = number, Width = 1, Height = 1, Durability = (byte)(number is MuunCompanion.WizardryStoneNumber or MuunCompanion.EvolutionStoneNumber ? 255 : 1) });
        }

        var plugIn = SeasonNineSystemsPlugIn.Get(gameContext)!;
        plugIn.IsSeasonNineRealm = () => seasonNine;
        plugIn.Muuns.StateFile = this._stateFile;
        plugIn.Muuns.UtcNow = () => Evening;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        return (plugIn, player);
    }

    private static void PrepareCombatAttacker(Player player, int level)
    {
        player.Attributes![Stats.Level] = level;
        player.Attributes.AddElement(new SimpleElement(level, AggregateType.AddRaw), Stats.TotalLevel);
        player.Attributes.AddElement(new SimpleElement(100_000, AggregateType.AddRaw), Stats.AttackRatePvm);
        player.Attributes.AddElement(new SimpleElement(100_000, AggregateType.AddRaw), Stats.AttackRatePvp);
        player.Attributes.AddElement(new SimpleElement(500, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(new SimpleElement(500, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
    }

    private static async Task<Monster> SpawnMonsterAsync(Player nearPlayer, INpcIntelligence? intelligence = null)
    {
        var map = nearPlayer.CurrentMap!;
        var def = new BasicModel.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 2,
            ObjectKind = NpcObjectKind.Monster,
            Designation = "Muun Target",
            AttackDelay = TimeSpan.FromMinutes(10),
        };
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100_000 });
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.DefenseBase, Value = 0 });
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.DefensePvm, Value = 0 });
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.DefenseRatePvm, Value = 0 });
        def.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.DamageReceiveDecrement, Value = 1 });
        var spawnArea = new BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = def,
            GameMap = map.Definition,
            X1 = nearPlayer.Position.X,
            X2 = nearPlayer.Position.X,
            Y1 = nearPlayer.Position.Y,
            Y2 = nearPlayer.Position.Y,
            Quantity = 1,
        };
        var monster = new Monster(spawnArea, def, map, NullDropGenerator.Instance, intelligence ?? new Mock<INpcIntelligence>().Object, nearPlayer.GameContext.PlugInManager, nearPlayer.GameContext.PathFinderPool);
        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 100_000;
        await map.AddAsync(monster).ConfigureAwait(false);
        return monster;
    }

    private static async Task<Player> CreateCombatTargetPlayerAsync(IGameContext gameContext, int level, string? name = null)
    {
        var target = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        if (name is not null && target.SelectedCharacter is not null)
        {
            target.SelectedCharacter.Name = name;
        }

        target.Attributes![Stats.Level] = level;
        target.Attributes.AddElement(new SimpleElement(level, AggregateType.AddRaw), Stats.TotalLevel);
        target.Attributes[Stats.CurrentShield] = 0;
        target.Attributes.AddElement(new SimpleElement(100_000, AggregateType.AddRaw), Stats.MaximumHealth);
        target.Attributes[Stats.CurrentHealth] = 100_000;
        return target;
    }
}
