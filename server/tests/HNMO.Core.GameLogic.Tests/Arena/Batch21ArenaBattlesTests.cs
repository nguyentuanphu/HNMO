// <copyright file="Batch21ArenaBattlesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Arena;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Arena Realm battle engine (1v1, 5v5, Battle Royale, Guild War), ArenaTeamRulesPlugIn callbacks, persistence, and shop.</summary>
[TestFixture]
internal sealed class Batch21ArenaBattlesTests : GameContextTestBase
{
    /// <summary>Verifies 1v1 duel lifecycle, combat restrictions, kill target scoring, Elo update, Honor Points, and ledger.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Duel1v1LifecycleAwardsEloAndPointsAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new JsonStateStore();
        var service = new ArenaBattleService(store, "arena-1v1.json");
        var rules = new ArenaTeamRulesPlugIn(service);

        var p1 = await this.EnterArenaPlayerAsync(arena, "DuelA").ConfigureAwait(false);
        var p2 = await this.EnterArenaPlayerAsync(arena, "DuelB").ConfigureAwait(false);

        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out var err1, out var started1), Is.True, err1);
        Assert.That(started1, Is.Null);
        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out var dupErr, out _), Is.False);
        Assert.That(dupErr, Is.EqualTo("already_queued"));

        Assert.That(service.JoinQueue(p2, ArenaMode.Duel1v1, out var err2, out var match), Is.True, err2);
        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Mode, Is.EqualTo(ArenaMode.Duel1v1));
        Assert.That(match.State, Is.EqualTo(ArenaMatchState.Active));

        // Self-attack blocked, opponent allowed via ArenaTeamRulesPlugIn callback.
        var selfArgs = new PlayerAttackingArgs(p1, p1);
        rules.PlayerAttacking(selfArgs);
        Assert.That(selfArgs.Cancel, Is.True);

        var oppArgs = new PlayerAttackingArgs(p1, p2);
        rules.PlayerAttacking(oppArgs);
        Assert.That(oppArgs.Cancel, Is.False);

        // Score 3 kills via ArenaTeamRulesPlugIn.AttackableGotKilledAsync.
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        Assert.That(match.TeamAScore, Is.EqualTo(1));
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        Assert.That(match.TeamAScore, Is.EqualTo(2));
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);

        Assert.That(match.State, Is.EqualTo(ArenaMatchState.Finished));
        Assert.That(match.WinningTeam, Is.EqualTo(ArenaTeam.TeamA));
        Assert.That(service.GetActiveMatch(p1), Is.Null);
        Assert.That(service.GetActiveMatch(p2), Is.Null);

        var entryA = service.RankingStore.GetEntry("DuelA");
        var entryB = service.RankingStore.GetEntry("DuelB");
        Assert.That(entryA.Wins, Is.EqualTo(1));
        Assert.That(entryA.Kills, Is.EqualTo(3));
        Assert.That(entryA.Points, Is.EqualTo(25));
        Assert.That(entryA.Rating, Is.GreaterThan(ArenaRankingEntry.DefaultRating));

        Assert.That(entryB.Losses, Is.EqualTo(1));
        Assert.That(entryB.Deaths, Is.EqualTo(3));
        Assert.That(entryB.Points, Is.EqualTo(5));
        Assert.That(entryB.Rating, Is.LessThan(ArenaRankingEntry.DefaultRating));

        Assert.That(service.RankingStore.GetLedger("DuelA"), Has.Count.EqualTo(1));
    }

    /// <summary>Verifies 5v5 balanced team draft, friendly-fire protection, team spawn gate selection, and match scoring.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Team5v5BalancesTeamsBlocksFriendlyFireAndSelectsGatesAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new JsonStateStore();
        var gateA = new ExitGate { Map = this.World.FirstMap.Definition, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var gateB = new ExitGate { Map = this.World.FirstMap.Definition, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90 };
        var service = new ArenaBattleService(store, "arena-5v5.json")
        {
            TeamSpawnGate = team => team == ArenaTeam.TeamA ? gateA : gateB,
        };
        var rules = new ArenaTeamRulesPlugIn(service);

        var players = new List<Player>();
        ArenaMatch? match = null;
        for (var i = 0; i < 10; i++)
        {
            var p = await this.EnterArenaPlayerAsync(arena, $"T5_{i}").ConfigureAwait(false);
            players.Add(p);
            service.RankingStore.AddPoints($"T5_{i}", $"T5_{i}", 1, "seed", ArenaMode.None, string.Empty, arena.Clock.UtcNow);
            Assert.That(service.JoinQueue(p, ArenaMode.Team5v5, out var err, out var started), Is.True, err);
            if (started is not null)
            {
                match = started;
            }
        }

        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Participants.Count(x => x.Team == ArenaTeam.TeamA), Is.EqualTo(5));
        Assert.That(match.Participants.Count(x => x.Team == ArenaTeam.TeamB), Is.EqualTo(5));

        var allyA1 = match.Participants.First(x => x.Team == ArenaTeam.TeamA).Player;
        var allyA2 = match.Participants.Last(x => x.Team == ArenaTeam.TeamA).Player;
        var enemyB1 = match.Participants.First(x => x.Team == ArenaTeam.TeamB).Player;

        // Friendly fire blocked; enemy allowed.
        var ffArgs = new PlayerAttackingArgs(allyA1, allyA2);
        rules.PlayerAttacking(ffArgs);
        Assert.That(ffArgs.Cancel, Is.True);

        var enemyArgs = new PlayerAttackingArgs(allyA1, enemyB1);
        rules.PlayerAttacking(enemyArgs);
        Assert.That(enemyArgs.Cancel, Is.False);

        // Respawn gate callback selects team-specific gate.
        var spawnA = new SpawnGateSelectionArgs();
        await rules.SelectSpawnGateAsync(allyA1, spawnA).ConfigureAwait(false);
        Assert.That(spawnA.Gate, Is.SameAs(gateA));

        var spawnB = new SpawnGateSelectionArgs();
        await rules.SelectSpawnGateAsync(enemyB1, spawnB).ConfigureAwait(false);
        Assert.That(spawnB.Gate, Is.SameAs(gateB));

        // Scoring 15 kills finishes 5v5 and grants Team A winner points (+40).
        for (var k = 0; k < 15; k++)
        {
            await rules.AttackableGotKilledAsync(enemyB1, allyA1).ConfigureAwait(false);
        }

        Assert.That(match.State, Is.EqualTo(ArenaMatchState.Finished));
        Assert.That(match.WinningTeam, Is.EqualTo(ArenaTeam.TeamA));
        Assert.That(service.RankingStore.GetPoints(allyA1.Account!.LoginName), Is.EqualTo(41));
        Assert.That(service.RankingStore.GetPoints(enemyB1.Account!.LoginName), Is.EqualTo(11));
    }

    /// <summary>Verifies Battle Royale free-for-all combat, elimination locking, and last-player-standing victory.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BattleRoyaleEliminatesPlayersUntilLastStandingAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new JsonStateStore();
        var service = new ArenaBattleService(store, "arena-br.json") { BattleRoyaleMinPlayers = 3 };
        var rules = new ArenaTeamRulesPlugIn(service);

        var p1 = await this.EnterArenaPlayerAsync(arena, "Roy1").ConfigureAwait(false);
        p1.Account!.LoginName = "roy_secret_login";
        var p2 = await this.EnterArenaPlayerAsync(arena, "Roy2").ConfigureAwait(false);
        var p3 = await this.EnterArenaPlayerAsync(arena, "Roy3").ConfigureAwait(false);

        Assert.That(service.JoinQueue(p1, ArenaMode.BattleRoyale, out _, out _), Is.True);
        Assert.That(service.JoinQueue(p2, ArenaMode.BattleRoyale, out _, out _), Is.True);
        Assert.That(service.JoinQueue(p3, ArenaMode.BattleRoyale, out _, out var match), Is.True);
        Assert.That(match, Is.Not.Null);
        Assert.That(match!.Mode, Is.EqualTo(ArenaMode.BattleRoyale));

        // FFA allows any live pair.
        var attackArgs = new PlayerAttackingArgs(p1, p2);
        rules.PlayerAttacking(attackArgs);
        Assert.That(attackArgs.Cancel, Is.False);

        // Eliminate p2; eliminated player cannot attack p3.
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        Assert.That(match.State, Is.EqualTo(ArenaMatchState.Active));
        var deadAttack = new PlayerAttackingArgs(p2, p3);
        rules.PlayerAttacking(deadAttack);
        Assert.That(deadAttack.Cancel, Is.True);

        // Eliminate p3; p1 wins Battle Royale (+60 pts).
        await rules.AttackableGotKilledAsync(p3, p1).ConfigureAwait(false);
        Assert.That(match.State, Is.EqualTo(ArenaMatchState.Finished));
        Assert.That(match.WinnerLogin, Is.EqualTo("roy_secret_login"));
        Assert.That(match.WinnerCharacterName, Is.EqualTo("Roy1"));
        Assert.That(service.RankingStore.GetPoints("roy_secret_login"), Is.EqualTo(60));
        Assert.That(service.RankingStore.GetPoints("Roy2"), Is.EqualTo(10));
    }

    /// <summary>Verifies Guild War guild requirement, same-guild protection, scoring, and guild rating updates.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildWarRequiresGuildBlocksAlliesAndUpdatesGuildRatingsAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new JsonStateStore();
        var service = new ArenaBattleService(store, "arena-gw.json") { GuildWarMinPerGuild = 2 };
        var rules = new ArenaTeamRulesPlugIn(service);

        var solo = await this.EnterArenaPlayerAsync(arena, "NoGuild").ConfigureAwait(false);
        Assert.That(service.JoinQueue(solo, ArenaMode.GuildWar, out var noGuildErr, out _), Is.False);
        Assert.That(noGuildErr, Is.EqualTo("no_guild"));

        var g1a = await this.EnterArenaPlayerAsync(arena, "G1A", guildId: 10).ConfigureAwait(false);
        var g1b = await this.EnterArenaPlayerAsync(arena, "G1B", guildId: 10).ConfigureAwait(false);
        var g2a = await this.EnterArenaPlayerAsync(arena, "G2A", guildId: 20).ConfigureAwait(false);
        var g2b = await this.EnterArenaPlayerAsync(arena, "G2B", guildId: 20).ConfigureAwait(false);

        Assert.That(service.JoinQueue(g1a, ArenaMode.GuildWar, out _, out _), Is.True);
        Assert.That(service.JoinQueue(g1b, ArenaMode.GuildWar, out _, out _), Is.True);
        var signups = service.GetGuildWarSignups();
        Assert.That(signups, Has.Count.EqualTo(1));
        Assert.That(signups[0], Is.EqualTo((10u, 2)));
        Assert.That(service.JoinQueue(g2a, ArenaMode.GuildWar, out _, out _), Is.True);
        Assert.That(service.JoinQueue(g2b, ArenaMode.GuildWar, out _, out var match), Is.True);
        Assert.That(match, Is.Not.Null);

        // Same guild blocked; opposing guild allowed.
        var allyArgs = new PlayerAttackingArgs(g1a, g1b);
        rules.PlayerAttacking(allyArgs);
        Assert.That(allyArgs.Cancel, Is.True);

        var foeArgs = new PlayerAttackingArgs(g1a, g2a);
        rules.PlayerAttacking(foeArgs);
        Assert.That(foeArgs.Cancel, Is.False);

        for (var i = 0; i < 20; i++)
        {
            await rules.AttackableGotKilledAsync(g2a, g1a).ConfigureAwait(false);
        }

        Assert.That(match!.State, Is.EqualTo(ArenaMatchState.Finished));
        Assert.That(match.WinningTeam, Is.EqualTo(ArenaTeam.TeamA));

        var guilds = service.RankingStore.GetTopGuilds();
        Assert.That(guilds, Has.Count.EqualTo(2));
        Assert.That(guilds[0].GuildId, Is.EqualTo(10u));
        Assert.That(guilds[0].Wins, Is.EqualTo(1));
        Assert.That(guilds[0].Rating, Is.GreaterThan(ArenaRankingEntry.DefaultRating));
        Assert.That(guilds[1].GuildId, Is.EqualTo(20u));
        Assert.That(guilds[1].Losses, Is.EqualTo(1));
    }

    /// <summary>Verifies queue leave, disconnect forfeit cleanup, wrong-realm refusal, and non-Arena callback isolation.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectForfeitAndRealmGuardsWorkAsync()
    {
        var home = this.Create(realm: RealmKind.SeasonSix);
        var arena = this.Create(realm: RealmKind.Arena);
        var store = new JsonStateStore();
        var service = new ArenaBattleService(store, "arena-misc.json");
        var rules = new ArenaTeamRulesPlugIn(service);

        var homePlayer = await this.EnterArenaPlayerAsync(home, "HomeP").ConfigureAwait(false);
        Assert.That(service.JoinQueue(homePlayer, ArenaMode.Duel1v1, out var realmErr, out _), Is.False);
        Assert.That(realmErr, Is.EqualTo("wrong_realm"));

        var p1 = await this.EnterArenaPlayerAsync(arena, "DiscA").ConfigureAwait(false);
        var p2 = await this.EnterArenaPlayerAsync(arena, "DiscB").ConfigureAwait(false);

        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out _, out _), Is.True);
        Assert.That(service.LeaveQueue(p1), Is.True);
        Assert.That(service.GetQueuedMode(p1), Is.EqualTo(ArenaMode.None));

        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out _, out _), Is.True);
        Assert.That(service.JoinQueue(p2, ArenaMode.Duel1v1, out _, out var match), Is.True);
        Assert.That(match, Is.Not.Null);

        await service.HandlePlayerDisconnectedAsync(p2).ConfigureAwait(false);
        Assert.That(match!.State, Is.EqualTo(ArenaMatchState.Finished));
        Assert.That(match.WinningTeam, Is.EqualTo(ArenaTeam.TeamA));
        Assert.That(service.RankingStore.GetPoints("DiscA"), Is.EqualTo(25));
        Assert.That(service.RankingStore.GetPoints("DiscB"), Is.Zero);

        // Non-Arena realm ignores callbacks completely.
        var homeAttack = new PlayerAttackingArgs(homePlayer, homePlayer);
        rules.PlayerAttacking(homeAttack);
        Assert.That(homeAttack.Cancel, Is.False);
    }

    /// <summary>Verifies JSON reload preserves ratings, points, guild rankings, ledger, and unknown extension data.</summary>
    [Test]
    public void RankingStorePersistsAcrossReloadAndPreservesExtensionData()
    {
        var store = new JsonStateStore();
        store.WriteRaw(
            "reload.json",
            ArenaRankingStore.SectionKey,
            """{"rankings":{"Hero":{"loginName":"Hero","characterName":"Hero","rating":1250,"points":180,"wins":5,"losses":1,"kills":15,"deaths":3,"futureField":"keep"}},"guildRankings":{},"ledger":[],"futureRoot":42}""");

        var rankingStore = new ArenaRankingStore(store, "reload.json");
        var entry = rankingStore.GetEntry("Hero");
        Assert.That(entry.Rating, Is.EqualTo(1250));
        Assert.That(entry.Points, Is.EqualTo(180));
        Assert.That(rankingStore.TrySpendPoints("Hero", 50, "test"), Is.True);
        Assert.That(rankingStore.GetPoints("Hero"), Is.EqualTo(130));

        var raw = store.ReadRaw("reload.json", ArenaRankingStore.SectionKey);
        using var doc = JsonDocument.Parse(raw);
        Assert.That(doc.RootElement.GetProperty("futureRoot").GetInt32(), Is.EqualTo(42));
        Assert.That(doc.RootElement.GetProperty("rankings").GetProperty("Hero").GetProperty("futureField").GetString(), Is.EqualTo("keep"));
    }

    /// <summary>Verifies ArenaShopPlugIn.BuyWithStoreAsync spends points on home realms and is disabled inside Arena.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaShopBuyWithStoreWorksOnHomeAndRefusesOnArenaAsync()
    {
        var home = this.Create(realm: RealmKind.SeasonSix);
        var arena = this.Create(realm: RealmKind.Arena);
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);

        var store = new JsonStateStore();
        var rankingStore = new ArenaRankingStore(store, "shop-arena.json");
        rankingStore.AddPoints("Buyer", "Buyer", 100, "win", ArenaMode.Duel1v1, "m1", home.Clock.UtcNow);

        var shop = new ArenaShopPlugIn();
        var arenaPlayer = await this.EnterArenaPlayerAsync(arena, "Buyer").ConfigureAwait(false);
        var (arenaOk, arenaErr) = await shop.BuyWithStoreAsync(arenaPlayer, "bless", rankingStore).ConfigureAwait(false);
        Assert.That(arenaOk, Is.False);
        Assert.That(arenaErr, Is.EqualTo("disabled"));
        Assert.That(rankingStore.GetPoints("Buyer"), Is.EqualTo(100));

        var homePlayer = await this.EnterArenaPlayerAsync(home, "Buyer").ConfigureAwait(false);
        var (homeOk, homeErr) = await shop.BuyWithStoreAsync(homePlayer, "bless", rankingStore).ConfigureAwait(false);
        Assert.That(homeOk, Is.True, homeErr);
        Assert.That(rankingStore.GetPoints("Buyer"), Is.EqualTo(50));
        Assert.That(homePlayer.Inventory!.Items.Count(), Is.EqualTo(1));
    }

    /// <summary>Verifies legacy Arena shop JSON with Price/Level and no Key deserializes and buys cleanly by index with level clamping.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Batch38LegacyShopConfigDeserializesPriceLevelWithoutKeyAsync()
    {
        var home = this.Create(realm: RealmKind.SeasonSix);
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 3, Durability = 20, IsActive = true };
        this.World.Configuration.Items.Add(swordDef);

        var legacyJson = """{"Items":[{"Group":0,"Number":1,"Price":75,"Level":9},{"Group":0,"Number":1,"Price":60,"Level":22}]}""";
        var cfg = JsonSerializer.Deserialize<ArenaShopConfiguration>(legacyJson)!;
        Assert.That(cfg.Items, Has.Count.EqualTo(2));
        Assert.That(cfg.Items[0].Key, Is.Empty);
        Assert.That(cfg.Items[0].EffectivePrice, Is.EqualTo(75));
        Assert.That(cfg.Items[0].Level, Is.EqualTo(9));
        Assert.That(cfg.Items[1].EffectivePrice, Is.EqualTo(60));

        // Explicit PricePoints wins over legacy Price regardless of JSON property order,
        // and both PricePoints and Price are emitted on serialize for 1.0.9 rollback compatibility.
        var priceOnly = JsonSerializer.Deserialize<ArenaShopItem>("""{"Price":500}""")!;
        var legacyFirstZero = JsonSerializer.Deserialize<ArenaShopItem>("""{"Price":500,"PricePoints":0}""")!;
        var zeroFirstLegacy = JsonSerializer.Deserialize<ArenaShopItem>("""{"PricePoints":0,"Price":500}""")!;
        var pointsFirstWin = JsonSerializer.Deserialize<ArenaShopItem>("""{"PricePoints":300,"Price":500}""")!;
        var legacyFirstWin = JsonSerializer.Deserialize<ArenaShopItem>("""{"Price":500,"PricePoints":300}""")!;
        var nullPrice = JsonSerializer.Deserialize<ArenaShopItem>("""{"PricePoints":250,"Price":null}""")!;
        var savedJson = JsonSerializer.Serialize(priceOnly);
        var pointsOnlyJson = JsonSerializer.Serialize(new ArenaShopItem { Key = "bless", Group = 14, Number = 13, PricePoints = 400 });
        var reloaded = JsonSerializer.Deserialize<ArenaShopItem>(savedJson)!;

        Assert.Multiple(() =>
        {
            Assert.That(priceOnly.PricePoints, Is.EqualTo(500));
            Assert.That(legacyFirstZero.PricePoints, Is.EqualTo(500));
            Assert.That(zeroFirstLegacy.PricePoints, Is.EqualTo(500));
            Assert.That(pointsFirstWin.PricePoints, Is.EqualTo(300));
            Assert.That(legacyFirstWin.PricePoints, Is.EqualTo(300));
            Assert.That(nullPrice.PricePoints, Is.EqualTo(250));
            Assert.That(savedJson, Does.Contain("\"PricePoints\":500"));
            Assert.That(savedJson, Does.Contain("\"Price\":500"));
            Assert.That(pointsOnlyJson, Does.Contain("\"PricePoints\":400"));
            Assert.That(pointsOnlyJson, Does.Contain("\"Price\":400"));
            Assert.That(reloaded.PricePoints, Is.EqualTo(500));
            Assert.That(reloaded.EffectivePrice, Is.EqualTo(500));
        });

        var store = new JsonStateStore();
        var rankingStore = new ArenaRankingStore(store, "shop-legacy.json");
        rankingStore.AddPoints("LegacyBuyer", "LegacyBuyer", 200, "win", ArenaMode.Duel1v1, "m1", home.Clock.UtcNow);

        var shop = new ArenaShopPlugIn { Configuration = cfg };
        var homePlayer = await this.EnterArenaPlayerAsync(home, "LegacyBuyer").ConfigureAwait(false);

        // Empty key must NOT match keyless items via BuyAsync.
        var (emptyOk, emptyErr) = await shop.BuyWithStoreAsync(homePlayer, string.Empty, rankingStore).ConfigureAwait(false);
        Assert.That(emptyOk, Is.False);
        Assert.That(emptyErr, Is.EqualTo("unknownItem"));

        // Index 0 deducts 75 and grants Level 9 item.
        var (ok0, err0) = await shop.BuyByIndexWithStoreAsync(homePlayer, 0, rankingStore).ConfigureAwait(false);
        Assert.That(ok0, Is.True, err0);
        Assert.That(rankingStore.GetPoints("LegacyBuyer"), Is.EqualTo(125));
        Assert.That(homePlayer.Inventory!.Items.Single().Level, Is.EqualTo(9));

        // Index 1 deducts 60 and clamps Level 22 -> 15.
        var (ok1, err1) = await shop.BuyByIndexWithStoreAsync(homePlayer, 1, rankingStore).ConfigureAwait(false);
        Assert.That(ok1, Is.True, err1);
        Assert.That(rankingStore.GetPoints("LegacyBuyer"), Is.EqualTo(65));
        Assert.That(homePlayer.Inventory!.Items.Select(i => i.Level), Is.EquivalentTo(new byte[] { 9, 15 }));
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

    private sealed class JsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public void WriteRaw(string fileName, string sectionKey, string json)
            => this._raw[(fileName, sectionKey)] = json;

        public string ReadRaw(string fileName, string sectionKey)
            => this._raw[(fileName, sectionKey)];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = update(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }
}
