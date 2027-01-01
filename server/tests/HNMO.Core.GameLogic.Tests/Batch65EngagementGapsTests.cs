// <copyright file="Batch65EngagementGapsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 2 of Batch #65: weekly engagement and prize gap fixes.</summary>
[TestFixture]
internal sealed class Batch65EngagementGapsTests : ActionTestBase
{
    /// <summary>Default quests, pass milestones, and ranking switches match the specification (reset omitted on Classic).</summary>
    [Test]
    public void DefaultsMatchSpec()
    {
        var cfg = new EngagementConfiguration();
        var classicQuests = EngagementConfiguration.CreateDefaultDailyQuests(isClassic: true);

        Assert.Multiple(() =>
        {
            Assert.That(cfg.SeasonKey, Is.EqualTo("s1"));
            Assert.That(cfg.WinnerLimit, Is.EqualTo(10));
            Assert.That(cfg.MinimumActivityThreshold, Is.EqualTo(1));
            Assert.That(cfg.PrivacyOptOutMode, Is.EqualTo(EngagementPrivacyOptOutMode.HidePublicNameKeepRewards));
            Assert.That(cfg.DailyQuests.Select(q => (q.Objective, q.TargetCount, q.PointsReward)), Is.EqualTo(new[]
            {
                (EngagementQuestObjective.MonsterKill, 50, 25),
                (EngagementQuestObjective.MiniGameFinish, 1, 25),
                (EngagementQuestObjective.CraftingMixSuccess, 1, 25),
                (EngagementQuestObjective.CharacterReset, 1, 25),
            }));
            Assert.That(classicQuests.Any(q => q.Objective == EngagementQuestObjective.CharacterReset), Is.False);
            Assert.That(EngagementConfiguration.CreateDefaultPassMilestones().Select(m => (m.Tier, m.RequiredPoints)), Is.EqualTo(new[] { (1, 25), (2, 50), (3, 100) }));
            Assert.That(cfg.IsCategoryEnabled(EngagementRankingCategory.Resets), Is.True);
            Assert.That(cfg.IsCategoryEnabled(EngagementRankingCategory.PlayerKills), Is.True);
            Assert.That(cfg.IsCategoryEnabled(EngagementRankingCategory.BossKills), Is.True);
            Assert.That(cfg.IsCategoryEnabled(EngagementRankingCategory.Guilds), Is.True);
        });
    }

    /// <summary>Entering the world ensures a score-0 current-week reset row exists without overwriting an existing score.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EnteringWorldEnsuresZeroResetRowWithoutOverwritingExistingAsync()
    {
        var store = new MemoryStateStore();
        this.Player.Account!.LoginName = "eng-login";
        var plugIn = new EngagementPlugIn
        {
            StateStore = store,
            PolicyVerifier = new AllowAllVerifier(),
            Configuration = new EngagementConfiguration
            {
                DailyQuestsEnabled = false,
                WeeklyRankingsEnabled = true,
                TimeZone = "UTC",
            },
        };

        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var state1 = store.Read<EngagementStoreState>(plugIn.Configuration.FileName, EngagementPlugIn.SectionKey)!;
        var row = state1.RankingEntries.Values.Single();
        Assert.That((row.Category, row.Score), Is.EqualTo((EngagementRankingCategory.Resets, 0L)));

        // Existing non-zero score must never be overwritten on re-entry.
        await plugIn.OnResetCompletedAsync(this.Player).ConfigureAwait(false);
        plugIn.FlushRankingBuffer(this.World.Realm);
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var state2 = store.Read<EngagementStoreState>(plugIn.Configuration.FileName, EngagementPlugIn.SectionKey)!;
        Assert.That(state2.RankingEntries.Values.Single().Score, Is.EqualTo(1L));
    }

    /// <summary>Buffered scores flush before public leaderboard reads and Sunday 23:59 snapshots/distributes the current week.</summary>
    [Test]
    public void BufferFlushesBeforeReadsAndSundayCutoverSnapshotsCurrentWeek()
    {
        var store = new MemoryStateStore();
        var sundayCutoverUtc = new DateTime(2027, 1, 3, 23, 59, 0, DateTimeKind.Utc);
        var weekKey = EngagementTime.GetIsoWeekKey(sundayCutoverUtc, "UTC");
        var plugIn = new EngagementPlugIn
        {
            StateStore = store,
            PolicyVerifier = new AllowAllVerifier(),
            Configuration = new EngagementConfiguration
            {
                WeeklyRankingsEnabled = true,
                TimeZone = "UTC",
                EligibleBossMonsterNumbers = [1],
            },
        };

        var hash = EngagementHashing.HashAccount("winner-1", null);
        plugIn.BufferRankingScore(
            new EngagementRankingEntry
            {
                RealmKey = SeasonRegistry.ToFeatureSeasonKey(this.World.Realm),
                Category = EngagementRankingCategory.Resets,
                WeekKey = weekKey,
                AccountHash = hash,
                DeliveryAccountKey = "winner-1",
                DisplayName = "HeroOne",
                FirstAchievedAtUtc = sundayCutoverUtc.AddHours(-1),
                Level = 400,
            },
            5);

        Assert.That(plugIn.BufferedScoreCount, Is.EqualTo(1));
        var board = plugIn.GetPublicLeaderboard(this.World.Realm, EngagementRankingCategory.Resets, weekKey);
        Assert.That(plugIn.BufferedScoreCount, Is.Zero);
        Assert.That(board.Single().Score, Is.EqualTo(5));

        var created = plugIn.CatchUpMissedWeeklySnapshots(this.World, sundayCutoverUtc);
        Assert.That(created, Is.EqualTo(4));
        var meta = plugIn.GetPublicSnapshotMetadata(this.World.Realm, EngagementRankingCategory.Resets, weekKey);
        Assert.That((meta.Exists, meta.Skipped), Is.EqualTo((true, false)));

        // Following Monday checks prior week only once (already processed).
        Assert.That(plugIn.CatchUpMissedWeeklySnapshots(this.World, sundayCutoverUtc.AddHours(2)), Is.Zero);
    }

    private sealed class AllowAllVerifier : IEngagementPolicyVerifier
    {
        public EngagementPolicyDecision Verify(RealmKind realm, EngagementSubsystem subsystem, DateTime utcNow)
            => new(true, "ok", "ok", "ok");
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
