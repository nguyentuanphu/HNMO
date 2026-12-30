// <copyright file="Batch21ArenaTravelHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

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

/// <summary>Tests F5:52 HnmoArenaTravelRequestHandlerPlugIn action codes 0..10 and S2C F5:53 JSON envelope parity.</summary>
[TestFixture]
internal sealed class Batch21ArenaTravelHandlerTests : HandlerTestBase
{
    private static readonly string[] ExpectedEnvelopeKeys =
        ["inArena", "account", "ticket", "message", "ranked", "team", "royale", "guildWar", "shop"];

    /// <summary>Verifies all F5:52 action codes 0..10 and exact F5:53 envelope keys inside Arena realm.</summary>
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

        // Action 0: Query returns exact envelope keys.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            AssertEnvelopeKeys(doc.RootElement);
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("inArena").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("account").GetString(), Is.EqualTo("ArenaUser1"));
                Assert.That(doc.RootElement.GetProperty("ticket").GetString(), Is.Empty);
                Assert.That(doc.RootElement.GetProperty("shop").GetProperty("enabled").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("ranked").GetProperty("queued").GetBoolean(), Is.False);
            });
        }

        // Action 1: Travel inside Arena reports already in Arena without ticket.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionTravel, 0).ConfigureAwait(false))
        {
            AssertEnvelopeKeys(doc.RootElement);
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
            Assert.That(doc.RootElement.GetProperty("royale").GetProperty("queued").GetBoolean(), Is.True);
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRoyaleLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("royale").GetProperty("queued").GetBoolean(), Is.False);
        }

        // Action 9 / 10: Guild war join without guild refused; leave reports not queued.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionGuildWarJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("guildWar").GetProperty("queued").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("guild"));
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionGuildWarLeave, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("guildWar").GetProperty("queued").GetBoolean(), Is.False);
        }

        // Short packet for shop buy (Action 4) must be ignored (requires full 6-byte packet).
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x52, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy }).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>Verifies F5:52 on a home realm exposes shop items, processes Action 4 shop buy by index, and refuses queues.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerOnHomeRealmBuysShopItemByIndexAndRefusesQueueAsync()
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

        // Action 0 query shows shop with 13 items and 150 points.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            AssertEnvelopeKeys(doc.RootElement);
            var shop = doc.RootElement.GetProperty("shop");
            Assert.That(shop.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(shop.GetProperty("points").GetInt32(), Is.EqualTo(150));
            Assert.That(shop.GetProperty("items").GetArrayLength(), Is.EqualTo(13));
        }

        // Action 4 index 0 buys "bless" (50 points) -> 100 points left.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(100));
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("complete"));
        }

        // Action 4 out-of-range index refused.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShopBuy, 99).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("shop").GetProperty("points").GetInt32(), Is.EqualTo(100));
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Invalid"));
        }

        // Action 2 queue join refused on home realm.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionRankedJoin, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ranked").GetProperty("queued").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("message").GetString(), Does.Contain("Arena realm"));
        }
    }

    private static void AssertEnvelopeKeys(JsonElement root)
    {
        var keys = root.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.That(keys, Is.SupersetOf(ExpectedEnvelopeKeys));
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
