// <copyright file="EventExtraPrizePart2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;
using IIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Comprehensive tests for T11 PR 2 event extra prizes: Castle Siege, Crywolf, Raklion,
/// S6 LMS &amp; Loren Deep (Erohim), S9 (5 events + Lord Silvester + 9 invasions), Find the GM,
/// and 5 S6 invasions (boss-only), across switch-off, winners vs finishers, disconnect deferral,
/// Classic inactive items, SeasonNineOnly gating, and Arena exclusion.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EventExtraPrizePart2Tests
{
    private const uint AlphaGuildId = 10;
    private const uint BravoGuildId = 20;

    /// <summary>Clears any per-test environment overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        ArenaRules.ActiveForTests.Value = null;
        ClassicRules.ActiveOverride = null;
        CastleSiegePlugIn.ArenaOverride = null;
    }

    /// <summary>Verifies every PR 2 event extra prize starts off with empty items and zero Zen by default.</summary>
    [Test]
    public void DefaultConfigs_ExtraPrizeIsOffByDefault()
    {
        var s6 = new S6EventsConfiguration();
        var s9 = new SeasonNineEventsConfiguration();
        var all = new[]
        {
            new CastleSiegeServerConfiguration().ExtraPrize,
            new CrywolfEventDefinition().ExtraPrize,
            new RaklionEventDefinition().ExtraPrize,
            s6.LmsExtraPrize,
            s6.LorenDeepExtraPrize,
            s9.AcheronGuardianExtraPrize,
            s9.ArcaBattleExtraPrize,
            s9.ChaosCastleSurvivalExtraPrize,
            s9.TormentedSquareExtraPrize,
            s9.UrukMountainExtraPrize,
            new PeriodicInvasionConfiguration().ExtraPrize,
            new FindTheGmConfiguration().ExtraPrize,
        }.Concat(s9.Invasions.Select(i => i.ExtraPrize));

        Assert.Multiple(() =>
        {
            foreach (var prize in all)
            {
                Assert.That(prize.Enabled, Is.False);
                Assert.That(prize.Zen, Is.Zero);
                Assert.That(prize.Items, Is.Empty);
            }
        });
    }

    /// <summary>
    /// Verifies that with the switch off, none of the PR 2 events grant even 1 Zen, item, or ledger row,
    /// even when Zen and 100% items are already filled in.
    /// </summary>
    [TestCase("CastleSiege")]
    [TestCase("Crywolf")]
    [TestCase("Raklion")]
    [TestCase("LMS")]
    [TestCase("LorenDeep")]
    [TestCase("S9_Acheron")]
    [TestCase("S9_Arca")]
    [TestCase("S9_CCS")]
    [TestCase("S9_TormentedSquare")]
    [TestCase("S9_Uruk")]
    [TestCase("S9_Invasion")]
    [TestCase("FindTheGM")]
    [TestCase("Invasion_Golden")]
    [TestCase("Invasion_WhiteWizard")]
    public async Task WhenSwitchIsOff_ZeroZenItemsOrLedgerRowsAreWrittenAsync(string eventCase)
    {
        var prize = DisabledPrizeWithValues();
        switch (eventCase)
        {
            case "CastleSiege":
                await RunCastleSiegeOutcomeAsync(prize, assertEmpty: true).ConfigureAwait(false);
                break;
            case "Crywolf":
                await RunCrywolfOutcomeAsync(prize, isDefended: true, assertEmpty: true).ConfigureAwait(false);
                break;
            case "Raklion":
                await RunRaklionOutcomeAsync(prize, success: true, assertEmpty: true).ConfigureAwait(false);
                break;
            case "LMS":
                await RunS6LmsOutcomeAsync(prize, assertEmpty: true).ConfigureAwait(false);
                break;
            case "LorenDeep":
                await RunS6LorenDeepBossAsync(prize, assertEmpty: true).ConfigureAwait(false);
                break;
            case "FindTheGM":
                await RunFindTheGmAsync(prize, assertEmpty: true).ConfigureAwait(false);
                break;
            case "Invasion_Golden":
                await RunS6InvasionAsync<GoldenInvasionPlugIn>(prize, InvasionMonsters.GoldenDragon, expectReward: false).ConfigureAwait(false);
                break;
            case "Invasion_WhiteWizard":
                await RunS6InvasionAsync<WhiteWizardInvasionPlugIn>(prize, InvasionMonsters.WhiteWizard, expectReward: false).ConfigureAwait(false);
                break;
            default:
                await RunSeasonNineOffCaseAsync(eventCase, prize).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Verifies Castle Siege pays Winners vs AllFinishers, enforces minimum participation seconds,
    /// preserves ledger delivery for eligible participants who logged out before battle end, and obeys Arena rules.
    /// </summary>
    [Test]
    public async Task CastleSiege_WinnersVsFinishers_OfflineParticipantAndArenaRulesWorkAsync()
    {
        // Winners mode + logged-out winner participant.
        var winnersPrize = EnabledBlessAndZenPrize(50_000, ExtraEventPrizeRecipients.Winners);
        var (winP, loseP, shortP, offlineAccount, ctx) = await RunCastleSiegeOutcomeAsync(winnersPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(winP.Money, Is.EqualTo(50_000));
            Assert.That(winP.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 13 }), Is.EqualTo(1));
            Assert.That(loseP.Money, Is.Zero);
            Assert.That(shortP.Money, Is.Zero);
        });

        // Logged-out winner participant gets queued and delivers on login.
        var relog = await CreateAccountPlayerAsync(ctx, offlineAccount.LoginName, "OfflineWinner", offlineAccount.Id).ConfigureAwait(false);
        await new EventExtraPrizePlugIn().PlayerStateChangedAsync(relog, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(relog.Money, Is.EqualTo(50_000));
        Assert.That(relog.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 13 }), Is.EqualTo(1));

        // AllFinishers mode pays both winning and losing sides (still excluding short participation).
        var allPrize = EnabledBlessAndZenPrize(40_000, ExtraEventPrizeRecipients.AllFinishers);
        var (win2, lose2, short2, _, _) = await RunCastleSiegeOutcomeAsync(allPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(win2.Money, Is.EqualTo(40_000));
            Assert.That(lose2.Money, Is.EqualTo(40_000));
            Assert.That(short2.Money, Is.Zero);
        });

        // Arena rules block delivery completely.
        ArenaRules.ActiveForTests.Value = true;
        var (arenaWin, arenaLose, _, _, _) = await RunCastleSiegeOutcomeAsync(allPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(arenaWin.Money, Is.Zero);
            Assert.That(arenaLose.Money, Is.Zero);
        });
    }

    /// <summary>
    /// Verifies Crywolf pays Contractors+Heroes (Winners) vs all defenders (AllFinishers) when Peace,
    /// and pays nothing when the fortress ends Occupied.
    /// </summary>
    [Test]
    public async Task Crywolf_DefendedAwardsWinnersVsFinishers_OccupiedGrantsNothingAsync()
    {
        var occupiedPrize = EnabledBlessAndZenPrize(30_000, ExtraEventPrizeRecipients.AllFinishers);
        var (occContractor, occHero, occDefender, _) = await RunCrywolfOutcomeAsync(occupiedPrize, isDefended: false, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(occContractor.Money, Is.Zero);
            Assert.That(occHero.Money, Is.Zero);
            Assert.That(occDefender.Money, Is.Zero);
        });

        var winnersPrize = EnabledBlessAndZenPrize(30_000, ExtraEventPrizeRecipients.Winners);
        var (contractor, topHero, defender, _) = await RunCrywolfOutcomeAsync(winnersPrize, isDefended: true, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(contractor.Money, Is.EqualTo(30_000));
            Assert.That(topHero.Money, Is.EqualTo(30_000));
            Assert.That(defender.Money, Is.Zero, "Non-contractor non-hero defender must not receive Winners extra prize.");
        });

        var allPrize = EnabledBlessAndZenPrize(25_000, ExtraEventPrizeRecipients.AllFinishers);
        var (c2, h2, d2, _) = await RunCrywolfOutcomeAsync(allPrize, isDefended: true, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(c2.Money, Is.EqualTo(25_000));
            Assert.That(h2.Money, Is.EqualTo(25_000));
            Assert.That(d2.Money, Is.EqualTo(25_000));
        });
    }

    /// <summary>Verifies Raklion pays Selupan killer (Winners) vs battle players (AllFinishers) on victory, and nothing on defeat.</summary>
    [Test]
    public async Task Raklion_SelupanVictoryAwardsKillerVsBattlePlayers_DefeatGrantsNothingAsync()
    {
        var failPrize = EnabledBlessAndZenPrize(60_000, ExtraEventPrizeRecipients.AllFinishers);
        var (failKiller, failAlly, _) = await RunRaklionOutcomeAsync(failPrize, success: false, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(failKiller.Money, Is.Zero);
            Assert.That(failAlly.Money, Is.Zero);
        });

        var winnersPrize = EnabledBlessAndZenPrize(60_000, ExtraEventPrizeRecipients.Winners);
        var (killer, ally, _) = await RunRaklionOutcomeAsync(winnersPrize, success: true, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(killer.Money, Is.EqualTo(60_000));
            Assert.That(ally.Money, Is.Zero);
        });

        // AllFinishers mode pays both killer and battle players; Winners does not pay ally.
        var allPrize = EnabledBlessAndZenPrize(55_000, ExtraEventPrizeRecipients.AllFinishers);
        var (k2, a2, _) = await RunRaklionOutcomeAsync(allPrize, success: true, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(k2.Money, Is.EqualTo(55_000));
            Assert.That(a2.Money, Is.EqualTo(55_000));
        });
    }

    /// <summary>Verifies bots are excluded when killing Selupan in Raklion or Erohim in Loren Deep.</summary>
    [Test]
    public async Task BotsAreExcludedFromLorenDeepAndRaklionExtraPrizesAsync()
    {
        var botPrize = EnabledBlessAndZenPrize(50_000, ExtraEventPrizeRecipients.Winners);

        // Raklion: bot killer does not populate _selupanKiller or receive extra prize.
        var (rkCtx, _) = CreateGameWithBless();
        var rkMap = (await rkCtx.GetMapAsync(0).ConfigureAwait(false))!;
        rkCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 459, Designation = "Selupan", ObjectKind = NpcObjectKind.Monster, IsActive = true });
        var rkDef = new RaklionEventDefinition { RaklionMapNumber = 0, HatcheryMapNumber = 0, ExtraPrize = botPrize };
        using var raklion = new RaklionContext((GameContext)rkCtx, rkDef);
        await raklion.InitializeAsync().ConfigureAwait(false);
        var botKiller = await CreateAccountPlayerAsync(rkCtx, "bot-rk", "BotSlayer").ConfigureAwait(false);
        botKiller.Account!.IsBot = true;
        await rkMap.AddAsync(botKiller).ConfigureAwait(false);
        var battlePlayers = (System.Collections.Concurrent.ConcurrentDictionary<Player, byte>)typeof(RaklionContext).GetField("_battlePlayers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(raklion)!;
        battlePlayers[botKiller] = 0;
        var selupan = CreateTestMonster(rkCtx, rkMap, 459);
        typeof(RaklionContext).GetField("_selupan", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(raklion, selupan);
        typeof(RaklionContext).GetMethod("OnSelupanDied", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(raklion, [selupan, new DeathInformation(botKiller.Id, botKiller.Name, default, 0)]);
        Assert.That(typeof(RaklionContext).GetField("_selupanKiller", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(raklion), Is.Null);
        await InvokeNonPublicAsync(raklion, "EndBattleAsync", true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(botKiller.Money, Is.Zero);
            Assert.That(botKiller.Inventory!.Items, Is.Empty);
        });

        // Loren Deep: bot killing Erohim (295) does not receive extra prize.
        var (ldCtx, _) = CreateGameWithBless();
        var ldMap = (await ldCtx.GetMapAsync(0).ConfigureAwait(false))!;
        ldCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 295, Designation = "Erohim", ObjectKind = NpcObjectKind.Monster, IsActive = true });
        var ldCfg = new S6EventsConfiguration
        {
            Enabled = true,
            LorenDeepEnabled = true,
            LorenDeepMapNumber = 0,
            LorenDeepExtraPrize = botPrize,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-botld-{Guid.NewGuid():N}.json"),
        };
        try
        {
            var plugIn = new S6EventsPlugIn { Configuration = ldCfg };
            typeof(S6EventsPlugIn).GetField("_lorenActive", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, true);
            typeof(S6EventsPlugIn).GetField("_lorenRunId", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, "bot-ld-run");
            var lorenMobs = (System.Collections.Concurrent.ConcurrentDictionary<Monster, byte>)typeof(S6EventsPlugIn).GetField("_lorenMobs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plugIn)!;
            var erohim = CreateTestMonster(ldCtx, ldMap, 295);
            lorenMobs.TryAdd(erohim, 0);
            var botSlayer = await CreateAccountPlayerAsync(ldCtx, "bot-ld", "BotErohim").ConfigureAwait(false);
            botSlayer.Account!.IsBot = true;
            await plugIn.AttackableGotKilledAsync(erohim, botSlayer).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(botSlayer.Money, Is.Zero);
                Assert.That(botSlayer.Inventory!.Items, Is.Empty);
            });
        }
        finally
        {
            if (File.Exists(ldCfg.FileName))
            {
                File.Delete(ldCfg.FileName);
            }
        }
    }

    /// <summary>
    /// Verifies LMS pays Winners vs timeout survivors and defers for a disconnecting winner,
    /// and verifies Loren Deep pays ONLY when Erohim (295) dies (never wave commanders/trash).
    /// </summary>
    [Test]
    public async Task S6Events_LmsWinnersVsSurvivorsAndDisconnect_AndLorenDeepBossOnlyErohimAsync()
    {
        // LMS Winners vs AllFinishers on timeout.
        var winnersPrize = EnabledBlessAndZenPrize(45_000, ExtraEventPrizeRecipients.Winners);
        var (lmsWin, lmsRunnerUp, _) = await RunS6LmsOutcomeAsync(winnersPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(lmsWin.Money, Is.EqualTo(45_000));
            Assert.That(lmsRunnerUp.Money, Is.Zero);
        });

        var allPrize = EnabledBlessAndZenPrize(35_000, ExtraEventPrizeRecipients.AllFinishers);
        var (lmsAll1, lmsAll2, _) = await RunS6LmsOutcomeAsync(allPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(lmsAll1.Money, Is.EqualTo(35_000));
            Assert.That(lmsAll2.Money, Is.EqualTo(35_000));
        });

        // Disconnecting winner at LMS end queues in ledger and delivers on next login.
        var (discWinner, ctx) = await RunS6LmsDisconnectingWinnerAsync(winnersPrize).ConfigureAwait(false);
        Assert.That(discWinner.Money, Is.Zero);
        var relog = await CreateAccountPlayerAsync(ctx, discWinner.Account!.LoginName, discWinner.SelectedCharacter!.Name, ((IIdentifiable)discWinner.Account).Id).ConfigureAwait(false);
        await new EventExtraPrizePlugIn().PlayerStateChangedAsync(relog, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(relog.Money, Is.EqualTo(45_000));

        // Loren Deep: trash/commander 303 grants nothing; Erohim 295 grants BossKiller prize once.
        var lorenPrize = EnabledBlessAndZenPrize(75_000, ExtraEventPrizeRecipients.AllFinishers);
        var (commanderSlayer, erohimSlayer) = await RunS6LorenDeepBossAsync(lorenPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(commanderSlayer.Money, Is.Zero, "Wave commander 303 is not Erohim.");
            Assert.That(erohimSlayer.Money, Is.EqualTo(75_000));
            Assert.That(erohimSlayer.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 13 }), Is.EqualTo(1));
        });
    }

    /// <summary>
    /// Verifies Season 9 Acheron, Arca Battle, Chaos Castle Survival, Tormented Square, Lord Silvester (673 vs guard 678),
    /// and all 9 S9 Invasion tracks (fixing the "invasion:" kill handler), plus SeasonNineOnly realm gating.
    /// </summary>
    [Test]
    public async Task SeasonNineEvents_All5EventsLordSilvesterAndInvasionsWorkAsync()
    {
        // Acheron Guardian (defenders on win, nothing on fail).
        var acheronCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            AcheronGuardianRewardZen = 0,
            AcheronGuardianRewardCoins = 0,
            AcheronGuardianRewardItemGroup = -1,
            AcheronGuardianExtraPrize = EnabledBlessAndZenPrize(10_000, ExtraEventPrizeRecipients.AllFinishers),
        };
        var acheronHero = await RunS9MatchOutcomeAsync(acheronCfg, [91], "acheron", complete: async (plugIn, match, cfg) =>
        {
            await InvokeNonPublicAsync(plugIn, "CompleteAcheronAsync", match, cfg, true).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(acheronHero.Money, Is.EqualTo(10_000));

        // Arca Battle (Winners vs AllFinishers).
        var arcaWinnersCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            ArcaBattleWinnerZen = 0,
            ArcaBattleWinnerCoins = 0,
            ArcaBattleMinGuildMembers = 1,
            ArcaBattleExtraPrize = EnabledBlessAndZenPrize(11_000, ExtraEventPrizeRecipients.Winners),
        };
        var (arcaWinner, arcaLoser) = await RunS9ArcaOutcomeAsync(arcaWinnersCfg).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(arcaWinner.Money, Is.EqualTo(11_000));
            Assert.That(arcaLoser.Money, Is.Zero);
        });

        // Chaos Castle Survival (champion).
        var ccsCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            ChaosCastleSurvivalMinPlayers = 1,
            ChaosCastleSurvivalWinnerZen = 0,
            ChaosCastleSurvivalWinnerCoins = 0,
            ChaosCastleSurvivalFinalAwardItemGroup = -1,
            ChaosCastleSurvivalExtraPrize = EnabledBlessAndZenPrize(12_000, ExtraEventPrizeRecipients.Winners),
        };
        var ccsChamp = await RunS9MatchOutcomeAsync(ccsCfg, [97], "ccs", async (plugIn, match, cfg) =>
        {
            await InvokeNonPublicAsync(plugIn, "TryCompleteChaosCastleSurvivalAsync", match, cfg, true).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(ccsChamp.Money, Is.EqualTo(12_000));

        // Tormented Square (Winners).
        var tsCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            TormentedSquareMinPlayers = 1,
            TormentedSquareMinPartyUsers = 1,
            TormentedSquareMinTeams = 1,
            TormentedSquareWinnerZen = 0,
            TormentedSquareWinnerCoins = 0,
            TormentedSquareExtraPrize = EnabledBlessAndZenPrize(13_000, ExtraEventPrizeRecipients.Winners),
        };
        var tsWinner = await RunS9MatchOutcomeAsync(tsCfg, [102], "tsquare", async (plugIn, match, cfg) =>
        {
            await InvokeNonPublicAsync(plugIn, "CompleteTormentedSquareAsync", match, cfg, true).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(tsWinner.Money, Is.EqualTo(13_000));

        // Uruk Mountain: Lord Silvester (673) pays; Elemental Guard (678) ignores.
        var urukCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            UrukMountainBossRewardZen = 0,
            UrukMountainBossRewardCoins = 0,
            UrukMountainExtraPrize = EnabledBlessAndZenPrize(14_000, ExtraEventPrizeRecipients.AllFinishers),
        };
        var (urukCtx, urukPlugIn, urukHero) = await CreateS9HarnessAsync(urukCfg, [100]).ConfigureAwait(false);
        urukCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 673, Designation = "Lord Silvester", ObjectKind = NpcObjectKind.Monster });
        urukCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 678, Designation = "Guard", ObjectKind = NpcObjectKind.Monster });
        var urukMap = (await urukCtx.GetMapAsync(100).ConfigureAwait(false))!;
        var guardMob = CreateTestMonster(urukCtx, urukMap, 678);
        await urukPlugIn.AttackableGotKilledAsync(guardMob, urukHero).ConfigureAwait(false);
        Assert.That(urukHero.Money, Is.Zero, "Uruk elemental guard must not grant boss extra prize.");
        var bossMob = CreateTestMonster(urukCtx, urukMap, 673);
        await urukPlugIn.AttackableGotKilledAsync(bossMob, urukHero).ConfigureAwait(false);
        Assert.That(urukHero.Money, Is.EqualTo(14_000));

        // SeasonNineOnly gates S9 payout when realm is not S9.
        urukPlugIn.IsSeasonNineRealm = () => false;
        var boss2 = CreateTestMonster(urukCtx, urukMap, 673);
        await urukPlugIn.AttackableGotKilledAsync(boss2, urukHero).ConfigureAwait(false);
        Assert.That(urukHero.Money, Is.EqualTo(14_000), "Non-S9 realm must not pay when SeasonNineOnly is true.");

        // 9 S9 Invasion tracks: verify "invasion:" kill path works (and enforces once per player per run).
        var invCfg = new SeasonNineEventsConfiguration
        {
            Enabled = true,
            InvasionManagerEnabled = true,
        };
        foreach (var inv in invCfg.Invasions)
        {
            inv.ExtraPrize = EnabledBlessAndZenPrize(15_000, ExtraEventPrizeRecipients.AllFinishers);
        }

        var (invCtx, invPlugIn, invHero) = await CreateS9HarnessAsync(invCfg, [0, 2, 3, 51]).ConfigureAwait(false);
        foreach (var entry in invCfg.Invasions.Where(e => e.Id is "red-dragon" or "s9-moon-rabbit"))
        {
            invCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = entry.MonsterNumber, Designation = entry.NameEn, ObjectKind = NpcObjectKind.Monster });
            await invPlugIn.StartInvasionAsync(invCtx, invCfg, entry).ConfigureAwait(false);
        }

        var map0 = (await invCtx.GetMapAsync(0).ConfigureAwait(false))!;
        var map0Mobs = map0.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>().ToList();
        var dragon = map0Mobs.First(m => m.Definition.Number == 44);
        var rabbit = map0Mobs.First(m => m.Definition.Number == 674);
        await invPlugIn.AttackableGotKilledAsync(dragon, invHero).ConfigureAwait(false);
        await invPlugIn.AttackableGotKilledAsync(rabbit, invHero).ConfigureAwait(false);
        Assert.That(invHero.Money, Is.EqualTo(30_000), "Both Red Dragon and Moon Rabbit invasion tracks must award once each.");
    }

    /// <summary>
    /// Verifies Find the GM and all 5 S6 invasions (Golden, Red Dragon, White Wizard, Rabbit, Snowman)
    /// award ONLY on the named boss (AnnouncedMonsterId), never on trash mobs, and respect Arena exclusion.
    /// </summary>
    [Test]
    public async Task FindTheGmAndFiveS6Invasions_BossOnlyNeverTrash_AndArenaBlocksAllAsync()
    {
        var enabledPrize = EnabledBlessAndZenPrize(22_000, ExtraEventPrizeRecipients.AllFinishers);

        // Find the GM: awards valid talk, not second call.
        var (gmWinner, _) = await RunFindTheGmAsync(enabledPrize, assertEmpty: false).ConfigureAwait(false);
        Assert.That(gmWinner.Money, Is.EqualTo(22_000));

        // 5 S6 Invasions: named boss kills award ExtraPrize; trash monster kills award nothing.
        await RunS6InvasionAsync<GoldenInvasionPlugIn>(enabledPrize, InvasionMonsters.GoldenGoblin, expectReward: false).ConfigureAwait(false);
        await RunS6InvasionAsync<GoldenInvasionPlugIn>(enabledPrize, InvasionMonsters.GoldenDragon, expectReward: true).ConfigureAwait(false);
        await RunS6InvasionAsync<RedDragonInvasionPlugIn>(enabledPrize, InvasionMonsters.RedDragon, expectReward: true).ConfigureAwait(false);
        await RunS6InvasionAsync<WhiteWizardInvasionPlugIn>(enabledPrize, InvasionMonsters.DestructiveOgreSoldier, expectReward: false).ConfigureAwait(false);
        await RunS6InvasionAsync<WhiteWizardInvasionPlugIn>(enabledPrize, InvasionMonsters.WhiteWizard, expectReward: true).ConfigureAwait(false);
        await RunS6InvasionAsync<RabbitInvasionPlugIn>(enabledPrize, InvasionMonsters.StrangeRabbit, expectReward: false).ConfigureAwait(false);
        await RunS6InvasionAsync<RabbitInvasionPlugIn>(enabledPrize, InvasionMonsters.HideousRabbit, expectReward: true).ConfigureAwait(false);
        await RunS6InvasionAsync<SnowmanInvasionPlugIn>(enabledPrize, InvasionMonsters.CursedGoblin, expectReward: false).ConfigureAwait(false);
        await RunS6InvasionAsync<SnowmanInvasionPlugIn>(enabledPrize, InvasionMonsters.CursedSanta, expectReward: true).ConfigureAwait(false);

        // Arena blocks even boss kills.
        ArenaRules.ActiveForTests.Value = true;
        await RunS6InvasionAsync<RedDragonInvasionPlugIn>(enabledPrize, InvasionMonsters.RedDragon, expectReward: false).ConfigureAwait(false);
    }

    private static ExtraEventPrize DisabledPrizeWithValues() => new()
    {
        Enabled = false,
        Recipients = ExtraEventPrizeRecipients.AllFinishers,
        Zen = 500_000,
        Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, Level = 0, ChancePercent = 100 }],
    };

    private static ExtraEventPrize EnabledBlessAndZenPrize(int zen, ExtraEventPrizeRecipients recipients) => new()
    {
        Enabled = true,
        Recipients = recipients,
        Zen = zen,
        Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Count = 1, Level = 0, ChancePercent = 100 }],
    };

    private static async Task<(Player Winner, Player Loser, Player ShortTime, BasicModel.Account OfflineAccount, GameServerContext Context)> RunCastleSiegeOutcomeAsync(
        ExtraEventPrize extraPrize,
        bool assertEmpty)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration cfg;
        Guid alphaPersistentGuildId;
        Guid bravoPersistentGuildId;
        using (var setup = persistence.CreateNewContext())
        {
            cfg = setup.CreateNew<GameConfiguration>();
            cfg.MaximumInventoryMoney = int.MaxValue;
            var bless = setup.CreateNew<BasicModel.ItemDefinition>();
            bless.Group = 14;
            bless.Number = 13;
            bless.Name = "Jewel of Bless";
            bless.Width = 1;
            bless.Height = 1;
            bless.Durability = 1;
            bless.IsActive = true;
            cfg.Items.Add(bless);

            var lorenciaDef = setup.CreateNew<BasicModel.GameMapDefinition>();
            lorenciaDef.Number = 0;
            lorenciaDef.Name = "Lorencia";
            lorenciaDef.IsActive = true;
            lorenciaDef.TerrainData = new byte[ushort.MaxValue + 3];
            lorenciaDef.SafezoneMap = lorenciaDef;
            cfg.Maps.Add(lorenciaDef);

            var mapDef = setup.CreateNew<BasicModel.GameMapDefinition>();
            mapDef.Number = 30;
            mapDef.Name = "Valley of Loren";
            mapDef.IsActive = true;
            mapDef.TerrainData = new byte[ushort.MaxValue + 3];
            mapDef.SafezoneMap = mapDef;
            var spawnGate = setup.CreateNew<BasicModel.ExitGate>();
            spawnGate.Map = mapDef;
            spawnGate.IsSpawnGate = true;
            mapDef.ExitGates.Add(spawnGate);
            cfg.Maps.Add(mapDef);

            var siegeCfg = setup.CreateNew<BasicModel.CastleSiegeConfiguration>();
            siegeCfg.Enabled = true;
            siegeCfg.CastleSiegeMapDefinition = mapDef;
            siegeCfg.ParticipantRewardMinSeconds = 60;
            var regEntry = setup.CreateNew<BasicModel.CastleSiegeStateScheduleEntry>();
            regEntry.State = CastleSiegeState.RegisterGuild;
            regEntry.DayOfWeek = DateTime.UtcNow.Date.AddDays(-1).DayOfWeek;
            siegeCfg.StateSchedule.Add(regEntry);
            var endEntry = setup.CreateNew<BasicModel.CastleSiegeStateScheduleEntry>();
            endEntry.State = CastleSiegeState.End;
            endEntry.DayOfWeek = DateTime.UtcNow.Date.AddDays(2).DayOfWeek;
            siegeCfg.StateSchedule.Add(endEntry);
            cfg.CastleSiegeConfiguration = siegeCfg;

            var alphaGuild = setup.CreateNew<BasicModel.Guild>();
            alphaGuild.Name = "WinnersGuild";
            alphaPersistentGuildId = alphaGuild.Id;
            var bravoGuild = setup.CreateNew<BasicModel.Guild>();
            bravoGuild.Name = "LosersGuild";
            bravoPersistentGuildId = bravoGuild.Id;

            var regAlpha = setup.CreateNew<BasicModel.CastleSiegeGuildRegistration>();
            regAlpha.GuildId = alphaPersistentGuildId;
            regAlpha.GuildName = "WinnersGuild";
            var regBravo = setup.CreateNew<BasicModel.CastleSiegeGuildRegistration>();
            regBravo.GuildId = bravoPersistentGuildId;
            regBravo.GuildName = "LosersGuild";

            var data = setup.CreateNew<BasicModel.CastleSiegeData>();
            data.IsOccupied = true;
            data.OwnerGuildId = alphaPersistentGuildId;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new CastleSiegePlugIn
        {
            Configuration = new CastleSiegeServerConfiguration { GameServerId = 4, ExtraPrize = extraPrize },
        };
        var plugins = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        plugins.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(plugIn);
        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(g => g.GetGuildIdAsync(alphaPersistentGuildId)).ReturnsAsync(AlphaGuildId);
        guildServer.Setup(g => g.GetGuildIdAsync(bravoPersistentGuildId)).ReturnsAsync(BravoGuildId);
        var initializer = new MapInitializer(cfg, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var game = new GameServerContext(
            new BasicModel.GameServerDefinition { ServerID = 4, GameConfiguration = cfg, ServerConfiguration = new BasicModel.GameServerConfiguration() },
            guildServer.Object,
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            persistence,
            initializer,
            NullLoggerFactory.Instance,
            plugins,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator())
        { ServerTimeZone = TimeZoneInfo.Utc };
        game.StopPeriodicTasks();

        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
        var siegeCtx = plugIn.GetContext(game)!;
        siegeCtx.FinalGuildList[alphaPersistentGuildId] = new CastleSiegeGuildParticipant
        {
            PersistentGuildId = alphaPersistentGuildId,
            GuildId = AlphaGuildId,
            GuildName = "WinnersGuild",
            Side = CastleSiegeJoinSide.Defense,
        };
        siegeCtx.FinalGuildList[bravoPersistentGuildId] = new CastleSiegeGuildParticipant
        {
            PersistentGuildId = bravoPersistentGuildId,
            GuildId = BravoGuildId,
            GuildName = "LosersGuild",
            Side = CastleSiegeJoinSide.Attack1,
        };
        siegeCtx.MiddleOwnerGuildId = alphaPersistentGuildId;

        plugIn.ForceState(CastleSiegeState.Start);
        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);

        var winPlayer = await CreateAccountPlayerAsync(game, "cs-win", "WinKnight").ConfigureAwait(false);
        var losePlayer = await CreateAccountPlayerAsync(game, "cs-lose", "LoseKnight").ConfigureAwait(false);
        var shortPlayer = await CreateAccountPlayerAsync(game, "cs-short", "ShortKnight").ConfigureAwait(false);
        await game.AddPlayerAsync(winPlayer).ConfigureAwait(false);
        await game.AddPlayerAsync(losePlayer).ConfigureAwait(false);
        await game.AddPlayerAsync(shortPlayer).ConfigureAwait(false);
        var offlineAccount = await CreatePersistedAccountAsync(persistence, cfg, "cs-offline").ConfigureAwait(false);

        siegeCtx.ParticipantTracking[winPlayer.SelectedCharacter!.Id] = new CastleSiegeParticipant
        {
            CharacterId = winPlayer.SelectedCharacter.Id,
            CharacterName = winPlayer.SelectedCharacter.Name,
            GuildId = AlphaGuildId,
            AccountId = ((IIdentifiable)winPlayer.Account!).Id,
            LoginName = winPlayer.Account!.LoginName,
            ParticipationTime = TimeSpan.FromSeconds(120),
        };
        siegeCtx.ParticipantTracking[losePlayer.SelectedCharacter!.Id] = new CastleSiegeParticipant
        {
            CharacterId = losePlayer.SelectedCharacter.Id,
            CharacterName = losePlayer.SelectedCharacter.Name,
            GuildId = BravoGuildId,
            AccountId = ((IIdentifiable)losePlayer.Account!).Id,
            LoginName = losePlayer.Account!.LoginName,
            ParticipationTime = TimeSpan.FromSeconds(120),
        };
        siegeCtx.ParticipantTracking[shortPlayer.SelectedCharacter!.Id] = new CastleSiegeParticipant
        {
            CharacterId = shortPlayer.SelectedCharacter.Id,
            CharacterName = shortPlayer.SelectedCharacter.Name,
            GuildId = AlphaGuildId,
            AccountId = ((IIdentifiable)shortPlayer.Account!).Id,
            LoginName = shortPlayer.Account!.LoginName,
            ParticipationTime = TimeSpan.FromSeconds(10),
        };
        var offlineCharId = Guid.NewGuid();
        siegeCtx.ParticipantTracking[offlineCharId] = new CastleSiegeParticipant
        {
            CharacterId = offlineCharId,
            CharacterName = "OfflineWinner",
            GuildId = AlphaGuildId,
            AccountId = ((IIdentifiable)offlineAccount).Id,
            LoginName = offlineAccount.LoginName,
            ParticipationTime = TimeSpan.FromSeconds(120),
        };

        plugIn.ForceState(CastleSiegeState.End);
        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);

        if (assertEmpty)
        {
            Assert.That(winPlayer.Money, Is.Zero);
            Assert.That(losePlayer.Money, Is.Zero);
            Assert.That(winPlayer.Inventory!.Items, Is.Empty);
            Assert.That(await AllLedgerRowsAsync(winPlayer).ConfigureAwait(false), Is.Empty);
        }

        return (winPlayer, losePlayer, shortPlayer, offlineAccount, game);
    }

    private static async Task<(Player Contractor, Player TopHero, Player Defender, IGameContext Context)> RunCrywolfOutcomeAsync(
        ExtraEventPrize extraPrize,
        bool isDefended,
        bool assertEmpty)
    {
        var (gameContext, _) = CreateGameWithBless();
        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        var definition = new CrywolfEventDefinition
        {
            MapNumber = 0,
            ContractCharacterClassNumbers = [0],
            MinimumContractLevel = 0,
            ContractDelay = TimeSpan.Zero,
            MonsterGroups = [],
            ExtraPrize = extraPrize,
        };
        await AddNpcAsync(map, definition.StatueNumber, new Point(121, 31)).ConfigureAwait(false);
        for (var i = 0; i < definition.AltarNumbers.Count; i++)
        {
            await AddNpcAsync(map, definition.AltarNumbers[i], new Point((byte)(125 - (i * 2)), 27)).ConfigureAwait(false);
        }

        using var crywolf = new CrywolfContext((GameContext)gameContext, definition);
        await crywolf.InitializeAsync().ConfigureAwait(false);

        var contractor = await CreateAccountPlayerAsync(gameContext, "cw-elf", "ElfContract").ConfigureAwait(false);
        var hero = await CreateAccountPlayerAsync(gameContext, "cw-hero", "HeroKnight").ConfigureAwait(false);
        var defender = await CreateAccountPlayerAsync(gameContext, "cw-def", "DefMage").ConfigureAwait(false);
        foreach (var p in new[] { contractor, hero, defender })
        {
            await ((GameContext)gameContext).AddPlayerAsync(p).ConfigureAwait(false);
            await p.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            p.IsAlive = true;
            await map.AddAsync(p).ConfigureAwait(false);
        }

        definition.HeroCount = 1;
        var scoresField = typeof(CrywolfContext).GetField("_scores", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var scores = (System.Collections.Concurrent.ConcurrentDictionary<Player, int>)scoresField.GetValue(crywolf)!;
        scores[hero] = 20_000;

        // Wire contracted altar.
        var altarsField = typeof(CrywolfContext).GetField("_altars", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var altars = (IReadOnlyList<CrywolfAltar>)altarsField.GetValue(crywolf)!;
        typeof(CrywolfAltar).GetProperty(nameof(CrywolfAltar.Contractor))!.SetValue(altars[0], contractor);
        typeof(CrywolfAltar).GetProperty(nameof(CrywolfAltar.State))!.SetValue(altars[0], CrywolfAltarState.Contracted);
        crywolf.GetType().GetProperty(nameof(CrywolfContext.Occupation))!.SetValue(crywolf, isDefended ? CrywolfOccupationState.Peace : CrywolfOccupationState.Occupied);

        await InvokeNonPublicAsync(crywolf, "EndBattleAsync").ConfigureAwait(false);

        if (assertEmpty)
        {
            Assert.That(contractor.Money, Is.Zero);
            Assert.That(hero.Money, Is.Zero);
            Assert.That(defender.Money, Is.Zero);
            Assert.That(await AllLedgerRowsAsync(contractor).ConfigureAwait(false), Is.Empty);
        }

        return (contractor, hero, defender, gameContext);
    }

    private static async Task<(Player Killer, Player Ally, IGameContext Context)> RunRaklionOutcomeAsync(
        ExtraEventPrize extraPrize,
        bool success,
        bool assertEmpty)
    {
        var (gameContext, _) = CreateGameWithBless();
        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        var definition = new RaklionEventDefinition { RaklionMapNumber = 0, HatcheryMapNumber = 0, ExtraPrize = extraPrize };
        using var raklion = new RaklionContext((GameContext)gameContext, definition);
        await raklion.InitializeAsync().ConfigureAwait(false);

        var killer = await CreateAccountPlayerAsync(gameContext, "rk-killer", "SelupanSlayer").ConfigureAwait(false);
        var ally = await CreateAccountPlayerAsync(gameContext, "rk-ally", "HatcheryMate").ConfigureAwait(false);
        var battlePlayers = (System.Collections.Concurrent.ConcurrentDictionary<Player, byte>)typeof(RaklionContext).GetField("_battlePlayers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(raklion)!;
        battlePlayers[killer] = 0;
        battlePlayers[ally] = 0;
        typeof(RaklionContext).GetField("_selupanKiller", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(raklion, success ? killer : null);

        await InvokeNonPublicAsync(raklion, "EndBattleAsync", success).ConfigureAwait(false);

        if (assertEmpty)
        {
            Assert.That(killer.Money, Is.Zero);
            Assert.That(ally.Money, Is.Zero);
            Assert.That(await AllLedgerRowsAsync(killer).ConfigureAwait(false), Is.Empty);
        }

        return (killer, ally, gameContext);
    }

    private static async Task<(Player Winner, Player RunnerUp, IGameContext Context)> RunS6LmsOutcomeAsync(
        ExtraEventPrize extraPrize,
        bool assertEmpty)
    {
        var (gameContext, _) = CreateGameWithBless();
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            LmsEnabled = true,
            LmsRewardCoins = 0,
            LmsRewardZen = 0,
            LmsRewardItemGroup = -1,
            LmsReturnMapNumber = 0,
            LmsExtraPrize = extraPrize,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-lms-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new HNMO.GameLogic.CashShop.CashShopSettings() }, true);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var winner = await CreateAccountPlayerAsync(gameContext, "lms-w", "LmsWinner").ConfigureAwait(false);
            var runnerUp = await CreateAccountPlayerAsync(gameContext, "lms-r", "LmsSecond").ConfigureAwait(false);
            var contestants = (System.Collections.Concurrent.ConcurrentDictionary<Player, int>)typeof(S6EventsPlugIn).GetField("_lmsContestants", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plugIn)!;
            contestants[winner] = 5;
            contestants[runnerUp] = 1;
            typeof(S6EventsPlugIn).GetField("_lmsPhase", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, S6EventsPlugIn.LmsPhase.Fighting);
            typeof(S6EventsPlugIn).GetField("_activeRoundId", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, Guid.NewGuid().ToString("N"));

            await plugIn.CheckLmsCompletionAsync(gameContext, cfg, timedOut: true).ConfigureAwait(false);

            if (assertEmpty)
            {
                Assert.That(winner.Money, Is.Zero);
                Assert.That(runnerUp.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(winner).ConfigureAwait(false), Is.Empty);
            }

            return (winner, runnerUp, gameContext);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task<(Player DisconnectingWinner, IGameContext Context)> RunS6LmsDisconnectingWinnerAsync(ExtraEventPrize extraPrize)
    {
        var (gameContext, _) = CreateGameWithBless();
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            LmsEnabled = true,
            LmsRewardCoins = 0,
            LmsRewardZen = 0,
            LmsRewardItemGroup = -1,
            LmsReturnMapNumber = 0,
            LmsExtraPrize = extraPrize,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-lmsd-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new HNMO.GameLogic.CashShop.CashShopSettings() }, true);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var winner = await CreateAccountPlayerAsync(gameContext, "lms-disc", "DropLms").ConfigureAwait(false);
            await winner.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);
            var contestants = (System.Collections.Concurrent.ConcurrentDictionary<Player, int>)typeof(S6EventsPlugIn).GetField("_lmsContestants", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plugIn)!;
            contestants[winner] = 2;
            typeof(S6EventsPlugIn).GetField("_lmsPhase", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, S6EventsPlugIn.LmsPhase.Fighting);
            typeof(S6EventsPlugIn).GetField("_activeRoundId", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, Guid.NewGuid().ToString("N"));

            await plugIn.CheckLmsCompletionAsync(gameContext, cfg, timedOut: false).ConfigureAwait(false);
            return (winner, gameContext);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task<(Player CommanderSlayer, Player ErohimSlayer)> RunS6LorenDeepBossAsync(
        ExtraEventPrize extraPrize,
        bool assertEmpty)
    {
        var (gameContext, _) = CreateGameWithBless();
        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        gameContext.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 303, Designation = "Commander", ObjectKind = NpcObjectKind.Monster });
        gameContext.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 295, Designation = "Erohim", ObjectKind = NpcObjectKind.Monster });

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            LorenDeepEnabled = true,
            LorenDeepMapNumber = 0,
            LorenDeepCommonAssaultWeight = 0,
            LorenDeepSpecialRaidWeight = 100,
            LorenDeepExtraPrize = extraPrize,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-loren-{Guid.NewGuid():N}.json"),
        };
        try
        {
            var plugIn = new S6EventsPlugIn { Configuration = cfg };
            typeof(S6EventsPlugIn).GetField("_lorenActive", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, true);
            typeof(S6EventsPlugIn).GetField("_lorenRunId", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(plugIn, "loren-run-1");

            var lorenMobs = (System.Collections.Concurrent.ConcurrentDictionary<Monster, byte>)typeof(S6EventsPlugIn).GetField("_lorenMobs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(plugIn)!;
            var commander = CreateTestMonster(gameContext, map, 303);
            var erohim = CreateTestMonster(gameContext, map, 295);
            lorenMobs.TryAdd(commander, 0);
            lorenMobs.TryAdd(erohim, 0);

            var commanderSlayer = await CreateAccountPlayerAsync(gameContext, "ld-cmd", "CmdSlayer").ConfigureAwait(false);
            var erohimSlayer = await CreateAccountPlayerAsync(gameContext, "ld-erohim", "ErohimSlayer").ConfigureAwait(false);
            await plugIn.AttackableGotKilledAsync(commander, commanderSlayer).ConfigureAwait(false);
            await plugIn.AttackableGotKilledAsync(erohim, erohimSlayer).ConfigureAwait(false);

            if (assertEmpty)
            {
                Assert.That(erohimSlayer.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(erohimSlayer).ConfigureAwait(false), Is.Empty);
            }

            return (commanderSlayer, erohimSlayer);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task RunSeasonNineOffCaseAsync(string eventCase, ExtraEventPrize prize)
    {
        switch (eventCase)
        {
            case "S9_Acheron":
                var acheron = await RunS9MatchOutcomeAsync(new SeasonNineEventsConfiguration { Enabled = true, AcheronGuardianRewardZen = 0, AcheronGuardianRewardCoins = 0, AcheronGuardianRewardItemGroup = -1, AcheronGuardianExtraPrize = prize }, [91], "acheron", (p, m, c) => InvokeNonPublicAsync(p, "CompleteAcheronAsync", m, c, true)).ConfigureAwait(false);
                Assert.That(acheron.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(acheron).ConfigureAwait(false), Is.Empty);
                break;
            case "S9_Arca":
                var (aw, _) = await RunS9ArcaOutcomeAsync(new SeasonNineEventsConfiguration { Enabled = true, ArcaBattleWinnerZen = 0, ArcaBattleWinnerCoins = 0, ArcaBattleMinGuildMembers = 1, ArcaBattleExtraPrize = prize }).ConfigureAwait(false);
                Assert.That(aw.Money, Is.Zero);
                break;
            case "S9_CCS":
                var ccs = await RunS9MatchOutcomeAsync(new SeasonNineEventsConfiguration { Enabled = true, ChaosCastleSurvivalMinPlayers = 1, ChaosCastleSurvivalWinnerZen = 0, ChaosCastleSurvivalWinnerCoins = 0, ChaosCastleSurvivalFinalAwardItemGroup = -1, ChaosCastleSurvivalExtraPrize = prize }, [97], "ccs", (p, m, c) => InvokeNonPublicAsync(p, "TryCompleteChaosCastleSurvivalAsync", m, c, true)).ConfigureAwait(false);
                Assert.That(ccs.Money, Is.Zero);
                break;
            case "S9_TormentedSquare":
                var ts = await RunS9MatchOutcomeAsync(new SeasonNineEventsConfiguration { Enabled = true, TormentedSquareMinPlayers = 1, TormentedSquareMinPartyUsers = 1, TormentedSquareMinTeams = 1, TormentedSquareWinnerZen = 0, TormentedSquareWinnerCoins = 0, TormentedSquareExtraPrize = prize }, [102], "tsquare", (p, m, c) => InvokeNonPublicAsync(p, "CompleteTormentedSquareAsync", m, c, true)).ConfigureAwait(false);
                Assert.That(ts.Money, Is.Zero);
                break;
            case "S9_Uruk":
                var urukCfg = new SeasonNineEventsConfiguration { Enabled = true, UrukMountainBossRewardZen = 0, UrukMountainBossRewardCoins = 0, UrukMountainExtraPrize = prize };
                var (uCtx, uPlugIn, uHero) = await CreateS9HarnessAsync(urukCfg, [100]).ConfigureAwait(false);
                uCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 673, Designation = "Silvester", ObjectKind = NpcObjectKind.Monster });
                var uMap = (await uCtx.GetMapAsync(100).ConfigureAwait(false))!;
                await uPlugIn.AttackableGotKilledAsync(CreateTestMonster(uCtx, uMap, 673), uHero).ConfigureAwait(false);
                Assert.That(uHero.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(uHero).ConfigureAwait(false), Is.Empty);
                break;
            case "S9_Invasion":
                var invCfg = new SeasonNineEventsConfiguration { Enabled = true, InvasionManagerEnabled = true };
                invCfg.Invasions[0].ExtraPrize = prize;
                var (iCtx, iPlugIn, iHero) = await CreateS9HarnessAsync(invCfg, [0, 2, 3]).ConfigureAwait(false);
                iCtx.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = 44, Designation = "Red Dragon", ObjectKind = NpcObjectKind.Monster });
                await iPlugIn.StartInvasionAsync(iCtx, invCfg, invCfg.Invasions[0]).ConfigureAwait(false);
                var iMap = (await iCtx.GetMapAsync(0).ConfigureAwait(false))!;
                var m44 = iMap.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>().First();
                await iPlugIn.AttackableGotKilledAsync(m44, iHero).ConfigureAwait(false);
                Assert.That(iHero.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(iHero).ConfigureAwait(false), Is.Empty);
                break;
        }
    }

    private static async Task<Player> RunS9MatchOutcomeAsync(
        SeasonNineEventsConfiguration cfg,
        short[] mapNumbers,
        string eventKey,
        Func<SeasonNineEventsPlugIn, SeasonNineEventsPlugIn.ActiveEventMatch, SeasonNineEventsConfiguration, ValueTask> complete)
    {
        cfg.FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-s9-{Guid.NewGuid():N}.json");
        try
        {
            var (context, plugIn, hero) = await CreateS9HarnessAsync(cfg, mapNumbers).ConfigureAwait(false);
            var map = (await context.GetMapAsync((ushort)mapNumbers[0]).ConfigureAwait(false))!;
            await hero.WarpToAsync(new ExitGate { Map = map.Definition, X1 = 50, X2 = 50, Y1 = 50, Y2 = 50 }).ConfigureAwait(false);
            await hero.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            var match = new SeasonNineEventsPlugIn.ActiveEventMatch(eventKey, context, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(10));
            match.RegisterParticipant(hero);
            match.RecordKill(hero, 10);
            await complete(plugIn, match, cfg).ConfigureAwait(false);
            return hero;
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task<(Player Winner, Player Loser)> RunS9ArcaOutcomeAsync(SeasonNineEventsConfiguration cfg)
    {
        cfg.FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-arca-{Guid.NewGuid():N}.json");
        try
        {
            var (context, plugIn, winner) = await CreateS9HarnessAsync(cfg, [92]).ConfigureAwait(false);
            var loser = await CreateAccountPlayerAsync(context, "s9-arca-lose", "ArcaLoser").ConfigureAwait(false);
            await context.AddPlayerAsync(loser).ConfigureAwait(false);
            winner.GuildStatus = new GuildMemberStatus(100, GuildPosition.GuildMaster);
            loser.GuildStatus = new GuildMemberStatus(200, GuildPosition.NormalMember);

            var match = new SeasonNineEventsPlugIn.ActiveEventMatch("arca", context, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(10));
            match.RegisterParticipant(winner);
            match.RegisterParticipant(loser);
            match.RecordKill(loser, 5);
            match.RecordKill(winner, 20);
            await InvokeNonPublicAsync(plugIn, "CompleteArcaBattleAsync", match, cfg, false).ConfigureAwait(false);
            return (winner, loser);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task<(Player Winner, IGameContext Context)> RunFindTheGmAsync(ExtraEventPrize extraPrize, bool assertEmpty)
    {
        var (gameContext, _) = CreateGameWithBless();
        var cfg = new FindTheGmConfiguration
        {
            RewardCoins = 0,
            RewardZen = 0,
            MaxWinners = 1,
            ExtraPrize = extraPrize,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-findgm-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = (short)InvasionMonsters.GameMaster, Designation = "GameMaster", ObjectKind = NpcObjectKind.PassiveNpc });
            var plugIn = new FindTheGmInvasionPlugIn { Configuration = cfg };
            var state = new InvasionGameServerState(gameContext);
            state.SetAnnouncedMaps([0]);
            await plugIn.StartForTestAsync(state).ConfigureAwait(false);
            var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
            var gmNpc = map.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<NonPlayerCharacter>().FirstOrDefault()
                ?? map.GetNpcsInRange(new Point(128, 128), byte.MaxValue).OfType<NonPlayerCharacter>().First(n => n.Definition.Number == InvasionMonsters.GameMaster);

            var finder = await CreateAccountPlayerAsync(gameContext, "findgm-w", "Finder").ConfigureAwait(false);
            var args = new NpcTalkEventArgs();
            await plugIn.PlayerTalksToNpcAsync(finder, gmNpc, args).ConfigureAwait(false);
            if (assertEmpty)
            {
                Assert.That(finder.Money, Is.Zero);
                Assert.That(await AllLedgerRowsAsync(finder).ConfigureAwait(false), Is.Empty);
            }

            return (finder, gameContext);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    private static async Task RunS6InvasionAsync<TPlugIn>(ExtraEventPrize extraPrize, ushort targetMobId, bool expectReward)
        where TPlugIn : BaseInvasionPlugIn<PeriodicInvasionConfiguration>, new()
    {
        var (gameContext, _) = CreateGameWithBless();
        var map = (await gameContext.GetMapAsync(0).ConfigureAwait(false))!;
        gameContext.Configuration.Monsters.Add(new BasicModel.MonsterDefinition { Number = (short)targetMobId, Designation = $"Mob{targetMobId}", ObjectKind = NpcObjectKind.Monster, IsActive = true });
        var plugIn = new TPlugIn
        {
            Configuration = new PeriodicInvasionConfiguration
            {
                ExtraPrize = extraPrize,
                Mobs = [new InvasionSpawnConfiguration(targetMobId, 1, [0], SpawnMapStrategy.RandomMap)],
            },
        };
        var state = plugIn.GetStateForTest(gameContext);
        state.RegisterMap(0, targetMobId);
        state.SetAnnouncedMaps([0]);

        var spawn = plugIn.Configuration.Mobs.Single();
        await InvokeSpawnAsync(plugIn, gameContext, (ushort)0, (IEnumerable<InvasionSpawnConfiguration>)[spawn]).ConfigureAwait(false);

        var mob = map.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>().First(m => m.Definition.Number == targetMobId);
        var slayer = await CreateAccountPlayerAsync(gameContext, $"inv-{targetMobId}", "InvSlayer").ConfigureAwait(false);
        await map.AddAsync(slayer).ConfigureAwait(false);
        await mob.ReflectDamageAsync(slayer, uint.MaxValue).ConfigureAwait(false);
        await state.LastExtraPrizeTask.ConfigureAwait(false);

        Assert.That(slayer.Money, Is.EqualTo(expectReward ? 22_000 : 0), $"Mob {targetMobId} expectation mismatch.");
        Assert.That(slayer.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 13 }), Is.EqualTo(expectReward ? 1 : 0));
    }

    private static ValueTask InvokeSpawnAsync<TPlugIn>(TPlugIn plugIn, IGameContext gameContext, ushort mapId, IEnumerable<InvasionSpawnConfiguration> spawns)
        where TPlugIn : BaseInvasionPlugIn<PeriodicInvasionConfiguration>
    {
        var method = typeof(BaseInvasionPlugIn<PeriodicInvasionConfiguration>).GetMethod("SpawnMobsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ValueTask)method.Invoke(plugIn, [gameContext, mapId, spawns])!;
    }

    private static Monster CreateTestMonster(IGameContext context, GameMap map, short number)
    {
        var def = context.Configuration.Monsters.First(m => m.Number == number);
        var area = new MonsterSpawnArea { GameMap = map.Definition, MonsterDefinition = def, Quantity = 1, X1 = 50, X2 = 50, Y1 = 50, Y2 = 50 };
        var mob = new Monster(area, def, map, context.DropGenerator, new BasicMonsterIntelligence(), context.PlugInManager, context.PathFinderPool);
        mob.Initialize();
        return mob;
    }

    private static async Task<(IGameContext Context, SeasonNineEventsPlugIn PlugIn, Player Hero)> CreateS9HarnessAsync(
        SeasonNineEventsConfiguration cfg,
        params short[] mapNumbers)
    {
        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineEventsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(cfg),
        };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        context.Configuration.MaximumInventoryMoney = int.MaxValue;
        context.Configuration.Items.Add(new BasicModel.ItemDefinition
        {
            Name = "Jewel of Bless",
            Group = 14,
            Number = 13,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
        });
        foreach (var mapNum in mapNumbers)
        {
            if (context.Configuration.Maps.All(m => m.Number != mapNum))
            {
                context.Configuration.Maps.Add(new BasicModel.GameMapDefinition
                {
                    Number = mapNum,
                    Name = $"Map{mapNum}",
                    TerrainData = new byte[ushort.MaxValue + 3],
                    IsActive = true,
                });
            }
        }

        var plugIn = SeasonNineEventsPlugIn.Get(context)!;
        plugIn.IsSeasonNineRealm = () => true;
        var hero = await CreateAccountPlayerAsync(context, "s9-hero", "S9Hero").ConfigureAwait(false);
        hero.Account!.IsBot = false;
        hero.IsAlive = true;
        await context.AddPlayerAsync(hero).ConfigureAwait(false);
        return (context, plugIn, hero);
    }

    private static (IGameContext Context, BasicModel.ItemDefinition Bless) CreateGameWithBless()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var bless = new BasicModel.ItemDefinition
        {
            Name = "Jewel of Bless",
            Group = 14,
            Number = 13,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
        };
        gameContext.Configuration.Items.Add(bless);
        return (gameContext, bless);
    }

    private static async ValueTask<BasicModel.Account> CreatePersistedAccountAsync(IPersistenceContextProvider provider, GameConfiguration cfg, string loginName)
    {
        using var ctx = provider.CreateNewPlayerContext(cfg);
        var acc = ctx.CreateNew<BasicModel.Account>();
        acc.LoginName = loginName;
        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return acc;
    }

    private static async ValueTask<Player> CreateAccountPlayerAsync(IGameContext gameContext, string login, string charName, Guid? existingAccountId = null)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account = new BasicModel.Account
        {
            Id = existingAccountId ?? Guid.NewGuid(),
            LoginName = login,
        };
        player.SelectedCharacter!.Name = charName;
        if (player.SelectedCharacter.Id == Guid.Empty)
        {
            player.SelectedCharacter.Id = Guid.NewGuid();
        }

        return player;
    }

    private static async ValueTask AddNpcAsync(GameMap map, short number, Point position)
    {
        var npcDefinition = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, ObjectKind = NpcObjectKind.PassiveNpc };
        var spawnArea = new MonsterSpawnArea
        {
            MonsterDefinition = npcDefinition,
            GameMap = map.Definition,
            X1 = position.X,
            X2 = position.X,
            Y1 = position.Y,
            Y2 = position.Y,
            Quantity = 1,
        };
        var npc = new NonPlayerCharacter(spawnArea, npcDefinition, map);
        npc.Initialize();
        await map.AddAsync(npc).ConfigureAwait(false);
    }

    private static ValueTask InvokeNonPublicAsync(object instance, string methodName, params object?[] args)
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

    private static async Task<List<AssetOperation>> AllLedgerRowsAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var accountId = ((IIdentifiable)player.Account!).Id;
        return (await context.GetAsync<AssetOperation>().ConfigureAwait(false))
            .Where(row => row.AccountId == accountId
                && (row.Kind == EventExtraPrizeService.WaitingRewardKind
                    || row.Kind == EventExtraPrizeService.WaitingRewardKind + "-delivery"))
            .ToList();
    }

    /// <summary>Verifies default Cherry Blossom and Lucky Coin configurations grant no extra prize.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CherryBlossomAndLuckyCoin_DefaultGivesNoExtraPrizeAsync(bool isCherryBlossom)
    {
        var (gameContext, bless) = CreateGameWithBless();
        var branchDef = new BasicModel.ItemDefinition { Group = 14, Number = (short)(isCherryBlossom ? 90 : 100), Name = "Token", Width = 1, Height = 1, Durability = 255, IsActive = true };
        gameContext.Configuration.Items.Add(branchDef);

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            CherryBlossomEnabled = true,
            LuckyCoinEnabled = true,
            CherryBlossomTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards = [new S6ExchangeRewardEntry { Weight = 100, NameEn = "Bless", NameVi = "Bless", ItemGroup = 14, ItemNumber = 13, ItemCount = 1 }],
                },
            ],
            LuckyCoinTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards = [new S6ExchangeRewardEntry { Weight = 100, NameEn = "Bless", NameVi = "Bless", ItemGroup = 14, ItemNumber = 13, ItemCount = 1 }],
                },
            ],
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-exdef-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new HNMO.GameLogic.CashShop.CashShopSettings() }, true);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var player = await CreateAccountPlayerAsync(gameContext, "ex-def", "ExDef").ConfigureAwait(false);
            var token = player.PersistenceContext.CreateNew<Item>();
            token.Definition = branchDef;
            token.Durability = 10;
            Assert.That(await player.Inventory!.AddItemAsync(12, token).ConfigureAwait(false), Is.True);

            await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom, 10).ConfigureAwait(false);

            Assert.That(player.Money, Is.Zero);
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
            Assert.That(await AllLedgerRowsAsync(player).ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>Verifies Cherry Blossom and Lucky Coin extra prizes are granted once, queued when bag is full, and idempotent on repeated request.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task CherryBlossomAndLuckyCoin_ExtraPrizeGrantedOnce_FullBagQueues_AndRepeatedRequestIsIdempotentAsync(bool isCherryBlossom)
    {
        var (gameContext, bless) = CreateGameWithBless();
        var tokenDef = new BasicModel.ItemDefinition { Group = 14, Number = (short)(isCherryBlossom ? 90 : 100), Name = "Token", Width = 1, Height = 1, Durability = 255, IsActive = true };
        var fillerDef = new BasicModel.ItemDefinition { Group = 14, Number = 15, Name = "ZenCoin", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(tokenDef);
        gameContext.Configuration.Items.Add(fillerDef);

        var prize = new ExtraEventPrize
        {
            Enabled = true,
            Zen = 12_345,
            Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Level = 0, Count = 1, ChancePercent = 100 }],
        };
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            CherryBlossomEnabled = true,
            LuckyCoinEnabled = true,
            CherryBlossomExtraPrize = isCherryBlossom ? prize : new(),
            LuckyCoinExtraPrize = isCherryBlossom ? new() : prize,
            CherryBlossomTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards = [new S6ExchangeRewardEntry { Weight = 100, NameEn = "1k Zen", NameVi = "1k Zen", Zen = 1_000 }],
                },
            ],
            LuckyCoinTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards = [new S6ExchangeRewardEntry { Weight = 100, NameEn = "1k Zen", NameVi = "1k Zen", Zen = 1_000 }],
                },
            ],
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-exok-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new HNMO.GameLogic.CashShop.CashShopSettings() }, true);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            // 1. Normal exchange: extra prize (Zen + Bless) is granted once.
            var player = await CreateAccountPlayerAsync(gameContext, "ex-ok", "ExOk").ConfigureAwait(false);
            var token = player.PersistenceContext.CreateNew<Item>();
            token.Definition = tokenDef;
            token.Durability = 10;
            Assert.That(await player.Inventory!.AddItemAsync(12, token).ConfigureAwait(false), Is.True);

            await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom, 10).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(1_000 + 12_345));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));

            // 2. Full bag: exchange succeeds, extra prize is queued in EventRewardLedger and delivers once space opens.
            var fullPlayer = await CreateAccountPlayerAsync(gameContext, "ex-full", "ExFull").ConfigureAwait(false);
            var fullToken = fullPlayer.PersistenceContext.CreateNew<Item>();
            fullToken.Definition = tokenDef;
            fullToken.Durability = 11;
            Assert.That(await fullPlayer.Inventory!.AddItemAsync(12, fullToken).ConfigureAwait(false), Is.True);
            for (byte slot = 13; slot < 76; slot++)
            {
                var filler = fullPlayer.PersistenceContext.CreateNew<Item>();
                filler.Definition = fillerDef;
                await fullPlayer.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false);
            }

            await plugIn.HandleExchangeCommandAsync(fullPlayer, isCherryBlossom, 10).ConfigureAwait(false);
            Assert.That(fullPlayer.Inventory.Items.Count(i => i.Definition == bless), Is.Zero);
            var pending = await AllLedgerRowsAsync(fullPlayer).ConfigureAwait(false);
            Assert.That(pending.Any(r => r.Kind == EventExtraPrizeService.WaitingRewardKind && r.PendingCount > 0), Is.True);

            // Free slot 13 and deliver waiting extra prize.
            var toRemove = fullPlayer.Inventory.GetItem(13)!;
            await fullPlayer.Inventory.RemoveItemAsync(toRemove).ConfigureAwait(false);
            await EventExtraPrizeService.DeliverWaitingAsync(fullPlayer, announce: false).ConfigureAwait(false);
            Assert.That(fullPlayer.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
            Assert.That(fullPlayer.Money, Is.EqualTo(1_000 + 12_345));

            // 3. Repeated request with the same exchange reference must not grant twice.
            await fullPlayer.Inventory.RemoveItemAsync(fullPlayer.Inventory.GetItem(14)!).ConfigureAwait(false);
            var repeatRef = "repeat-ref-1";
            await S6EventsPlugIn.GrantExchangeExtraPrizeAsync(fullPlayer, cfg, isCherryBlossom, repeatRef).ConfigureAwait(false);
            await S6EventsPlugIn.GrantExchangeExtraPrizeAsync(fullPlayer, cfg, isCherryBlossom, repeatRef).ConfigureAwait(false);
            Assert.That(fullPlayer.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(2));
            Assert.That(fullPlayer.Money, Is.EqualTo(1_000 + 12_345 + 12_345));
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>Verifies stopping between atomic token+ledger commit and delivery loses nothing and delivers once, and unknown commit outcome disconnects without saving.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CherryBlossom_StopBetweenCommitAndDelivery_AndUnknownOutcome_AreSafeAsync()
    {
        var (gameContext, bless) = CreateGameWithBless();
        var tokenDef = new BasicModel.ItemDefinition { Group = 14, Number = 90, Name = "Token", Width = 1, Height = 1, Durability = 255, IsActive = true };
        gameContext.Configuration.Items.Add(tokenDef);

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            CherryBlossomEnabled = true,
            CherryBlossomExtraPrize = new ExtraEventPrize
            {
                Enabled = true,
                Zen = 20_000,
                Items = [new ExtraEventPrizeItem { Group = 14, Number = 13, Level = 0, Count = 1, ChancePercent = 100 }],
            },
            CherryBlossomTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards = [new S6ExchangeRewardEntry { Weight = 100, NameEn = "5k Zen + 25 WCoinC", NameVi = "5k Zen + 25 WCoinC", Zen = 5_000, Coins = 25, CoinType = CashShopCoinType.WCoinC }],
                },
            ],
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-stop-{Guid.NewGuid():N}.json"),
        };
        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.FeaturePlugIns.AddPlugIn(new HNMO.GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new HNMO.GameLogic.CashShop.CashShopSettings() }, true);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            // 1. Stop right after atomic commit (between taking tokens and paying rewards).
            var player = await CreateAccountPlayerAsync(gameContext, "ex-stop", "ExStop").ConfigureAwait(false);
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var acc = actx.CreateNew<Account>();
                ((IIdentifiable)acc).Id = ((IIdentifiable)player.Account!).Id;
                acc.LoginName = player.Account.LoginName;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }
            var token = player.PersistenceContext.CreateNew<Item>();
            token.Definition = tokenDef;
            token.Durability = 10;
            Assert.That(await player.Inventory!.AddItemAsync(12, token).ConfigureAwait(false), Is.True);

            S6EventsPlugIn.AfterExchangeCommitForTests = _ => throw new OperationCanceledException("Simulated stop after commit.");
            Assert.ThrowsAsync<OperationCanceledException>(() => plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: true, 10).AsTask());
            S6EventsPlugIn.AfterExchangeCommitForTests = null;

            // Tokens taken, nothing delivered yet, both owed rewards waiting in ledger.
            Assert.That(player.Money, Is.Zero);
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.Zero);
            Assert.That(player.Inventory.Items.Any(i => i.Definition == tokenDef), Is.False);

            // Simulate next login delivery: delivers both main + extra prize once, never twice.
            var deliverMain = typeof(S6EventsPlugIn).GetMethod("DeliverWaitingGoodsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);
            await EventExtraPrizeService.DeliverWaitingAsync(player, announce: false).ConfigureAwait(false);
            await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);
            await EventExtraPrizeService.DeliverWaitingAsync(player, announce: false).ConfigureAwait(false);

            Assert.That(player.Money, Is.EqualTo(5_000 + 20_000));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));

            // 2. Unknown commit outcome (null) disconnects without saving.
            var unknownPlayer = await CreateAccountPlayerAsync(gameContext, "ex-unk", "ExUnk").ConfigureAwait(false);
            var unkToken = unknownPlayer.PersistenceContext.CreateNew<Item>();
            unkToken.Definition = tokenDef;
            unkToken.Durability = 10;
            Assert.That(await unknownPlayer.Inventory!.AddItemAsync(12, unkToken).ConfigureAwait(false), Is.True);

            S6EventsPlugIn.CommitExchangeForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(null);
            await plugIn.HandleExchangeCommandAsync(unknownPlayer, isCherryBlossom: true, 10).ConfigureAwait(false);
            S6EventsPlugIn.CommitExchangeForTests = null;

            Assert.That(unknownPlayer.SavesDisabled, Is.True);
            Assert.That(unknownPlayer.Money, Is.Zero);

            // 3. Coins-only prize: stop after coins granted and before mark delivered -> re-login delivers once and closes row.
            {
                var coinPlayer = await CreateAccountPlayerAsync(gameContext, "ex-coin", "ExCoin").ConfigureAwait(false);
                var coinAccId = ((IIdentifiable)coinPlayer.Account!).Id;
                var coinRef = "coin-stop-ref";
                var coinOwed = new S6EventsOwedReward
                {
                    RewardId = Guid.NewGuid().ToString("N"),
                    LoginName = coinPlayer.Account!.LoginName,
                    CharacterName = coinPlayer.SelectedCharacter!.Name,
                    ReasonEn = "25 WCoinC",
                    ReasonVi = "25 WCoinC",
                    Coins = 25,
                    CoinType = CashShopCoinType.WCoinC,
                    CoinReference = coinRef,
                };
                var coinRowId = Guid.Parse(coinOwed.RewardId);
                using (var qctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
                {
                    var acc = qctx.CreateNew<Account>();
                    ((IIdentifiable)acc).Id = coinAccId;
                    acc.LoginName = coinPlayer.Account.LoginName;
                    var row = qctx.CreateNew<AssetOperation>();
                    row.Id = coinRowId;
                    row.AccountId = coinAccId;
                    row.Kind = S6EventsPlugIn.WaitingRewardKind;
                    row.PayloadHash = AssetOperationCommitter.PayloadHash(System.Text.Json.JsonSerializer.Serialize(coinOwed));
                    row.Source = "game";
                    row.Detail = System.Text.Json.JsonSerializer.Serialize(coinOwed);
                    row.PendingKey = coinPlayer.SelectedCharacter.Name.Trim().ToLowerInvariant();
                    row.PendingCount = 1;
                    row.CreatedAt = DateTime.UtcNow;
                    await qctx.SaveChangesAsync().ConfigureAwait(false);
                }

                // Simulate stop right after MissionCoinGranter.GrantRewardAsync succeeded, before DeliverPendingAsync marked the row delivered.
                await HNMO.GameLogic.PlugIns.Missions.MissionCoinGranter.GrantRewardAsync(
                    gameContext,
                    new HNMO.GameLogic.PlugIns.Missions.CoinGrant(coinPlayer.Account.LoginName, CashShopCoinType.WCoinC, 25, "25 WCoinC", coinRef),
                    "S6 events").ConfigureAwait(false);

                // Re-login runs DeliverWaitingGoodsAsync: closes the waiting row and never grants coins a second time.
                await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [coinPlayer, cfg, false])!).ConfigureAwait(false);
                using (var checkCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
                {
                    var grants = (await checkCtx.GetAsync<CashShopCoinGrant>().ConfigureAwait(false))
                        .Where(g => g.AccountId == coinAccId && g.Reference == coinRef)
                        .ToList();
                    Assert.That(grants, Has.Count.EqualTo(1));
                    var op = (await checkCtx.GetAsync<AssetOperation>().ConfigureAwait(false)).Single(o => o.Id == coinRowId);
                    Assert.That(op.PendingCount, Is.Zero);
                }

                // 4. Cash shop switched off: coins row stays open until cash shop is active again.
                var offRef = "coin-off-ref";
                var offOwed = new S6EventsOwedReward
                {
                    RewardId = Guid.NewGuid().ToString("N"),
                    LoginName = coinPlayer.Account.LoginName,
                    CharacterName = coinPlayer.SelectedCharacter.Name,
                    ReasonEn = "25 WCoinC",
                    ReasonVi = "25 WCoinC",
                    Coins = 25,
                    CoinType = CashShopCoinType.WCoinC,
                    CoinReference = offRef,
                };
                var offRowId = Guid.Parse(offOwed.RewardId);
                using (var qctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
                {
                    var row = qctx.CreateNew<AssetOperation>();
                    row.Id = offRowId;
                    row.AccountId = coinAccId;
                    row.Kind = S6EventsPlugIn.WaitingRewardKind;
                    row.PayloadHash = AssetOperationCommitter.PayloadHash(System.Text.Json.JsonSerializer.Serialize(offOwed));
                    row.Source = "game";
                    row.Detail = System.Text.Json.JsonSerializer.Serialize(offOwed);
                    row.PendingKey = coinPlayer.SelectedCharacter.Name.Trim().ToLowerInvariant();
                    row.PendingCount = 1;
                    row.CreatedAt = DateTime.UtcNow;
                    await qctx.SaveChangesAsync().ConfigureAwait(false);
                }

                gameContext.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
                await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [coinPlayer, cfg, false])!).ConfigureAwait(false);
                using (var checkOffCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
                {
                    var offOp = (await checkOffCtx.GetAsync<AssetOperation>().ConfigureAwait(false)).Single(o => o.Id == offRowId);
                    Assert.That(offOp.PendingCount, Is.EqualTo(1));
                }
            }
        }
        finally
        {
            S6EventsPlugIn.AfterExchangeCommitForTests = null;
            S6EventsPlugIn.CommitExchangeForTests = null;
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>
    /// Verifies that when the Cash Shop is switched off:
    /// 1) token exchange strips coins, delivers item/Zen at once, and never shows a "Bag full" message;
    /// 2) an already waiting mixed row (goods + coins) delivers goods at once and leaves only the coins waiting in a row with the same <c>CoinReference</c>.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ExchangeAndWaitingMixedRow_WhenCashShopOff_GivesGoodsAndLeavesOnlyCoinsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var tokenDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Number = 90, Group = 14, Name = "Cherry Blossom", Width = 1, Height = 1, Durability = 255, IsActive = true };
        var bless = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Number = 13, Group = 14, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        gameContext.Configuration.Items.Add(tokenDef);
        gameContext.Configuration.Items.Add(bless);

        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            CherryBlossomEnabled = true,
            CherryBlossomItemGroup = 14,
            CherryBlossomItemNumber = 90,
            CherryBlossomTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards =
                    [
                        new S6ExchangeRewardEntry
                        {
                            NameEn = "Bless + Coins",
                            NameVi = "Ngoc + Xu",
                            Zen = 5_000,
                            Coins = 10,
                            CoinType = CashShopCoinType.WCoinC,
                            ItemGroup = 14,
                            ItemNumber = 13,
                            ItemCount = 1,
                        },
                    ],
                },
            ],
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-cashoff-{Guid.NewGuid():N}.json"),
        };

        try
        {
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            gameContext.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            Assert.That(HNMO.GameLogic.PlugIns.Missions.MissionCoinGranter.CoinRewardsAllowed(gameContext), Is.False);
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var player = await CreateAccountPlayerAsync(gameContext, "ex-cashoff", "ExCashOff").ConfigureAwait(false);
            var accId = ((IIdentifiable)player.Account!).Id;
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var acc = actx.CreateNew<Account>();
                ((IIdentifiable)acc).Id = accId;
                acc.LoginName = player.Account.LoginName;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }

            var showMsg = Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!);

            // 1. Exchange with Cash Shop off: goods delivered immediately, no coins, no "Bag full" message.
            var token = player.PersistenceContext.CreateNew<Item>();
            token.Definition = tokenDef;
            token.Durability = 10;
            Assert.That(await player.Inventory!.AddItemAsync(12, token).ConfigureAwait(false), Is.True);

            Assert.That(await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: true, 10).ConfigureAwait(false), Is.True);
            Assert.That(player.Money, Is.EqualTo(5_000));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(1));
            showMsg.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Bag full", StringComparison.OrdinalIgnoreCase)), It.IsAny<MessageType>()), Times.Never);
            showMsg.Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("server", StringComparison.OrdinalIgnoreCase)), It.IsAny<MessageType>()), Times.Once);

            // 2. Pre-existing waiting mixed row (goods + coins) while Cash Shop is off:
            // delivers goods now, closes mixed row, leaves coins-only row with same CoinReference.
            var mixedRef = "mixed-off-ref";
            var mixedOwed = new S6EventsOwedReward
            {
                RewardId = Guid.NewGuid().ToString("N"),
                LoginName = player.Account.LoginName,
                CharacterName = player.SelectedCharacter!.Name,
                ReasonEn = "Bless + 15 WCoinC",
                ReasonVi = "Ngoc + 15 WCoinC",
                Zen = 3_000,
                Coins = 15,
                CoinType = CashShopCoinType.WCoinC,
                CoinReference = mixedRef,
                ItemGroup = 14,
                ItemNumber = 13,
                ItemCount = 1,
            };
            var mixedRowId = Guid.Parse(mixedOwed.RewardId);
            using (var qctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var row = qctx.CreateNew<AssetOperation>();
                row.Id = mixedRowId;
                row.AccountId = accId;
                row.Kind = S6EventsPlugIn.WaitingRewardKind;
                row.PayloadHash = AssetOperationCommitter.PayloadHash(System.Text.Json.JsonSerializer.Serialize(mixedOwed));
                row.Source = "game";
                row.Detail = System.Text.Json.JsonSerializer.Serialize(mixedOwed);
                row.PendingKey = player.SelectedCharacter.Name.Trim().ToLowerInvariant();
                row.PendingCount = 1;
                row.CreatedAt = DateTime.UtcNow;
                await qctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var deliverMain = typeof(S6EventsPlugIn).GetMethod("DeliverWaitingGoodsAsync", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Player), typeof(S6EventsConfiguration), typeof(bool)])!;
            await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);

            Assert.That(player.Money, Is.EqualTo(8_000));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(2));

            Guid coinOnlyRowId;
            using (var checkCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var mixedOp = (await checkCtx.GetAsync<AssetOperation>().ConfigureAwait(false)).Single(o => o.Id == mixedRowId);
                Assert.That(mixedOp.PendingCount, Is.Zero);

                var pendingCoins = (await checkCtx.GetAsync<AssetOperation>().ConfigureAwait(false))
                    .Where(o => o.AccountId == accId && o.Kind == S6EventsPlugIn.WaitingRewardKind && o.PendingCount > 0)
                    .ToList();
                Assert.That(pendingCoins, Has.Count.EqualTo(1));
                coinOnlyRowId = pendingCoins[0].Id;
                var coinOnly = System.Text.Json.JsonSerializer.Deserialize<S6EventsOwedReward>(pendingCoins[0].Detail!)!;
                Assert.That(coinOnly.Coins, Is.EqualTo(15));
                Assert.That(coinOnly.CoinReference, Is.EqualTo(mixedRef));
                Assert.That(coinOnly.Zen, Is.Zero);
                Assert.That(coinOnly.ItemCount, Is.Zero);
            }

            // Re-enable Cash Shop -> next delivery grants the 15 coins once and closes the coins-only row.
            gameContext.PlugInManager.ActivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            if (gameContext.FeaturePlugIns.GetPlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>() is { } cashShop)
            {
                cashShop.Configuration ??= new HNMO.GameLogic.CashShop.CashShopSettings();
            }

            Assert.That(HNMO.GameLogic.PlugIns.Missions.MissionCoinGranter.CoinRewardsAllowed(gameContext), Is.True);
            await ((ValueTask<HashSet<Guid>>)deliverMain.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);

            using (var checkAfterCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var grants = (await checkAfterCtx.GetAsync<CashShopCoinGrant>().ConfigureAwait(false))
                    .Where(g => g.AccountId == accId && g.Reference == mixedRef)
                    .ToList();
                Assert.That(grants, Has.Count.EqualTo(1));
                Assert.That(grants[0].Amount, Is.EqualTo(15));
                var closedCoinOp = (await checkAfterCtx.GetAsync<AssetOperation>().ConfigureAwait(false)).Single(o => o.Id == coinOnlyRowId);
                Assert.That(closedCoinOp.PendingCount, Is.Zero);
            }
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>
    /// Verifies a coins-only exchange tier with no extra prize takes no tokens and returns <c>false</c>
    /// when the Cash Shop is switched off or when paid with bound tokens.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task CoinsOnlyExchange_WhenCashShopOff_OrBoundTokens_TakesNothingAndReturnsFalseAsync()
    {
        HNMO.Interfaces.GiftItemRegistry.ResetForTests();
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            LuckyCoinEnabled = true,
            LuckyCoinItemGroup = 14,
            LuckyCoinItemNumber = 100,
            LuckyCoinTiers =
            [
                new S6ExchangeTier
                {
                    RequiredCount = 10,
                    Rewards =
                    [
                        new S6ExchangeRewardEntry
                        {
                            NameEn = "15 WCoinC",
                            NameVi = "15 WCoinC",
                            Coins = 15,
                            CoinType = CashShopCoinType.WCoinC,
                            ItemGroup = -1,
                            ItemCount = 0,
                        },
                    ],
                },
            ],
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-coinsonly-{Guid.NewGuid():N}.json"),
        };
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext();
            var coinDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Number = 100, Group = 14, Name = "Lucky Coin", Width = 1, Height = 1, Durability = 255, IsActive = true };
            gameContext.Configuration.Items.Add(coinDef);
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var player = await CreateAccountPlayerAsync(gameContext, "coins-only-acc", "CoinsOnly").ConfigureAwait(false);
            var accId = ((IIdentifiable)player.Account!).Id;
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var acc = actx.CreateNew<Account>();
                ((IIdentifiable)acc).Id = accId;
                acc.LoginName = player.Account.LoginName;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }

            // Case 1: Cash Shop off -> coins-only exchange takes nothing and returns false.
            gameContext.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            var freeTokens = player.PersistenceContext.CreateNew<Item>();
            freeTokens.Definition = coinDef;
            freeTokens.Durability = 10;
            Assert.That(await player.Inventory!.AddItemAsync(12, freeTokens).ConfigureAwait(false), Is.True);

            Assert.That(await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: false, 10).ConfigureAwait(false), Is.False);
            Assert.That(player.Inventory.Items.Contains(freeTokens), Is.True);
            Assert.That((int)freeTokens.Durability, Is.EqualTo(10));

            // Case 2: Cash Shop on, paid with bound tokens (no extra prize) -> takes nothing and returns false.
            gameContext.PlugInManager.ActivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            if (gameContext.FeaturePlugIns.GetPlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>() is { } cashShop)
            {
                cashShop.Configuration ??= new HNMO.GameLogic.CashShop.CashShopSettings();
            }

            await player.Inventory.RemoveItemAsync(freeTokens).ConfigureAwait(false);
            var boundTokens = player.PersistenceContext.CreateNew<Item>();
            boundTokens.Definition = coinDef;
            boundTokens.Durability = 10;
            HNMO.Interfaces.GiftItemRegistry.Register(new HNMO.Interfaces.GiftItemTag(boundTokens.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));
            Assert.That(await player.Inventory.AddItemAsync(12, boundTokens).ConfigureAwait(false), Is.True);

            Assert.That(await plugIn.HandleExchangeCommandAsync(player, isCherryBlossom: false, 10).ConfigureAwait(false), Is.False);
            Assert.That(player.Inventory.Items.Contains(boundTokens), Is.True);
            Assert.That((int)boundTokens.Durability, Is.EqualTo(10));
        }
        finally
        {
            HNMO.Interfaces.GiftItemRegistry.ResetForTests();
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>
    /// Verifies that in <c>DeliverWaitingGoodsCoreAsync</c>, if queueing the coins-only row fails
    /// when Cash Shop is off, no goods are given and the original waiting row remains pending.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task DeliverWaitingGoods_WhenCoinOnlyQueueFails_GivesNoGoodsAndKeepsOriginalRowAsync()
    {
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-qfail-{Guid.NewGuid():N}.json"),
        };
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext();
            gameContext.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var player = await CreateAccountPlayerAsync(gameContext, "qfail-acc", "QFailChar").ConfigureAwait(false);
            player.Money = 0;
            var accId = ((IIdentifiable)player.Account!).Id;
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var acc = actx.CreateNew<Account>();
                ((IIdentifiable)acc).Id = accId;
                acc.LoginName = player.Account.LoginName;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }

            var coinRef = $"qfail-ref-{Guid.NewGuid():N}";
            var rewardId = EventRewardLedger.RewardIdFor(S6EventsPlugIn.WaitingRewardKind, coinRef, player.Account.LoginName, player.SelectedCharacter!.Name);
            var reward = new S6EventsOwedReward
            {
                RewardId = rewardId.ToString("N"),
                LoginName = player.Account.LoginName,
                CharacterName = player.SelectedCharacter.Name,
                ReasonEn = "Test Reward",
                ReasonVi = "Test Reward",
                Coins = 25,
                CoinType = CashShopCoinType.WCoinC,
                CoinReference = coinRef,
                Zen = 500,
                ItemGroup = -1,
                ItemCount = 0,
            };
            var logger = gameContext.LoggerFactory.CreateLogger(nameof(S6EventsPlugIn));
            Assert.That(await EventRewardLedger.QueueAsync(
                gameContext,
                accId,
                S6EventsPlugIn.WaitingRewardKind,
                rewardId,
                reward.CharacterName,
                System.Text.Json.JsonSerializer.Serialize(reward),
                logger).ConfigureAwait(false), Is.True);

            // Pre-populate a conflicting AssetOperation at coinOnlyId so QueueAsync for coinOnly fails.
            var coinOnlyId = EventRewardLedger.RewardIdFor(S6EventsPlugIn.WaitingRewardKind, $"{coinRef}|coins", reward.LoginName, reward.CharacterName);
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var conflict = actx.CreateNew<AssetOperation>();
                ((IIdentifiable)conflict).Id = coinOnlyId;
                conflict.AccountId = accId;
                conflict.Kind = S6EventsPlugIn.WaitingRewardKind;
                conflict.PendingKey = reward.CharacterName;
                conflict.Detail = "{}";
                conflict.PendingCount = 1;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }

            var deliverMethod = typeof(S6EventsPlugIn).GetMethod("DeliverWaitingGoodsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var delivered = await ((ValueTask<HashSet<Guid>>)deliverMethod.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);

            Assert.That(delivered, Is.Empty);
            Assert.That(player.Money, Is.EqualTo(0), "No Zen goods may be given if queuing the coins-only row failed.");

            using var checkCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            var originalRow = (await checkCtx.GetAsync<AssetOperation>().ConfigureAwait(false)).FirstOrDefault(r => r.Id == rewardId);
            Assert.That(originalRow, Is.Not.Null);
            Assert.That(originalRow!.PendingCount, Is.EqualTo(1), "Original waiting row must remain pending.");
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }

    /// <summary>
    /// Verifies that when Cash Shop is off and the bag is full, both the original row and the coins-only row
    /// stay pending without doubling coins when the player later logs in with space and Cash Shop on.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task DeliverWaitingGoods_WhenBagFullAndCashShopOff_DoesNotDoubleCoinsAfterShopOnAsync()
    {
        var cfg = new S6EventsConfiguration
        {
            Enabled = true,
            FileName = Path.Combine(Path.GetTempPath(), $"hnmo-ep2-bagfull-{Guid.NewGuid():N}.json"),
        };
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext();
            gameContext.PlugInManager.DeactivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            gameContext.PlugInManager.RegisterPlugIn<IPeriodicTaskPlugIn, S6EventsPlugIn>();
            gameContext.PlugInManager.ActivatePlugIn<S6EventsPlugIn>();
            var plugIn = S6EventsPlugIn.Get(gameContext)!;
            plugIn.Configuration = cfg;

            var player = await CreateAccountPlayerAsync(gameContext, "bagfull-acc", "BagFullChar").ConfigureAwait(false);
            var blessDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
            var blockDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 250, Name = "Full Bag Block", Width = 8, Height = 8, Durability = 1, IsActive = true };
            gameContext.Configuration.Items.Add(blessDef);
            gameContext.Configuration.Items.Add(blockDef);
            var accId = ((IIdentifiable)player.Account!).Id;
            using (var actx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
            {
                var acc = actx.CreateNew<Account>();
                ((IIdentifiable)acc).Id = accId;
                acc.LoginName = player.Account.LoginName;
                await actx.SaveChangesAsync().ConfigureAwait(false);
            }

            // Fill the entire 8x8 inventory with one 8x8 item so TryDeliverGoodsAsync fails due to bag full.
            var firstFiller = player.PersistenceContext.CreateNew<Item>();
            firstFiller.Definition = blockDef;
            firstFiller.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(12, firstFiller).ConfigureAwait(false), Is.True);

            var coinRef = $"bagfull-ref-{Guid.NewGuid():N}";
            var rewardId = EventRewardLedger.RewardIdFor(S6EventsPlugIn.WaitingRewardKind, coinRef, player.Account.LoginName, player.SelectedCharacter!.Name);
            var reward = new S6EventsOwedReward
            {
                RewardId = rewardId.ToString("N"),
                LoginName = player.Account.LoginName,
                CharacterName = player.SelectedCharacter.Name,
                ReasonEn = "Test Reward",
                ReasonVi = "Test Reward",
                Coins = 30,
                CoinType = CashShopCoinType.WCoinC,
                CoinReference = coinRef,
                ItemGroup = blessDef.Group,
                ItemNumber = blessDef.Number,
                ItemCount = 1,
            };
            var logger = gameContext.LoggerFactory.CreateLogger(nameof(S6EventsPlugIn));
            Assert.That(await EventRewardLedger.QueueAsync(
                gameContext,
                accId,
                S6EventsPlugIn.WaitingRewardKind,
                rewardId,
                reward.CharacterName,
                System.Text.Json.JsonSerializer.Serialize(reward),
                logger).ConfigureAwait(false), Is.True);

            var deliverMethod = typeof(S6EventsPlugIn).GetMethod("DeliverWaitingGoodsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var firstPass = await ((ValueTask<HashSet<Guid>>)deliverMethod.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);
            Assert.That(firstPass, Is.Empty, "Bag full must defer delivery.");

            // Free 1 slot and turn Cash Shop ON for the next login.
            await player.Inventory!.RemoveItemAsync(firstFiller!).ConfigureAwait(false);
            player.PersistenceContext.Detach(firstFiller!);
            gameContext.PlugInManager.ActivatePlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>();
            if (gameContext.FeaturePlugIns.GetPlugIn<HNMO.GameLogic.CashShop.CashShopFeaturePlugIn>() is { } cashShop)
            {
                cashShop.Configuration ??= new HNMO.GameLogic.CashShop.CashShopSettings();
            }

            Assert.That(HNMO.GameLogic.PlugIns.Missions.MissionCoinGranter.CoinRewardsAllowed(gameContext), Is.True);
            var secondPass = await ((ValueTask<HashSet<Guid>>)deliverMethod.Invoke(plugIn, [player, cfg, false])!).ConfigureAwait(false);
            using var checkCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
            var grants = (await checkCtx.GetAsync<CashShopCoinGrant>().ConfigureAwait(false))
                .Where(g => g.AccountId == accId)
                .ToList();
            var ops = (await checkCtx.GetAsync<AssetOperation>().ConfigureAwait(false))
                .Where(o => o.AccountId == accId)
                .Select(o => $"{o.Kind}:{o.Id}:{o.PendingCount}")
                .ToList();
            Assert.That(secondPass, Does.Contain(rewardId), $"invCount={player.Inventory.Items.Count()}, grants={grants.Sum(g => g.Amount)}, ops=[{string.Join(", ", ops)}]");

            Assert.That(grants.Sum(g => g.Amount), Is.EqualTo(30), "Coins must be granted exactly once via the shared CoinReference.");
        }
        finally
        {
            if (File.Exists(cfg.FileName))
            {
                File.Delete(cfg.FileName);
            }
        }
    }
}

internal static class FindTheGmInvasionTestExtensions
{
    public static ValueTask StartForTestAsync(this FindTheGmInvasionPlugIn plugIn, InvasionGameServerState state)
    {
        var method = typeof(FindTheGmInvasionPlugIn).GetMethod("SpawnMobsOnMapsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ValueTask)method.Invoke(plugIn, [state])!;
    }

    public static InvasionGameServerState GetStateForTest(this BaseInvasionPlugIn<PeriodicInvasionConfiguration> plugIn, IGameContext gameContext)
    {
        var method = typeof(PeriodicTaskBasePlugIn<PeriodicInvasionConfiguration, InvasionGameServerState>)
            .GetMethod("GetStateByGameContext", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (InvasionGameServerState)method.Invoke(plugIn, [gameContext])!;
    }
}
