// <copyright file="GameplayQoLAndEventsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.GameplayQoL;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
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
        var wingDef = new ItemDefinition { Group = 12, Number = 2, Name = "Wing of Satan", ItemSlot = new HNMO.Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.WingsSlot } } };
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

    [Test]
    public async Task DismantleChatCommand_RefusesOpenWindow_RequiresConfirm_AndInheritsBoundTagAsync()
    {
        var rulesConfig = new HNMO.PlugIns.PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new PlayerRulesConfiguration { DismantleCommandEnabled = true }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([rulesConfig]);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "dism1", IsBot = false };
        var cfg = player.GameContext.Configuration;
        cfg.MaximumInventoryMoney = 2_000_000_000;
        var soulDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 14, Name = "Jewel of Soul", Width = 1, Height = 1, Durability = 1 };
        cfg.Items.Add(soulDef);
        var helmDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 7, Number = 1, Name = "Leather Helm", Width = 2, Height = 2, Durability = 30 };
        cfg.Items.Add(helmDef);

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = helmDef;
        item.Level = 9;
        item.Durability = 30;
        item.Serial = Guid.NewGuid();
        Assert.That(await player.Inventory!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        var slot = item.ItemSlot;

        // Bind as non-gift bound item (e.g. mixed from a bound item)
        var baseTag = new GiftItemTag(item.Serial!.Value, IsGift: false, IsBound: true, GiftId: Guid.NewGuid(), Source: "Mix", GrantedBy: "Test", Reason: "Mix", CreatedAtUtc: DateTimeOffset.UtcNow);
        GiftItemRegistry.Register(baseTag);

        // 1. Refuse when BackupInventory is present (open trade/mix window)
        var cmd = new DismantleChatCommandPlugIn();
        player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);
        await cmd.HandleCommandAsync(player, $"/dismantle {slot}").ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == slot && i.Definition == helmDef), Is.True);

        player.BackupInventory = null;

        // 2. First command asks for 15s confirmation without destroying item
        var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        DismantleChatCommandPlugIn.UtcNow = () => now;
        try
        {
            await cmd.HandleCommandAsync(player, $"/dismantle {slot}").ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == slot && i.Definition == helmDef), Is.True);

            // Second command within 15s dismantles item & binds yielded Jewel of Soul
            now = now.AddSeconds(5);
            await cmd.HandleCommandAsync(player, $"/dismantle {slot}").ConfigureAwait(false);
            Assert.That(player.Inventory.Items.Any(i => i.Definition == helmDef), Is.False);
            var jewel = player.Inventory.Items.FirstOrDefault(i => i.Definition == soulDef);
            Assert.That(jewel, Is.Not.Null);
            Assert.That(GiftItemRegistry.IsBound(jewel!.Serial), Is.True);
        }
        finally
        {
            DismantleChatCommandPlugIn.UtcNow = static () => DateTimeOffset.UtcNow;
        }
    }

    [Test]
    public async Task DismantleChatCommand_RefusesExpiringItemsAndHostGiftsAsync()
    {
        var rulesConfig = new HNMO.PlugIns.PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new PlayerRulesConfiguration { DismantleCommandEnabled = true }),
        };
        var gameContext = GameContextTestHelper.CreateGameContext([rulesConfig]);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "dism2", IsBot = false };
        var helmDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 7, Number = 1, Name = "Leather Helm", Width = 2, Height = 2, Durability = 30 };

        var cmd = new DismantleChatCommandPlugIn();
        var expiring = player.PersistenceContext.CreateNew<Item>();
        expiring.Definition = helmDef;
        expiring.Level = 9;
        expiring.ExpiresAtUtc = DateTime.UtcNow.AddDays(1);
        Assert.That(await player.Inventory!.AddItemAsync(expiring).ConfigureAwait(false), Is.True);
        var expSlot = expiring.ItemSlot;
        await cmd.HandleCommandAsync(player, $"/dismantle {expSlot}").ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == expSlot), Is.True);

        var gift = player.PersistenceContext.CreateNew<Item>();
        gift.Definition = helmDef;
        gift.Level = 9;
        gift.Serial = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(gift.Serial!.Value, IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "HostGift", GrantedBy: "Host", Reason: "Gift", CreatedAtUtc: DateTimeOffset.UtcNow));
        Assert.That(await player.Inventory.AddItemAsync(gift).ConfigureAwait(false), Is.True);
        var giftSlot = gift.ItemSlot;
        await cmd.HandleCommandAsync(player, $"/dismantle {giftSlot}").ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == giftSlot), Is.True);

        var funClone = player.PersistenceContext.CreateNew<Item>();
        funClone.Definition = helmDef;
        funClone.Level = 9;
        funClone.Serial = Guid.NewGuid();
        HNMO.GameLogic.FunMode.FunCloneTag.Register(funClone.Serial!.Value, bindToAccount: false, channel: "LuckyX2", actorName: "Test", reason: "Test", createdAtUtc: DateTimeOffset.UtcNow);
        Assert.That(await player.Inventory.AddItemAsync(funClone).ConfigureAwait(false), Is.True);
        var cloneSlot = funClone.ItemSlot;
        await cmd.HandleCommandAsync(player, $"/dismantle {cloneSlot}").ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == cloneSlot), Is.True);

        var questBoundDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 7, Number = 2, Name = "Quest Helm", Width = 2, Height = 2, Durability = 30, IsBoundToCharacter = true };
        var questBound = player.PersistenceContext.CreateNew<Item>();
        questBound.Definition = questBoundDef;
        questBound.Level = 9;
        Assert.That(await player.Inventory.AddItemAsync(questBound).ConfigureAwait(false), Is.True);
        var qbSlot = questBound.ItemSlot;
        await cmd.HandleCommandAsync(player, $"/dismantle {qbSlot}").ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(i => i.ItemSlot == qbSlot), Is.True);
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
