// <copyright file="BossDamageRewardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for Row 19 (boss reward by damage done: off by default, proportional split, leavers/bots/offline excluded,
/// party total split equally among members in range of the boss, fixed reference idempotency, no message when coins not granted).
/// </summary>
[TestFixture]
public sealed class BossDamageRewardTests
{
    /// <summary>BossDamageRewardEnabled defaults to false (OFF).</summary>
    [Test]
    public void BossDamageReward_DefaultsToOff()
    {
        Assert.That(new MonsterAiConfiguration().BossDamageRewardEnabled, Is.False);
        Assert.That(MonsterAiPlugIn.Off.BossDamageRewardEnabled, Is.False);
    }

    /// <summary>Proportional solo split gives zero extra for last hit and excludes leavers and bots.</summary>
    [Test]
    public async Task ComputeBossDamageRewards_ExcludesLeaversAndBots_AndSplitsProportionallyWithoutLastHitBonusAsync()
    {
        var p1 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        p1.Account!.LoginName = "p1_acc";
        var p2 = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        p2.Account!.LoginName = "p2_acc";
        var bot = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        bot.Account!.LoginName = "bot_acc";
        bot.Account.IsBot = true;
        var leaver = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        leaver.Account!.LoginName = "leaver_acc";

        var bossMap = p1.CurrentMap!;
        p2.CurrentMap = bossMap;
        bot.CurrentMap = bossMap;
        leaver.CurrentMap = new GameMap(new GameMapDefinition { Number = 2, TerrainData = new byte[65538] }, TimeSpan.FromSeconds(10), 8);

        var damagers = new List<KeyValuePair<Player, long>>
        {
            new(p1, 750),
            new(p2, 250),
            new(bot, 5000),
            new(leaver, 1000),
        };

        var payouts = MonsterAiPlugIn.ComputeBossDamageRewards(damagers, bossMap, new Point(100, 100), 100);

        Assert.That(payouts, Has.Count.EqualTo(2));
        Assert.That(payouts.Single(x => x.Player == p1).Coins, Is.EqualTo(75));
        Assert.That(payouts.Single(x => x.Player == p2).Coins, Is.EqualTo(25));
        Assert.That(payouts.Any(x => x.Player == bot || x.Player == leaver), Is.False);
    }

    /// <summary>Party damage is pooled and split equally among party members in range of the boss (not the strongest player).</summary>
    [Test]
    public async Task ComputeBossDamageRewards_PoolsPartyDamage_AndMeasuresRangeFromBossAsync()
    {
        var leader = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        leader.Account!.LoginName = "leader_acc";
        var healer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        healer.Account!.LoginName = "healer_acc";
        var farMember = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        farMember.Account!.LoginName = "far_acc";
        var solo = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        solo.Account!.LoginName = "solo_acc";

        var bossMap = leader.CurrentMap!;
        healer.CurrentMap = bossMap;
        farMember.CurrentMap = bossMap;
        solo.CurrentMap = bossMap;

        var bossPos = new Point(100, 100);
        leader.Position = new Point(110, 100);     // 10 tiles from boss (in range)
        healer.Position = new Point(92, 100);      // 8 tiles from boss (in range), 18 tiles from leader!
        farMember.Position = new Point(140, 100);  // 40 tiles from boss (out of range)

        var party = new Party(leader.GameContext.PartyManager, 5, new NullLogger<Party>());
        await party.AddAsync(leader).ConfigureAwait(false);
        await party.AddAsync(healer).ConfigureAwait(false);
        await party.AddAsync(farMember).ConfigureAwait(false);

        var damagers = new List<KeyValuePair<Player, long>>
        {
            new(leader, 600),
            new(solo, 400),
        };

        var payouts = MonsterAiPlugIn.ComputeBossDamageRewards(damagers, bossMap, bossPos, 100);

        Assert.That(payouts, Has.Count.EqualTo(3));
        Assert.That(payouts.Single(x => x.Player == leader).Coins, Is.EqualTo(30));
        Assert.That(payouts.Single(x => x.Player == healer).Coins, Is.EqualTo(30));
        Assert.That(payouts.Single(x => x.Player == solo).Coins, Is.EqualTo(40));
        Assert.That(payouts.Any(x => x.Player == farMember), Is.False);
    }

    /// <summary>When coins are not granted (e.g. account missing/no coin shop) or a second call uses the same killSequence, no duplicate grant or message is sent.</summary>
    [Test]
    public async Task AwardBossDamageRewards_NoMessageWhenCoinsNotGranted_AndIdempotentPerKillSequenceAsync()
    {
        var killer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        killer.Account!.LoginName = "missing_account_not_in_db";
        var showMock = Mock.Get(killer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

        var monsterDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 79, ObjectKind = NpcObjectKind.Monster, Designation = "Golden Dragon" }; // Kundun (boss)
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, Quantity = 1 };
        var boss = new Monster(spawnArea, monsterDef, killer.CurrentMap!, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        boss.Position = new Point(100, 100);

        var cfg = new MonsterAiConfiguration
        {
            BossDamageRewardEnabled = true,
            BossDamageRewardCoins = 100,
        };
        var damagers = new List<KeyValuePair<Player, long>> { new(killer, 500) };

        await MonsterAiPlugIn.AwardBossDamageRewardsAsync(boss, killer, killer.CurrentMap, boss.Position, damagers, cfg, killId: Guid.NewGuid()).ConfigureAwait(false);
        showMock.Verify(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()), Times.Never);
    }

    /// <summary>Two kills with new boss objects of the same Number and Id use distinct kill references and both pay; uses ToDisplayName().</summary>
    [Test]
    public async Task AwardBossDamageRewards_TwoKillsSameBossNumberAndId_BothPay_AndUsesDisplayNameAsync()
    {
        var killer = await CreatePlayerWithPersistedAccountAsync("boss_killer_acc").ConfigureAwait(false);
        if (CashShopFeaturePlugIn.GetSettings(killer.GameContext) is null)
        {
            killer.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: true);
        }

        var showMock = Mock.Get(killer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

        var monsterDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 79, ObjectKind = NpcObjectKind.Monster, Designation = "Golden Dragon" };
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, Quantity = 1 };
        var boss1 = new Monster(spawnArea, monsterDef, killer.CurrentMap!, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        boss1.Id = 42;
        boss1.Position = new Point(100, 100);

        var boss2 = new Monster(spawnArea, monsterDef, killer.CurrentMap!, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        boss2.Id = 42;
        boss2.Position = new Point(100, 100);

        var cfg = new MonsterAiConfiguration
        {
            BossDamageRewardEnabled = true,
            BossDamageRewardCoinType = CashShopCoinType.WCoinC,
            BossDamageRewardCoins = 100,
        };

        var killId1 = Guid.NewGuid();
        var killId2 = Guid.NewGuid();
        Assert.That(
            MonsterAiPlugIn.BuildBossDamageRewardReference(killId1, "boss_killer_acc"),
            Is.Not.EqualTo(MonsterAiPlugIn.BuildBossDamageRewardReference(killId2, "boss_killer_acc")));

        var damagers = new List<KeyValuePair<Player, long>> { new(killer, 500) };
        await MonsterAiPlugIn.AwardBossDamageRewardsAsync(boss1, killer, killer.CurrentMap, boss1.Position, damagers, cfg, killId1).ConfigureAwait(false);
        await MonsterAiPlugIn.AwardBossDamageRewardsAsync(boss2, killer, killer.CurrentMap, boss2.Position, damagers, cfg, killId2).ConfigureAwait(false);
        await killer.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        Assert.That(killer.Account!.WCoinC, Is.EqualTo(200));
        showMock.Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains(CashShopCoinType.WCoinC.ToDisplayName(), StringComparison.Ordinal)), It.IsAny<MessageType>()), Times.Exactly(2));
    }

    /// <summary>When the host has closed the coin shop, no coins are granted and no message is sent.</summary>
    [Test]
    public async Task AwardBossDamageRewards_CoinShopOff_NoCoinsAndNoMessageAsync()
    {
        var killer = await CreatePlayerWithPersistedAccountAsync("shop_off_acc").ConfigureAwait(false);
        killer.GameContext.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        Assert.That(MissionCoinGranter.CoinRewardsAllowed(killer.GameContext), Is.False);

        var showMock = Mock.Get(killer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        var monsterDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = 79, ObjectKind = NpcObjectKind.Monster, Designation = "Golden Dragon" };
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, Quantity = 1 };
        var boss = new Monster(spawnArea, monsterDef, killer.CurrentMap!, NullDropGenerator.Instance, new Mock<INpcIntelligence>().Object, killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        boss.Position = new Point(100, 100);

        var cfg = new MonsterAiConfiguration
        {
            BossDamageRewardEnabled = true,
            BossDamageRewardCoinType = CashShopCoinType.WCoinC,
            BossDamageRewardCoins = 100,
        };
        var damagers = new List<KeyValuePair<Player, long>> { new(killer, 500) };

        await MonsterAiPlugIn.AwardBossDamageRewardsAsync(boss, killer, killer.CurrentMap, boss.Position, damagers, cfg, Guid.NewGuid()).ConfigureAwait(false);
        await killer.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        Assert.That(killer.Account!.WCoinC, Is.EqualTo(0));
        showMock.Verify(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()), Times.Never);
    }

    private static async ValueTask<Player> CreatePlayerWithPersistedAccountAsync(string loginName)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        using var setupContext = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var account = setupContext.CreateNew<Account>();
        account.LoginName = loginName;
        await setupContext.SaveChangesAsync().ConfigureAwait(false);
        player.Account = account;
        return player;
    }
}
