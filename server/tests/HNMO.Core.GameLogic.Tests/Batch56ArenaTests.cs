// <copyright file="Batch56ArenaTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Arena idempotency, equal guild teams, neutral draws, per-account ledger, durable shop purchases, and lock-free ranking reads.</summary>
[TestFixture]
internal sealed class Batch56ArenaTests : GameContextTestBase
{
    [Test]
    public async Task FinishedMatchRecordedOnceEvenAfterFailedWriteAndRestartAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new TestJsonStateStore();
        var service = new ArenaBattleService(store, "arena-retry.json");
        var rules = new ArenaTeamRulesPlugIn(service);

        var p1 = await this.EnterArenaPlayerAsync(arena, "RetryA").ConfigureAwait(false);
        var p2 = await this.EnterArenaPlayerAsync(arena, "RetryB").ConfigureAwait(false);
        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out _, out _), Is.True);
        Assert.That(service.JoinQueue(p2, ArenaMode.Duel1v1, out _, out var match), Is.True);

        // Fail the first write when the match completes.
        store.FailNextUpdate = true;
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(match!.State, Is.EqualTo(ArenaMatchState.Finished));
            Assert.That(service.PendingResultCount, Is.EqualTo(1));
            Assert.That(service.RankingStore.GetEntry("RetryA").Wins, Is.Zero);
            Assert.That(service.RankingStore.GetPoints("RetryA"), Is.Zero);
        });

        // Recover and flush pending result -> recorded once.
        store.FailNextUpdate = false;
        Assert.That(service.FlushPendingResults(), Is.EqualTo(1));
        Assert.That(service.PendingResultCount, Is.Zero);

        var entryA = service.RankingStore.GetEntry("RetryA");
        var entryB = service.RankingStore.GetEntry("RetryB");
        Assert.Multiple(() =>
        {
            Assert.That(entryA.Wins, Is.EqualTo(1));
            Assert.That(entryA.Points, Is.EqualTo(25));
            Assert.That(entryB.Losses, Is.EqualTo(1));
            Assert.That(entryB.Points, Is.EqualTo(5));
        });

        // Simulate restart with a fresh ArenaRankingStore over the same persisted state and replay same match.
        var restarted = new ArenaRankingStore(store, "arena-retry.json");
        Assert.That(restarted.TryRecordMatchResult(match!, arena.Clock.UtcNow), Is.False);
        restarted.RecordMatchResult(match!, arena.Clock.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(restarted.GetEntry("RetryA").Wins, Is.EqualTo(1));
            Assert.That(restarted.GetEntry("RetryA").Points, Is.EqualTo(25));
            Assert.That(restarted.GetEntry("RetryA").Rating, Is.EqualTo(entryA.Rating));
            Assert.That(restarted.GetEntry("RetryB").Losses, Is.EqualTo(1));
            Assert.That(restarted.GetEntry("RetryB").Points, Is.EqualTo(5));
            Assert.That(restarted.GetLedger("RetryA"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task GuildWarStartsOnlyWithEqualTeamsAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new TestJsonStateStore();
        var service = new ArenaBattleService(store, "arena-equal-gw.json")
        {
            GuildWarMinPerGuild = 1,
            GuildWarMaxPerGuild = 5,
        };

        var g1a = await this.EnterArenaPlayerAsync(arena, "G1A", guildId: 10).ConfigureAwait(false);
        var g1b = await this.EnterArenaPlayerAsync(arena, "G1B", guildId: 10).ConfigureAwait(false);
        var g2a = await this.EnterArenaPlayerAsync(arena, "G2A", guildId: 20).ConfigureAwait(false);
        var g2b = await this.EnterArenaPlayerAsync(arena, "G2B", guildId: 20).ConfigureAwait(false);

        // 2 vs 1 must NOT start.
        Assert.That(service.JoinQueue(g1a, ArenaMode.GuildWar, out _, out var m1), Is.True);
        Assert.That(service.JoinQueue(g1b, ArenaMode.GuildWar, out _, out var m2), Is.True);
        Assert.That(service.JoinQueue(g2a, ArenaMode.GuildWar, out _, out var m3), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(m1, Is.Null);
            Assert.That(m2, Is.Null);
            Assert.That(m3, Is.Null);
            Assert.That(service.GetActiveMatches(), Is.Empty);
        });

        // 2 vs 2 starts cleanly.
        Assert.That(service.JoinQueue(g2b, ArenaMode.GuildWar, out _, out var matched), Is.True);
        Assert.That(matched, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(matched!.Participants.Count(p => p.Team == ArenaTeam.TeamA), Is.EqualTo(2));
            Assert.That(matched.Participants.Count(p => p.Team == ArenaTeam.TeamB), Is.EqualTo(2));
        });

        // 6 vs 5 with max 5 per guild starts equal 5v5.
        ArenaMatch? cappedMatch = null;
        for (var i = 0; i < 6; i++)
        {
            var p = await this.EnterArenaPlayerAsync(arena, $"G3_{i}", guildId: 30).ConfigureAwait(false);
            Assert.That(service.JoinQueue(p, ArenaMode.GuildWar, out _, out var started), Is.True);
            Assert.That(started, Is.Null);
        }

        for (var i = 0; i < 5; i++)
        {
            var p = await this.EnterArenaPlayerAsync(arena, $"G4_{i}", guildId: 40).ConfigureAwait(false);
            Assert.That(service.JoinQueue(p, ArenaMode.GuildWar, out _, out var started), Is.True);
            if (started is not null)
            {
                cappedMatch = started;
            }
        }

        Assert.That(cappedMatch, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(cappedMatch!.Participants.Count(p => p.Team == ArenaTeam.TeamA), Is.EqualTo(5));
            Assert.That(cappedMatch.Participants.Count(p => p.Team == ArenaTeam.TeamB), Is.EqualTo(5));
        });
    }

    [Test]
    public async Task DrawIsNeutralForBothPlayersAndGuildsAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new TestJsonStateStore();
        var ranking = new ArenaRankingStore(store, "arena-draw.json");

        var g1 = await this.EnterArenaPlayerAsync(arena, "DrawA", guildId: 101).ConfigureAwait(false);
        var g2 = await this.EnterArenaPlayerAsync(arena, "DrawB", guildId: 202).ConfigureAwait(false);
        var match = new ArenaMatch(
            ArenaMode.GuildWar,
            [new ArenaParticipant(g1, ArenaTeam.TeamA), new ArenaParticipant(g2, ArenaTeam.TeamB)],
            arena.Clock.UtcNow,
            killTarget: 5);

        Assert.That(match.RegisterKill(g2, g1, arena.Clock.UtcNow), Is.False);
        Assert.That(match.RegisterKill(g1, g2, arena.Clock.UtcNow), Is.False);
        match.FinishByTime(arena.Clock.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(match.State, Is.EqualTo(ArenaMatchState.Finished));
            Assert.That(match.WinningTeam, Is.EqualTo(ArenaTeam.None));
            Assert.That(match.IsDraw, Is.True);
        });

        Assert.That(ranking.TryRecordMatchResult(match, arena.Clock.UtcNow), Is.True);
        Assert.That(ranking.TryRecordMatchResult(match, arena.Clock.UtcNow), Is.False);

        var entryA = ranking.GetEntry("DrawA");
        var entryB = ranking.GetEntry("DrawB");
        Assert.Multiple(() =>
        {
            Assert.That(entryA.Rating, Is.EqualTo(ArenaRankingEntry.DefaultRating));
            Assert.That(entryB.Rating, Is.EqualTo(ArenaRankingEntry.DefaultRating));
            Assert.That(entryA.Wins, Is.Zero);
            Assert.That(entryA.Losses, Is.Zero);
            Assert.That(entryB.Wins, Is.Zero);
            Assert.That(entryB.Losses, Is.Zero);
            Assert.That(entryA.Points, Is.Zero);
            Assert.That(entryB.Points, Is.Zero);
            Assert.That(entryA.Kills, Is.EqualTo(1));
            Assert.That(entryA.Deaths, Is.EqualTo(1));
            Assert.That(entryB.Kills, Is.EqualTo(1));
            Assert.That(entryB.Deaths, Is.EqualTo(1));
            Assert.That(ranking.GetTopGuilds(), Is.Empty);
        });
    }

    [Test]
    public void QuietPlayerLedgerIsRetainedPerAccountLimit()
    {
        var store = new TestJsonStateStore();
        var ranking = new ArenaRankingStore(store, "arena-ledger.json")
        {
            MaxLedgerEntriesPerAccount = 5,
        };
        var baseTime = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

        ranking.AddPoints("Quiet", "Quiet", 10, "quiet_1", ArenaMode.Duel1v1, "qm1", baseTime);
        ranking.AddPoints("Quiet", "Quiet", 20, "quiet_2", ArenaMode.Duel1v1, "qm2", baseTime.AddMinutes(1));

        for (var i = 0; i < 25; i++)
        {
            ranking.AddPoints("Active", "Active", 5, $"active_{i}", ArenaMode.Duel1v1, $"am{i}", baseTime.AddMinutes(10 + i));
        }

        var quietLedger = ranking.GetLedger("Quiet", 20);
        var activeLedger = ranking.GetLedger("Active", 20);
        Assert.Multiple(() =>
        {
            Assert.That(quietLedger.Select(e => e.Reason), Is.EqualTo(new[] { "quiet_2", "quiet_1" }));
            Assert.That(activeLedger, Has.Count.EqualTo(5));
            Assert.That(activeLedger[0].Reason, Is.EqualTo("active_24"));
            Assert.That(activeLedger[^1].Reason, Is.EqualTo("active_20"));
        });
    }

    [Test]
    public async Task ArenaShopDurableReservationHandlesSaveFailureAndStopRecoveryAsync()
    {
        var proxy = System.Reflection.DispatchProxy.Create<HNMO.Persistence.IPersistenceContextProvider, Actions.FailingProvider>();
        var saves = (Actions.FailingProvider)(object)proxy;
        saves.Inner = this.World.PersistenceContextProvider;
        saves.Root = saves;
        this.World.PersistenceContextProvider = proxy;

        var home = this.Create(realm: RealmKind.SeasonSix);
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);

        var store = new TestJsonStateStore();
        var ranking = new ArenaRankingStore(store, "arena-shop-durable.json");
        ranking.AddPoints("Buyer", "Buyer", 200, "seed", ArenaMode.Duel1v1, "m0", home.Clock.UtcNow);

        var shop = new ArenaShopPlugIn();
        var views = new PlayerViews();
        var player = new Player(home, views);
        await this.EnterAsync(player, "Buyer").ConfigureAwait(false);
        player.Account!.LoginName = "Buyer";
        views.TakeLog();

        // Case A: Save returns false -> item rolled back, points refunded immediately.
        saves.IsFailing = true;
        var (okFail, errFail) = await shop.BuyWithStoreAsync(player, "bless", ranking).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okFail, Is.False);
            Assert.That(errFail, Is.EqualTo("saveFailed"));
            Assert.That(player.Inventory!.Items, Is.Empty);
            Assert.That(ranking.GetPoints("Buyer"), Is.EqualTo(200));
            Assert.That(store.Read<ArenaRankingState>("arena-shop-durable.json", ArenaRankingStore.SectionKey)!.PendingPurchases, Is.Empty);
            Assert.That(views.TakeLog().Any(x => x.Contains("refunded", StringComparison.OrdinalIgnoreCase)), Is.True);
        });

        // Case B1: Exception thrown inside context save produces an unknown outcome -> holds pending record for recovery refund.
        saves.IsFailing = false;
        saves.Saving = () => throw new InvalidOperationException("simulated save error");
        var (okCrash, errCrash) = await shop.BuyWithStoreAsync(player, "bless", ranking).ConfigureAwait(false);
        saves.Saving = null;

        var pendingAfterCrash = store.Read<ArenaRankingState>("arena-shop-durable.json", ArenaRankingStore.SectionKey)!.PendingPurchases;
        Assert.Multiple(() =>
        {
            Assert.That(okCrash, Is.False);
            Assert.That(errCrash, Is.EqualTo("savePending"));
            Assert.That(ranking.GetPoints("Buyer"), Is.EqualTo(150));
            Assert.That(pendingAfterCrash, Has.Count.EqualTo(1));
        });
        ranking.RefundPendingPurchase(pendingAfterCrash[0].ReferenceId, home.Clock.UtcNow);

        // Case B2: Process stop between reservation and completion leaves a durable pending record recovered once after restart.
        Assert.That(ranking.TryReservePurchase("Buyer", 50, "bless", home.Clock.UtcNow, out var crashedRef), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(crashedRef, Is.Not.Empty);
            Assert.That(ranking.GetPoints("Buyer"), Is.EqualTo(150));
            Assert.That(store.Read<ArenaRankingState>("arena-shop-durable.json", ArenaRankingStore.SectionKey)!.PendingPurchases, Has.Count.EqualTo(1));
        });

        // Simulate restart: new ArenaRankingStore recovers pending purchase once; repeating is a no-op.
        var restarted = new ArenaRankingStore(store, "arena-shop-durable.json");
        Assert.Multiple(() =>
        {
            Assert.That(restarted.RefundPendingPurchasesForLogin("Buyer", home.Clock.UtcNow), Is.EqualTo(1));
            Assert.That(restarted.GetPoints("Buyer"), Is.EqualTo(200));
            Assert.That(restarted.RefundPendingPurchasesForLogin("Buyer", home.Clock.UtcNow), Is.Zero);
            Assert.That(restarted.RefundPendingPurchase(crashedRef, home.Clock.UtcNow), Is.False);
            Assert.That(restarted.GetPoints("Buyer"), Is.EqualTo(200));
        });

        // Case C: After reconnecting, a successful save completes and removes the pending record.
        var reconnectedViews = new PlayerViews();
        var reconnected = new Player(home, reconnectedViews);
        await this.EnterAsync(reconnected, "Buyer").ConfigureAwait(false);
        reconnected.Account!.LoginName = "Buyer";
        var (okGood, errGood) = await shop.BuyWithStoreAsync(reconnected, "bless", restarted).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okGood, Is.True, errGood);
            Assert.That(reconnected.Inventory!.Items, Has.Count.EqualTo(1));
            Assert.That(restarted.GetPoints("Buyer"), Is.EqualTo(150));
            Assert.That(store.Read<ArenaRankingState>("arena-shop-durable.json", ArenaRankingStore.SectionKey)!.PendingPurchases, Is.Empty);
        });
        this.World.Logger.Errors.Clear();
    }

    [Test]
    public async Task ReadingRankingDoesNotBlockMatchmakingAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new TestJsonStateStore();
        var service = new ArenaBattleService(store, "arena-nonblock.json");

        // Warm snapshot before stalling backing reads.
        service.RankingStore.AddPoints("Seed", "Seed", 10, "seed", ArenaMode.Duel1v1, "ms", arena.Clock.UtcNow);
        _ = service.RankingStore.GetTopPlayers();

        using var blockReads = new ManualResetEventSlim(false);
        store.ReadGate = blockReads;

        var players = new List<Player>();
        for (var i = 0; i < 10; i++)
        {
            players.Add(await this.EnterArenaPlayerAsync(arena, $"Fast_{i}").ConfigureAwait(false));
        }

        // Neither reading rankings nor matching 10 players into 5v5 calls back into the blocked store.Read.
        var topTask = Task.Run(() => service.RankingStore.GetTopPlayers(10));
        var matchTask = Task.Run(() =>
        {
            ArenaMatch? matched = null;
            foreach (var p in players)
            {
                Assert.That(service.JoinQueue(p, ArenaMode.Team5v5, out _, out var started), Is.True);
                if (started is not null)
                {
                    matched = started;
                }
            }

            return matched;
        });

        Assert.That(Task.WaitAll([topTask, matchTask], TimeSpan.FromSeconds(3)), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(topTask.Result, Has.Count.EqualTo(1));
            Assert.That(matchTask.Result, Is.Not.Null);
            Assert.That(matchTask.Result!.Participants, Has.Count.EqualTo(10));
        });

        blockReads.Set();
    }

    private async Task<Player> EnterArenaPlayerAsync(GameContext context, string name, uint guildId = 0)
    {
        var player = new Player(context, new PlayerViews());
        await this.EnterAsync(player, name).ConfigureAwait(false);
        player.Account!.LoginName = name;
        if (guildId > 0)
        {
            player.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.NormalMember);
        }

        return player;
    }

    private sealed class TestJsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public bool FailNextUpdate { get; set; }

        public ManualResetEventSlim? ReadGate { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            this.ReadGate?.Wait();
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            if (this.FailNextUpdate)
            {
                throw new IOException("simulated transient write failure");
            }

            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = update(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }
}
