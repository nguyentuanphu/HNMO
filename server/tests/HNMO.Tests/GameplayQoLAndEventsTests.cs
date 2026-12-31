// <copyright file="GameplayQoLAndEventsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.GameplayQoL;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Persistence;
using NUnit.Framework;

/// <summary>Tests for kill-streak EXP, item dismantling, odd market price warning, PvP kill counter, and 6/day event caps + lasting rankings.</summary>
[TestFixture]
public sealed class GameplayQoLAndEventsTests
{
    [Test]
    public async Task KillStreakExpTracker_AppliesTieredBonus_AndResetsOnTimeoutOrDeath()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var tracker = new KillStreakExpTracker(() => now);

        Assert.Multiple(() =>
        {
            Assert.That(KillStreakExpTracker.GetBonusRate(9), Is.EqualTo(0.0));
            Assert.That(KillStreakExpTracker.GetBonusRate(10), Is.EqualTo(0.05));
            Assert.That(KillStreakExpTracker.GetBonusRate(25), Is.EqualTo(0.10));
            Assert.That(KillStreakExpTracker.GetBonusRate(50), Is.EqualTo(0.15));
            Assert.That(KillStreakExpTracker.GetBonusRate(100), Is.EqualTo(0.25));
        });

        var chId = Guid.NewGuid();
        var (player, monster) = await CreateTestPlayerAndMonsterAsync(chId).ConfigureAwait(false);

        for (var i = 1; i <= 9; i++)
        {
            var r = tracker.RecordKill(player, monster, 1000);
            Assert.That(r.Experience, Is.EqualTo(1000));
            Assert.That(r.HitMilestone, Is.False);
        }

        var tenth = tracker.RecordKill(player, monster, 1000);
        Assert.That(tenth.StreakCount, Is.EqualTo(10));
        Assert.That(tenth.Experience, Is.EqualTo(1050));
        Assert.That(tenth.HitMilestone, Is.True);

        // Expire after 31 seconds
        now = now.AddSeconds(31);
        Assert.That(tracker.GetCurrentStreak(chId), Is.EqualTo(0));
        var resetAfterTimeout = tracker.RecordKill(player, monster, 1000);
        Assert.That(resetAfterTimeout.StreakCount, Is.EqualTo(1));
        Assert.That(resetAfterTimeout.Experience, Is.EqualTo(1000));

        // Reset on death
        tracker.Reset(player);
        Assert.That(tracker.GetCurrentStreak(chId), Is.EqualTo(0));
    }

    [Test]
    public void DismantleChatCommand_ValidatesEquipmentAndCalculatesYield()
    {
        var armorDef = new ItemDefinition { Group = 7, Number = 1, Name = "Leather Helm" };
        var armor = new HNMO.Persistence.BasicModel.Item { Definition = armorDef, Level = 9 };
        var wingDef = new ItemDefinition { Group = 12, Number = 2, Name = "Wing of Satan" };
        var wing = new HNMO.Persistence.BasicModel.Item { Definition = wingDef, Level = 0 };
        var jewelDef = new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" };
        var jewel = new HNMO.Persistence.BasicModel.Item { Definition = jewelDef, Level = 0 };

        Assert.Multiple(() =>
        {
            Assert.That(DismantleChatCommandPlugIn.IsDismantleableEquipment(armor), Is.True);
            Assert.That(DismantleChatCommandPlugIn.IsDismantleableEquipment(wing), Is.True);
            Assert.That(DismantleChatCommandPlugIn.IsDismantleableEquipment(jewel), Is.False);
        });

        var (zen, jewels) = DismantleChatCommandPlugIn.CalculateYield(armor);
        Assert.That(zen, Is.GreaterThan(5_000));
        Assert.That(jewels, Does.Contain((14, 14)));
    }

    [Test]
    public void OddMarketPriceDetector_WarnsOnSuspiciouslyLowPrices()
    {
        var wingDef = new ItemDefinition { Group = 12, Number = 36, Name = "Wing of Storm", Value = 200_000 };
        var wing = new HNMO.Persistence.BasicModel.Item { Definition = wingDef, Level = 9 };

        Assert.That(OddMarketPriceDetector.TryGetOddPriceWarning(wing, new ShopPrice(1_000), out var en1, out var vi1), Is.True);
        Assert.That(en1, Is.Not.Empty);
        Assert.That(vi1, Is.Not.Empty);

        Assert.That(OddMarketPriceDetector.TryGetOddPriceWarning(wing, new ShopPrice(50_000_000), out _, out _), Is.False);
        Assert.That(OddMarketPriceDetector.TryGetOddPriceWarning(wing, new ShopPrice(1, CoinType: HNMO.DataModel.Configuration.CashShopCoinType.WCoinC), out _, out _), Is.True);
    }

    [Test]
    public async Task PlayerKillCounterService_TracksTotalAndStreaks_AndResetsVictimStreak()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var svc = new PlayerKillCounterService(backend, () => now);
        var (killer, _) = await CreateTestPlayerAndMonsterAsync(Guid.NewGuid(), Guid.NewGuid()).ConfigureAwait(false);
        var (victim, _) = await CreateTestPlayerAndMonsterAsync(Guid.NewGuid(), Guid.NewGuid()).ConfigureAwait(false);

        var s1 = svc.RecordPvpKill(killer, victim);
        Assert.That(svc.RecordPvpKill(killer, victim), Is.Null); // same-victim cooldown
        now = now.AddMinutes(4);
        var s2 = svc.RecordPvpKill(killer, victim);
        Assert.That(s1!.TotalKills, Is.EqualTo(1));
        Assert.That(s2!.TotalKills, Is.EqualTo(2));
        Assert.That(s2.CurrentStreak, Is.EqualTo(2));
        Assert.That(s2.BestStreak, Is.EqualTo(2));

        // Victim kills killer -> killer's CurrentStreak resets to 0, BestStreak stays 2
        var sVictim = svc.RecordPvpKill(victim, killer);
        Assert.That(sVictim!.TotalKills, Is.EqualTo(1));
        var afterDeath = svc.GetStats(killer.SelectedCharacter!.Id);
        Assert.That(afterDeath.TotalKills, Is.EqualTo(2));
        Assert.That(afterDeath.CurrentStreak, Is.EqualTo(0));
        Assert.That(afterDeath.BestStreak, Is.EqualTo(2));
    }

    [Test]
    public void EventEntryAndRankingService_EnforcesSixPerDay_AndPersistsRankings()
    {
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var svc = new EventEntryAndRankingService(backend, () => now);
        var accId = Guid.NewGuid();

        for (var i = 1; i <= 6; i++)
        {
            Assert.That(svc.CanEnterToday(accId, EventEntryAndRankingService.ChaosCastleEventKey, out var used), Is.True);
            Assert.That(used, Is.EqualTo(i - 1));
            Assert.That(svc.RecordEntry(accId, EventEntryAndRankingService.ChaosCastleEventKey), Is.EqualTo(i));
        }

        Assert.That(svc.CanEnterToday(accId, EventEntryAndRankingService.ChaosCastleEventKey, out var usedAfterSix), Is.False);
        Assert.That(usedAfterSix, Is.EqualTo(6));
        Assert.That(svc.CanEnterToday(accId, EventEntryAndRankingService.ArcaBattleEventKey, out _), Is.True);

        // Next Sydney day resets the cap
        now = now.AddDays(1);
        Assert.That(svc.CanEnterToday(accId, EventEntryAndRankingService.ChaosCastleEventKey, out var nextDayUsed), Is.True);
        Assert.That(nextDayUsed, Is.EqualTo(0));

        // Lasting rankings
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        svc.RecordRankingResult(EventEntryAndRankingService.ArcaBattleEventKey, p1, "Alpha", won: true, scoreDelta: 100, killsDelta: 5);
        svc.RecordRankingResult(EventEntryAndRankingService.ArcaBattleEventKey, p2, "Beta", won: false, scoreDelta: 50, killsDelta: 2);
        svc.RecordRankingResult(EventEntryAndRankingService.ArcaBattleEventKey, p1, "Alpha", won: true, scoreDelta: 100, killsDelta: 3);

        var top = svc.GetTopRankings(EventEntryAndRankingService.ArcaBattleEventKey, 10);
        Assert.That(top, Has.Count.EqualTo(2));
        Assert.That(top[0].DisplayName, Is.EqualTo("Alpha"));
        Assert.That(top[0].Wins, Is.EqualTo(2));
        Assert.That(top[0].TotalScore, Is.EqualTo(200));
        Assert.That(top[0].TotalKills, Is.EqualTo(8));
    }

    private static async Task<(Player Player, Monster Monster)> CreateTestPlayerAndMonsterAsync(Guid charId, Guid? accId = null)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = accId ?? Guid.NewGuid(), LoginName = $"acc_{charId:N}"[..12], IsBot = false };
        player.SelectedCharacter!.Id = charId;
        player.SelectedCharacter.Name = $"Hero_{charId:N}"[..12];
        var monsterDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 1, Designation = "Goblin", ObjectKind = HNMO.DataModel.Configuration.NpcObjectKind.Monster };
        var monster = new Monster(new HNMO.Persistence.BasicModel.MonsterSpawnArea(), monsterDef, player.CurrentMap!, NullDropGenerator.Instance, Moq.Mock.Of<INpcIntelligence>(), player.GameContext.PlugInManager, player.GameContext.PathFinderPool);
        return (player, monster);
    }
}
