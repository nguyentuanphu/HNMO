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

/// <summary>Tests F5:52 HnmoArenaTravelRequestHandlerPlugIn live queue, forfeit, leaderboard, and shop actions.</summary>
[TestFixture]
internal sealed class Batch21ArenaTravelHandlerTests : HandlerTestBase
{
    /// <summary>Verifies F5:52 query, join queue, leave queue, match start, forfeit, leaderboard, and error refusals.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerWiresQueueForfeitLeaderboardAndGuardsAsync()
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

        // Action 0: Query returns live state and disabled shop inside Arena.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionQuery, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("inArena").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("shopEnabled").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("queuedMode").GetString(), Is.EqualTo("None"));
        }

        // Action 1: Invalid mode refused cleanly.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, 99).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("invalid_mode"));
        }

        // Action 1: Join GuildWar without guild refused.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.GuildWar).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("no_guild"));
        }

        // Action 1: Busy player refused.
        this.Player.BackupInventory = new BackupItemStorage(this.Player.Inventory!);
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.Duel1v1).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("busy"));
        }

        this.Player.BackupInventory = null;

        // Action 1: Join 1v1 succeeds, duplicate returns already_queued, Action 2 leaves cleanly.
        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.Duel1v1).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("queuedMode").GetString(), Is.EqualTo("Duel1v1"));
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.Duel1v1).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("already_queued"));
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionLeaveQueue, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("queuedMode").GetString(), Is.EqualTo("None"));
        }

        // Second player joins; match starts; Player 1 forfeits; leaderboard reflects winner.
        var opponent = await this.EnterOtherAsync("ArenaUser2").ConfigureAwait(false);
        try
        {
            using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.Duel1v1).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            }

            Assert.That(service.JoinQueue(opponent, ArenaMode.Duel1v1, out _, out var match), Is.True);
            Assert.That(match, Is.Not.Null);

            using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionForfeit, 0).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            }

            using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionForfeit, 0).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("not_in_match"));
            }

            using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionLeaderboard, 10).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
                Assert.That(doc.RootElement.GetProperty("leaderboard").GetArrayLength(), Is.EqualTo(2));
            }

            // Action 5: Shop query refused inside Arena realm.
            using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShop, 0).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("disabled_in_arena"));
            }

            // Unknown action returns invalid_action.
            using (var doc = await this.SendArenaAsync(handler, this.Player, 99, 0).ConfigureAwait(false))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("invalid_action"));
            }
        }
        finally
        {
            await opponent.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Verifies F5:52 on a home realm enables shop query and refuses queue join with wrong_realm.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerOnHomeRealmShowsShopAndRefusesQueueAsync()
    {
        this.World.Realm = RealmKind.SeasonSix;
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "HomeArenaUser";
        this.Player.Account.LanguageIsoCode = "en";

        var store = new MemoryStateStore();
        var service = new ArenaBattleService(store, "f5-home.json");
        service.RankingStore.AddPoints("HomeArenaUser", "HomeArenaUser", 150, "reward", ArenaMode.Duel1v1, "m1", this.World.Clock.UtcNow);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ArenaShopPlugIn());

        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionShop, 0).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("shopEnabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("points").GetInt32(), Is.EqualTo(150));
            Assert.That(doc.RootElement.GetProperty("shopItems").GetArrayLength(), Is.EqualTo(13));
        }

        using (var doc = await this.SendArenaAsync(handler, this.Player, HnmoArenaTravelRequestHandlerPlugIn.ActionJoinQueue, (byte)ArenaMode.Duel1v1).ConfigureAwait(false))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("wrong_realm"));
        }
    }

    private async Task<JsonDocument> SendArenaAsync(HnmoArenaTravelRequestHandlerPlugIn handler, RemotePlayer player, byte action, byte index)
    {
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x06, 0xF5, 0x52, action, index }).ConfigureAwait(false);
        var frame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x53);
        var json = Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0');
        return JsonDocument.Parse(json);
    }

    private async Task<RemotePlayer> EnterOtherAsync(string name)
    {
        var character = this.World.Character(100, 110);
        character.Name = name;
        character.Attributes.Add(new Model.StatAttribute(HNMO.GameLogic.Tests.Bridge.ModelBuilder.Stored(HNMO.GameLogic.Attributes.Stats.Level), 1) { Id = Guid.NewGuid() });
        var account = new Model.Account { Id = Guid.NewGuid(), LoginName = name, LanguageIsoCode = "en" };
        account.Characters.Add(character);
        var player = new RemotePlayer(this.World, new TestConnection(), Extended, this.World.Random) { Account = account };
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await this.WaitAsync().ConfigureAwait(false);
        return player;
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
