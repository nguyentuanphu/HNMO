// <copyright file="Batch19F5RemainingPluginsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Verifies Batch #19 wiring of remaining F5 windows to existing and new Core plug-ins.</summary>
[TestFixture]
internal sealed class Batch19F5RemainingPluginsTests : ViewTestBase
{
    /// <summary>F5:6C dispatches MU Rummy commands directly to <see cref="S6EventsPlugIn.HandleMuRummyAsync"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MuRummyHandlerWiresToS6EventsPlugInAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var handler = new HnmoMuRummyCommandHandlerPlugIn();

        // Inactive when S6EventsPlugIn is not registered.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMuRummyPacket("{\"action\":\"status\"}")).ConfigureAwait(false);
        var disabledDoc = ParseLastJsonFrame();
        Assert.That(disabledDoc["enabled"]?.GetValue<bool>(), Is.False);
        Assert.That(disabledDoc["active"]?.GetValue<bool>(), Is.False);

        // Active S6EventsPlugIn with Mu Rummy enabled.
        var s6 = new S6EventsPlugIn { Configuration = new S6EventsConfiguration { Enabled = true, MuRummyEnabled = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(s6);

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMuRummyPacket("{\"action\":\"start\"}")).ConfigureAwait(false);
        var started = ParseLastJsonFrame();
        Assert.That(started["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(started["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(started["active"]?.GetValue<bool>(), Is.True);
        Assert.That(started["hand"]?.AsArray(), Has.Count.EqualTo(5));

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMuRummyPacket("{\"action\":\"finish\"}")).ConfigureAwait(false);
        var finished = ParseLastJsonFrame();
        Assert.That(finished["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(finished["active"]?.GetValue<bool>(), Is.False);

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildMuRummyPacket("{\"action\":\"unknown\"}")).ConfigureAwait(false);
        var unknown = ParseLastJsonFrame();
        Assert.That(unknown["ok"]?.GetValue<bool>(), Is.False);
        Assert.That(unknown["error"]?.GetValue<string>(), Is.EqualTo("unknownAction"));
    }

    /// <summary>F5:61 lists active Gremory Case rewards and F5:63 validates auth, expiry, ownership, trade state, and inventory delivery.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GremoryCaseListAndClaimValidateAndDeliverAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.Account!.LoginName = "gremoryuser";
        var itemDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            Width = 1,
            Height = 1,
            Durability = 1,
        };
        this.World.Configuration.Items.Add(itemDef);

        var plugIn = new GremoryCaseSessionPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);
        GremoryCaseSessionPlugIn.Forget(this.Player);

        var now = this.Player.GameContext.Clock.UtcNow;
        var validId = Guid.NewGuid();
        var expiredId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        plugIn.EnqueueReward(new GremoryCaseEntry(validId, "gremoryuser", string.Empty, 14, 13, 0, 1, "event", now.AddHours(1), AuthCode: 42));
        plugIn.EnqueueReward(new GremoryCaseEntry(expiredId, "gremoryuser", string.Empty, 14, 13, 0, 1, "old", now.AddMinutes(-5), AuthCode: 0));
        plugIn.EnqueueReward(new GremoryCaseEntry(otherUserId, "someoneelse", string.Empty, 14, 13, 0, 1, "other", now.AddHours(1), AuthCode: 0));

        var listHandler = new HnmoGremoryCaseRequestHandlerPlugIn();
        var claimHandler = new HnmoGremoryCaseClaimHandlerPlugIn();

        // Claim before list -> not_loaded.
        this.Connection.TakePackets();
        await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(validId, 42)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("not_loaded"));

        // Request list -> marks loaded and filters out expired + other account.
        this.Connection.TakePackets();
        await listHandler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x61 }).ConfigureAwait(false);
        var list = ParseLastJsonFrame();
        Assert.That(list["ok"]?.GetValue<bool>(), Is.True);
        var items = list["items"]!.AsArray();
        Assert.That(items, Has.Count.EqualTo(1));
        Assert.That(items[0]?["rewardId"]?.GetValue<string>(), Is.EqualTo(validId.ToString()));

        // Empty GUID -> invalid_id.
        this.Connection.TakePackets();
        await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(Guid.Empty, 0)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("invalid_id"));

        // Wrong auth code -> invalid_auth, entry preserved.
        this.Connection.TakePackets();
        await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(validId, 99)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("invalid_auth"));
        Assert.That(plugIn.GetPendingRewards(this.Player, now), Has.Count.EqualTo(1));

        // Valid claim -> delivers item, emits item appear frame, prevents double claim.
        this.Connection.TakePackets();
        await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(validId, 42)).ConfigureAwait(false);
        var claimSent = this.Connection.TakePackets();
        Assert.That(claimSent.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(JsonNode.Parse(ExtractJson(claimSent[^1]))!["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(1));

        this.Connection.TakePackets();
        await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(validId, 42)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("not_found"));

        // Offered-item guard preserves reward.
        var tradeBlockedId = Guid.NewGuid();
        plugIn.EnqueueReward(new GremoryCaseEntry(tradeBlockedId, "gremoryuser", string.Empty, 14, 13, 0, 1, "event", now.AddHours(1)));
        var dummyItem = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        dummyItem.Definition = itemDef;
        dummyItem.Durability = 1;
        await this.Player.TemporaryStorage!.AddItemAsync(dummyItem).ConfigureAwait(false);
        try
        {
            this.Connection.TakePackets();
            await claimHandler.HandlePacketAsync(this.Player, BuildGremoryClaimPacket(tradeBlockedId, 0)).ConfigureAwait(false);
            Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("trade_open"));
            Assert.That(plugIn.GetPendingRewards(this.Player, now), Has.Count.EqualTo(1));
        }
        finally
        {
            await this.Player.TemporaryStorage.RemoveItemAsync(dummyItem).ConfigureAwait(false);
        }
    }

    /// <summary>F5:52 exposes live Arena realm, schedule, and shop configuration when Arena plug-ins are registered.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTravelHandlerReturnsLiveArenaStateAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var handler = new HnmoArenaTravelRequestHandlerPlugIn();

        // Inactive when no Arena plug-ins are registered.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildArenaPacket(0, 0)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["enabled"]?.GetValue<bool>(), Is.False);

        // Register ArenaShopPlugIn on home realm.
        var shop = new ArenaShopPlugIn
        {
            Configuration = new ArenaShopConfiguration
            {
                Items = [new ArenaShopItem { Key = "bless", Group = 14, Number = 13, PricePoints = 100 }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(shop);

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildArenaPacket(0, 0)).ConfigureAwait(false);
        var query = ParseLastJsonFrame();
        Assert.That(query["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(query["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(query["shopEnabled"]?.GetValue<bool>(), Is.True);
        Assert.That(query["shopItems"]?.AsArray(), Has.Count.EqualTo(1));
        Assert.That(query["shopItems"]?[0]?["key"]?.GetValue<string>(), Is.EqualTo("bless"));

        // Non-query queue join without ArenaBattleService attached returns explicit arena_service_unavailable.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, BuildArenaPacket(1, 0)).ConfigureAwait(false);
        var transfer = ParseLastJsonFrame();
        Assert.That(transfer["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(transfer["ok"]?.GetValue<bool>(), Is.False);
        Assert.That(transfer["error"]?.GetValue<string>(), Is.EqualTo("arena_service_unavailable"));
    }

    /// <summary>F5:56 computes real MU Helper auto-play policy from <see cref="MuHelperFeaturePlugIn"/> and player attributes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AutoPlayHandlerComputesLiveMuHelperPolicyAsync()
    {
        this.SetStat(Stats.Level, 50);
        this.SetStat(Stats.MasterLevel, 0);
        this.SetStat(Stats.IsVip, 0);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);

        var handler = new HnmoUltimateAutoPlayRequestHandlerPlugIn();
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x56 }).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["enabled"]?.GetValue<bool>(), Is.False);

        var feature = new MuHelperFeaturePlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(feature);

        // Level 50 non-VIP below default MinLevel 80.
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x56 }).ConfigureAwait(false);
        var denied = ParseLastJsonFrame();
        Assert.That(denied["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(denied["allowed"]?.GetValue<bool>(), Is.False);
        Assert.That(denied["reason"]?.GetValue<string>(), Is.EqualTo("below_min_level"));
        Assert.That(denied["minLevel"]?.GetValue<int>(), Is.EqualTo(80));

        // VIP lowers minLevel to 1 -> allowed with calculated Zen cost.
        this.Player.Attributes![Stats.IsVip] = 1;
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x56 }).ConfigureAwait(false);
        var allowed = ParseLastJsonFrame();
        Assert.That(allowed["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(allowed["allowed"]?.GetValue<bool>(), Is.True);
        Assert.That(allowed["isVip"]?.GetValue<bool>(), Is.True);
        Assert.That(allowed["minLevel"]?.GetValue<int>(), Is.EqualTo(1));
        Assert.That(allowed["zenCost"]?.GetValue<int>(), Is.EqualTo(1000));

        // Disabled feature configuration reports disabled explicitly.
        feature.Configuration!.Enabled = false;
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x56 }).ConfigureAwait(false);
        var off = ParseLastJsonFrame();
        Assert.That(off["enabled"]?.GetValue<bool>(), Is.False);
        Assert.That(off["allowed"]?.GetValue<bool>(), Is.False);
        Assert.That(off["reason"]?.GetValue<string>(), Is.EqualTo("disabled"));
    }

    /// <summary>F5:54 and F5:60 persist bounded, validated reports to <see cref="BugReportsPlugIn"/> with per-player rate limiting.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BugReportAndAutoErrorReportPersistAndRateLimitAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.Account!.LoginName = "reporter1";

        var store = new MemoryStateStore();
        var plugIn = new BugReportsPlugIn
        {
            StateStore = store,
            Configuration = new BugReportsConfiguration
            {
                Enabled = true,
                FileName = "test-bug-reports.json",
                MaxStoredReports = 3,
                MinSubmitIntervalSeconds = 10,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var bugHandler = new HnmoBugReportCommandHandlerPlugIn();
        var autoHandler = new HnmoAutoErrorReportHandlerPlugIn();

        // Empty submission rejected.
        this.Connection.TakePackets();
        await bugHandler.HandlePacketAsync(this.Player, BuildBugReportPacket(HnmoBugReportCommandHandlerPlugIn.ActionSubmit, "{}")).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("empty"));

        // Valid JSON submission persisted.
        this.Connection.TakePackets();
        await bugHandler.HandlePacketAsync(this.Player, BuildBugReportPacket(HnmoBugReportCommandHandlerPlugIn.ActionSubmit, "{\"summary\":\"UI glitch\",\"detail\":\"Window overlapped\"}")).ConfigureAwait(false);
        var created = ParseLastJsonFrame();
        Assert.That(created["enabled"]?.GetValue<bool>(), Is.True);
        Assert.That(created["ok"]?.GetValue<bool>(), Is.True);
        var reportId = created["reportId"]?.GetValue<string>();
        Assert.That(reportId, Is.Not.Null.And.Not.Empty);
        Assert.That(created["reports"]?.AsArray(), Has.Count.EqualTo(1));

        // Immediate repeat is rate-limited.
        this.Connection.TakePackets();
        await bugHandler.HandlePacketAsync(this.Player, BuildBugReportPacket(HnmoBugReportCommandHandlerPlugIn.ActionSubmit, "{\"summary\":\"Spam\",\"detail\":\"Spam\"}")).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("rate_limited"));

        // List returns stored entry.
        this.Connection.TakePackets();
        await bugHandler.HandlePacketAsync(this.Player, BuildBugReportPacket(HnmoBugReportCommandHandlerPlugIn.ActionList, string.Empty)).ConfigureAwait(false);
        var listed = ParseLastJsonFrame();
        Assert.That(listed["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(listed["reports"]?[0]?["id"]?.GetValue<string>(), Is.EqualTo(reportId));

        // Unknown action rejected cleanly.
        this.Connection.TakePackets();
        await bugHandler.HandlePacketAsync(this.Player, BuildBugReportPacket(9, string.Empty)).ConfigureAwait(false);
        Assert.That(ParseLastJsonFrame()["error"]?.GetValue<string>(), Is.EqualTo("unknown_action"));

        // Auto error report with zero cooldown stores kind=auto_error and trims ring buffer.
        plugIn.Configuration.MinSubmitIntervalSeconds = 0;
        await autoHandler.HandlePacketAsync(this.Player, BuildAutoErrorPacket("{\"code\":\"E42\"}")).ConfigureAwait(false);
        var reports = plugIn.ListForPlayer(this.Player);
        Assert.That(reports, Has.Count.EqualTo(2));
        Assert.That(reports.Any(r => r.Kind == "auto_error" && r.Detail.Contains("E42", StringComparison.Ordinal)), Is.True);

        // NUL byte payload is dropped safely.
        var bad = BuildAutoErrorPacket("a\0b");
        await autoHandler.HandlePacketAsync(this.Player, bad).ConfigureAwait(false);
        Assert.That(plugIn.ListForPlayer(this.Player), Has.Count.EqualTo(2));

        // Ring buffer caps at MaxStoredReports = 3.
        plugIn.Submit(this.Player, "bug", "Three", "3", DateTime.UtcNow.AddMinutes(1));
        plugIn.Submit(this.Player, "bug", "Four", "4", DateTime.UtcNow.AddMinutes(2));
        Assert.That(store.Read<BugReportsState>("test-bug-reports.json", BugReportsPlugIn.SectionKey)!.Reports, Has.Count.EqualTo(3));
    }

    private static byte[] BuildMuRummyPacket(string json)
    {
        var buf = new byte[HnmoMuRummyCommandRef.GetRequiredSize(json)];
        var pkt = new HnmoMuRummyCommandRef(buf);
        pkt.Json = json;
        return buf;
    }

    private static byte[] BuildGremoryClaimPacket(Guid rewardId, uint authCode)
    {
        var buf = new byte[HnmoGremoryCaseClaimRef.Length];
        var pkt = new HnmoGremoryCaseClaimRef(buf);
        rewardId.TryWriteBytes(pkt.RewardId);
        pkt.AuthCode = authCode;
        return buf;
    }

    private static byte[] BuildArenaPacket(byte action, byte index)
    {
        var buf = new byte[HnmoArenaTravelRequestRef.Length];
        var pkt = new HnmoArenaTravelRequestRef(buf);
        pkt.Action = action;
        pkt.Index = index;
        return buf;
    }

    private static byte[] BuildBugReportPacket(byte action, string json)
    {
        var buf = new byte[HnmoBugReportCommandRef.GetRequiredSize(json)];
        var pkt = new HnmoBugReportCommandRef(buf);
        pkt.Action = action;
        pkt.Json = json;
        return buf;
    }

    private static byte[] BuildAutoErrorPacket(string json)
    {
        var buf = new byte[HnmoAutoErrorReportRef.GetRequiredSize(json)];
        var pkt = new HnmoAutoErrorReportRef(buf);
        pkt.Json = json;
        return buf;
    }

    private static string ExtractJson(byte[] frame)
    {
        var offset = frame.Length > 0 && frame[0] == 0xC2 ? 5 : 4;
        if (frame.Length <= offset)
        {
            return string.Empty;
        }

        var payload = frame.AsSpan(offset);
        var nul = payload.IndexOf((byte)0);
        if (nul >= 0)
        {
            payload = payload[..nul];
        }

        return Encoding.UTF8.GetString(payload);
    }

    private JsonObject ParseLastJsonFrame()
    {
        var sent = this.Connection.TakePackets();
        Assert.That(sent, Is.Not.Empty);
        var raw = ExtractJson(sent[^1]);
        var node = JsonNode.Parse(raw) as JsonObject;
        Assert.That(node, Is.Not.Null, $"Expected JSON object in frame: {raw}");
        return node!;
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
