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
