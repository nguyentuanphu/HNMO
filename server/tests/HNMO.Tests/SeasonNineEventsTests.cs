// <copyright file="SeasonNineEventsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using GameMapDefinition = HNMO.Persistence.BasicModel.GameMapDefinition;
using CharacterClass = HNMO.Persistence.BasicModel.CharacterClass;
using ItemDefinition = HNMO.Persistence.BasicModel.ItemDefinition;
using PlugInConfiguration = HNMO.PlugIns.PlugInConfiguration;

/// <summary>
/// Unit tests for <see cref="SeasonNineEventsEngine"/>, <see cref="SeasonNineEventsStore"/>, and default suite config.
/// </summary>
[TestFixture]
public class SeasonNineEventsTests
{
    /// <summary>Verifies default Season 9 configuration disables plug-in by default, gates to S9, and populates 9 invasion tracks and 23 CCS slots.</summary>
    [Test]
    public void DefaultsMatchSeasonNineSuiteSchedules()
    {
        var cfg = new SeasonNineEventsConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(cfg.SeasonNineOnly, Is.True);
            Assert.That(cfg.ChaosCastleSurvivalDailyTimes, Has.Count.GreaterThanOrEqualTo(23));
            Assert.That(cfg.TormentedSquareDailyTimes, Has.Count.EqualTo(5));
            Assert.That(cfg.Invasions, Has.Count.EqualTo(9));
            Assert.That(cfg.Invasions.Any(i => i.MonsterNumber == 674), Is.True);
            Assert.That(cfg.Invasions.Any(i => i.MonsterNumber == 675), Is.True);
            Assert.That(cfg.Invasions.Any(i => i.MonsterNumber == 676), Is.True);
            Assert.That(cfg.Invasions.Any(i => i.MonsterNumber == 691), Is.True);
            Assert.That(SeasonNineEventsEngine.AcheronObelisks, Has.Count.EqualTo(3));
            Assert.That(SeasonNineEventsEngine.TormentedSquareRounds, Has.Count.EqualTo(15));
            Assert.That(SeasonNineEventsEngine.UrukMountainGuardMonsterIds, Is.EquivalentTo(new short[] { 678, 679, 680 }));
        });
    }

    /// <summary>Verifies active-day filtering separates Acheron Guardian and Wednesday Arca Battle days.</summary>
    [Test]
    public void ScheduleResolutionRespectsActiveDays()
    {
        // Wednesday 22:00 UTC
        var wed22Utc = new DateTime(2026, 11, 25, 22, 0, 0, DateTimeKind.Utc);
        Assert.Multiple(() =>
        {
            Assert.That(SeasonNineEventsEngine.ResolveDueScheduleSlot(["22:00"], "UTC", wed22Utc, "Sun,Mon,Tue,Thu,Fri,Sat"), Is.Null);
            Assert.That(SeasonNineEventsEngine.ResolveDueScheduleSlot(["22:00"], "UTC", wed22Utc, "Wed"), Is.EqualTo("2026-11-25 22:00"));
        });
    }

    /// <summary>Verifies tournament stage resolution and gift item numbers for Chaos Castle Survival and Tormented Square.</summary>
    [Test]
    public void TournamentStageAndRewardsResolveCorrectly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SeasonNineEventsEngine.ResolveTournamentStage(16, "16,17,18", "19,20", 21), Is.EqualTo(SeasonNineEventsEngine.TournamentStage.Elimination));
            Assert.That(SeasonNineEventsEngine.ResolveTournamentStage(20, "16,17,18", "19,20", 21), Is.EqualTo(SeasonNineEventsEngine.TournamentStage.SemiFinal));
            Assert.That(SeasonNineEventsEngine.ResolveTournamentStage(21, "16,17,18", "19,20", 21), Is.EqualTo(SeasonNineEventsEngine.TournamentStage.Final));
            Assert.That(SeasonNineEventsEngine.ResolveTournamentStage(24, "16,17,18", "19,20", 21), Is.EqualTo(SeasonNineEventsEngine.TournamentStage.Practice));
            Assert.That(SeasonNineEventsEngine.ResolveChaosCastleSurvivalGiftNumber(SeasonNineEventsEngine.TournamentStage.Elimination), Is.EqualTo(254));
            Assert.That(SeasonNineEventsEngine.ResolveChaosCastleSurvivalGiftNumber(SeasonNineEventsEngine.TournamentStage.SemiFinal), Is.EqualTo(256));
            Assert.That(SeasonNineEventsEngine.ResolveChaosCastleSurvivalGiftNumber(SeasonNineEventsEngine.TournamentStage.Final), Is.EqualTo(257));
            Assert.That(SeasonNineEventsEngine.IsInRewardDayRange(24, 24, 25), Is.True);
            Assert.That(SeasonNineEventsEngine.IsInRewardDayRange(26, 24, 25), Is.False);
        });
    }

    /// <summary>Verifies Arca Battle Trophy of Battle booty mix rate calculation and persistent slot deduplication.</summary>
    [Test]
    public void TrophyMixRateAndStoreSlotDeduplicationWork()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SeasonNineEventsEngine.CalculateTrophyOfBattleMixRate(1, 55, 50, 45, 5), Is.EqualTo(59));
            Assert.That(SeasonNineEventsEngine.CalculateTrophyOfBattleMixRate(50, 55, 50, 45, 5), Is.EqualTo(100));
        });

        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = SeasonNineEventsStore.Open(path);
            Assert.That(store.TryClaimScheduleSlot("acheron", "2026-11-26 23:00"), Is.True);
            Assert.That(store.TryClaimScheduleSlot("acheron", "2026-11-26 23:00"), Is.False);
            Assert.That(store.TryClaimScheduleSlot("arca", "2026-11-26 23:00"), Is.True);

            var utc = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
            Assert.That(store.TryClaimUrukGuardCooldown(utc, 300), Is.True);
            Assert.That(store.TryClaimUrukGuardCooldown(utc.AddSeconds(120), 300), Is.False);
            Assert.That(store.TryClaimUrukGuardCooldown(utc.AddSeconds(305), 300), Is.True);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Verifies clearing Acheron Guardian obelisks and defenders delivers configured rewards and records victory history.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AcheronGuardian_ClearingObelisksAndDefenders_DeliversRewardsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-ach-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                FileName = path,
                AcheronGuardianRewardZen = 2_500_000,
                AcheronGuardianRewardCoins = 0,
                AcheronGuardianRewardItemGroup = 12,
                AcheronGuardianRewardItemNumber = 212,
            };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [92, 96]).ConfigureAwait(false);
            await hero.WarpToAsync(new ExitGate { Map = context.Configuration.Maps.First(m => m.Number == 92), X1 = 85, X2 = 85, Y1 = 45, Y2 = 45 }).ConfigureAwait(false);

            var result = await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], "acheron").ConfigureAwait(false);
            Assert.That(result, Is.EqualTo("Ok"));
            Assert.That(plugIn.IsEventLive("acheron"), Is.True);

            var spawned = CollectMonsters(context, [92, 96]);
            Assert.That(spawned, Is.Not.Empty);

            foreach (var mob in spawned)
            {
                await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(plugIn.IsEventLive("acheron"), Is.False);
                Assert.That(hero.Money, Is.EqualTo(2_500_000));
                Assert.That(hero.Inventory!.Items.Any(i => i.Definition?.Group == 12 && i.Definition.Number == 212), Is.True);
                Assert.That(SeasonNineEventsStore.Open(path).Snapshot().History.Any(h => h.EventKey == "acheron" && h.Summary.Contains("Victory")), Is.True);
            });
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Verifies clearing Arca Battle obelisks and elementals awards the winning guild/scorer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArcaBattle_ClearingMobs_DeliversWinnerRewardsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-arca-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                FileName = path,
                ArcaBattleWinnerZen = 3_000_000,
                ArcaBattleWinnerCoins = 0,
                ArcaBattleMinGuildMembers = 1,
            };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [92, 96]).ConfigureAwait(false);

            Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], "arca").ConfigureAwait(false), Is.EqualTo("Ok"));

            var spawned = CollectMonsters(context, [92, 96]);
            Assert.That(spawned, Is.Not.Empty);
            foreach (var mob in spawned)
            {
                await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(plugIn.IsEventLive("arca"), Is.False);
                Assert.That(hero.Money, Is.EqualTo(3_000_000));
                Assert.That(SeasonNineEventsStore.Open(path).Snapshot().History.Any(h => h.EventKey == "arca" && h.Summary.Contains("Conquered")), Is.True);
            });
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Verifies Chaos Castle Survival shrinks outer players, resolves Final stage, and delivers Gift 14:257 + Badge 13:276.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosCastleSurvival_ShrinksAndDeliversFinalStageGiftAndBadgeAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-ccs-{Guid.NewGuid():N}.json");
        try
        {
            var finalUtc = new DateTime(2026, 11, 21, 10, 15, 0, DateTimeKind.Utc);
            var currentUtc = finalUtc;
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                TimeZone = "UTC",
                FileName = path,
                ChaosCastleSurvivalFinalDay = 21,
                ChaosCastleSurvivalDurationMinutes = 10,
                ChaosCastleSurvivalDailyTimes = [],
                ChaosCastleSurvivalWinnerZen = 4_000_000,
                ChaosCastleSurvivalWinnerCoins = 0,
                ChaosCastleSurvivalFinalAwardItemGroup = 13,
                ChaosCastleSurvivalFinalAwardItemNumber = 276,
            };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [97]).ConfigureAwait(false);
            plugIn.UtcNow = () => currentUtc;

            var outsider = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            outsider.Account!.IsBot = false;
            outsider.Account.LoginName = "s9_edge";
            outsider.SelectedCharacter!.Name = "EdgeVictim";
            await context.AddPlayerAsync(outsider).ConfigureAwait(false);

            var map97 = context.Configuration.Maps.First(m => m.Number == 97);
            await hero.WarpToAsync(new ExitGate { Map = map97, X1 = 33, X2 = 33, Y1 = 91, Y2 = 91 }).ConfigureAwait(false);
            await hero.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await outsider.WarpToAsync(new ExitGate { Map = map97, X1 = 60, X2 = 60, Y1 = 91, Y2 = 91 }).ConfigureAwait(false);
            await outsider.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], "ccs").ConfigureAwait(false), Is.EqualTo("Ok"));

            // Advance 8 minutes (80% elapsed -> stage 3 safeRadius 8): outsider at (60,91) is eliminated and warped to Lorencia.
            currentUtc = finalUtc.AddMinutes(8);
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync((GameContext)context).ConfigureAwait(false);
            Assert.That(outsider.SelectedCharacter!.CurrentMap!.Number, Is.Zero, "player outside shrinking safe radius is eliminated to map 0");
            Assert.That(outsider.CurrentMap, Is.Null, "eliminated player was removed from Chaos Castle Survival map");

            // Hero clears all CCS monsters and wins Final stage rewards.
            var mobs = CollectMonsters(context, [97]);
            Assert.That(mobs, Is.Not.Empty);
            foreach (var mob in mobs)
            {
                await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
            }

            Assert.Multiple(() =>
            {
                Assert.That(plugIn.IsEventLive("ccs"), Is.False);
                Assert.That(hero.Money, Is.EqualTo(4_000_000));
                Assert.That(hero.Inventory!.Items.Any(i => i.Definition?.Group == 14 && i.Definition.Number == 257), Is.True, "Final stage Gift of High Knights (14:257)");
                Assert.That(hero.Inventory!.Items.Any(i => i.Definition?.Group == 13 && i.Definition.Number == 276), Is.True, "Champion Badge (13:276)");
            });
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Verifies Tormented Square advances waves sequentially and delivers rewards on final wave clear.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TormentedSquare_AdvancesWavesAndDeliversRewardsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-tsq-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                FileName = path,
                TormentedSquareRoundsCount = 3,
                TormentedSquareWinnerZen = 5_000_000,
                TormentedSquareWinnerCoins = 0,
                TormentedSquareMinPlayers = 1,
                TormentedSquareMinPartyUsers = 1,
                TormentedSquareMinTeams = 1,
            };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [102]).ConfigureAwait(false);
            var map102 = context.Configuration.Maps.First(m => m.Number == 102);
            await hero.WarpToAsync(new ExitGate { Map = map102, X1 = 127, X2 = 127, Y1 = 128, Y2 = 128 }).ConfigureAwait(false);

            Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], "tsquare").ConfigureAwait(false), Is.EqualTo("Ok"));

            for (var round = 1; round <= 3; round++)
            {
                var expectedMobId = SeasonNineEventsEngine.TormentedSquareRounds[round - 1].MonsterNumber;
                var roundMobs = CollectMonsters(context, [102]).Where(m => m.Definition.Number == expectedMobId).ToList();
                Assert.That(roundMobs, Is.Not.Empty, $"Expected wave {round} monster {expectedMobId}");
                foreach (var mob in roundMobs)
                {
                    await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(plugIn.IsEventLive("tsquare"), Is.False);
                Assert.That(hero.Money, Is.EqualTo(5_000_000));
                Assert.That(SeasonNineEventsStore.Open(path).Snapshot().History.Any(h => h.EventKey == "tsquare" && h.Summary.Contains("Cleared 3 waves")), Is.True);
            });
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>A player who is alone in an event which needs more players gets no prize; with enough players there is one.</summary>
    /// <param name="eventKey">The event.</param>
    /// <param name="mapNumber">The map of the event.</param>
    /// <param name="isEnough">If set to <c>true</c>, enough players take part.</param>
    /// <returns>The task.</returns>
    [TestCase("ccs", 97, false)]
    [TestCase("ccs", 97, true)]
    [TestCase("tsquare", 102, false)]
    [TestCase("tsquare", 102, true)]
    public async Task AnEventWithTooFewPlayersPaysNoPrizeAsync(string eventKey, short mapNumber, bool isEnough)
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-few-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new SeasonNineEventsConfiguration
            {
                Enabled = true,
                FileName = path,
                ChaosCastleSurvivalDailyTimes = [],
                ChaosCastleSurvivalWinnerZen = 1_000_000,
                ChaosCastleSurvivalWinnerCoins = 0,
                TormentedSquareDailyTimes = [],
                TormentedSquareRoundsCount = 1,
                TormentedSquareWinnerZen = 1_000_000,
                TormentedSquareWinnerCoins = 0,
            };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [mapNumber]).ConfigureAwait(false);
            var players = new List<Player> { hero };
            var needed = eventKey == "ccs" ? cfg.ChaosCastleSurvivalMinPlayers : cfg.TormentedSquareMinPlayers;
            while (players.Count < (isEnough ? needed : needed - 1))
            {
                var other = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
                other.Account!.LoginName = $"s9_other_{players.Count}";
                other.Account.IsBot = false;
                other.SelectedCharacter!.Name = $"Other{players.Count}";
                await context.AddPlayerAsync(other).ConfigureAwait(false);
                players.Add(other);
            }

            for (var i = 0; i + 1 < players.Count; i += 2)
            {
                var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
                await party.AddAsync(players[i]).ConfigureAwait(false);
                await party.AddAsync(players[i + 1]).ConfigureAwait(false);
            }

            var map = context.Configuration.Maps.First(m => m.Number == mapNumber);
            foreach (var player in players)
            {
                await player.WarpToAsync(new ExitGate { Map = map, X1 = 33, X2 = 33, Y1 = 91, Y2 = 91 }).ConfigureAwait(false);
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }

            Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], eventKey).ConfigureAwait(false), Is.EqualTo("Ok"));
            foreach (var other in players.Skip(1).Where(_ => eventKey == "ccs"))
            {
                await plugIn.AttackableGotKilledAsync(other, hero).ConfigureAwait(false);
            }

            foreach (var mob in CollectMonsters(context, [mapNumber]))
            {
                await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
            }

            Assert.That(plugIn.IsEventLive(eventKey), Is.False);
            Assert.That(hero.Money, Is.EqualTo(isEnough ? 1_000_000 : 0));
            Assert.That(SeasonNineEventsStore.Open(path).Snapshot().History.Any(h => h.EventKey == eventKey && h.Summary.StartsWith("No prize")), Is.EqualTo(!isEnough));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Only a guild with the number of members which the host asks for wins the Arca Battle.</summary>
    /// <param name="members">The number of members.</param>
    /// <returns>The task.</returns>
    [TestCase(9)]
    [TestCase(10)]
    public async Task ArcaBattleNeedsAGuildWithEnoughMembersAsync(int members)
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-s9e-guild-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new SeasonNineEventsConfiguration { Enabled = true, FileName = path, ArcaBattleWinnerZen = 3_000_000, ArcaBattleWinnerCoins = 0 };
            var (context, plugIn, hero) = await CreateEventTestHarnessAsync(cfg, [92, 96]).ConfigureAwait(false);
            plugIn.GuildMemberCountAsync = (_, guildId) => ValueTask.FromResult(guildId == 7 ? members : 0);
            hero.GuildStatus = new GuildMemberStatus(7, GuildPosition.GuildMaster);
            Assert.That(await SeasonNineEventsPlugIn.TriggerEventNowAsync([context], "arca").ConfigureAwait(false), Is.EqualTo("Ok"));

            foreach (var mob in CollectMonsters(context, [92, 96]))
            {
                await plugIn.AttackableGotKilledAsync(mob, hero).ConfigureAwait(false);
            }

            Assert.That(plugIn.IsEventLive("arca"), Is.False);
            Assert.That(hero.Money, Is.EqualTo(members == 10 ? 3_000_000 : 0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<(IGameContext Context, SeasonNineEventsPlugIn PlugIn, Player Hero)> CreateEventTestHarnessAsync(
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
        foreach (var mapNum in mapNumbers)
        {
            if (context.Configuration.Maps.All(m => m.Number != mapNum))
            {
                context.Configuration.Maps.Add(new GameMapDefinition
                {
                    Number = mapNum,
                    Name = $"Map{mapNum}",
                    TerrainData = new byte[ushort.MaxValue + 3],
                });
            }
        }

        var monsterIds = new HashSet<short>([598, 644, 645]);
        foreach (var id in SeasonNineEventsEngine.AcheronGuardianMonsterIds.Take(3))
        {
            monsterIds.Add(id);
        }

        foreach (var id in SeasonNineEventsEngine.ArcaBattleMonsterIds.Take(3))
        {
            monsterIds.Add(id);
        }

        foreach (var round in SeasonNineEventsEngine.TormentedSquareRounds.Take(3))
        {
            monsterIds.Add(round.MonsterNumber);
        }

        foreach (var mobId in monsterIds)
        {
            context.Configuration.Monsters.Add(new MonsterDefinition
            {
                Number = mobId,
                Designation = $"Mob{mobId}",
                ObjectKind = NpcObjectKind.Monster,
            });
        }

        context.Configuration.Items.Add(new ItemDefinition { Group = 12, Number = 212, Name = "Arca's Prophecy", Width = 1, Height = 1, MaximumItemLevel = 15, Durability = 1 });
        context.Configuration.Items.Add(new ItemDefinition { Group = 14, Number = 254, Name = "Gift of Henchmen", Width = 1, Height = 1, MaximumItemLevel = 0, Durability = 1 });
        context.Configuration.Items.Add(new ItemDefinition { Group = 14, Number = 256, Name = "Gift of Knights", Width = 1, Height = 1, MaximumItemLevel = 0, Durability = 1 });
        context.Configuration.Items.Add(new ItemDefinition { Group = 14, Number = 257, Name = "Gift of High Knights", Width = 1, Height = 1, MaximumItemLevel = 0, Durability = 1 });
        context.Configuration.Items.Add(new ItemDefinition { Group = 13, Number = 276, Name = "Conqueror's Badge", Width = 1, Height = 1, MaximumItemLevel = 0, Durability = 1 });

        var plugIn = SeasonNineEventsPlugIn.Get(context)!;
        plugIn.IsSeasonNineRealm = () => true;

        var hero = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        hero.Account!.LoginName = "s9_hero_acc";
        hero.Account.IsBot = false;
        hero.SelectedCharacter!.Name = "S9Hero";
        hero.IsAlive = true;
        await context.AddPlayerAsync(hero).ConfigureAwait(false);
        return (context, plugIn, hero);
    }

    private static List<Monster> CollectMonsters(IGameContext context, params short[] mapNumbers)
    {
        var result = new List<Monster>();
        foreach (var num in mapNumbers)
        {
            var map = context.GetMapAsync((ushort)num).AsTask().GetAwaiter().GetResult();
            if (map is null)
            {
                continue;
            }

            result.AddRange(map.GetAttackableNpcs().OfType<Monster>());
        }

        return result;
    }
}
