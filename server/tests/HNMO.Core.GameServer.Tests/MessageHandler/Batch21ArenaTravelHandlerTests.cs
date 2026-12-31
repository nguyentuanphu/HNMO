// <copyright file="Batch21ArenaTravelHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Reflection;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests F5:52 action codes 0..10, exact F5:53 inner JSON shapes/null rules, and atomic Action 4 shop buy with item-appear packet.</summary>
[TestFixture]
internal sealed class Batch21ArenaTravelHandlerTests : HandlerTestBase
{
    private static readonly string[] ExpectedEnvelopeKeys =
        ["inArena", "account", "ticket", "message", "ranked", "team", "royale", "guildWar", "shop"];

    private static readonly string[] ExpectedRankedKeys =
        ["rating", "wins", "losses", "weekWins", "weekLosses", "queued", "inDuel", "waiting", "top", "week"];

    private static readonly string[] ExpectedTeamKeys =
        ["queued", "waiting", "size", "minSize", "killsToWin", "minutes", "running", "side", "scoreA", "scoreB", "secondsLeft", "ended", "winner", "teamA", "teamB"];

    private static readonly string[] ExpectedRoyaleKeys =
        ["times", "next", "nextSydney", "secondsToStart", "signupOpen", "signedUp", "signups", "minPlayers", "running", "fighter", "alive", "kills", "left", "total", "secondsLeft", "zoneX", "zoneY", "zoneRadius", "finalX", "finalY", "ended", "place", "winner"];

    private static readonly string[] ExpectedGuildWarKeys =
        ["days", "times", "nextSydney", "secondsToStart", "signupOpen", "signedUp", "myGuild", "minMembers", "guilds", "running", "waiting", "side", "guildA", "guildB", "scoreA", "scoreB", "secondsLeft", "flags", "captureSeconds", "ended", "winner", "champion"];

    private static readonly string[] ExpectedShopItemKeys =
        ["index", "Category", "NameEn", "NameVi", "Price"];

    /// <summary>Verifies all F5:52 action codes 0..10 and exact F5:53 inner shapes inside Arena realm (shop is null).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerSupportsAllActionCodesAndEnvelopeKeysAsync()
    {
        this.World.Realm = RealmKind.Arena;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "ArenaUser1";
        this.Player.Account.LanguageIsoCode = "en";

        var store = new MemoryStateStore();
        var service = new ArenaBattleService(store, "f5-arena.json");
        var rules = new ArenaTeamRulesPlugIn(service);
        var shop = new ArenaShopPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(rules);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shop);

        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        // Action 0: Query returns exact inner shapes and shop == null in Arena.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            AssertKeys(root, ExpectedEnvelopeKeys);
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("inArena").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("account").GetString(), Is.EqualTo("ArenaUser1"));
                Assert.That(root.GetProperty("ticket").GetString(), Is.Empty);
                Assert.That(root.GetProperty("shop").ValueKind, Is.EqualTo(JsonValueKind.Null), "shop must be null in Arena.");
                AssertKeys(root.GetProperty("ranked"), ExpectedRankedKeys);
                AssertKeys(root.GetProperty("team"), ExpectedTeamKeys);
                AssertKeys(root.GetProperty("royale"), ExpectedRoyaleKeys);
                AssertKeys(root.GetProperty("guildWar"), ExpectedGuildWarKeys);
                Assert.That(root.GetProperty("team").GetProperty("teamA").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(root.GetProperty("team").GetProperty("teamB").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(root.GetProperty("team").GetProperty("side").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(root.GetProperty("team").GetProperty("side").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("team").GetProperty("winner").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(root.GetProperty("team").GetProperty("winner").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("royale").GetProperty("times").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(root.GetProperty("guildWar").GetProperty("days").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(root.GetProperty("guildWar").GetProperty("times").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(root.GetProperty("guildWar").GetProperty("side").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(root.GetProperty("guildWar").GetProperty("side").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("guildWar").GetProperty("winner").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(root.GetProperty("guildWar").GetProperty("winner").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("guildWar").GetProperty("flags").ValueKind, Is.EqualTo(JsonValueKind.Null));
            });
        }

        // Action 1: Travel inside Arena reports already in Arena without ticket.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionTravel, 0).ConfigureAwait(false))
        {
            AssertKeys(doc.RootElement, ExpectedEnvelopeKeys);
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("already in the Arena"));
        }

        // Action 2 / 3: 1v1 ranked join & leave (including busy check).
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRankedJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ranked").GetProperty("queued").GetBoolean(), Is.False);
        }

        this.Player.BackupInventory = null;
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRankedJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ranked").GetProperty("queued").GetBoolean(), Is.True);
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRankedLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ranked").GetProperty("queued").GetBoolean(), Is.False);
        }

        // Action 4: Shop buy refused inside Arena realm.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("home realms"));
        }

        // Action 5 / 6: Team battle join & leave.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionTeamJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("team").GetProperty("queued").GetBoolean(), Is.True);
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionTeamLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("team").GetProperty("queued").GetBoolean(), Is.False);
        }

        // Action 7 / 8: Battle royale join & leave.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRoyaleJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("royale").GetProperty("signedUp").GetBoolean(), Is.True);
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRoyaleLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("royale").GetProperty("signedUp").GetBoolean(), Is.False);
        }

        // Action 9 / 10: Guild war join without guild refused; leave reports not queued.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionGuildWarJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("guildWar").GetProperty("signedUp").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("guild"));
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionGuildWarLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("guildWar").GetProperty("signedUp").GetBoolean(), Is.False);
        }

        // Short packet for shop buy (Action 4) must be ignored (requires full 6-byte packet).
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy }).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>Home realm F5:53 nulls ranked/team/royale/guildWar, uses exact PascalCase shop item keys, saves atomically, sends item-appear on success, and rolls back on save failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerOnHomeRealmContractAndAtomicShopBuyAsync()
    {
        this.World.Realm = RealmKind.SeasonSix;
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };
        this.World.Configuration.Items.Add(blessDef);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "HomeArenaUser";
        this.Player.Account.LanguageIsoCode = "en";

        var store = new MemoryStateStore();
        var service = new ArenaBattleService(store, "f5-home.json");
        service.RankingStore.AddPoints("HomeArenaUser", "HomeArenaUser", 150, "reward", ArenaMode.Duel1v1, "m1", this.World.Clock.UtcNow);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ArenaShopPlugIn());

        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        // Action 0: home server sets ranked/team/royale/guildWar to null and shop items use exact PascalCase keys.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            AssertKeys(root, ExpectedEnvelopeKeys);
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("ranked").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(root.GetProperty("team").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(root.GetProperty("royale").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(root.GetProperty("guildWar").ValueKind, Is.EqualTo(JsonValueKind.Null));

                var shop = root.GetProperty("shop");
                Assert.That(shop.GetProperty("points").GetInt32(), Is.EqualTo(150));
                Assert.That(shop.GetProperty("items").GetArrayLength(), Is.EqualTo(13));
                var firstItem = shop.GetProperty("items")[0];
                AssertKeys(firstItem, ExpectedShopItemKeys);
                Assert.That(firstItem.GetProperty("Price").GetInt32(), Is.EqualTo(50));
            });
        }

        // Action 4 save succeeds -> item added, points spent (150 -> 100), item-appear packet (0x22) emitted.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0 }).ConfigureAwait(false);
        var okPackets = this.Connection.TakePackets();
        var okFrame = okPackets.First(f => f[3] == 0xF5 && f[4] == 0x53);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(okFrame[5..]).TrimEnd('\0')))
        {
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(100));
                Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("complete"));
                Assert.That(okPackets.Any(f => f.Length >= 4 && f[2] == 0x22), Is.True, "Item-appear packet (0x22) must be sent after successful shop buy.");
                Assert.That(this.Player.Inventory!.Items.Count(i => i.Definition == blessDef), Is.EqualTo(1));
            });
        }

        // Action 4 save fails -> item rolled back, points refunded (stays 100), NO item-appear packet emitted.
        var originalStore = SetPersistenceStore(this.Player, () => ValueTask.FromResult<bool?>(false));
        try
        {
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0 }).ConfigureAwait(false);
        }
        finally
        {
            SetPersistenceStore(this.Player, originalStore);
            this.Problems.Clear();
        }

        var failPackets = this.Connection.TakePackets();
        var failFrame = failPackets.First(f => f[3] == 0xF5 && f[4] == 0x53);
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(failFrame[5..]).TrimEnd('\0')))
        {
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(100), "Points must be refunded when save fails.");
                Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("refunded"));
                Assert.That(failPackets.Any(f => f.Length >= 4 && f[2] == 0x22), Is.False, "Item-appear packet must NOT be sent when save fails.");
                Assert.That(this.Player.Inventory!.Items.Count(i => i.Definition == blessDef), Is.EqualTo(1), "Rolled-back item must not remain in bag.");
            });
        }

        // Action 4 out-of-range index refused.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 99).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Invalid"));
        }

        // Action 2 queue join refused on home realm (ranked is null on home server).
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRankedJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ranked").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Arena realm"));
        }
    }

    /// <summary>Verifies Batch #38 F5:53 string/int types, Royale winner privacy, Guild War names/signup counts, and legacy shop buy by index.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Batch38ArenaPolishContractAndLegacyShopBuyAsync()
    {
        this.World.Realm = RealmKind.Arena;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "secret_login_a";
        this.Player.SelectedCharacter!.Name = "CharWinner";
        this.Player.GuildStatus = new GuildMemberStatus(101, GuildPosition.GuildMaster);

        var guilds = new Dictionary<uint, Guild>
        {
            [101] = new() { Name = "Alpha" },
            [202] = new() { Name = "Bravo" },
        };
        this.World.Servers.Answers[nameof(IGuildServer.GetGuildAsync)] = args => guilds.GetValueOrDefault((uint)args[0]!);

        var store = new MemoryStateStore();
        var service = new ArenaBattleService(store, "b38-arena.json")
        {
            GuildWarMinPerGuild = 2,
            BattleRoyaleMinPlayers = 2,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ArenaShopPlugIn());

        var (ally, _) = await this.AddSecondPlayerAsync("secret_ally", "AllyChar", 101).ConfigureAwait(false);
        var (foeA, foeAConn) = await this.AddSecondPlayerAsync("secret_foe_a", "FoeCharA", 202).ConfigureAwait(false);
        var (foeB, _) = await this.AddSecondPlayerAsync("secret_foe_b", "FoeCharB", 202).ConfigureAwait(false);
        Assert.That(service.JoinQueue(this.Player, ArenaMode.GuildWar, out _, out _), Is.True);
        Assert.That(service.JoinQueue(ally, ArenaMode.GuildWar, out _, out _), Is.True);

        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        // Queued Guild War: myGuild is guild name and guilds[].count is signup count (2), not wins (0).
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var gw = doc.RootElement.GetProperty("guildWar");
            Assert.Multiple(() =>
            {
                Assert.That(gw.GetProperty("days").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(gw.GetProperty("times").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(gw.GetProperty("myGuild").GetString(), Is.EqualTo("Alpha"));
                Assert.That(gw.GetProperty("guilds").GetArrayLength(), Is.EqualTo(1));
                Assert.That(gw.GetProperty("guilds")[0].GetProperty("name").GetString(), Is.EqualTo("Alpha"));
                Assert.That(gw.GetProperty("guilds")[0].GetProperty("count").GetInt32(), Is.EqualTo(2));
                Assert.That(gw.GetProperty("side").GetInt32(), Is.Zero);
                Assert.That(gw.GetProperty("winner").GetInt32(), Is.Zero);
            });
        }

        // Start Guild War match: guildA/guildB are names, side is 1 (TeamA) / 2 (TeamB).
        Assert.That(service.JoinQueue(foeA, ArenaMode.GuildWar, out _, out _), Is.True);
        Assert.That(service.JoinQueue(foeB, ArenaMode.GuildWar, out _, out var gwMatch), Is.True);
        Assert.That(gwMatch, Is.Not.Null);
        using (var docA = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var gw = docA.RootElement.GetProperty("guildWar");
            Assert.Multiple(() =>
            {
                Assert.That(gw.GetProperty("guildA").GetString(), Is.EqualTo("Alpha"));
                Assert.That(gw.GetProperty("guildB").GetString(), Is.EqualTo("Bravo"));
                Assert.That(gw.GetProperty("side").GetInt32(), Is.EqualTo(1));
                Assert.That(gw.GetProperty("winner").GetInt32(), Is.Zero);
            });
        }

        using (var docB = await SendArenaOnConnectionAsync(handler, foeA, foeAConn, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            Assert.That(docB.RootElement.GetProperty("guildWar").GetProperty("side").GetInt32(), Is.EqualTo(2));
        }

        // Finish Guild War match in-place via reflection check of winner int using TeamB winner directly on ArenaMatch.
        var warEndField = typeof(ArenaBattleService).GetField("_matchByPlayer", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var map = (Dictionary<Player, ArenaMatch>)warEndField.GetValue(service)!;
        gwMatch!.FinishByTime(this.World.Clock.UtcNow);
        using (var docEnd = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var gw = docEnd.RootElement.GetProperty("guildWar");
            Assert.That(gw.GetProperty("ended").GetBoolean(), Is.True);
            Assert.That(gw.GetProperty("winner").GetInt32(), Is.Zero); // Batch #56 Point 20: 0-0 tie finishes as neutral draw.
        }

        // Battle Royale finished match: royale.winner outputs character name ("CharWinner"), never login ("secret_login_a").
        var royaleMatch = new ArenaMatch(
            ArenaMode.BattleRoyale,
            [new ArenaParticipant(this.Player, ArenaTeam.None), new ArenaParticipant(foeA, ArenaTeam.None)],
            this.World.Clock.UtcNow);
        Assert.That(royaleMatch.RegisterKill(foeA, this.Player, this.World.Clock.UtcNow), Is.True);
        map[this.Player] = royaleMatch;
        using (var docRoy = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var roy = docRoy.RootElement.GetProperty("royale");
            Assert.Multiple(() =>
            {
                Assert.That(roy.GetProperty("times").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(roy.GetProperty("ended").GetBoolean(), Is.True);
                Assert.That(roy.GetProperty("winner").GetString(), Is.EqualTo("CharWinner"));
                Assert.That(roy.GetProperty("winner").GetString(), Is.Not.EqualTo("secret_login_a"));
            });
        }

        // Team5v5 finished match with TeamB winner outputs winner == -1 and side == 2 for TeamB.
        var teamMatch = new ArenaMatch(
            ArenaMode.Team5v5,
            [new ArenaParticipant(this.Player, ArenaTeam.TeamA), new ArenaParticipant(foeA, ArenaTeam.TeamB)],
            this.World.Clock.UtcNow,
            killTarget: 1);
        Assert.That(teamMatch.RegisterKill(this.Player, foeA, this.World.Clock.UtcNow), Is.True);
        map[foeA] = teamMatch;
        using (var docTeam = await SendArenaOnConnectionAsync(handler, foeA, foeAConn, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            var tm = docTeam.RootElement.GetProperty("team");
            Assert.Multiple(() =>
            {
                Assert.That(tm.GetProperty("side").GetInt32(), Is.EqualTo(2));
                Assert.That(tm.GetProperty("ended").GetBoolean(), Is.True);
                Assert.That(tm.GetProperty("winner").GetInt32(), Is.EqualTo(-1));
            });
        }

        // Home realm legacy shop JSON without Key, with Price & Level: Action 4 buys by index and applies Level.
        this.World.Realm = RealmKind.SeasonSix;
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 3, Durability = 20, IsActive = true };
        this.World.Configuration.Items.Add(swordDef);
        var legacyShop = this.World.PlugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<ArenaShopPlugIn>().Single();
        legacyShop.Configuration = JsonSerializer.Deserialize<ArenaShopConfiguration>("""{"Items":[{"Group":0,"Number":1,"Price":75,"Level":9}]}""")!;
        service.RankingStore.AddPoints("secret_login_a", "CharWinner", 100, "seed", ArenaMode.Duel1v1, "m0", this.World.Clock.UtcNow);

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0 }).ConfigureAwait(false);
        var packets = this.Connection.TakePackets();
        var frame = packets.First(f => f[3] == 0xF5 && f[4] == 0x53);
        using (var docShop = JsonDocument.Parse(Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0')))
        {
            Assert.Multiple(() =>
            {
                Assert.That(docShop.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(25));
                Assert.That(docShop.RootElement.GetProperty("shop").GetProperty("items")[0].GetProperty("Price").GetInt32(), Is.EqualTo(75));
                Assert.That(this.Player.Inventory!.Items.Single(i => i.Definition == swordDef).Level, Is.EqualTo(9));
                Assert.That(packets.Any(f => f.Length >= 4 && f[2] == 0x22), Is.True);
            });
        }
    }

    private static async Task<JsonDocument> SendArenaOnConnectionAsync(HnmoArenaTravelRequestHandlerPlugIn handler, RemotePlayer player, TestConnection connection, byte action, byte index)
    {
        connection.TakePackets();
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, action, index }).ConfigureAwait(false);
        var frame = connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x53);
        var json = Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0');
        return JsonDocument.Parse(json);
    }

    private async Task<(RemotePlayer Player, TestConnection Connection)> AddSecondPlayerAsync(string login, string charName, uint guildId)
    {
        var ch = this.World.Character(101, 111);
        ch.Name = charName;
        ch.Attributes.Add(new Model.StatAttribute(HNMO.GameLogic.Attributes.Stats.Level, 1));
        var acc = new Model.Account { Id = Guid.NewGuid(), LoginName = login };
        acc.Characters.Add(ch);
        var conn = new TestConnection();
        var p = new RemotePlayer(this.World, conn, Extended, this.World.Random) { Account = acc };
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await p.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await p.EnterWorldAsync(ch).ConfigureAwait(false), Is.True);
        p.GuildStatus = new GuildMemberStatus(guildId, GuildPosition.NormalMember);
        return (p, conn);
    }

    private static void AssertKeys(JsonElement obj, string[] expectedKeys)
    {
        var actual = obj.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(actual, Is.EquivalentTo(expectedKeys));
    }

    private static Func<ValueTask<bool?>> SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var previous = (Func<ValueTask<bool?>>)storeProp.GetValue(persistence)!;
        storeProp.SetValue(persistence, storeCallback);
        return previous;
    }

    private async Task<JsonDocument> SendArenaAsync(HnmoArenaTravelRequestHandlerPlugIn handler, RemotePlayer player, byte action, byte index)
    {
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, action, index }).ConfigureAwait(false);
        var frame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x53);
        var json = Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0');
        return JsonDocument.Parse(json);
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<(string File, string Section), object> _data = [];

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue((fileName ?? string.Empty, sectionKey), out var value) ? (T)value : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._data.TryGetValue(key, out var raw) ? (T)raw : null;
            var next = update(existing);
            this._data[key] = next;
            return next;
        }
    }
}
