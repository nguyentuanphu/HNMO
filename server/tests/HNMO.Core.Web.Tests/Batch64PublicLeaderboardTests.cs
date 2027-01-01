// <copyright file="Batch64PublicLeaderboardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Net.Http;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #64 Point 3: anonymous read-only public leaderboard endpoint, snapshot integrity, privacy, opt-out modes, exclusions, tiebreakers, Classic boss gate, and payout recovery.</summary>
[TestFixture]
internal sealed class Batch64PublicLeaderboardTests
{
    private const string HostId = "host-b64";
    private const string WeekKey = "2026-W52";
    private static readonly DateTime MondayAfterUtc = new(2026, 12, 28, 0, 5, 0, DateTimeKind.Utc); // Monday 11:05 +11 Sydney

    /// <summary>Anonymous GET returns read-only public JSON across all 4 seasons with zero raw IP, login, or email exposure, rejects invalid queries and writes, and handles missing plugin safely.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnonymousHttpEndpointServesAllFourSeasonsWithoutPiiAndRejectsWritesAsync()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        var engagement = CreateActivePlugIn(cfg, store, MondayAfterUtc);

        const string secretLogin = "secretLoginXYZ";
        const string secretIp = "203.0.113.42";
        const string secretEmail = "player@example.invalid";
        var accountHash = EngagementHashing.HashAccount(secretLogin);

        foreach (var realm in new[] { RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Classic })
        {
            engagement.BufferRankingScore(
                new EngagementRankingEntry
                {
                    RealmKey = SeasonRegistry.ToFeatureSeasonKey(realm),
                    Category = EngagementRankingCategory.Resets,
                    WeekKey = WeekKey,
                    AccountHash = accountHash,
                    DeliveryAccountKey = secretLogin,
                    DisplayName = "HeroOne",
                    FirstAchievedAtUtc = MondayAfterUtc.AddDays(-2),
                    Level = 350,
                },
                12);
            _ = engagement.TryTakeWeeklySnapshot(realm, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        }

        // Arena creates a skipped snapshot cleanly.
        var (arenaCreated, arenaStatus, arenaSnap) = engagement.TryTakeWeeklySnapshot(RealmKind.Arena, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        Assert.Multiple(() =>
        {
            Assert.That(arenaCreated, Is.True);
            Assert.That(arenaStatus, Is.EqualTo("skipped:arena_excluded"));
            Assert.That(arenaSnap.Skipped, Is.True);
        });

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(engagement);
        builder.Services.AddAdminPanel(builder.Configuration);

        await using var app = builder.Build();
        app.MapAdminPanel();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            foreach (var (queryRealm, canonical, expectedRows) in new[]
            {
                ("s6", "s6", 1),
                ("s9", "s9", 1),
                ("classic", "classic", 1),
                ("arena", "arena", 0),
            })
            {
                using var response = await client.GetAsync($"{PublicLeaderboardEndpoint.RoutePath}?realm={queryRealm}&category=Resets&week={WeekKey}").ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(response.Headers.CacheControl?.Public, Is.True);
                    Assert.That(body, Does.Not.Contain(secretLogin));
                    Assert.That(body, Does.Not.Contain(secretIp));
                    Assert.That(body, Does.Not.Contain(secretEmail));
                });

                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                Assert.Multiple(() =>
                {
                    Assert.That(root.GetProperty("realm").GetString(), Is.EqualTo(canonical));
                    Assert.That(root.GetProperty("category").GetString(), Is.EqualTo("Resets"));
                    Assert.That(root.GetProperty("weekKey").GetString(), Is.EqualTo(WeekKey));
                    Assert.That(root.GetProperty("isSnapshot").GetBoolean(), Is.True);
                    Assert.That(root.GetProperty("skipped").GetBoolean(), Is.EqualTo(expectedRows == 0));
                    Assert.That(root.GetProperty("rows").GetArrayLength(), Is.EqualTo(expectedRows));
                    if (expectedRows == 1)
                    {
                        var row = root.GetProperty("rows")[0];
                        var propNames = row.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                        Assert.That(propNames, Is.EqualTo(new[] { "accountHash", "displayName", "rank", "score" }));
                        Assert.That(row.GetProperty("rank").GetInt32(), Is.EqualTo(1));
                        Assert.That(row.GetProperty("accountHash").GetString(), Is.EqualTo(accountHash));
                        Assert.That(row.GetProperty("displayName").GetString(), Is.EqualTo("HeroOne"));
                        Assert.That(row.GetProperty("score").GetInt64(), Is.EqualTo(12));
                        Assert.That(root.GetProperty("integrityHash").GetString(), Has.Length.EqualTo(64));
                    }
                });
            }

            // Invalid query parameters fail with 400 Bad Request; POST is rejected as read-only (405).
            using var badRealm = await client.GetAsync($"{PublicLeaderboardEndpoint.RoutePath}?realm=unknown").ConfigureAwait(false);
            using var badCat = await client.GetAsync($"{PublicLeaderboardEndpoint.RoutePath}?realm=s6&category=Bogus").ConfigureAwait(false);
            using var badWeek = await client.GetAsync($"{PublicLeaderboardEndpoint.RoutePath}?realm=s6&week=2026-W99").ConfigureAwait(false);
            using var postRes = await client.PostAsync(PublicLeaderboardEndpoint.RoutePath, new StringContent("{}")).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(badRealm.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(badCat.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(badWeek.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
                Assert.That(postRes.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
            });
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }

        // Unregistered plugin returns empty skipped response safely.
        var emptyResponse = PublicLeaderboardEndpoint.BuildResponse(null, RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey);
        Assert.Multiple(() =>
        {
            Assert.That(emptyResponse.IsSnapshot, Is.False);
            Assert.That(emptyResponse.Skipped, Is.True);
            Assert.That(emptyResponse.IntegrityHash, Is.Null);
            Assert.That(emptyResponse.Rows, Is.Empty);
        });
    }

    /// <summary>Disabled globally, host disabled, or category disabled records skipped snapshots with zero payouts.</summary>
    [Test]
    public void DisabledOrSkippedSnapshotsPayNothing()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateConfig();
        cfg.WeeklyRankRewards = [new() { Coins = 50, Zen = 5_000 }];
        var world = new StubGameContext(RealmKind.SeasonSix, MondayAfterUtc);

        // Missing policy verifier (globally disabled).
        var noPolicyPlugIn = new EngagementPlugIn { Configuration = cfg, StateStore = store };
        var (pCreated, pStatus, pSnap) = noPolicyPlugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        var pDist = noPolicyPlugIn.DistributeWeeklySnapshot(world, pSnap.SnapshotKey);
        Assert.Multiple(() =>
        {
            Assert.That(pCreated, Is.True);
            Assert.That(pStatus, Does.StartWith("skipped:"));
            Assert.That(pSnap.Skipped, Is.True);
            Assert.That(pDist.DeliveredNow, Is.Zero);
        });

        // Host disabled.
        var hostOffCfg = CreateConfig();
        hostOffCfg.WeeklyRankingsEnabled = false;
        hostOffCfg.EnabledRankingCategories[EngagementRankingCategory.PlayerKills] = true;
        var hostOffPlugIn = CreateActivePlugIn(hostOffCfg, store, MondayAfterUtc);
        var (_, hStatus, hSnap) = hostOffPlugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.PlayerKills, WeekKey, MondayAfterUtc);
        Assert.Multiple(() =>
        {
            Assert.That(hStatus, Is.EqualTo("skipped:host_disabled"));
            Assert.That(hSnap.Skipped, Is.True);
            Assert.That(hostOffPlugIn.DistributeWeeklySnapshot(world, hSnap.SnapshotKey).DeliveredNow, Is.Zero);
        });

        // Category disabled.
        cfg.EnabledRankingCategories[EngagementRankingCategory.Guilds] = false;
        var catOffPlugIn = CreateActivePlugIn(cfg, store, MondayAfterUtc);
        var (_, cStatus, cSnap) = catOffPlugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Guilds, WeekKey, MondayAfterUtc);
        Assert.Multiple(() =>
        {
            Assert.That(cStatus, Is.EqualTo("skipped:category_disabled"));
            Assert.That(cSnap.Skipped, Is.True);
            Assert.That(catOffPlugIn.DistributeWeeklySnapshot(world, cSnap.SnapshotKey).Status, Is.EqualTo("snapshot_skipped"));
            Assert.That(EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName), Is.Empty);
        });
    }

    /// <summary>Classic boss ranking skips when no eligible bosses are configured and seals normally once eligible bosses exist.</summary>
    [Test]
    public void ClassicBossCategoryRequiresEligibleBossList()
    {
        var storeNoBoss = new InMemoryStateStore();
        var cfgNoBoss = CreateConfig();
        cfgNoBoss.EnabledRankingCategories[EngagementRankingCategory.BossKills] = true;
        var plugInNoBoss = CreateActivePlugIn(cfgNoBoss, storeNoBoss, MondayAfterUtc);
        var (_, skipStatus, skippedSnap) = plugInNoBoss.TryTakeWeeklySnapshot(RealmKind.Classic, EngagementRankingCategory.BossKills, WeekKey, MondayAfterUtc);
        Assert.Multiple(() =>
        {
            Assert.That(skipStatus, Is.EqualTo("skipped:no_eligible_bosses"));
            Assert.That(skippedSnap.Skipped, Is.True);
        });

        var storeWithBoss = new InMemoryStateStore();
        var cfgWithBoss = CreateConfig();
        cfgWithBoss.EnabledRankingCategories[EngagementRankingCategory.BossKills] = true;
        cfgWithBoss.EligibleBossMonsterNumbers = [275];
        var plugInWithBoss = CreateActivePlugIn(cfgWithBoss, storeWithBoss, MondayAfterUtc);
        plugInWithBoss.BufferRankingScore(
            new EngagementRankingEntry
            {
                RealmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.Classic),
                Category = EngagementRankingCategory.BossKills,
                WeekKey = WeekKey,
                AccountHash = EngagementHashing.HashAccount("classic-slayer"),
                DeliveryAccountKey = "classic-slayer",
                DisplayName = "Slayer",
                FirstAchievedAtUtc = MondayAfterUtc.AddDays(-1),
                Level = 220,
            },
            3);
        var (okCreated, okStatus, okSnap) = plugInWithBoss.TryTakeWeeklySnapshot(RealmKind.Classic, EngagementRankingCategory.BossKills, WeekKey, MondayAfterUtc);
        Assert.Multiple(() =>
        {
            Assert.That(okCreated, Is.True);
            Assert.That(okStatus, Is.EqualTo("sealed"));
            Assert.That(okSnap.Skipped, Is.False);
            Assert.That(okSnap.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "Slayer" }));
        });
    }

    /// <summary>Duplicate snapshots return the existing immutable snapshot; exclusions, tiebreakers, and winner cap hold strictly.</summary>
    [Test]
    public void DuplicateSnapshotExclusionsTiebreakersAndWinnerCapWork()
    {
        var store = new InMemoryStateStore();
        var cfg = CreateConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg.MinimumActivityThreshold = 5;
        cfg.WinnerLimit = 4;
        var plugIn = CreateActivePlugIn(cfg, store, MondayAfterUtc);
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);

        var tEarly = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc);
        var tLate = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
        void Add(string login, string name, long score, DateTime at, int level, bool banned = false, bool staff = false, bool bot = false, bool deleted = false)
            => plugIn.BufferRankingScore(
                new EngagementRankingEntry
                {
                    RealmKey = realmKey,
                    Category = EngagementRankingCategory.Resets,
                    WeekKey = WeekKey,
                    AccountHash = EngagementHashing.HashAccount(login),
                    DeliveryAccountKey = login,
                    DisplayName = name,
                    FirstAchievedAtUtc = at,
                    Level = level,
                    IsBanned = banned,
                    IsStaff = staff,
                    IsBot = bot,
                    IsSoftDeleted = deleted,
                },
                score);

        // Tiebreakers: higher score > earlier achievement > higher level > alphabetical display name.
        Add("zara", "Zara", 30, tLate, 400);
        Add("anna", "Anna", 20, tEarly, 300);
        Add("bravo", "Bravo", 20, tEarly, 300);
        Add("carl", "Carl", 20, tEarly, 350);
        Add("dana", "Dana", 20, tLate, 400);
        Add("banned", "Banned", 99, tEarly, 400, banned: true);
        Add("gm", "GameMaster", 99, tEarly, 400, staff: true);
        Add("bot", "Bot", 99, tEarly, 400, bot: true);
        Add("del", "Deleted", 99, tEarly, 400, deleted: true);
        Add("low", "TooLow", 4, tEarly, 400);

        var (created1, status1, snap1) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        var (created2, status2, snap2) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc.AddHours(1));
        Assert.Multiple(() =>
        {
            Assert.That(created1, Is.True);
            Assert.That(status1, Is.EqualTo("sealed"));
            Assert.That(created2, Is.False);
            Assert.That(status2, Is.EqualTo("duplicate_snapshot"));
            Assert.That(snap2.IntegrityHash, Is.EqualTo(snap1.IntegrityHash));
            Assert.That(snap1.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "Zara", "Carl", "Anna", "Bravo" }));
            Assert.That(snap1.IntegrityHash, Is.EqualTo(EngagementHashing.ComputeSnapshotIntegrityHash(snap1.Winners)));
        });
    }

    /// <summary>Opt-out supports both hiding publicly while preserving rewards, and excluding from both board and payout.</summary>
    [Test]
    public void OptOutModesIntegrityVerificationAndHostTimeZoneCutoverWork()
    {
        var optedHash = EngagementHashing.HashAccount("optout");
        var world = new StubGameContext(RealmKind.SeasonSix, MondayAfterUtc);

        // Mode 1: HidePublicNameKeepRewards.
        var store1 = new InMemoryStateStore();
        var cfg1 = CreateConfig();
        cfg1.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg1.PrivacyOptOutMode = EngagementPrivacyOptOutMode.HidePublicNameKeepRewards;
        cfg1.OptedOutAccountHashes = [optedHash];
        cfg1.WeeklyRankRewards = [new() { Coins = 10 }, new() { Coins = 5 }];
        var p1 = CreateActivePlugIn(cfg1, store1, MondayAfterUtc);
        var rk = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);
        p1.BufferRankingScore(new EngagementRankingEntry { RealmKey = rk, Category = EngagementRankingCategory.Resets, WeekKey = WeekKey, AccountHash = optedHash, DeliveryAccountKey = "optout", DisplayName = "Secret", FirstAchievedAtUtc = MondayAfterUtc }, 50);
        p1.BufferRankingScore(new EngagementRankingEntry { RealmKey = rk, Category = EngagementRankingCategory.Resets, WeekKey = WeekKey, AccountHash = EngagementHashing.HashAccount("pub"), DeliveryAccountKey = "pub", DisplayName = "Public", FirstAchievedAtUtc = MondayAfterUtc }, 10);
        var (_, _, s1) = p1.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        var dist1 = p1.DistributeWeeklySnapshot(world, s1.SnapshotKey);
        var board1 = p1.GetPublicLeaderboard(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey);
        Assert.Multiple(() =>
        {
            Assert.That(s1.Winners, Has.Count.EqualTo(2));
            Assert.That(dist1.DeliveredNow, Is.EqualTo(2));
            Assert.That(board1.Select(r => r.DisplayName), Is.EqualTo(new[] { "Public" }));
        });

        // Mode 2: ExcludeFromBoardAndRanking + integrity tamper rejection.
        var store2 = new InMemoryStateStore();
        var cfg2 = CreateConfig();
        cfg2.EnabledRankingCategories[EngagementRankingCategory.Resets] = true;
        cfg2.PrivacyOptOutMode = EngagementPrivacyOptOutMode.ExcludeFromBoardAndRanking;
        cfg2.OptedOutAccountHashes = [optedHash];
        cfg2.WeeklyRankRewards = [new() { Coins = 10 }];
        var p2 = CreateActivePlugIn(cfg2, store2, MondayAfterUtc);
        p2.BufferRankingScore(new EngagementRankingEntry { RealmKey = rk, Category = EngagementRankingCategory.Resets, WeekKey = WeekKey, AccountHash = optedHash, DeliveryAccountKey = "optout", DisplayName = "Secret", FirstAchievedAtUtc = MondayAfterUtc }, 50);
        p2.BufferRankingScore(new EngagementRankingEntry { RealmKey = rk, Category = EngagementRankingCategory.Resets, WeekKey = WeekKey, AccountHash = EngagementHashing.HashAccount("pub"), DeliveryAccountKey = "pub", DisplayName = "Public", FirstAchievedAtUtc = MondayAfterUtc }, 10);
        var (_, _, s2) = p2.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Resets, WeekKey, MondayAfterUtc);
        Assert.That(s2.Winners.Select(w => w.DisplayName), Is.EqualTo(new[] { "Public" }));

        store2.Update<EngagementStoreState>(cfg2.FileName, EngagementPlugIn.SectionKey, st =>
        {
            st!.Snapshots[s2.SnapshotKey].Winners[0].Score = 12345;
            return st;
        });
        Assert.That(p2.DistributeWeeklySnapshot(world, s2.SnapshotKey).Status, Is.EqualTo("integrity_mismatch"));

        // Host timezone default (TimeZoneInfo.Local) and explicit Australia/Sydney Sunday 23:59 cutover.
        var sunday2359SydneyUtc = new DateTime(2026, 12, 27, 12, 59, 0, DateTimeKind.Utc);
        var monday0000SydneyUtc = new DateTime(2026, 12, 27, 13, 0, 0, DateTimeKind.Utc);
        Assert.Multiple(() =>
        {
            Assert.That(EngagementTime.ResolveTimeZone(string.Empty), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(EngagementTime.IsPastWeekCutover(sunday2359SydneyUtc, "Australia/Sydney", WeekKey), Is.False);
            Assert.That(EngagementTime.IsPastWeekCutover(monday0000SydneyUtc, "Australia/Sydney", WeekKey), Is.True);
        });
    }

    /// <summary>Guild payouts support both leader gift box and split active members, resuming interrupted payouts without ever paying twice.</summary>
    /// <param name="mode">The guild payout mode.</param>
    [TestCase(EngagementGuildPayoutMode.LeaderGiftBox)]
    [TestCase(EngagementGuildPayoutMode.SplitActiveMembers)]
    public void GuildGiftBoxPayoutAndInterruptedResumeNeverDoublePay(EngagementGuildPayoutMode mode)
    {
        var store = new InMemoryStateStore();
        var cfg = CreateConfig();
        cfg.EnabledRankingCategories[EngagementRankingCategory.Guilds] = true;
        cfg.GuildPayoutMode = mode;
        cfg.WeeklyRankRewards = [new() { Zen = 10, Coins = 7, CoinType = CashShopCoinType.GoblinPoints, Items = [new() { Group = 14, Number = 13, Count = 2 }] }];
        var plugIn = CreateActivePlugIn(cfg, store, MondayAfterUtc);
        var world = new StubGameContext(RealmKind.SeasonSix, MondayAfterUtc);
        var t0 = MondayAfterUtc.AddDays(-3);

        plugIn.BufferRankingScore(
            new EngagementRankingEntry
            {
                RealmKey = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix),
                Category = EngagementRankingCategory.Guilds,
                WeekKey = WeekKey,
                AccountHash = EngagementHashing.HashAccount("guild:9"),
                DeliveryAccountKey = "leaderAcc",
                DisplayName = "Guardians",
                GuildId = 9,
                FirstAchievedAtUtc = t0,
                ActiveGuildMembers =
                [
                    new() { AccountHash = EngagementHashing.HashAccount("m1"), DeliveryAccountKey = "m1", FirstActiveAtUtc = t0 },
                    new() { AccountHash = EngagementHashing.HashAccount("m2"), DeliveryAccountKey = "m2", FirstActiveAtUtc = t0.AddMinutes(1) },
                    new() { AccountHash = EngagementHashing.HashAccount("m3"), DeliveryAccountKey = "m3", FirstActiveAtUtc = t0.AddMinutes(2) },
                ],
            },
            25);

        var (_, _, snap) = plugIn.TryTakeWeeklySnapshot(RealmKind.SeasonSix, EngagementRankingCategory.Guilds, WeekKey, MondayAfterUtc);
        if (mode == EngagementGuildPayoutMode.SplitActiveMembers)
        {
            var first = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey, stopAfterCount: 1);
            var second = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
            var replay = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
            var letters = EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName).OrderBy(l => l.AccountKey, StringComparer.Ordinal).ToList();
            Assert.Multiple(() =>
            {
                Assert.That((first.DeliveredNow, first.Remaining, first.Status), Is.EqualTo((1, 2, "paused")));
                Assert.That((second.DeliveredNow, second.AlreadyDelivered, second.Remaining, second.Status), Is.EqualTo((2, 1, 0, "complete")));
                Assert.That((replay.DeliveredNow, replay.AlreadyDelivered, replay.Remaining), Is.EqualTo((0, 3, 0)));
                Assert.That(letters, Has.Count.EqualTo(3));
                Assert.That((letters[0].AccountKey, letters[0].Zen, letters[0].Coins, letters[0].Pieces), Is.EqualTo(("m1", 4, 3, 2)));
                Assert.That((letters[1].AccountKey, letters[1].Zen, letters[1].Coins, letters[1].Pieces), Is.EqualTo(("m2", 3, 2, 0)));
                Assert.That((letters[2].AccountKey, letters[2].Zen, letters[2].Coins, letters[2].Pieces), Is.EqualTo(("m3", 3, 2, 0)));
            });
        }
        else
        {
            var first = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
            var replay = plugIn.DistributeWeeklySnapshot(world, snap.SnapshotKey);
            var letters = EngagementGiftBoxDelivery.ReadLetters(store, cfg.FileName);
            Assert.Multiple(() =>
            {
                Assert.That((first.DeliveredNow, first.Remaining, first.Status), Is.EqualTo((1, 0, "complete")));
                Assert.That((replay.DeliveredNow, replay.AlreadyDelivered, replay.Remaining), Is.EqualTo((0, 1, 0)));
                Assert.That(letters, Has.Count.EqualTo(1));
                Assert.That((letters[0].AccountKey, letters[0].Zen, letters[0].Coins, letters[0].Pieces), Is.EqualTo(("leaderAcc", 10, 7, 2)));
            });
        }
    }

    private static EngagementConfiguration CreateConfig() => new()
    {
        WeeklyRankingsEnabled = true,
        SeasonKey = "s1",
        TimeZone = "Australia/Sydney",
        FileName = "b64-test.json",
        PairCacheFileName = "b64-pairs.json",
    };

    private static EngagementPlugIn CreateActivePlugIn(EngagementConfiguration cfg, IHnmoStateStore store, DateTime utcNow)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new EngagementPolicyPayload(
            HostId,
            ["s6", "s9", "classic"],
            EngagementOptIn: true,
            DailyQuestsOptIn: true,
            WeeklyRankingsOptIn: true,
            ParentKillSwitch: false,
            DailyQuestsKillSwitch: false,
            WeeklyRankingsKillSwitch: false,
            CommercialGateEnabled: false,
            ExpiresAtUtc: new DateTimeOffset(utcNow.AddDays(7), TimeSpan.Zero),
            Nonce: "n-b64"));

        return new EngagementPlugIn
        {
            Configuration = cfg,
            StateStore = store,
            PolicyVerifier = new SignedEngagementPolicyVerifier((_, _) => true, payload, [1, 2, 3], HostId),
        };
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = JsonSerializer.Serialize(next);
            return next;
        }
    }

    private sealed class StubGameContext(RealmKind realm, DateTime utcNow) : IGameContext
    {
        public Model.GameConfiguration Configuration { get; } = new() { Id = Guid.NewGuid() };

        GameConfiguration IGameContext.Configuration => this.Configuration;

        public IPersistenceContextProvider PersistenceContextProvider => null!;

        public IItemPowerUpFactory ItemPowerUpFactory => null!;

        public PlugInManager PlugInManager { get; } = new(null, NullLoggerFactory.Instance, EmptyServiceProvider.Instance, null);

        public ILoggerFactory LoggerFactory { get; } = NullLoggerFactory.Instance;

        public IClock Clock { get; } = new FixedClock(utcNow);

        public RealmKind Realm { get; } = realm;

        public ExperienceAward Leveling => null!;

        public ServerExperienceRates ExperienceRates => default;

        public IOutlawRules OutlawRules => null!;

        public DropCatalog DropCatalog => null!;

        public IDropRateSource DropRates => null!;

        public IKillMoney KillMoney => null!;

        public IMoneyDistribution MoneyDistribution => null!;

        public IQuestItemMatcher QuestItemMatcher => null!;

        public SelfDefenseRegister<Player> SelfDefense => null!;

        public IPartyManager PartyManager => null!;

        public DuelRoomManager DuelRoomManager => null!;

        public ITradeSaver TradeSaver => null!;

        public IPlayerRestrictions Restrictions => null!;

        public IItemStatSettings ItemStatSettings => null!;

        public ItemPrices ItemPrices => null!;

        public ICastleSiegeTaxProvider CastleSiegeTaxes => null!;

        public IRateTuning RateTuning => null!;

        public ICharacterRules CharacterRules => null!;

        public IWarpRules WarpRules => null!;

        public ILoginRules LoginRules => null!;

        public OfflinePlayerManager OfflinePlayerManager => null!;

        public ISharedCoins SharedCoins => null!;

        public ISkillRules SkillRules => null!;

        public IGuildRules GuildRules => null!;

        public IQuestRules QuestRules => null!;

        public IMiniGameRules MiniGameRules => null!;

        public IMiniGameManager MiniGames => null!;

        public IChatRules ChatRules => null!;

        public IDuelRules DuelRules => null!;

        public ValueTask<IReadOnlyList<Player>> GetPlayersAsync() => new([]);

        public ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition) => new((GameMap?)null);

        public ValueTask<GameMap?> GetMapForPlaceAsync(GameMapDefinition definition) => new((GameMap?)null);
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = utcNow;

        public Task Delay(TimeSpan delay, System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;

        public long GetTimestamp() => 0;
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public static EmptyServiceProvider Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
