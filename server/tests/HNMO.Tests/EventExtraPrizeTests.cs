// <copyright file="EventExtraPrizeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MiniGames.Doppelganger;
using HNMO.GameLogic.MiniGames.ImperialGuardian;
using HNMO.GameLogic.MiniGames.Kanturu;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Unit tests for the shared <see cref="ExtraEventPrize"/> model, <see cref="EventExtraPrizeService"/>,
/// <see cref="EventExtraPrizePlugIn"/>, and all 7 mini-games in PR 1.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventExtraPrizeTests
{
    private const byte FirstBagSlot = 12;

    /// <summary>Verifies extra prize is off by default across every event configuration.</summary>
    [Test]
    public void ExtraPrize_IsOffByDefaultAcrossAllEventConfigs()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BloodCastleStartConfiguration.Default.ExtraPrize.Enabled, Is.False);
            Assert.That(DevilSquareStartConfiguration.Default.ExtraPrize.Enabled, Is.False);
            Assert.That(ChaosCastleStartConfiguration.Default.ExtraPrize.Enabled, Is.False);
            Assert.That(IllusionTempleStartConfiguration.Default.ExtraPrize.Enabled, Is.False);
            Assert.That(KanturuStartConfiguration.Default.ExtraPrize.Enabled, Is.False);
            Assert.That(new DoppelgangerEventDefinition().ExtraPrize.Enabled, Is.False);
            Assert.That(new ImperialGuardianEventDefinition().ExtraPrize.Enabled, Is.False);
            Assert.That(BloodCastleStartConfiguration.Default.ExtraPrize.Zen, Is.Zero);
            Assert.That(BloodCastleStartConfiguration.Default.ExtraPrize.Items, Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that with the switch off, none of the 7 mini-games change a player's Zen,
    /// inventory, or ledger, even if Zen and item entries were filled in.
    /// </summary>
    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    [TestCase(MiniGameType.IllusionTemple)]
    [TestCase(MiniGameType.Doppelganger)]
    [TestCase(MiniGameType.ImperialGuardian)]
    [TestCase(MiniGameType.Kanturu)]
    public async Task WhenSwitchIsOff_NothingChangesForAnyMiniGameAsync(MiniGameType type)
    {
        var configuredOff = new ExtraEventPrize
        {
            Enabled = false,
            Recipients = ExtraEventPrizeRecipients.AllFinishers,
            Zen = 500_000,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 2, Level = 0, ChancePercent = 100 }],
        };

        var (gameContext, bless) = CreateGameWithBless(configuredOff, type);
        var player = await CreateAccountPlayerAsync(gameContext, "off-user", "OffHero").ConfigureAwait(false);
        player.IsAlive = true;
        var moneyBefore = player.Money;

        await RunMiniGameOutcomeAsync(gameContext, player, type, isSuccess: true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(moneyBefore), $"{type}: Zen must not change when switch is off.");
            Assert.That(player.Inventory!.Items.Count(i => i.Definition == bless), Is.Zero, $"{type}: items must not change when switch is off.");
        });
        Assert.That(await AllLedgerRowsAsync(player).ConfigureAwait(false), Is.Empty, $"{type}: no ledger rows may be written when switch is off.");
    }

    /// <summary>
    /// Verifies ChancePercent &lt;= 0 (or NaN) never rolls and probability rolls happen once per run without re-rolling on retry.
    /// </summary>
    [Test]
    public async Task ChanceZeroNeverRolls_AndPartialChancePreRollsOnlyOncePerRunAsync()
    {
        var (gameContext, bless) = CreateGameWithBless();
        var player = await CreateAccountPlayerAsync(gameContext, "chance-acc", "ChanceHero").ConfigureAwait(false);

        var zeroPrize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 0,
            Items =
            [
                new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = 0 },
                new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = double.NaN },
            ],
        };

        var alwaysWinRng = new Mock<IRandomizer>();
        alwaysWinRng.Setup(r => r.NextDouble()).Returns(0.0);

        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, zeroPrize, "bc-l1", "run-zero", [player], [player], true, "BC 1", "HL 1", alwaysWinRng.Object).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(await AllLedgerRowsAsync(player).ConfigureAwait(false), Is.Empty);

        var halfChancePrize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 0,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = 50 }],
        };

        // Fill bag so the first pre-roll hits (0.20 < 0.50) and waits in the ledger.
        var fillers = await FillBagAsync(player).ConfigureAwait(false);
        var hitThenMissRng = new Mock<IRandomizer>();
        hitThenMissRng.SetupSequence(r => r.NextDouble()).Returns(0.20).Returns(0.99);

        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, halfChancePrize, "bc-l1", "run-reroll-check", [player], [player], true, "BC 1", "HL 1", hitThenMissRng.Object).ConfigureAwait(false);

        // Retrying the same run with a miss roll (0.99) must reuse the single pre-rolled row rather than re-rolling.
        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, halfChancePrize, "bc-l1", "run-reroll-check", [player], [player], true, "BC 1", "HL 1", hitThenMissRng.Object).ConfigureAwait(false);

        hitThenMissRng.Verify(r => r.NextDouble(), Times.Once, "Pre-roll must run once per player and run.");
        foreach (var filler in fillers)
        {
            await player.Inventory.RemoveItemAsync(filler).ConfigureAwait(false);
        }

        await new EventExtraPrizePlugIn().PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies Zen cap overflow (including int32 overflow edge) and BackupInventory keep the batch waiting atomically.
    /// </summary>
    [Test]
    public async Task ZenCapAndBackupInventoryDeferDeliveryAtomicallyUntilSpaceIsFreeAsync()
    {
        var (gameContext, bless) = CreateGameWithBless();
        gameContext.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var player = await CreateAccountPlayerAsync(gameContext, "zencap-acc", "ZenHero").ConfigureAwait(false);
        player.Money = 1_600_000_000;

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 600_000_000, // 1.6B + 0.6B = 2.2B > 2.0B (also overflows signed int32)
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = 100 }],
        };

        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, prize, "ds-l1", "run-zencap", [player], [player], true, "DS 1", "DS 1").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(1_600_000_000));
            Assert.That(player.Inventory!.Items, Is.Empty, "Item must roll back atomically when Zen would exceed cap.");
        });
        Assert.That(await PendingCountAsync(player).ConfigureAwait(false), Is.EqualTo(1));

        // Spend Zen so it now fits, but keep BackupInventory non-null (simulated open trade/crafting dialog).
        player.Money = 1_000_000_000;
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        var plugIn = new EventExtraPrizePlugIn();
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(await PendingCountAsync(player).ConfigureAwait(false), Is.EqualTo(1), "BackupInventory must defer delivery.");

        player.BackupInventory = null;
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(1_600_000_000));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
        });
        Assert.That(await PendingCountAsync(player).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Verifies full-bag atomic rollback and once-only delivery on login/relog via EventExtraPrizePlugIn.</summary>
    [Test]
    public async Task PartialBagSpaceRollsBackAllItemsAndDeliversOnceOnReconnectAsync()
    {
        var (gameContext, bless) = CreateGameWithBless();
        var player = await CreateAccountPlayerAsync(gameContext, "bag-acc", "BagHero").ConfigureAwait(false);
        var fillers = await FillBagAsync(player).ConfigureAwait(false);
        // Leave only ONE slot free while the prize tries to give TWO items plus Zen.
        await player.Inventory!.RemoveItemAsync(fillers[0]).ConfigureAwait(false);

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 250_000,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 2, ChancePercent = 100 }],
        };

        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, prize, "cc-l1", "run-partial-bag", [player], [player], true, "CC 1", "HNL 1").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.Zero, "Zen must not be added when items did not all fit.");
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.Zero, "First jewel must roll back when second does not fit.");
        });
        Assert.That(await PendingCountAsync(player).ConfigureAwait(false), Is.EqualTo(1));

        await player.Inventory.RemoveItemAsync(fillers[1]).ConfigureAwait(false);
        var plugIn = new EventExtraPrizePlugIn();
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(250_000));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(2));
        });
        Assert.That(await PendingCountAsync(player).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Verifies Arena exclusion, Classic inactive item filtering, level clamping, and count clamping.</summary>
    [Test]
    public async Task EnforcesArenaExclusion_ClassicInactiveItems_AndLevelCountClampsAsync()
    {
        var (gameContext, bless) = CreateGameWithBless();
        var sword = new BasicModel.ItemDefinition
        {
            Name = "Short Sword",
            Group = 0,
            Number = 1,
            Width = 1,
            Height = 2,
            Durability = 20,
            MaximumItemLevel = 11,
            IsActive = true,
        };
        var season9Item = new BasicModel.ItemDefinition
        {
            Name = "Season 9 Item",
            Group = 14,
            Number = 200,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = false,
        };
        gameContext.Configuration.Items.Add(sword);
        gameContext.Configuration.Items.Add(season9Item);

        var player = await CreateAccountPlayerAsync(gameContext, "rules-acc", "RulesHero").ConfigureAwait(false);
        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 100_000,
            Items =
            [
                new ExtraEventPrizeItem { Group = 0, Number = 1, Count = 1, Level = 15, ChancePercent = 100 },
                new ExtraEventPrizeItem { Group = 14, Number = 200, Count = 2, Level = 0, ChancePercent = 100 },
                new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 25, Level = 15, ChancePercent = 100 },
            ],
        };

        // Under Arena rules nothing is queued or granted.
        ArenaRules.ActiveForTests.Value = true;
        try
        {
            await EventExtraPrizeService.GrantForEventAsync(
                gameContext, prize, "bc-l1", "run-arena", [player], [player], true, "BC 1", "HL 1").ConfigureAwait(false);
            Assert.That(player.Money, Is.Zero);
            Assert.That(player.Inventory!.Items, Is.Empty);
            Assert.That(await AllLedgerRowsAsync(player).ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            ArenaRules.ActiveForTests.Value = null;
        }

        // Outside Arena: active sword clamps level to MaximumItemLevel (11); inactive item is skipped; count 25 clamps to 20.
        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, prize, "bc-l1", "run-clamps", [player], [player], true, "BC 1", "HL 1").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(100_000));
            Assert.That(player.Inventory!.Items.Single(i => i.Definition == sword).Level, Is.EqualTo(11));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == season9Item), Is.Zero);
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(20));
        });
    }

    /// <summary>Verifies DevilSquare sets rank-1 Winner and distinguishes Winners vs AllFinishers.</summary>
    [Test]
    public async Task DevilSquare_RankOneIsWinner_AndRespectsRecipientChoiceAsync()
    {
        var prize = EnabledZenPrize(10_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.DevilSquare);
        var lowScorer = await CreateAccountPlayerAsync(gameContext, "ds-low", "LowScorer").ConfigureAwait(false);
        var topScorer = await CreateAccountPlayerAsync(gameContext, "ds-top", "TopScorer").ConfigureAwait(false);

        await using var ds = new DevilSquareContext(new MiniGameMapKey(9, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.DevilSquare, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(ds, "OnGameStartAsync", (ICollection<Player>)[lowScorer, topScorer]).ConfigureAwait(false);

        var states = (IDictionary)typeof(DevilSquareContext).GetField("_gameStates", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ds)!;
        var topState = states[topScorer.Name]!;
        topState.GetType().GetMethod("AddScore")!.Invoke(topState, [500]);

        await InvokeNonPublicAsync(ds, "GameEndedAsync", (ICollection<Player>)[lowScorer, topScorer]).ConfigureAwait(false);

        var winner = typeof(DevilSquareContext).GetProperty("Winner", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ds);
        Assert.Multiple(() =>
        {
            Assert.That(winner, Is.SameAs(topScorer));
            Assert.That(topScorer.Money, Is.EqualTo(10_000));
            Assert.That(lowScorer.Money, Is.Zero);
        });

        // With AllFinishers on a second run, both receive it.
        var dsStartPlugIn = (DevilSquareStartPlugIn)gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.DevilSquare)!;
        dsStartPlugIn.Configuration!.ExtraPrize.Recipients = ExtraEventPrizeRecipients.AllFinishers;
        await using var dsAll = new DevilSquareContext(new MiniGameMapKey(9, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.DevilSquare, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(dsAll, "OnGameStartAsync", (ICollection<Player>)[lowScorer, topScorer]).ConfigureAwait(false);
        await InvokeNonPublicAsync(dsAll, "GameEndedAsync", (ICollection<Player>)[lowScorer, topScorer]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(topScorer.Money, Is.EqualTo(20_000));
            Assert.That(lowScorer.Money, Is.EqualTo(10_000));
        });
    }

    /// <summary>Verifies ChaosCastle leaves Winner null when all players died and awards alive Winner when surviving.</summary>
    [Test]
    public async Task ChaosCastle_AllDeadHasNoWinner_AliveSurvivorWinsExtraPrizeAsync()
    {
        var prize = EnabledZenPrize(15_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.ChaosCastle);
        var deadOne = await CreateAccountPlayerAsync(gameContext, "cc-d1", "DeadOne").ConfigureAwait(false);
        var deadTwo = await CreateAccountPlayerAsync(gameContext, "cc-d2", "DeadTwo").ConfigureAwait(false);
        deadOne.IsAlive = false;
        deadTwo.IsAlive = false;

        await using var ccAllDead = new ChaosCastleContext(new MiniGameMapKey(18, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.ChaosCastle, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(ccAllDead, "OnGameStartAsync", (ICollection<Player>)[deadOne, deadTwo]).ConfigureAwait(false);
        await InvokeNonPublicAsync(ccAllDead, "GameEndedAsync", (ICollection<Player>)[deadOne, deadTwo]).ConfigureAwait(false);

        var deadWinner = typeof(ChaosCastleContext).GetProperty("Winner", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ccAllDead);
        Assert.Multiple(() =>
        {
            Assert.That(deadWinner, Is.Null);
            Assert.That(deadOne.Money, Is.Zero);
            Assert.That(deadTwo.Money, Is.Zero);
        });

        deadTwo.IsAlive = true;
        await using var ccSurvivor = new ChaosCastleContext(new MiniGameMapKey(18, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.ChaosCastle, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(ccSurvivor, "OnGameStartAsync", (ICollection<Player>)[deadOne, deadTwo]).ConfigureAwait(false);
        await InvokeNonPublicAsync(ccSurvivor, "GameEndedAsync", (ICollection<Player>)[deadOne, deadTwo]).ConfigureAwait(false);

        var aliveWinner = typeof(ChaosCastleContext).GetProperty("Winner", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ccSurvivor);
        Assert.Multiple(() =>
        {
            Assert.That(aliveWinner, Is.SameAs(deadTwo));
            Assert.That(deadTwo.Money, Is.EqualTo(15_000));
            Assert.That(deadOne.Money, Is.Zero);
        });
    }

    /// <summary>
    /// Verifies Chaos Castle with all players dead sets no winner, sends failed end notices (even for rank 1),
    /// skips Winner-dependent rewards while preserving rank-based normal rewards and ranking order.
    /// </summary>
    [Test]
    public async Task ChaosCastle_AllDead_HasNoWinnerAndFailedEndNotice_WhileKeepingRankingAndNormalPrizesAsync()
    {
        var dropGen = new Mock<IDropGenerator>();
        dropGen.Setup(d => d.GenerateItemDrop(It.IsAny<DropItemGroup>()))
            .Returns<DropItemGroup>(group => group.PossibleItems.FirstOrDefault() is { } itemDef
                ? new Item { Definition = itemDef, Durability = itemDef.Durability }
                : null);

        var (gameContext, bless) = CreateGameWithBless(EnabledZenPrize(15_000, ExtraEventPrizeRecipients.Winners), MiniGameType.ChaosCastle, dropGen.Object);
        var deadTop = await CreateAccountPlayerAsync(gameContext, "cc-all-1", "DeadTop").ConfigureAwait(false);
        var deadLow = await CreateAccountPlayerAsync(gameContext, "cc-all-2", "DeadLow").ConfigureAwait(false);
        var topNotice = Mock.Get(deadTop.ViewPlugIns.GetPlugIn<IChaosCastleScoreTableViewPlugin>()!);
        var lowNotice = Mock.Get(deadLow.ViewPlugIns.GetPlugIn<IChaosCastleScoreTableViewPlugin>()!);

        var def = CreateMiniGameDef(gameContext, MiniGameType.ChaosCastle, 1);
        def.SaveRankingStatistics = true;

        var jewelGroup = new BasicModel.DropItemGroup { Id = Guid.NewGuid(), Chance = 1.0 };
        jewelGroup.PossibleItems.Add(bless);
        def.Rewards.Add(new BasicModel.MiniGameReward
        {
            Id = Guid.NewGuid(),
            RewardType = MiniGameRewardType.ItemDrop,
            RewardAmount = 1,
            ItemReward = jewelGroup,
            RequiredSuccess = MiniGameSuccessFlags.Winner | MiniGameSuccessFlags.Alive,
        });
        def.Rewards.Add(new BasicModel.MiniGameReward
        {
            Id = Guid.NewGuid(),
            Rank = 1,
            RewardType = MiniGameRewardType.Money,
            RewardAmount = 50_000,
            RequiredSuccess = MiniGameSuccessFlags.None,
        });
        def.Rewards.Add(new BasicModel.MiniGameReward
        {
            Id = Guid.NewGuid(),
            RewardType = MiniGameRewardType.Money,
            RewardAmount = 30_000,
            RequiredSuccess = MiniGameSuccessFlags.Winner,
        });

        await using var cc = new ChaosCastleContext(new MiniGameMapKey(18, 1, string.Empty), def, gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(cc, "OnGameStartAsync", (ICollection<Player>)[deadLow, deadTop]).ConfigureAwait(false);

        var states = (IDictionary)typeof(ChaosCastleContext).GetField("_gameStates", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cc)!;
        var topState = states[deadTop.Name]!;
        topState.GetType().GetMethod("AddScore")!.Invoke(topState, [500]);

        deadTop.IsAlive = false;
        deadLow.IsAlive = false;

        await InvokeNonPublicAsync(cc, "GameEndedAsync", (ICollection<Player>)[deadLow, deadTop]).ConfigureAwait(false);

        var winner = typeof(ChaosCastleContext).GetProperty("Winner", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(cc);
        using var rankContext = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(MiniGameRankingEntry), false, gameContext.Configuration);
        var rankings = (await rankContext.GetAsync<MiniGameRankingEntry>().ConfigureAwait(false))
            .OrderBy(r => r.Rank)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(winner, Is.Null, "Nobody survived, so Winner must stay null.");
            Assert.That(deadTop.Money, Is.EqualTo(50_000), "Rank 1 normal non-winner reward still pays; Winner-only (30k) and Winners ExtraPrize (15k) do not.");
            Assert.That(deadLow.Money, Is.Zero);
            Assert.That(deadTop.Inventory!.Items, Is.Empty, "Winner|Alive item reward must not drop when nobody survived.");
            Assert.That(deadLow.Inventory!.Items, Is.Empty);
            Assert.That(rankings, Has.Count.EqualTo(2));
            Assert.That(rankings[0].Rank, Is.EqualTo(1));
            Assert.That(rankings[0].Character, Is.SameAs(deadTop.SelectedCharacter));
            Assert.That(rankings[0].Score, Is.EqualTo(500));
            Assert.That(rankings[1].Rank, Is.EqualTo(2));
            Assert.That(rankings[1].Character, Is.SameAs(deadLow.SelectedCharacter));
            Assert.That(rankings[1].Score, Is.Zero);
        });
        dropGen.Verify(d => d.GenerateItemDrop(It.IsAny<DropItemGroup>()), Times.Never);
        topNotice.Verify(v => v.ShowScoreTableAsync(false, deadTop.Name, 0, 0, 0), Times.Once);
        topNotice.Verify(v => v.ShowScoreTableAsync(true, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        lowNotice.Verify(v => v.ShowScoreTableAsync(false, deadLow.Name, 0, 0, 0), Times.Once);
        lowNotice.Verify(v => v.ShowScoreTableAsync(true, It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        Assert.That(await AllLedgerRowsAsync(deadTop).ConfigureAwait(false), Is.Empty);
        Assert.That(await AllLedgerRowsAsync(deadLow).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Verifies exact behavior when a winner's connection drops at event end:
    /// if still in the finishers snapshot with a selected character while disconnecting, the reward is queued in the ledger and delivers on next login;
    /// if disconnect cleanup has already removed the player from the event or cleared the character before grant, nothing is queued.
    /// </summary>
    [Test]
    public async Task WinnerDisconnectsAtEventEnd_QueuedWhenStillFinisherAndDeliveredOnRelogin_OrSkippedIfAlreadyRemovedAsync()
    {
        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Recipients = ExtraEventPrizeRecipients.Winners,
            Zen = 25_000,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, ChancePercent = 100 }],
        };
        var (gameContext, bless) = CreateGameWithBless(prize, MiniGameType.BloodCastle);
        var map = gameContext.Configuration.Maps.First();
        map.IsActive = true;
        map.SafezoneMap = map;
        map.ExitGates.Add(new BasicModel.ExitGate { Map = map, IsSpawnGate = true });

        // Case A: connection drops right as the event ends while still in the finishers snapshot (PlayerState == Disconnected).
        var accountId = Guid.NewGuid();
        var droppingWinner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        droppingWinner.Account = new BasicModel.Account { Id = accountId, LoginName = "bc-drop-win" };
        droppingWinner.SelectedCharacter!.Name = "DropWinner";
        await droppingWinner.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);

        await using var bcInSnapshot = new BloodCastleContext(new MiniGameMapKey(11, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.BloodCastle, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(bcInSnapshot, "OnGameStartAsync", (ICollection<Player>)[droppingWinner]).ConfigureAwait(false);
        typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bcInSnapshot, droppingWinner);
        await InvokeNonPublicAsync(bcInSnapshot, "GameEndedAsync", (ICollection<Player>)[droppingWinner]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(droppingWinner.IsConnected, Is.False);
            Assert.That(droppingWinner.Money, Is.Zero, "Disconnecting session bag must not be mutated mid-teardown.");
            Assert.That(droppingWinner.Inventory!.Items, Is.Empty);
        });
        Assert.That(await PendingCountAsync(droppingWinner).ConfigureAwait(false), Is.EqualTo(1), "Prize must be queued in the ledger for next login.");

        var reloggedWinner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        reloggedWinner.Account = new BasicModel.Account { Id = accountId, LoginName = "bc-drop-win" };
        reloggedWinner.SelectedCharacter!.Name = "DropWinner";
        await new EventExtraPrizePlugIn().PlayerStateChangedAsync(reloggedWinner, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(reloggedWinner.Money, Is.EqualTo(25_000));
            Assert.That(reloggedWinner.Inventory!.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
        });
        Assert.That(await PendingCountAsync(reloggedWinner).ConfigureAwait(false), Is.Zero);

        // Case B: player disconnected and left the event / cleared character before StopAsync snapshots finishers -> not awarded at all.
        var earlyDropWinner = await CreateAccountPlayerAsync(gameContext, "bc-early-drop", "EarlyDrop").ConfigureAwait(false);
        var mate = await CreateAccountPlayerAsync(gameContext, "bc-stay", "StayFinisher").ConfigureAwait(false);
        await using var bcEarly = new BloodCastleContext(new MiniGameMapKey(11, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.BloodCastle, 1), gameContext, CreateMapInitializer());
        Assert.That(await bcEarly.TryEnterAsync(earlyDropWinner).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        Assert.That(await bcEarly.TryEnterAsync(mate).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        earlyDropWinner.CurrentMap = bcEarly.Map;
        await bcEarly.Map.AddAsync(earlyDropWinner).ConfigureAwait(false);
        await InvokeNonPublicAsync(bcEarly, "OnGameStartAsync", (ICollection<Player>)[earlyDropWinner, mate]).ConfigureAwait(false);
        typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bcEarly, earlyDropWinner);

        await earlyDropWinner.DisconnectAsync().ConfigureAwait(false);
        await InvokeNonPublicAsync(bcEarly, "StopAsync").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(earlyDropWinner.SelectedCharacter, Is.Null);
            Assert.That(mate.Money, Is.Zero, "Non-winning finisher does not receive Winners prize.");
        });
        Assert.That(await AllLedgerRowsAsync(earlyDropWinner).ConfigureAwait(false), Is.Empty, "Removed disconnected player must not be queued.");

        // Calling GrantForEventAsync even if SelectedCharacter was already cleared on a stale finisher reference also does not crash or queue.
        await EventExtraPrizeService.GrantForEventAsync(
            gameContext, prize, "bloodcastle-l1", "stale-null-char", [earlyDropWinner], [earlyDropWinner], true, "Blood Castle 1", "Huyết Lâu 1").ConfigureAwait(false);
        Assert.That(await AllLedgerRowsAsync(earlyDropWinner).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Verifies BloodCastle gives Winners prize to winner + winning party and AllFinishers to everyone (even on timeout).</summary>
    [Test]
    public async Task BloodCastle_WinnerAndWinningPartyVsAllFinishersAsync()
    {
        var prize = EnabledZenPrize(20_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.BloodCastle);
        var winner = await CreateAccountPlayerAsync(gameContext, "bc-w", "BcWin").ConfigureAwait(false);
        var mate = await CreateAccountPlayerAsync(gameContext, "bc-m", "BcMate").ConfigureAwait(false);
        var rival = await CreateAccountPlayerAsync(gameContext, "bc-r", "BcRival").ConfigureAwait(false);
        await using var party = new Party(new PartyManager(5, NullLogger<Party>.Instance), 5, NullLogger<Party>.Instance);
        winner.Party = party;
        mate.Party = party;

        await using var bcWon = new BloodCastleContext(new MiniGameMapKey(11, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.BloodCastle, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(bcWon, "OnGameStartAsync", (ICollection<Player>)[winner, mate, rival]).ConfigureAwait(false);
        typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bcWon, winner);
        await InvokeNonPublicAsync(bcWon, "GameEndedAsync", (ICollection<Player>)[winner, mate, rival]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(winner.Money, Is.EqualTo(20_000));
            Assert.That(mate.Money, Is.EqualTo(20_000));
            Assert.That(rival.Money, Is.Zero);
        });

        // Timeout (no winner) with AllFinishers gives to everybody who finished.
        var bcStartPlugIn = (BloodCastleStartPlugIn)gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.BloodCastle)!;
        bcStartPlugIn.Configuration!.ExtraPrize.Recipients = ExtraEventPrizeRecipients.AllFinishers;
        await using var bcTimeout = new BloodCastleContext(new MiniGameMapKey(11, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.BloodCastle, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(bcTimeout, "OnGameStartAsync", (ICollection<Player>)[winner, mate, rival]).ConfigureAwait(false);
        await InvokeNonPublicAsync(bcTimeout, "GameEndedAsync", (ICollection<Player>)[winner, mate, rival]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(winner.Money, Is.EqualTo(40_000));
            Assert.That(mate.Money, Is.EqualTo(40_000));
            Assert.That(rival.Money, Is.EqualTo(20_000));
        });
    }

    /// <summary>Verifies IllusionTemple honors Winners vs AllFinishers (including draw handling) while preserving WinnerPrize.</summary>
    [Test]
    public async Task IllusionTemple_SupportsWinnersAndAllFinishersWithoutBreakingWinnerPrizeAsync()
    {
        var prize = EnabledZenPrize(30_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.IllusionTemple);
        var allied = await CreateAccountPlayerAsync(gameContext, "it-a", "AlliedHero").ConfigureAwait(false);
        var illusion = await CreateAccountPlayerAsync(gameContext, "it-b", "IllusionHero").ConfigureAwait(false);

        var startPlugIn = (IllusionTempleStartPlugIn)gameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.IllusionTemple)!;
        startPlugIn.Configuration!.WinnerPrize = new PrizeBag { Zen = 5_000 };

        await using var itWon = new IllusionTempleContext(new MiniGameMapKey(45, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.IllusionTemple, 1), gameContext, CreateMapInitializer());
        itWon.PreparationDuration = TimeSpan.Zero;
        var teams = (IDictionary)typeof(IllusionTempleContext).GetField("_teams", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(itWon)!;
        teams[allied] = IllusionTempleTeam.AlliedForces;
        teams[illusion] = IllusionTempleTeam.IllusionForces;
        itWon.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);
        await InvokeNonPublicAsync(itWon, "OnGameStartAsync", (ICollection<Player>)[allied, illusion]).ConfigureAwait(false);
        await InvokeNonPublicAsync(itWon, "GameEndedAsync", (ICollection<Player>)[allied, illusion]).ConfigureAwait(false);

        var itLedger = (await AllLedgerRowsAsync(allied).ConfigureAwait(false))
            .Single(r => r.Kind == EventExtraPrizeService.WaitingRewardKind);
        using (var reasonDoc = JsonDocument.Parse(itLedger.Detail!))
        {
            Assert.That(reasonDoc.RootElement.GetProperty("reasonEn").GetString(), Is.EqualTo("Illusion Temple 1"));
            Assert.That(reasonDoc.RootElement.GetProperty("reasonVi").GetString(), Is.EqualTo("Đền Ảo Ảnh 1"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(allied.Money, Is.EqualTo(35_000), "Winner receives both WinnerPrize and ExtraPrize.");
            Assert.That(illusion.Money, Is.Zero);
        });

        // Draw under AllFinishers awards extra prize to everybody who finished while WinnerPrize pays nobody.
        startPlugIn.Configuration.ExtraPrize.Recipients = ExtraEventPrizeRecipients.AllFinishers;
        await using var itDraw = new IllusionTempleContext(new MiniGameMapKey(45, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.IllusionTemple, 1), gameContext, CreateMapInitializer());
        itDraw.PreparationDuration = TimeSpan.Zero;
        var drawTeams = (IDictionary)typeof(IllusionTempleContext).GetField("_teams", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(itDraw)!;
        drawTeams[allied] = IllusionTempleTeam.AlliedForces;
        drawTeams[illusion] = IllusionTempleTeam.IllusionForces;
        await InvokeNonPublicAsync(itDraw, "OnGameStartAsync", (ICollection<Player>)[allied, illusion]).ConfigureAwait(false);
        await InvokeNonPublicAsync(itDraw, "GameEndedAsync", (ICollection<Player>)[allied, illusion]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(allied.Money, Is.EqualTo(65_000));
            Assert.That(illusion.Money, Is.EqualTo(30_000));
        });
    }

    /// <summary>Verifies Doppelganger gives ExtraPrize on Success only (not on failed defense, and not to failed players).</summary>
    [Test]
    public async Task Doppelganger_GrantsOnSuccessOnlyAndExcludesAlreadyFailedPlayersAsync()
    {
        var prize = EnabledZenPrize(40_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.Doppelganger);
        var survivor = await CreateAccountPlayerAsync(gameContext, "dg-ok", "DgSurvivor").ConfigureAwait(false);
        var diedEarlier = await CreateAccountPlayerAsync(gameContext, "dg-fail", "DgFailed").ConfigureAwait(false);

        // Success run: survivor gets it; diedEarlier already in _playerResults does not.
        await using var dgSuccess = new DoppelgangerContext(new MiniGameMapKey(65, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.Doppelganger, 1), gameContext, CreateMapInitializer());
        var results = (IDictionary)typeof(DoppelgangerContext).GetField("_playerResults", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dgSuccess)!;
        results[diedEarlier] = DoppelgangerResult.Failed;
        await InvokeNonPublicAsync(dgSuccess, "GameEndedAsync", (ICollection<Player>)[survivor, diedEarlier]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(survivor.Money, Is.EqualTo(40_000));
            Assert.That(diedEarlier.Money, Is.Zero);
        });

        // Defense failed run: nobody receives extra prize.
        await using var dgFailed = new DoppelgangerContext(new MiniGameMapKey(65, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.Doppelganger, 1), gameContext, CreateMapInitializer());
        typeof(DoppelgangerContext).GetField("_goalCount", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(dgFailed, 3);
        await InvokeNonPublicAsync(dgFailed, "GameEndedAsync", (ICollection<Player>)[survivor]).ConfigureAwait(false);

        Assert.That(survivor.Money, Is.EqualTo(40_000));
    }

    /// <summary>Verifies ImperialGuardian grants once on CompleteAsync and grants nothing on FailAsync.</summary>
    [Test]
    public async Task ImperialGuardian_GrantsOnceOnCompleteAndNothingOnFailAsync()
    {
        var prize = EnabledZenPrize(50_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.ImperialGuardian);
        var hero = await CreateAccountPlayerAsync(gameContext, "ig-acc", "IgHero").ConfigureAwait(false);

        // FailAsync grants nothing.
        await using var igFail = new ImperialGuardianContext(new MiniGameMapKey(69, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.ImperialGuardian, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(igFail, "FailAsync").ConfigureAwait(false);
        await InvokeNonPublicAsync(igFail, "GameEndedAsync", (ICollection<Player>)[hero]).ConfigureAwait(false);
        Assert.That(hero.Money, Is.Zero);

        // CompleteAsync grants once; subsequent GameEndedAsync must not duplicate.
        await using var igWin = new ImperialGuardianContext(new MiniGameMapKey(69, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.ImperialGuardian, 1), gameContext, CreateMapInitializer());
        Assert.That(await igWin.TryEnterAsync(hero).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        await InvokeNonPublicAsync(igWin, "CompleteAsync").ConfigureAwait(false);
        await InvokeNonPublicAsync(igWin, "GameEndedAsync", (ICollection<Player>)[hero]).ConfigureAwait(false);

        Assert.That(hero.Money, Is.EqualTo(50_000));
    }

    /// <summary>Verifies Kanturu grants immediately in OpenElphisBarrierAsync when !TowerMode, once only, and never in TowerMode or defeat.</summary>
    [Test]
    public async Task Kanturu_GrantsOnceOnNonTowerVictoryAndNeverInTowerModeOrDefeatAsync()
    {
        var prize = EnabledZenPrize(60_000, ExtraEventPrizeRecipients.Winners);
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.Kanturu);
        var hero = await CreateAccountPlayerAsync(gameContext, "kt-acc", "KanturuHero").ConfigureAwait(false);

        // Normal battle victory -> OpenElphisBarrierAsync delivers immediately without waiting for GameEndedAsync.
        await using var ktBattle = new KanturuContext(new MiniGameMapKey(39, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.Kanturu, 1), gameContext, CreateMapInitializer());
        Assert.That(await ktBattle.TryEnterAsync(hero).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        typeof(KanturuContext).GetField("_isVictory", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(ktBattle, 1);
        await InvokeNonPublicAsync(ktBattle, "OpenElphisBarrierAsync").ConfigureAwait(false);
        Assert.That(hero.Money, Is.EqualTo(60_000), "Must deliver immediately on Nightmare victory without waiting 23h.");

        await InvokeNonPublicAsync(ktBattle, "GameEndedAsync", (ICollection<Player>)[hero]).ConfigureAwait(false);
        Assert.That(hero.Money, Is.EqualTo(60_000), "GameEndedAsync must not duplicate delivery.");

        // Defeat grants nothing.
        await using var ktDefeat = new KanturuContext(new MiniGameMapKey(39, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.Kanturu, 1), gameContext, CreateMapInitializer());
        await InvokeNonPublicAsync(ktDefeat, "GameEndedAsync", (ICollection<Player>)[hero]).ConfigureAwait(false);
        Assert.That(hero.Money, Is.EqualTo(60_000));

        // TowerMode never grants extra prize.
        await using var ktTower = new KanturuContext(new MiniGameMapKey(39, 1, string.Empty), CreateMiniGameDef(gameContext, MiniGameType.Kanturu, 1), gameContext, CreateMapInitializer());
        typeof(KanturuContext).GetProperty("TowerMode")!.SetValue(ktTower, true);
        typeof(KanturuContext).GetField("_isVictory", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(ktTower, 1);
        Assert.That(await ktTower.TryEnterAsync(hero).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        await InvokeNonPublicAsync(ktTower, "OpenElphisBarrierAsync").ConfigureAwait(false);
        await InvokeNonPublicAsync(ktTower, "GameEndedAsync", (ICollection<Player>)[hero]).ConfigureAwait(false);
        Assert.That(hero.Money, Is.EqualTo(60_000), "TowerMode must never pay extra prizes.");
    }

    /// <summary>Verifies Season 9 items (including Pentagrams) initialize properly, clamp levels, and stay untouched when switch is off.</summary>
    [Test]
    public async Task Season9_PentagramItemInitializesElementAndRespectsSwitchOffAsync()
    {
        var offPrize = new ExtraEventPrize
        {
            Enabled = false,
            Zen = 90_000,
            Items = [new ExtraEventPrizeItem { Group = 12, Number = 200, Count = 1, Level = 15, ChancePercent = 100 }],
        };
        var (gameContext, _) = CreateGameWithBless(offPrize, MiniGameType.Doppelganger);
        var pentagram = new BasicModel.ItemDefinition
        {
            Name = "Muren's Book of Magic",
            Group = 12,
            Number = 200,
            Width = 1,
            Height = 1,
            Durability = 255,
            MaximumItemLevel = 15,
            IsActive = true,
        };
        gameContext.Configuration.Items.Add(pentagram);

        var hero = await CreateAccountPlayerAsync(gameContext, "s9-acc", "S9Hero").ConfigureAwait(false);
        await RunMiniGameOutcomeAsync(gameContext, hero, MiniGameType.Doppelganger, isSuccess: true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(hero.Money, Is.Zero);
            Assert.That(hero.Inventory!.Items, Is.Empty);
        });

        var dgPlugIn = gameContext.FeaturePlugIns.GetPlugIn<DoppelgangerFeaturePlugIn>()!;
        dgPlugIn.Configuration!.ExtraPrize.Enabled = true;
        await RunMiniGameOutcomeAsync(gameContext, hero, MiniGameType.Doppelganger, isSuccess: true).ConfigureAwait(false);

        var delivered = hero.Inventory!.Items.Single(i => i.Definition == pentagram);
        Assert.Multiple(() =>
        {
            Assert.That(hero.Money, Is.EqualTo(90_000));
            Assert.That(delivered.Level, Is.EqualTo(15));
            Assert.That(delivered.PentagramElement, Is.InRange((byte)1, (byte)5), "Season 9 Pentagram must receive a valid element.");
        });
    }

    /// <summary>Verifies non-stackable, non-wearable items (e.g. Talisman of Mobility) keep their definition Durability instead of collapsing to 1.</summary>
    [Test]
    public async Task NonStackableNonWearableItem_PreservesConfiguredFullDurabilityAsync()
    {
        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Items = [new ExtraEventPrizeItem { Group = 13, Number = 70, Count = 1, Level = 0, ChancePercent = 100 }],
        };
        var (gameContext, _) = CreateGameWithBless(prize, MiniGameType.Doppelganger);
        var talismanOfMobility = new BasicModel.ItemDefinition
        {
            Name = "Talisman of Mobility",
            Group = 13,
            Number = 70,
            Width = 1,
            Height = 1,
            Durability = 10,
            ItemSlot = null,
            IsActive = true,
        };
        gameContext.Configuration.Items.Add(talismanOfMobility);

        var hero = await CreateAccountPlayerAsync(gameContext, "talisman-acc", "TalismanHero").ConfigureAwait(false);
        await RunMiniGameOutcomeAsync(gameContext, hero, MiniGameType.Doppelganger, isSuccess: true).ConfigureAwait(false);

        var delivered = hero.Inventory!.Items.Single(i => i.Definition == talismanOfMobility);
        Assert.That(delivered.Durability, Is.EqualTo(10), "Non-stackable non-wearable item must keep its definition Durability (10), not be overwritten to 1.");
    }

    /// <summary>
    /// Verifies non-public ledger JSON payload types keep parameterless constructors and explicit <see cref="JsonPropertyNameAttribute"/> mappings
    /// so obfuscation does not corrupt deferred extra-prize JSON in release builds.
    /// </summary>
    [Test]
    public void InternalLedgerJsonTypes_KeepParameterlessCtorsAndJsonPropertyNames()
    {
        var jsonTypes = new[]
        {
            typeof(EventExtraPrizeService.ExtraEventPrizeOwedReward),
            typeof(EventExtraPrizeService.ExtraEventPrizeGrantedItem),
        };

        Assert.Multiple(() =>
        {
            foreach (var type in jsonTypes)
            {
                Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null, $"{type.Name} must have a parameterless constructor.");
                Assert.That(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).All(c => c.GetParameters().Length == 0), Is.True, $"{type.Name} must not have constructor arguments.");
                foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
                    Assert.That(attr, Is.Not.Null, $"{type.Name}.{prop.Name} must specify [JsonPropertyName].");
                    Assert.That(string.IsNullOrWhiteSpace(attr!.Name), Is.False);
                }
            }
        });

        var sample = new EventExtraPrizeService.ExtraEventPrizeOwedReward
        {
            RewardId = "abc",
            LoginName = "acc",
            CharacterName = "Hero",
            ReasonEn = "Blood Castle",
            ReasonVi = "Huyết Lâu",
            Zen = 12345,
            Items = [new EventExtraPrizeService.ExtraEventPrizeGrantedItem { Group = 14, Number = 13, Count = 2, Level = 3 }],
        };

        var json = JsonSerializer.Serialize(sample);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.That(doc.RootElement.TryGetProperty("rewardId", out _), Is.True);
            var item = doc.RootElement.GetProperty("items")[0];
            Assert.That(item.TryGetProperty("group", out _), Is.True);
            Assert.That(item.TryGetProperty("level", out _), Is.True);
        }

        var roundTrip = JsonSerializer.Deserialize<EventExtraPrizeService.ExtraEventPrizeOwedReward>(json)!;
        Assert.Multiple(() =>
        {
            Assert.That(roundTrip.RewardId, Is.EqualTo("abc"));
            Assert.That(roundTrip.Zen, Is.EqualTo(12345));
            Assert.That(roundTrip.Items, Has.Count.EqualTo(1));
            Assert.That(roundTrip.Items[0].Group, Is.EqualTo(14));
            Assert.That(roundTrip.Items[0].Number, Is.EqualTo(13));
            Assert.That(roundTrip.Items[0].Count, Is.EqualTo(2));
            Assert.That(roundTrip.Items[0].Level, Is.EqualTo(3));
        });
    }

    /// <summary>
    /// Verifies <see cref="ExtraEventPrize.Items"/> loads whether JSON uses plain arrays (e.g. saved over pre-PR1 settings without <c>$values</c>)
    /// or <c>{ "$id": ..., "$values": [...] }</c> reference wrappers, with or without a <see cref="ReferenceHandler"/>.
    /// </summary>
    [Test]
    public void ExtraPrizeItemsJson_HandlesBothPlainArraysAndPreserveValuesWithOrWithoutReferenceHandler()
    {
        const string plainArrayJson = """
            {
              "ExtraPrize": {
                "Enabled": true,
                "Recipients": 1,
                "Zen": 1000,
                "Items": [ { "Group": 14, "Number": 13, "Count": 2, "Level": 3, "ChancePercent": 100 } ]
              }
            }
            """;

        const string valuesObjectJson = """
            {
              "$id": "1",
              "ExtraPrize": {
                "$id": "2",
                "Enabled": true,
                "Recipients": 1,
                "Zen": 1000,
                "Items": { "$id": "3", "$values": [ { "$id": "4", "Group": 14, "Number": 13, "Count": 2, "Level": 3, "ChancePercent": 100 } ] }
              }
            }
            """;

        var plainRow = new PlugInConfiguration { CustomConfiguration = plainArrayJson };
        var valuesRow = new PlugInConfiguration { CustomConfiguration = valuesObjectJson };
        var preservedRefs = ReferenceHandler.Preserve;

        var a = plainRow.GetConfiguration<BloodCastleStartConfiguration>(preservedRefs)!;
        var b = valuesRow.GetConfiguration<BloodCastleStartConfiguration>(null)!;
        var c = plainRow.GetConfiguration<BloodCastleStartConfiguration>(null)!;
        var d = valuesRow.GetConfiguration<BloodCastleStartConfiguration>(preservedRefs)!;

        Assert.Multiple(() =>
        {
            foreach (var cfg in new[] { a, b, c, d })
            {
                Assert.That(cfg.ExtraPrize.Enabled, Is.True);
                Assert.That(cfg.ExtraPrize.Items, Has.Count.EqualTo(1));
                Assert.That(cfg.ExtraPrize.Items[0].Group, Is.EqualTo(14));
                Assert.That(cfg.ExtraPrize.Items[0].Number, Is.EqualTo(13));
                Assert.That(cfg.ExtraPrize.Items[0].Count, Is.EqualTo(2));
                Assert.That(cfg.ExtraPrize.Items[0].Level, Is.EqualTo(3));
            }
        });
    }

    private static ExtraEventPrize EnabledZenPrize(int zen, ExtraEventPrizeRecipients recipients) => new()
    {
        Enabled = true,
        Zen = zen,
        Recipients = recipients,
    };

    private static (IGameContext Context, BasicModel.ItemDefinition Bless) CreateGameWithBless(ExtraEventPrize? prize = null, MiniGameType? configureType = null, IDropGenerator? dropGenerator = null)
    {
        var additional = new List<PlugInConfiguration>();
        if (prize is not null && configureType is { } type)
        {
            var plugInType = type switch
            {
                MiniGameType.BloodCastle => typeof(BloodCastleStartPlugIn),
                MiniGameType.DevilSquare => typeof(DevilSquareStartPlugIn),
                MiniGameType.ChaosCastle => typeof(ChaosCastleStartPlugIn),
                MiniGameType.IllusionTemple => typeof(IllusionTempleStartPlugIn),
                MiniGameType.Kanturu => typeof(KanturuStartPlugIn),
                MiniGameType.Doppelganger => typeof(DoppelgangerFeaturePlugIn),
                MiniGameType.ImperialGuardian => typeof(ImperialGuardianFeaturePlugIn),
                _ => throw new ArgumentOutOfRangeException(nameof(configureType)),
            };

            object config = type switch
            {
                MiniGameType.BloodCastle => WithStartPrize(BloodCastleStartConfiguration.Default, prize),
                MiniGameType.DevilSquare => WithStartPrize(DevilSquareStartConfiguration.Default, prize),
                MiniGameType.ChaosCastle => WithStartPrize(ChaosCastleStartConfiguration.Default, prize),
                MiniGameType.IllusionTemple => WithStartPrize(IllusionTempleStartConfiguration.Default, prize),
                MiniGameType.Kanturu => WithStartPrize(KanturuStartConfiguration.Default, prize),
                MiniGameType.Doppelganger => new DoppelgangerEventDefinition { ExtraPrize = prize },
                MiniGameType.ImperialGuardian => new ImperialGuardianEventDefinition { ExtraPrize = prize },
                _ => throw new ArgumentOutOfRangeException(nameof(configureType)),
            };

            var cfgRow = new PlugInConfiguration { TypeId = plugInType.GUID, IsActive = true };
            cfgRow.SetConfiguration(config, null);
            additional.Add(cfgRow);
        }

        var gameContext = GameContextTestHelper.CreateGameContext(additional, dropGenerator);
        var bless = new BasicModel.ItemDefinition { Name = "Jewel of Bless", Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(bless);
        return (gameContext, bless);
    }

    private static T WithStartPrize<T>(T config, ExtraEventPrize prize)
        where T : MiniGameStartConfiguration
    {
        config.ExtraPrize = prize;
        return config;
    }

    private static async ValueTask<Player> CreateAccountPlayerAsync(IGameContext gameContext, string login, string charName)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = login };
        player.SelectedCharacter!.Name = charName;
        return player;
    }

    private static MiniGameDefinition CreateMiniGameDef(IGameContext gameContext, MiniGameType type, byte level)
    {
        var map = gameContext.Configuration.Maps.First();
        var defMock = new Mock<MiniGameDefinition>();
        defMock.SetupAllProperties();
        defMock.SetupGet(d => d.Rewards).Returns(new List<MiniGameReward>());
        defMock.SetupGet(d => d.SpawnWaves).Returns(new List<MiniGameSpawnWave>());
        defMock.SetupGet(d => d.ChangeEvents).Returns(new List<MiniGameChangeEvent>());
        defMock.SetupGet(d => d.Entrance).Returns(new ExitGate { Map = map });
        var def = defMock.Object;
        def.Type = type;
        def.GameLevel = level;
        def.MapCreationPolicy = type is MiniGameType.Doppelganger or MiniGameType.ImperialGuardian
            ? MiniGameMapCreationPolicy.OnePerParty
            : MiniGameMapCreationPolicy.Shared;
        def.EnterDuration = TimeSpan.FromMinutes(1);
        def.GameDuration = TimeSpan.FromMinutes(5);
        def.ExitDuration = TimeSpan.FromMinutes(1);
        def.MaximumPlayerCount = 10;
        return def;
    }

    private static IMapInitializer CreateMapInitializer()
    {
        var mapInitializerMock = new Mock<IMapInitializer>();
        mapInitializerMock.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns<GameMapDefinition>(map => new GameMap(map, TimeSpan.FromMinutes(1), 16));
        return mapInitializerMock.Object;
    }

    private static async ValueTask RunMiniGameOutcomeAsync(IGameContext gameContext, Player player, MiniGameType type, bool isSuccess)
    {
        var def = CreateMiniGameDef(gameContext, type, 1);
        var key = new MiniGameMapKey(0, 1, string.Empty);
        var mapInit = CreateMapInitializer();
        ICollection<Player> players = [player];

        switch (type)
        {
            case MiniGameType.BloodCastle:
                await using (var bc = new BloodCastleContext(key, def, gameContext, mapInit))
                {
                    await InvokeNonPublicAsync(bc, "OnGameStartAsync", players).ConfigureAwait(false);
                    if (isSuccess)
                    {
                        typeof(BloodCastleContext).GetField("_winner", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(bc, player);
                    }

                    await InvokeNonPublicAsync(bc, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.DevilSquare:
                await using (var ds = new DevilSquareContext(key, def, gameContext, mapInit))
                {
                    await InvokeNonPublicAsync(ds, "OnGameStartAsync", players).ConfigureAwait(false);
                    await InvokeNonPublicAsync(ds, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.ChaosCastle:
                await using (var cc = new ChaosCastleContext(key, def, gameContext, mapInit))
                {
                    await InvokeNonPublicAsync(cc, "OnGameStartAsync", players).ConfigureAwait(false);
                    await InvokeNonPublicAsync(cc, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.IllusionTemple:
                await using (var it = new IllusionTempleContext(key, def, gameContext, mapInit))
                {
                    it.PreparationDuration = TimeSpan.Zero;
                    var teams = (IDictionary)typeof(IllusionTempleContext).GetField("_teams", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(it)!;
                    teams[player] = IllusionTempleTeam.AlliedForces;
                    if (isSuccess)
                    {
                        it.Score.IncreaseScore(IllusionTempleTeam.AlliedForces, 2);
                    }

                    await InvokeNonPublicAsync(it, "OnGameStartAsync", players).ConfigureAwait(false);
                    await InvokeNonPublicAsync(it, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.Doppelganger:
                await using (var dg = new DoppelgangerContext(key, def, gameContext, mapInit))
                {
                    await InvokeNonPublicAsync(dg, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.ImperialGuardian:
                await using (var ig = new ImperialGuardianContext(key, def, gameContext, mapInit))
                {
                    await ig.TryEnterAsync(player).ConfigureAwait(false);
                    await InvokeNonPublicAsync(ig, isSuccess ? "CompleteAsync" : "FailAsync").ConfigureAwait(false);
                    await InvokeNonPublicAsync(ig, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;

            case MiniGameType.Kanturu:
                await using (var kt = new KanturuContext(key, def, gameContext, mapInit))
                {
                    await kt.TryEnterAsync(player).ConfigureAwait(false);
                    if (isSuccess)
                    {
                        typeof(KanturuContext).GetField("_isVictory", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(kt, 1);
                        await InvokeNonPublicAsync(kt, "OpenElphisBarrierAsync").ConfigureAwait(false);
                    }

                    await InvokeNonPublicAsync(kt, "GameEndedAsync", players).ConfigureAwait(false);
                }

                break;
        }
    }

    private static ValueTask InvokeNonPublicAsync(object instance, string methodName, params object[] args)
    {
        for (var type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } method)
            {
                return (ValueTask)method.Invoke(instance, args)!;
            }
        }

        throw new MissingMethodException(instance.GetType().Name, methodName);
    }

    private static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        player.GameContext.Configuration.Items.Add(filler);
        var items = new List<Item>();
        for (var slot = FirstBagSlot; slot < FirstBagSlot + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            item.ItemSlot = (byte)slot;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            items.Add(item);
        }

        return items;
    }

    private static async Task<int> PendingCountAsync(Player player) =>
        (await player.PersistenceContext.GetPendingAssetOperationsAsync(((HNMO.Persistence.IIdentifiable)player.Account!).Id).ConfigureAwait(false))
        .Count(row => row.Kind == EventExtraPrizeService.WaitingRewardKind);

    private static async Task<List<AssetOperation>> AllLedgerRowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var accountId = ((HNMO.Persistence.IIdentifiable)player.Account!).Id;
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false))
            .Where(row => row.AccountId == accountId
                && (row.Kind == EventExtraPrizeService.WaitingRewardKind
                    || row.Kind == EventExtraPrizeService.WaitingRewardKind + "-delivery"))
            .ToList();
    }
}
