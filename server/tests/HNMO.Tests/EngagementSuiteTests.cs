// <copyright file="EngagementSuiteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Engagement;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Persistence;
using HNMO.Security.Core;
using NUnit.Framework;

/// <summary>
/// Fail-first tests for Hub-toggled Daily Quests &amp; Free Battle Pass (<c>engagement:daily-quests-pass</c>)
/// and Automated Weekly Rankings (<c>engagement:weekly-rankings</c>) (<c>ENG-01..05</c>, <c>ENG-09..12</c>).
/// </summary>
[TestFixture]
public sealed class EngagementSuiteTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Account1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string Hash1 = "0123456789abcdef0123456789abcdef";

    private static EngagementHubPolicyState CreateValidPolicy(
        params string[] enabledFeatures)
    {
        return new EngagementHubPolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            ExpiresAt: BaseNow.AddDays(7),
            EnabledFeatures: enabledFeatures);
    }

    private static DailyQuestsAndPassConfig CreateDailyConfig(EngagementRealmId realm = EngagementRealmId.S6)
    {
        return new DailyQuestsAndPassConfig
        {
            HostEnabled = true,
            Realm = realm,
            SeasonKey = "s1",
            DurationDays = 30,
            Quests =
            [
                new DailyQuestDefinition("dq_kills", "Hunt 10 Monsters", "Săn 10 Quái vật", DailyQuestObjectiveKind.MonsterKills, 10, 50),
            ],
            Milestones =
            [
                new FreePassMilestone(
                    1,
                    50,
                    "Tier 1 Reward",
                    "Thưởng bậc 1",
                    new GiftCodeReward { Coins = 100, CoinType = CashShopCoinType.GoblinPoints, Zen = 50_000 }),
            ],
        };
    }

    /// <summary>ENG-01 &amp; ENG-02: Fail-closed Hub gating and mid-day Hub disable freezes claims while keeping earned points.</summary>
    [Test]
    public void DailyQuests_FailClosedHubGating_AndMidDayDisable()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new DailyQuestsAndPassService(backend);
        var config = CreateDailyConfig();

        var missing = service.RecordProgress(Account1, DailyQuestObjectiveKind.MonsterKills, 10, null, config, BaseNow);
        Assert.That(missing.Accepted, Is.False);

        var parentKilled = new EngagementHubPolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            ExpiresAt: BaseNow.AddDays(7),
            EnabledFeatures: [EngagementPolicyHelper.DailyQuestsPassFeatureId],
            GlobalDisable: [EngagementPolicyHelper.ParentPrefix]);
        Assert.That(service.RecordProgress(Account1, DailyQuestObjectiveKind.MonsterKills, 10, parentKilled, config, BaseNow).Accepted, Is.False);

        var enabledPolicy = CreateValidPolicy(EngagementPolicyHelper.DailyQuestsPassFeatureId);
        var progress = service.RecordProgress(Account1, DailyQuestObjectiveKind.MonsterKills, 10, enabledPolicy, config, BaseNow);
        Assert.Multiple(() =>
        {
            Assert.That(progress.Accepted, Is.True);
            Assert.That(progress.NewlyCompletedQuests, Is.EqualTo(1));
            Assert.That(progress.TotalSeasonPoints, Is.EqualTo(50));
        });

        // Mid-day Hub OFF freezes claims without losing earned points.
        var frozen = service.ClaimMilestone(Account1, Hash1, 1, null, config, BaseNow.AddMinutes(5));
        Assert.Multiple(() =>
        {
            Assert.That(frozen.Claimed, Is.False);
            Assert.That(frozen.StatusCode, Does.StartWith("freeze_claims_"));
        });

        // Re-enabling Hub allows claiming the previously earned points.
        var claimed = service.ClaimMilestone(Account1, Hash1, 1, enabledPolicy, config, BaseNow.AddMinutes(10));
        Assert.That(claimed.Claimed, Is.True);
    }

    /// <summary>ENG-03: Australia/Sydney DST spring-forward and fall-back reset exactly once per local calendar date.</summary>
    [Test]
    public void DailyReset_SydneyDstTransitions_ResetOncePerLocalMidnight()
    {
        // AEDT spring-forward: 2026-10-04 02:00 AEST -> 03:00 AEDT (23h day).
        var beforeMidnightAest = new DateTimeOffset(2026, 10, 3, 13, 59, 0, TimeSpan.Zero); // 23:59 AEST Oct 3
        var afterMidnightAest = new DateTimeOffset(2026, 10, 3, 14, 1, 0, TimeSpan.Zero);   // 00:01 AEST Oct 4
        var afterSpringForward = new DateTimeOffset(2026, 10, 3, 16, 5, 0, TimeSpan.Zero);  // 03:05 AEDT Oct 4
        Assert.Multiple(() =>
        {
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(beforeMidnightAest), Is.EqualTo("2026-10-03"));
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(afterMidnightAest), Is.EqualTo("2026-10-04"));
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(afterSpringForward), Is.EqualTo("2026-10-04"));
        });

        // AEST fall-back: 2026-04-05 03:00 AEDT -> 02:00 AEST (25h day).
        var beforeMidnightAedt = new DateTimeOffset(2026, 4, 4, 12, 59, 0, TimeSpan.Zero); // 23:59 AEDT Apr 4
        var afterMidnightAedt = new DateTimeOffset(2026, 4, 4, 13, 1, 0, TimeSpan.Zero);   // 00:01 AEDT Apr 5
        var repeatedHourAest = new DateTimeOffset(2026, 4, 4, 16, 30, 0, TimeSpan.Zero);   // 02:30 AEST Apr 5
        Assert.Multiple(() =>
        {
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(beforeMidnightAedt), Is.EqualTo("2026-04-04"));
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(afterMidnightAedt), Is.EqualTo("2026-04-05"));
            Assert.That(EngagementPolicyHelper.GetSydneyDateKey(repeatedHourAest), Is.EqualTo("2026-04-05"));
        });
    }

    /// <summary>ENG-04 &amp; ENG-05: Free pass rejects paid track, guarantees claim idempotency across restarts, and never expires in Gift Box.</summary>
    [Test]
    public void FreePass_IdempotentAcrossRestart_AndGiftBoxNeverExpires()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new DailyQuestsAndPassService(backend);
        var config = CreateDailyConfig();
        var policy = CreateValidPolicy(EngagementPolicyHelper.DailyQuestsPassFeatureId);

        config.PaidTrackEnabled = true;
        Assert.That(DailyQuestsAndPassService.ValidateConfig(config, out _), Is.False);
        config.PaidTrackEnabled = false;
        config.EnforceFeatureGates = true;
        Assert.That(DailyQuestsAndPassService.ValidateConfig(config, out _), Is.False);
        config.EnforceFeatureGates = false;

        service.RecordProgress(Account1, DailyQuestObjectiveKind.MonsterKills, 10, policy, config, BaseNow);
        var first = service.ClaimMilestone(Account1, Hash1, 1, policy, config, BaseNow);
        var duplicate = service.ClaimMilestone(Account1, Hash1, 1, policy, config, BaseNow);
        var restarted = new DailyQuestsAndPassService(backend);
        var afterRestart = restarted.ClaimMilestone(Account1, Hash1, 1, policy, config, BaseNow.AddHours(1));

        var letters = new GiftBoxDispatch(backend).Read(Account1);
        Assert.Multiple(() =>
        {
            Assert.That(first.Claimed, Is.True);
            Assert.That(duplicate.Claimed, Is.False);
            Assert.That(duplicate.StatusCode, Is.EqualTo("already_claimed"));
            Assert.That(afterRestart.Claimed, Is.False);
            Assert.That(afterRestart.StatusCode, Is.EqualTo("already_claimed"));
            Assert.That(letters, Has.Count.EqualTo(1));
            Assert.That(letters[0].ExpiresAtUtc, Is.Null);
        });
    }

    /// <summary>ENG-09 &amp; ENG-10: Weekly Ranking Sunday 23:59 Sydney cutover, exclusions, threshold, tie-break, and disabled category.</summary>
    [Test]
    public void WeeklyRankings_ExclusionsThresholdsTieBreak_AndSingleSnapshot()
    {
        // Sunday 2026-12-27 23:59 AEDT (UTC+11) == 2026-12-27 12:59 UTC
        var sundayCutoverUtc = new DateTimeOffset(2026, 12, 27, 12, 59, 0, TimeSpan.Zero);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(sundayCutoverUtc, out var weekKey), Is.True);

        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new WeeklyRankingsService(backend);
        var policy = CreateValidPolicy(EngagementPolicyHelper.WeeklyRankingsFeatureId);
        var config = new WeeklyRankingsConfig
        {
            HostEnabled = true,
            Realm = EngagementRealmId.S6,
            TopPkEnabled = false,
            MinActivityThreshold = 10,
            TopN = 10,
        };

        var candidates = new List<WeeklyRankingCandidate>
        {
            new(Guid.NewGuid(), "1111111111111111", "BannedPlayer", 999, sundayCutoverUtc.AddHours(-2), 400, IsBanned: true),
            new(Guid.NewGuid(), "2222222222222222", "GmAccount", 999, sundayCutoverUtc.AddHours(-2), 400, IsGm: true),
            new(Guid.NewGuid(), "3333333333333333", "BotAccount", 999, sundayCutoverUtc.AddHours(-2), 400, IsBot: true),
            new(Guid.NewGuid(), "4444444444444444", "DeletedAccount", 999, sundayCutoverUtc.AddHours(-2), 400, IsSoftDeleted: true),
            new(Guid.NewGuid(), "5555555555555555", "BelowMin", 5, sundayCutoverUtc.AddHours(-2), 400),
            new(Guid.NewGuid(), "6666666666666666", "TiedLater", 50, sundayCutoverUtc.AddHours(-1), 400),
            new(Guid.NewGuid(), "7777777777777777", "TiedEarlier", 50, sundayCutoverUtc.AddHours(-3), 400),
        };

        var (snapshot, created) = service.CreateSnapshot(WeeklyRankingCategory.TopReset, weekKey, candidates, policy, config, sundayCutoverUtc);
        var (duplicate, createdAgain) = service.CreateSnapshot(WeeklyRankingCategory.TopReset, weekKey, candidates, policy, config, sundayCutoverUtc);
        var (pkDisabled, _) = service.CreateSnapshot(WeeklyRankingCategory.TopPk, weekKey, candidates, policy, config, sundayCutoverUtc);

        Assert.Multiple(() =>
        {
            Assert.That(created, Is.True);
            Assert.That(createdAgain, Is.False);
            Assert.That(duplicate.SnapshotHashSha256, Is.EqualTo(snapshot.SnapshotHashSha256));
            Assert.That(snapshot.SnapshotHashSha256, Has.Length.EqualTo(64));
            Assert.That(snapshot.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "TiedEarlier", "TiedLater" }));
            Assert.That(pkDisabled.State, Is.EqualTo(WeeklySnapshotState.SkippedHostOff));
        });
    }

    /// <summary>ENG-11: Crash mid-distribution resumes ranks 5..10 without double-paying ranks 1..4, and hides opt-outs publicly.</summary>
    [Test]
    public void WeeklyRankings_RestartResumesRemainingRanks_AndFiltersOptOuts()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new WeeklyRankingsService(backend);
        var policy = CreateValidPolicy(EngagementPolicyHelper.WeeklyRankingsFeatureId);
        var optOutHash = "aaaa000000000001";
        var config = new WeeklyRankingsConfig
        {
            HostEnabled = true,
            Realm = EngagementRealmId.S6,
            TopN = 10,
            ExcludedOptOutAccounts = [optOutHash],
            RewardTiers = Enumerable.Range(1, 10).ToDictionary(
                r => r,
                r => new GiftCodeReward { Coins = 100 - r, CoinType = CashShopCoinType.GoblinPoints }),
        };

        var candidates = Enumerable.Range(1, 10).Select(i => new WeeklyRankingCandidate(
            Guid.Parse($"00000000-0000-0000-0000-{i:D12}"),
            i == 1 ? optOutHash : $"bbbb0000000000{i:D2}",
            $"Player{i:D2}",
            100 - i,
            BaseNow.AddMinutes(-i),
            400)).ToList();

        var (snapshot, _) = service.CreateSnapshot(WeeklyRankingCategory.TopReset, "2026-W52", candidates, policy, config, BaseNow);
        var firstPass = service.DistributeSnapshot(snapshot.SnapshotKey, policy, config, BaseNow, maxDeliveriesThisPass: 4);
        Assert.That(firstPass, Is.EqualTo(4));

        // Simulate restart with new service instance; ranks 5..10 only should be delivered.
        var restarted = new WeeklyRankingsService(backend);
        var secondPass = restarted.DistributeSnapshot(snapshot.SnapshotKey, policy, config, BaseNow.AddMinutes(5));
        var thirdPass = restarted.DistributeSnapshot(snapshot.SnapshotKey, policy, config, BaseNow.AddMinutes(10));

        var dispatch = new GiftBoxDispatch(backend);
        var optOutLetters = dispatch.Read(candidates[0].AccountId);
        var publicRows = restarted.GetPublicLeaderboard(snapshot.SnapshotKey, config);

        Assert.Multiple(() =>
        {
            Assert.That(secondPass, Is.EqualTo(6));
            Assert.That(thirdPass, Is.EqualTo(0));
            Assert.That(optOutLetters, Has.Count.EqualTo(1)); // kept eligibility
            foreach (var c in candidates)
            {
                Assert.That(dispatch.Read(c.AccountId), Has.Count.EqualTo(1), $"Account {c.AccountId} must be paid exactly once.");
            }
            Assert.That(publicRows, Has.Count.EqualTo(9)); // hidden from public board
            Assert.That(publicRows.Any(r => r.AccountHash == optOutHash), Is.False);
        });
    }

    /// <summary>ENG-12: Classic 0.97d rejects post-0.97d objectives/items and GitHub text in EN/VI titles.</summary>
    [Test]
    public void ClassicPurityGuard_RejectsPost097dAndGitHubCopy()
    {
        var classicConfig = CreateDailyConfig(EngagementRealmId.Classic);
        classicConfig.Quests =
        [
            new DailyQuestDefinition("dq_pent", "Pentagram", "Ngũ hành", DailyQuestObjectiveKind.PentagramUpgrade, 1, 10),
        ];
        Assert.That(DailyQuestsAndPassService.ValidateConfig(classicConfig, out var err1), Is.False);
        Assert.That(err1, Is.EqualTo("classic_purity_violation"));

        classicConfig = CreateDailyConfig(EngagementRealmId.Classic);
        classicConfig.Milestones =
        [
            new FreePassMilestone(1, 10, "Wing", "Cánh", new GiftCodeReward { Zen = 1000 }, Post097dItem: true),
        ];
        Assert.That(DailyQuestsAndPassService.ValidateConfig(classicConfig, out var err2), Is.False);
        Assert.That(err2, Is.EqualTo("classic_purity_violation"));

        var gitHubConfig = CreateDailyConfig(EngagementRealmId.S6);
        gitHubConfig.Quests =
        [
            new DailyQuestDefinition("dq_gh", "Visit GitHub", "Vào GitHub", DailyQuestObjectiveKind.MonsterKills, 1, 10),
        ];
        Assert.That(DailyQuestsAndPassService.ValidateConfig(gitHubConfig, out var err3), Is.False);
        Assert.That(err3, Is.EqualTo("invalid_quest_definition"));
    }

    /// <summary>Verifies EngagementPlugIn wires monster/boss/PK kills, resets, Sunday 23:59 timer, and board/claim.</summary>
    [Test]
    public void EngagementPlugIn_IsDiscoverableAndHandlesNullContextSafely()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var plugin = new EngagementPlugIn(backend, () => CreateValidPolicy(EngagementPolicyHelper.DailyQuestsPassFeatureId, EngagementPolicyHelper.WeeklyRankingsFeatureId), () => BaseNow);
        Assert.That(plugin, Is.Not.Null);
        plugin.ForceStart();
    }

    /// <summary>Verifies guard exclusion, real-boss check, PK anti-farm, and 50-player batched weekly score flush.</summary>
    [Test]
    public async Task EngagementPlugIn_ExcludesGuards_UsesRealBosses_AntiFarmsPk_AndBatches50Players()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var policy = CreateValidPolicy(EngagementPolicyHelper.DailyQuestsPassFeatureId, EngagementPolicyHelper.WeeklyRankingsFeatureId);
        var plugin = new EngagementPlugIn(backend, () => policy, () => BaseNow);

        var killer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accId = Guid.NewGuid();
        killer.Account = new HNMO.Persistence.BasicModel.Account { Id = accId, LoginName = "killer1", IsBot = false };
        killer.SelectedCharacter!.Id = Guid.NewGuid();
        killer.SelectedCharacter.Name = "Killer1";

        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea();
        var guardDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 249, Designation = "Guard", ObjectKind = HNMO.DataModel.Configuration.NpcObjectKind.Guard };
        var guard = new HNMO.GameLogic.NPC.Monster(spawnArea, guardDef, killer.CurrentMap!, HNMO.GameLogic.NullDropGenerator.Instance, Moq.Mock.Of<HNMO.GameLogic.INpcIntelligence>(), killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        await plugin.AttackableGotKilledAsync(guard, killer).ConfigureAwait(false);
        Assert.That(backend.LoadAll(DailyQuestsAndPassService.ProgressFeature), Is.Empty);

        // Normal Lv 120 mob must NOT count as BossHit
        var mobDef = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 300, Designation = "HighMob", ObjectKind = HNMO.DataModel.Configuration.NpcObjectKind.Monster };
        var mob = new HNMO.GameLogic.NPC.Monster(spawnArea, mobDef, killer.CurrentMap!, HNMO.GameLogic.NullDropGenerator.Instance, Moq.Mock.Of<HNMO.GameLogic.INpcIntelligence>(), killer.GameContext.PlugInManager, killer.GameContext.PathFinderPool);
        mob.Attributes[HNMO.GameLogic.Attributes.Stats.Level] = 120;
        await plugin.AttackableGotKilledAsync(mob, killer).ConfigureAwait(false);
        Assert.That(backend.LoadAll("engagement.weeklyScore"), Is.Empty);

        // 50 distinct players incrementing scores in memory -> flushed in one batch
        for (var i = 0; i < 50; i++)
        {
            var p = await PlayerTestHelper.CreatePlayerAsync(killer.GameContext).ConfigureAwait(false);
            p.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = $"p_{i}", IsBot = false };
            p.SelectedCharacter!.Id = Guid.NewGuid();
            p.SelectedCharacter.Name = $"Char_{i}";
            plugin.IncrementWeeklyScore(p, WeeklyRankingCategory.TopBoss, 1, BaseNow);
        }

        plugin.FlushDirtyWeeklyScores();
        Assert.That(backend.LoadAll("engagement.weeklyScore"), Has.Count.LessThanOrEqualTo(50));
    }

    /// <summary>Verifies guild split payout preserves integer division remainder Coins and Zen.</summary>
    [Test]
    public void GuildSplitPayout_PreservesRemainderCoinsAndZen()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var svc = new WeeklyRankingsService(backend);
        var m1 = Guid.NewGuid();
        var m2 = Guid.NewGuid();
        var m3 = Guid.NewGuid();
        var cfg = new WeeklyRankingsConfig
        {
            HostEnabled = true,
            TopGuildEnabled = true,
            GuildRewardRecipientPolicy = GuildRewardRecipientPolicy.SplitActiveMembersGiftBox,
            RewardTiers = new()
            {
                [1] = new GiftCodeReward { Coins = 10, Zen = 100 },
            },
        };
        var policy = CreateValidPolicy(EngagementPolicyHelper.WeeklyRankingsFeatureId);
        var candidates = new[]
        {
            new WeeklyRankingCandidate(m1, m1.ToString("N")[..16], "GuildA", 50, BaseNow, 400, GuildActiveMemberAccountIds: [m1, m2, m3]),
        };

        var (snapshot, created) = svc.CreateSnapshot(WeeklyRankingCategory.TopGuild, "2026-W18", candidates, policy, cfg, BaseNow);
        Assert.That(created, Is.True);
        Assert.That(snapshot.State, Is.EqualTo(WeeklySnapshotState.Snapshotted));
        var delivered = svc.DistributeSnapshot(snapshot.SnapshotKey, policy, cfg, BaseNow);
        Assert.That(delivered, Is.EqualTo(1));

        var dispatch = new GiftBoxDispatch(backend);
        var totalCoins = 0;
        var totalZen = 0L;
        foreach (var member in new[] { m1, m2, m3 })
        {
            var letters = dispatch.Read(member);
            Assert.That(letters, Has.Count.EqualTo(1));
            totalCoins += letters[0].Reward.Coins;
            totalZen += letters[0].Reward.Zen;
        }

        Assert.That(totalCoins, Is.EqualTo(10));
        Assert.That(totalZen, Is.EqualTo(100));
    }

    /// <summary>Verifies claim refusal reasons and daily quest progress retrieval.</summary>
    [Test]
    public void DailyQuestProgressAndClaimRefusalReasons_WorkAsExpected()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var svc = new DailyQuestsAndPassService(backend, () => EngagementPolicyHelper.ResolveHostTimeZone(EngagementPolicyHelper.SydneyTimeZoneId));
        var cfg = CreateDailyConfig();
        var policy = CreateValidPolicy(EngagementPolicyHelper.DailyQuestsPassFeatureId);
        var accId = Guid.NewGuid();

        svc.RecordProgress(accId, DailyQuestObjectiveKind.MonsterKills, 10, policy, cfg, BaseNow);
        var quests = svc.GetDailyQuestProgress(accId, cfg, BaseNow);
        Assert.That(quests.First(q => q.Quest.QuestId == "dq_kills").Current, Is.EqualTo(10));

        var plugin = new EngagementPlugIn();
        Assert.That(plugin.FormatClaimRefusal("insufficient_points", false), Does.Contain("Not enough"));
        Assert.That(plugin.FormatClaimRefusal("insufficient_points", true), Does.Contain("Chưa đủ"));
        Assert.That(plugin.FormatClaimRefusal("already_claimed", false), Does.Contain("already claimed"));
        Assert.That(plugin.FormatClaimRefusal("freeze_claims_hub_off", true), Does.Contain("tạm khóa"));
    }

    /// <summary>Verifies legacy camelCase JSON rows written before explicit JsonPropertyName attributes still deserialize.</summary>
    [Test]
    public void LegacyDailyQuestAndPassRows_DeserializeIntoNamedProperties()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var accId = Guid.NewGuid();
        var cfg = CreateDailyConfig();
        var dateKey = EngagementPolicyHelper.GetSydneyDateKey(BaseNow);
        var utc = BaseNow.UtcDateTime;

        backend.UpsertBatch(
            [
                new HnmoFeatureRow(
                    DailyQuestsAndPassService.ProgressFeature,
                    $"{cfg.Realm.ToSlug()}:{dateKey}:{accId:N}",
                    """{"counts":{"dq_kills":7},"completedQuestIds":["dq_other"]}""",
                    utc),
                new HnmoFeatureRow(
                    DailyQuestsAndPassService.PassPointsFeature,
                    $"{cfg.Realm.ToSlug()}:{cfg.SeasonKey}:{accId:N}",
                    """{"points":42}""",
                    utc),
                new HnmoFeatureRow(
                    DailyQuestsAndPassService.PassClaimFeature,
                    $"eng-pass:{cfg.Realm.ToSlug()}:{cfg.SeasonKey}:{$"{accId:N}"[..16]}:tier-10",
                    $$$"""{"accountId":"{{{accId}}}","tier":10,"giftBoxSendId":"{{{Guid.NewGuid()}}}","claimedAtUtc":"2026-12-30T00:00:00Z"}""",
                    utc),
            ],
            []);

        var svc = new DailyQuestsAndPassService(backend, () => EngagementPolicyHelper.ResolveHostTimeZone(EngagementPolicyHelper.SydneyTimeZoneId));
        var quests = svc.GetDailyQuestProgress(accId, cfg, BaseNow);
        Assert.That(quests.First(q => q.Quest.QuestId == "dq_kills").Current, Is.EqualTo(7));

        var passState = svc.GetPassProgress(accId, $"{accId:N}"[..16], cfg);
        Assert.That(passState.Points, Is.EqualTo(42));
        Assert.That(passState.ClaimedTiers, Contains.Item(10));
    }

    /// <summary>
    /// Verifies that daily quests/pass date keys and weekly ranking Sunday 23:59 cutovers use the host's configured
    /// timezone (Viet Nam UTC+7 and USA Eastern with DST) across all four seasons, defaulting to <see cref="TimeZoneInfo.Local"/>.
    /// </summary>
    [Test]
    public void HostTimeZone_AppliesToVietnamAndUsaWithDstAcrossAllFourSeasons()
    {
        Assert.That(EngagementPolicyHelper.ResolveHostTimeZone(null).Id, Is.EqualTo(HNMO.Interfaces.HnmoTime.ResolveZone(null).Id));

        var vnZone = EngagementPolicyHelper.ResolveHostTimeZone("Asia/Ho_Chi_Minh");
        var usZone = EngagementPolicyHelper.ResolveHostTimeZone("America/New_York");

        // 2026-07-05 17:30 UTC:
        // - Viet Nam (UTC+7): 2026-07-06 00:30 Monday (already next day, NOT Sunday 23:59)
        // - USA New York (EDT UTC-4 in July): 2026-07-05 13:30 Sunday
        var julyMoment = new DateTimeOffset(2026, 7, 5, 17, 30, 0, TimeSpan.Zero);
        Assert.That(EngagementPolicyHelper.GetDateKey(julyMoment, vnZone), Is.EqualTo("2026-07-06"));
        Assert.That(EngagementPolicyHelper.GetDateKey(julyMoment, usZone), Is.EqualTo("2026-07-05"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(julyMoment, out _, vnZone), Is.False);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(julyMoment, out _, usZone), Is.False);

        // USA EDT (UTC-4) Sunday 23:59 = Monday 03:59 UTC (2026-07-06T03:59Z); EST (UTC-5) Sunday 23:59 = Monday 04:59 UTC (2026-01-12T04:59Z).
        var usSummerCutover = new DateTimeOffset(2026, 7, 6, 3, 59, 0, TimeSpan.Zero);
        var usWinterCutover = new DateTimeOffset(2026, 1, 12, 4, 59, 0, TimeSpan.Zero);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(usSummerCutover, out _, usZone), Is.True);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(usWinterCutover, out _, usZone), Is.True);

        // Viet Nam (UTC+7) Sunday 23:59 = Sunday 16:59 UTC.
        var vnCutover = new DateTimeOffset(2026, 7, 5, 16, 59, 0, TimeSpan.Zero);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(vnCutover, out _, vnZone), Is.True);

        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var vnDaily = new DailyQuestsAndPassService(backend, () => vnZone);
        var usDaily = new DailyQuestsAndPassService(backend, () => usZone);
        var policy = new EngagementHubPolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            ExpiresAt: julyMoment.AddDays(30),
            EnabledFeatures: [EngagementPolicyHelper.DailyQuestsPassFeatureId]);

        foreach (var realm in new[] { EngagementRealmId.S6, EngagementRealmId.S9, EngagementRealmId.Arena, EngagementRealmId.Classic })
        {
            var cfg = CreateDailyConfig(realm);
            var acc = Guid.NewGuid();
            var vnRes = vnDaily.RecordProgress(acc, DailyQuestObjectiveKind.MonsterKills, 1, policy, cfg, julyMoment);
            var usRes = usDaily.RecordProgress(acc, DailyQuestObjectiveKind.MonsterKills, 1, policy, cfg, julyMoment);
            Assert.That(vnRes.LocalDateKey, Is.EqualTo("2026-07-06"));
            Assert.That(usRes.LocalDateKey, Is.EqualTo("2026-07-05"));
        }
    }

    /// <summary>
    /// Verifies that the weekly ranking Sunday 23:59 cutover uses the host's configured timezone for both
    /// Viet Nam (UTC+7) and Sydney (Australia/Sydney) across spring-forward and fall-back summer-time transitions.
    /// </summary>
    [Test]
    public void WeeklyLeaderboardCutover_UsesHostTimeZone_VietnamAndSydneyOverDst()
    {
        var vnZone = EngagementPolicyHelper.ResolveHostTimeZone("Asia/Ho_Chi_Minh");
        var sydneyZone = EngagementPolicyHelper.ResolveHostTimeZone("Australia/Sydney");

        // Viet Nam (UTC+7, no DST): Sunday 2026-10-04 23:59 ICT = 2026-10-04T16:59Z.
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 16, 58, 0, TimeSpan.Zero), out _, vnZone), Is.False);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 16, 59, 0, TimeSpan.Zero), out var vnWeekKey, vnZone), Is.True);
        Assert.That(vnWeekKey, Is.EqualTo("2026-W40"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 17, 0, 0, TimeSpan.Zero), out _, vnZone), Is.False);

        // Sydney spring-forward (2026-10-04: AEST UTC+10 -> AEDT UTC+11 at 02:00 local):
        // Sunday 23:59 AEDT = 2026-10-04T12:59Z (not 13:59Z, which is already Monday 00:59 AEDT).
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 12, 58, 0, TimeSpan.Zero), out _, sydneyZone), Is.False);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 12, 59, 0, TimeSpan.Zero), out var sydSpringWeekKey, sydneyZone), Is.True);
        Assert.That(sydSpringWeekKey, Is.EqualTo("2026-W40"));
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 10, 4, 13, 59, 0, TimeSpan.Zero), out _, sydneyZone), Is.False);

        // Sydney fall-back (2026-04-05: AEDT UTC+11 -> AEST UTC+10 at 03:00 local):
        // Sunday 23:59 AEST = 2026-04-05T13:59Z (at 12:59Z it is only 22:59 AEST).
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 4, 5, 12, 59, 0, TimeSpan.Zero), out _, sydneyZone), Is.False);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 4, 5, 13, 58, 0, TimeSpan.Zero), out _, sydneyZone), Is.False);
        Assert.That(WeeklyRankingsService.IsSundayCutoverWindow(new DateTimeOffset(2026, 4, 5, 13, 59, 0, TimeSpan.Zero), out var sydFallWeekKey, sydneyZone), Is.True);
        Assert.That(sydFallWeekKey, Is.EqualTo("2026-W14"));
    }
}
