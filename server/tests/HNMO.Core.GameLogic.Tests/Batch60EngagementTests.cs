// <copyright file="Batch60EngagementTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Comprehensive tests for Batch #60 Piece 1 (Engagement suite):
/// daily quests, free-only milestone pass, automated weekly rankings, fail-closed signed policy gates,
/// Classic &amp; Arena rules, DST/ISO-week cutover, PK anti-farming, split guild rewards, and payout resume.
/// </summary>
[TestFixture]
internal sealed class Batch60EngagementTests
{
    private const string TestHostId = "host-test-01";
    private static readonly DateTime BaseUtc = new(2026, 12, 31, 13, 0, 0, DateTimeKind.Utc); // 2027-01-01 00:00 +11 in Sydney

    /// <summary>Defaults are OFF and policy defaults to fail-closed with zero mutations and localized EN/VI refusal notices.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefaultsOffAndMissingPolicyFailsClosedAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = "acc-disabled";
        await using var _ = player.ConfigureAwait(false);

        var plugIn = new EngagementPlugIn();
        var defaultCfg = (EngagementConfiguration)plugIn.CreateDefaultConfig();

        Assert.Multiple(() =>
        {
            Assert.That(defaultCfg.DailyQuestsEnabled, Is.False);
            Assert.That(defaultCfg.WeeklyRankingsEnabled, Is.False);
            Assert.That(defaultCfg.PaidTrackEnabled, Is.False);
            Assert.That(defaultCfg.CommercialGateEnabled, Is.False);
            Assert.That(defaultCfg.SeasonLengthDays, Is.EqualTo(30));
            Assert.That(defaultCfg.MinimumActivityThreshold, Is.EqualTo(1));
            Assert.That(defaultCfg.WinnerLimit, Is.EqualTo(10));
            Assert.That(defaultCfg.TimeZone, Is.Empty);
            Assert.That(EngagementTime.ResolveTimeZone(defaultCfg.TimeZone), Is.EqualTo(TimeZoneInfo.Local));
        });

        var store = new InMemoryStateStore();
        plugIn.StateStore = store;
        plugIn.Configuration = CreateValidConfig();

        var progressed = await plugIn.OnObjectiveProgressAsync(player, EngagementQuestObjective.MonsterKill, 5).ConfigureAwait(false);
        var (claimed, message) = await plugIn.ClaimMilestoneAsync(player, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(progressed, Is.False);
            Assert.That(claimed, Is.False);
            Assert.That(message, Is.Not.Empty);
            Assert.That(EngagementGiftBoxDelivery.ReadLetters(store, defaultCfg.FileName), Is.Empty);
        });
    }

    /// <summary>Signed policy verifier fails closed on bad signature, expiry, host/realm mismatch, kill-switches, missing opt-in, and commercial gate.</summary>
    [Test]
    public void SignedPolicyVerifierEnforcesAllFailClosedChecks()
    {
        var now = BaseUtc;
        var validPayload = new EngagementPolicyPayload(
            TestHostId,
            ["s6", "s9", "classic"],
            EngagementOptIn: true,
            DailyQuestsOptIn: true,
            WeeklyRankingsOptIn: true,
            ParentKillSwitch: false,
            DailyQuestsKillSwitch: false,
            WeeklyRankingsKillSwitch: false,
            CommercialGateEnabled: false,
            ExpiresAtUtc: new DateTimeOffset(now.AddHours(1), TimeSpan.Zero),
            Nonce: "n-1");

        Assert.Multiple(() =>
        {
            Assert.That(Verify(validPayload, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).Allowed, Is.True);
            Assert.That(Verify(validPayload, RealmKind.SeasonNine, EngagementSubsystem.WeeklyRankings, now).Allowed, Is.True);
            Assert.That(Verify(validPayload, RealmKind.Arena, EngagementSubsystem.DailyQuestsPass, now).Allowed, Is.False);

            // Bad signature
            var badSig = new SignedEngagementPolicyVerifier((_, _) => false, Serialize(validPayload), [1, 2, 3], TestHostId);
            Assert.That(badSig.Verify(RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("policy_unverified"));

            // Expired
            Assert.That(Verify(validPayload with { ExpiresAtUtc = new DateTimeOffset(now.AddSeconds(-1), TimeSpan.Zero) }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("policy_expired"));

            // Host mismatch
            var wrongHost = new SignedEngagementPolicyVerifier((_, _) => true, Serialize(validPayload), [1], "other-host");
            Assert.That(wrongHost.Verify(RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("policy_host_mismatch"));

            // Kill switches and opt-in flags
            Assert.That(Verify(validPayload with { ParentKillSwitch = true }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("parent_kill_switch"));
            Assert.That(Verify(validPayload with { DailyQuestsKillSwitch = true }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("quests_kill_switch"));
            Assert.That(Verify(validPayload with { WeeklyRankingsKillSwitch = true }, RealmKind.SeasonSix, EngagementSubsystem.WeeklyRankings, now).ReasonCode, Is.EqualTo("rankings_kill_switch"));
            Assert.That(Verify(validPayload with { EngagementOptIn = false }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("policy_not_opted_in"));
            Assert.That(Verify(validPayload with { DailyQuestsOptIn = false }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("quests_not_opted_in"));
            Assert.That(Verify(validPayload with { WeeklyRankingsOptIn = false }, RealmKind.SeasonSix, EngagementSubsystem.WeeklyRankings, now).ReasonCode, Is.EqualTo("rankings_not_opted_in"));
            Assert.That(Verify(validPayload with { CommercialGateEnabled = true }, RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("commercial_gate_rejected"));

            // Malformed JSON
            var badJson = new SignedEngagementPolicyVerifier((_, _) => true, Encoding.UTF8.GetBytes("{not-json"), [1], TestHostId);
            Assert.That(badJson.Verify(RealmKind.SeasonSix, EngagementSubsystem.DailyQuestsPass, now).ReasonCode, Is.EqualTo("policy_invalid"));
        });
    }

    /// <summary>Config validator enforces free-only lock, numeric bounds, bilingual titles, forbidden source-repo tokens, and Classic exclusions.</summary>
    [Test]
    public void ConfigValidatorRejectsInvalidFreeOnlyBoundsTitlesAndClassicViolations()
    {
        var paid = CreateValidConfig();
        paid.PaidTrackEnabled = true;

        var commercial = CreateValidConfig();
        commercial.CommercialGateEnabled = true;

        var badKey = CreateValidConfig();
        badKey.SeasonKey = new string('a', 33);

        var badDays = CreateValidConfig();
        badDays.SeasonLengthDays = 6;

        var tooManyQuests = CreateValidConfig();
        tooManyQuests.DailyQuests = Enumerable.Range(1, 65)
            .Select(i => new DailyQuestDefinition { Id = $"q{i}", TitleEn = "Quest", TitleVi = "Nhiệm vụ", TargetCount = 1 })
            .ToList();

        var tooManyMilestones = CreateValidConfig();
        tooManyMilestones.PassMilestones = Enumerable.Range(1, 101)
            .Select(i => new PassMilestoneDefinition { Tier = i, TitleEn = "Tier", TitleVi = "Mốc", Reward = new() { Coins = 1 } })
            .ToList();

        var badWinnerLimit = CreateValidConfig();
        badWinnerLimit.WinnerLimit = 101;

        var badTitle = CreateValidConfig();
        badTitle.DailyQuests[0].TitleEn = "Kill OpenMU dragons";

        var blankVi = CreateValidConfig();
        blankVi.PassMilestones[0].TitleVi = "   ";

        var classicPostQuest = CreateValidConfig();
        classicPostQuest.DailyQuests[0].Objective = EngagementQuestObjective.PentagramUpgrade;

        var classicPostItem = CreateValidConfig();
        classicPostItem.PassMilestones[0].Reward.Items.Add(new EngagementRewardItemConfig { Group = 12, Number = 200, Count = 1 });

        var classicBossWithoutList = CreateValidConfig();
        classicBossWithoutList.EnabledRankingCategories[EngagementRankingCategory.BossKills] = true;
        classicBossWithoutList.EligibleBossMonsterNumbers.Clear();

        Assert.Multiple(() =>
        {
            Assert.That(EngagementConfigValidator.Validate(CreateValidConfig(), RealmKind.SeasonSix).IsValid, Is.True);
            Assert.That(EngagementConfigValidator.Validate(paid, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(commercial, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(badKey, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(badDays, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(tooManyQuests, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(tooManyMilestones, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(badWinnerLimit, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(badTitle, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(blankVi, RealmKind.SeasonSix).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(classicPostQuest, RealmKind.Classic).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(classicPostItem, RealmKind.Classic).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(classicBossWithoutList, RealmKind.Classic).IsValid, Is.False);
            Assert.That(EngagementConfigValidator.Validate(classicPostQuest, RealmKind.SeasonNine).IsValid, Is.True);

            // Malformed settings JSON falls back safely to disabled defaults.
            Assert.That(EngagementConfigValidator.TryLoadFromJson("{corrupt", out var fallback, out var error), Is.False);
            Assert.That(fallback.DailyQuestsEnabled, Is.False);
            Assert.That(fallback.WeeklyRankingsEnabled, Is.False);
            Assert.That(error, Is.Not.Null);
        });
    }

    /// <summary>Works on SeasonSix, SeasonNine, and Classic while skipping tracking and claiming on Arena.</summary>
    /// <param name="realm">The realm under test.</param>
    /// <param name="expectActive">Whether tracking and claims should succeed.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Classic, true)]
    [TestCase(RealmKind.Arena, false)]
    public async Task AllFourSeasonsBehaviorAsync(RealmKind realm, bool expectActive)
    {
        var world = new PlayerWorld { Realm = realm };
        var origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Clock.Shift = BaseUtc - origin;
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = $"acc-{realm}";
        await using var _ = player.ConfigureAwait(false);

        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        if (realm == RealmKind.Classic)
        {
            cfg.EnabledRankingCategories[EngagementRankingCategory.BossKills] = false;
        }

        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);

        var progressed = await plugIn.OnObjectiveProgressAsync(player, EngagementQuestObjective.MonsterKill, 2).ConfigureAwait(false);
        var (claimed, _) = await plugIn.ClaimMilestoneAsync(player, 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(progressed, Is.EqualTo(expectActive));
            Assert.That(claimed, Is.EqualTo(expectActive));
            Assert.That(EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName), Has.Count.EqualTo(expectActive ? 1 : 0));
        });
    }

    /// <summary>Daily progress resets at host-TZ midnight (DST +11), caps at target, awards season points once/day, excludes summons/guards, and delivers bound no-expiry gift-box rewards with permanent claim markers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DailyProgressMidnightRolloverExclusionsAndBoundNoExpiryClaimAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Clock.Shift = new DateTime(2026, 12, 31, 12, 59, 0, DateTimeKind.Utc) - origin; // 2026-12-31 23:59 +11 Sydney
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = "acc-rollover";
        await using var _ = player.ConfigureAwait(false);

        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.TimeZone = "Australia/Sydney";
        cfg.DailyQuests[0].TargetCount = 2;
        cfg.DailyQuests[0].PointsReward = 10;
        cfg.PassMilestones[0].RequiredPoints = 10;
        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);

        var regularMonster = CreateMonster(world, NpcObjectKind.Monster);
        var guard = CreateMonster(world, NpcObjectKind.Guard);
        var summon = CreateMonster(world, NpcObjectKind.Monster, summonedBy: player);

        // Guards and summons must be excluded.
        await plugIn.AttackableGotKilledAsync(guard, player).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(summon, player).ConfigureAwait(false);

        // 3 regular kills cap at 2 and credit points once.
        await plugIn.AttackableGotKilledAsync(regularMonster, player).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(regularMonster, player).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(regularMonster, player).ConfigureAwait(false);

        // Advance past Sydney midnight (2027-01-01 00:00 +11).
        world.Clock.Shift = new DateTime(2026, 12, 31, 13, 0, 0, DateTimeKind.Utc) - origin;
        var snapshotJson = plugIn.BuildMissionWindowSnapshotJson(player);
        using (var doc = JsonDocument.Parse(snapshotJson))
        {
            Assert.That(doc.RootElement.GetProperty("seasonPoints").GetInt32(), Is.EqualTo(10));
            Assert.That(doc.RootElement.GetProperty("dailyQuests")[0].GetProperty("progress").GetInt32(), Is.EqualTo(0));
            Assert.That(doc.RootElement.GetProperty("milestones")[0].GetProperty("claimable").GetBoolean(), Is.True);
        }

        // Invalid account hash and missing tier must be rejected.
        var (badHashOk, _) = await plugIn.ClaimMilestoneAsync(player, 1, accountHashOverride: "not-a-hash").ConfigureAwait(false);
        var (missingTierOk, _) = await plugIn.ClaimMilestoneAsync(player, 99).ConfigureAwait(false);
        var (firstClaimOk, _) = await plugIn.ClaimMilestoneAsync(player, 1).ConfigureAwait(false);
        var (secondClaimOk, _) = await plugIn.ClaimMilestoneAsync(player, 1).ConfigureAwait(false);

        var letters = EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName);
        Assert.Multiple(() =>
        {
            Assert.That(badHashOk, Is.False);
            Assert.That(missingTierOk, Is.False);
            Assert.That(firstClaimOk, Is.True);
            Assert.That(secondClaimOk, Is.False);
            Assert.That(letters, Has.Count.EqualTo(1));
            Assert.That(letters[0].Bound, Is.True);
            Assert.That(letters[0].ExpiresAtUtc, Is.Null);
        });
    }

    /// <summary>PK anti-farming excludes bots, same IP/machine pairs, counts each pair once per host-local day, and falls back safely when the pair cache fails.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PkAntiFarmingAndUnreadablePairCacheFallbackAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Clock.Shift = new DateTime(2026, 12, 31, 12, 59, 0, DateTimeKind.Utc) - origin;

        var (killer, _) = await world.EnterAsync().ConfigureAwait(false);
        var (victim, _) = await world.EnterAsync().ConfigureAwait(false);
        var (bot, _) = await world.EnterAsync().ConfigureAwait(false);
        killer.Account!.LoginName = "acc-killer";
        victim.Account!.LoginName = "acc-victim";
        bot.Account!.LoginName = "acc-bot";
        bot.Account!.IsBot = true;
        await using var _ = killer.ConfigureAwait(false);
        await using var __ = victim.ConfigureAwait(false);
        await using var ___ = bot.ConfigureAwait(false);

        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.TimeZone = "Australia/Sydney";
        cfg.DailyQuests = [new() { Id = "pk", TitleEn = "PK", TitleVi = "PK", Objective = EngagementQuestObjective.PlayerDefeat, TargetCount = 5, PointsReward = 5 }];
        cfg.EnabledRankingCategories[EngagementRankingCategory.PlayerKills] = true;
        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);

        // Bot kill excluded.
        await plugIn.AttackableGotKilledAsync(bot, killer).ConfigureAwait(false);

        // Same IP excluded.
        plugIn.SessionIdentityProvider = _ => ("10.0.0.1", "m1");
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);

        // Same machine excluded.
        plugIn.SessionIdentityProvider = p => p == killer ? ("10.0.0.1", "same-pc") : ("10.0.0.2", "same-pc");
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);

        // Distinct IP + machine: counted once per day.
        plugIn.SessionIdentityProvider = p => p == killer ? ("10.0.0.1", "pc-a") : ("10.0.0.2", "pc-b");
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);

        var beforeRollover = plugIn.FlushRankingBuffer(RealmKind.SeasonSix);
        Assert.That(beforeRollover, Is.EqualTo(1));

        // Next host-local day allows the same pair again, even if the persistent pair cache throws.
        store.ThrowOnSection = EngagementPlugIn.PairCacheSectionKey;
        world.Clock.Shift = new DateTime(2026, 12, 31, 13, 1, 0, DateTimeKind.Utc) - origin;
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);
        var afterRollover = plugIn.FlushRankingBuffer(RealmKind.SeasonSix);
        Assert.That(afterRollover, Is.EqualTo(1));
    }

    /// <summary>Weekly snapshots enforce immutability, tiebreakers, exclusions, integrity seal, skipped snapshots, catch-up across ISO week/year boundary, and public board redaction.</summary>
    [Test]
    public void WeeklySnapshotTiebreakersExclusionsCatchUpAndPublicRedaction()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.TimeZone = "Australia/Sydney";
        cfg.MinimumActivityThreshold = 5;
        cfg.WinnerLimit = 10;
        cfg.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg.EnabledRankingCategories[EngagementRankingCategory.BossKills] = false;
        cfg.PrivacyOptOutMode = EngagementPrivacyOptOutMode.HidePublicNameKeepRewards;

        var optOutHash = EngagementHashing.HashAccount("optout-acc");
        cfg.OptedOutAccountHashes.Add(optOutHash);

        var mondayAfter = new DateTime(2027, 1, 4, 0, 5, 0, DateTimeKind.Utc); // Monday 2027-01-04 11:05 +11 Sydney
        var priorWeek = EngagementTime.GetLastCompletedIsoWeekKey(mondayAfter, cfg.TimeZone);
        Assert.That(priorWeek, Is.EqualTo("2026-W53"));

        var plugIn = CreateActivePlugIn(cfg, store, mondayAfter);
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);

        void AddEntry(string login, string name, long score, DateTime achieved, int level, bool banned = false, bool staff = false, bool bot = false, bool deleted = false)
            => plugIn.BufferRankingScore(
                new EngagementRankingEntry
                {
                    RealmKey = realmKey,
                    Category = EngagementRankingCategory.Resets,
                    WeekKey = priorWeek,
                    AccountHash = EngagementHashing.HashAccount(login),
                    DeliveryAccountKey = login,
                    DisplayName = name,
                    FirstAchievedAtUtc = achieved,
                    Level = level,
                    IsBanned = banned,
                    IsStaff = staff,
                    IsBot = bot,
                    IsSoftDeleted = deleted,
                },
                score);

        var t1 = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 12, 29, 11, 0, 0, DateTimeKind.Utc);
        AddEntry("alpha", "Alpha", 20, t2, 300);
        AddEntry("beta", "Beta", 20, t1, 200);       // Earlier achievement beats Alpha!
        AddEntry("gamma", "Gamma", 20, t1, 250);     // Same time as Beta, higher level beats Beta!
        AddEntry("optout-acc", "SecretName", 15, t1, 300);
        AddEntry("banned", "Banned", 99, t1, 400, banned: true);
        AddEntry("staff", "GM", 99, t1, 400, staff: true);
        AddEntry("bot", "Bot", 99, t1, 400, bot: true);
        AddEntry("deleted", "Deleted", 99, t1, 400, deleted: true);
        AddEntry("low", "Low", 4, t1, 400);          // Below minimum threshold 5.

        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var createdCount = plugIn.CatchUpMissedWeeklySnapshots(world, mondayAfter);
        Assert.That(createdCount, Is.EqualTo(4));

        var (dupCreated, dupStatus, snap) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, priorWeek, mondayAfter);
        Assert.Multiple(() =>
        {
            Assert.That(dupCreated, Is.False);
            Assert.That(dupStatus, Is.EqualTo("duplicate_snapshot"));
            Assert.That(snap.Skipped, Is.False);
            Assert.That(snap.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "Gamma", "Beta", "Alpha", "SecretName" }));
            Assert.That(snap.IntegrityHash, Is.EqualTo(EngagementHashing.ComputeSnapshotIntegrityHash(snap.Winners)));
        });

        // Public board hides opted-out account and exposes only (Rank, AccountHash, DisplayName, Score).
        var board = plugIn.GetPublicLeaderboard(RealmKind.SeasonSix, EngagementRankingCategory.Resets, priorWeek);
        Assert.Multiple(() =>
        {
            Assert.That(board.Select(r => r.DisplayName), Is.EqualTo(new[] { "Gamma", "Beta", "Alpha" }));
            Assert.That(board.All(r => EngagementHashing.IsValidAccountHash(r.AccountHash)), Is.True);
        });

        // Unenabled category recorded as skipped and never paid.
        var bossKey = EngagementHashing.BuildSnapshotKey(RealmKind.SeasonSix, EngagementRankingCategory.BossKills, priorWeek);
        var (_, _, _, paySkippedStatus) = plugIn.DistributeWeeklySnapshot(world, bossKey);
        Assert.That(paySkippedStatus, Is.EqualTo("snapshot_skipped"));
    }

    /// <summary>Split guild payouts divide coins/Zen evenly with remainders to earliest active members, send items to the first active member, and resume cleanly without double-paying.</summary>
    [Test]
    public void SplitGuildRemainderDistributionAndInterruptedPayoutResume()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Guilds] = true;
        cfg.GuildPayoutMode = EngagementGuildPayoutMode.SplitActiveMembers;
        cfg.WeeklyRankRewards =
        [
            new()
            {
                Zen = 10,
                Coins = 7,
                CoinType = CashShopCoinType.GoblinPoints,
                Items = [new() { Group = 14, Number = 13, Count = 2 }],
            },
        ];

        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);
        var weekKey = "2026-W52";
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);

        var t0 = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc);
        plugIn.BufferRankingScore(
            new EngagementRankingEntry
            {
                RealmKey = realmKey,
                Category = EngagementRankingCategory.Guilds,
                WeekKey = weekKey,
                AccountHash = EngagementHashing.HashAccount("guild:7"),
                DeliveryAccountKey = "leader",
                DisplayName = "Knights",
                GuildId = 7,
                FirstAchievedAtUtc = t0,
                ActiveGuildMembers =
                [
                    new() { AccountHash = EngagementHashing.HashAccount("m1"), DeliveryAccountKey = "m1", FirstActiveAtUtc = t0 },
                    new() { AccountHash = EngagementHashing.HashAccount("m2"), DeliveryAccountKey = "m2", FirstActiveAtUtc = t0.AddMinutes(1) },
                    new() { AccountHash = EngagementHashing.HashAccount("m3"), DeliveryAccountKey = "m3", FirstActiveAtUtc = t0.AddMinutes(2) },
                ],
            },
            10);

        var (_, _, snap) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Guilds, weekKey, BaseUtc);
        var firstRun = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey, stopAfterCount: 2);
        var secondRun = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
        var letters = EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName).OrderBy(l => l.AccountKey, StringComparer.Ordinal).ToList();

        Assert.Multiple(() =>
        {
            Assert.That((firstRun.DeliveredNow, firstRun.Remaining, firstRun.Status), Is.EqualTo((2, 1, "paused")));
            Assert.That((secondRun.DeliveredNow, secondRun.AlreadyDelivered, secondRun.Remaining, secondRun.Status), Is.EqualTo((1, 2, 0, "complete")));
            Assert.That(letters, Has.Count.EqualTo(3));

            // 10 Zen / 3 => 4, 3, 3 | 7 Coins / 3 => 3, 2, 2 | 2 items => 2, 0, 0
            Assert.That((letters[0].AccountKey, letters[0].Zen, letters[0].Coins, letters[0].Pieces, letters[0].Bound, letters[0].ExpiresAtUtc), Is.EqualTo(("m1", 4, 3, 2, true, (DateTime?)null)));
            Assert.That((letters[1].AccountKey, letters[1].Zen, letters[1].Coins, letters[1].Pieces), Is.EqualTo(("m2", 3, 2, 0)));
            Assert.That((letters[2].AccountKey, letters[2].Zen, letters[2].Coins, letters[2].Pieces), Is.EqualTo(("m3", 3, 2, 0)));
        });
    }

    /// <summary>ExcludeFromBoardAndRanking omits opted-out accounts from both boards and snapshots, and tampered snapshots fail integrity checks.</summary>
    [Test]
    public void ExcludeOptOutAndIntegrityMismatchAreEnforced()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg.PrivacyOptOutMode = EngagementPrivacyOptOutMode.ExcludeFromBoardAndRanking;
        var optOutHash = EngagementHashing.HashAccount("hidden-acc");
        cfg.OptedOutAccountHashes.Add(optOutHash);
        cfg.WeeklyRankRewards = [new() { Coins = 10 }];

        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);
        var weekKey = "2026-W52";
        plugIn.BufferRankingScore(new EngagementRankingEntry { RealmKey = realmKey, Category = EngagementRankingCategory.Resets, WeekKey = weekKey, AccountHash = optOutHash, DeliveryAccountKey = "hidden-acc", DisplayName = "Hidden", FirstAchievedAtUtc = BaseUtc }, 50);
        plugIn.BufferRankingScore(new EngagementRankingEntry { RealmKey = realmKey, Category = EngagementRankingCategory.Resets, WeekKey = weekKey, AccountHash = EngagementHashing.HashAccount("shown-acc"), DeliveryAccountKey = "shown-acc", DisplayName = "Shown", FirstAchievedAtUtc = BaseUtc }, 10);

        var (_, _, snap) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, weekKey, BaseUtc);
        Assert.That(snap.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "Shown" }));

        // Tamper with stored snapshot winner score -> distribution must reject integrity_mismatch.
        store.Update<EngagementStoreState>(cfg.FileName, EngagementPlugIn.SectionKey, current =>
        {
            current!.Snapshots[snap.SnapshotKey].Winners[0].Score = 9999;
            return current;
        });

        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (_, _, _, status) = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
        Assert.That(status, Is.EqualTo("integrity_mismatch"));
    }

    /// <summary>Crafting mixes advance only on success, and completed resets advance quests and buffer weekly reset scores.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CraftingSuccessAndResetHooksAdvanceTrackingAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Clock.Shift = BaseUtc - origin;
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = "acc-craft";
        await using var _ = player.ConfigureAwait(false);

        var store = new InMemoryStateStore();
        var cfg = CreateValidConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg.DailyQuests =
        [
            new() { Id = "mix", TitleEn = "Mix", TitleVi = "Xoay đồ", Objective = EngagementQuestObjective.CraftingMixSuccess, TargetCount = 1, PointsReward = 3 },
            new() { Id = "rst", TitleEn = "Reset", TitleVi = "Reset", Objective = EngagementQuestObjective.CharacterReset, TargetCount = 1, PointsReward = 7 },
        ];
        var plugIn = CreateActivePlugIn(cfg, store, BaseUtc);

        await plugIn.ItemCraftedAsync(player, CraftingResult.Failed).ConfigureAwait(false);
        Assert.That(plugIn.BuildMissionWindowSnapshotJson(player), Does.Contain("\"seasonPoints\":0"));

        await plugIn.ItemCraftedAsync(player, CraftingResult.Success).ConfigureAwait(false);
        await plugIn.OnResetCompletedAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(plugIn.BufferedScoreCount, Is.EqualTo(1));
            Assert.That(plugIn.BuildMissionWindowSnapshotJson(player), Does.Contain("\"seasonPoints\":10"));
            Assert.That(plugIn.BufferedScoreCount, Is.Zero);
        });
    }

    private static EngagementConfiguration CreateValidConfig() => new()
    {
        DailyQuestsEnabled = true,
        WeeklyRankingsEnabled = true,
        SeasonKey = "s1",
        SeasonLengthDays = 30,
        DailyQuests =
        [
            new()
            {
                Id = "kill-2",
                TitleEn = "Defeat 2 monsters",
                TitleVi = "Hạ gục 2 quái vật",
                Objective = EngagementQuestObjective.MonsterKill,
                TargetCount = 2,
                PointsReward = 10,
            },
        ],
        PassMilestones =
        [
            new()
            {
                Tier = 1,
                RequiredPoints = 10,
                TitleEn = "Starter Bundle",
                TitleVi = "Gói Khởi Đầu",
                Reward = new() { Coins = 5, Zen = 1000, CoinType = CashShopCoinType.GoblinPoints },
            },
        ],
    };

    private static EngagementPlugIn CreateActivePlugIn(EngagementConfiguration cfg, IHnmoStateStore store, DateTime utcNow)
    {
        var payload = new EngagementPolicyPayload(
            TestHostId,
            ["s6", "s9", "classic"],
            EngagementOptIn: true,
            DailyQuestsOptIn: true,
            WeeklyRankingsOptIn: true,
            ParentKillSwitch: false,
            DailyQuestsKillSwitch: false,
            WeeklyRankingsKillSwitch: false,
            CommercialGateEnabled: false,
            ExpiresAtUtc: new DateTimeOffset(utcNow.AddDays(7), TimeSpan.Zero),
            Nonce: "nonce-ok");

        return new EngagementPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            PolicyVerifier = new SignedEngagementPolicyVerifier((_, _) => true, Serialize(payload), [1, 2, 3], TestHostId),
        };
    }

    private static EngagementPolicyDecision Verify(EngagementPolicyPayload payload, RealmKind realm, EngagementSubsystem subsystem, DateTime utcNow)
        => new SignedEngagementPolicyVerifier((_, _) => true, Serialize(payload), [1], TestHostId).Verify(realm, subsystem, utcNow);

    private static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value);

    private static Monster CreateMonster(PlayerWorld world, NpcObjectKind kind, ICombatant? summonedBy = null)
    {
        var def = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100));
        def.ObjectKind = kind;
        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        return new Monster(area, def, world.FirstMap, world.Realm, clock: world.Clock) { SummonedBy = summonedBy };
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public string? ThrowOnSection { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            if (string.Equals(this.ThrowOnSection, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Simulated unreadable cache.");
            }

            return this._sections.TryGetValue(sectionKey, out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            if (string.Equals(this.ThrowOnSection, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Simulated unreadable cache.");
            }

            var current = this.Read<T>(fileName, sectionKey);
            var next = update(current);
            this._sections[sectionKey] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
