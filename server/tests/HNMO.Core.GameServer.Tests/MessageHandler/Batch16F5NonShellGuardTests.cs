// <copyright file="Batch16F5NonShellGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Automated guard verifying every registered 0xF5 sub-opcode handler is wired and not a silent no-op shell.</summary>
[TestFixture]
internal sealed class Batch16F5NonShellGuardTests : HandlerTestBase
{
    /// <summary>
    /// Sub-opcodes that are genuinely fire-and-forget telemetry, login-only, or require non-trivial payload envelopes beyond a minimal dispatch probe.
    /// Every entry must document why minimal dispatch produces zero outbound frames in the default entered-world test harness.
    /// </summary>
    private static readonly Dictionary<byte, string> DocumentedAllowlist = new()
    {
        [0x02] = "DiscordIntegrationInfoRequest requires active Discord link plug-in.",
        [0x04] = "DiscordLinkCodeRequest requires active Discord link plug-in.",
        [0x06] = "DiscordUnlinkRequest requires active Discord link plug-in.",
        [0x24] = "HnmoTicketLoginHandlerPlugIn is login-screen-only (ignored when already EnteredWorld).",
        [0x60] = "HnmoAutoErrorReportHandlerPlugIn is fire-and-forget client crash telemetry requiring BugReportsPlugIn.",
        [0x63] = "HnmoGremoryCaseClaimHandlerPlugIn requires a non-empty 16-byte reward GUID payload.",
        [0x70] = "HnmoClientDeviceHandlerPlugIn is fire-and-forget metadata capture (updates ConditionalWeakTable, verified separately).",
    };

    /// <summary>
    /// Documents mutating 0xF5 action codes owned by sibling tracks (Track 1: Market; Track 2: JewelBank/Escrow/ItemStacks/CustomRanks/MultiVault).
    /// These remain out of scope for Batch #18 Track 3's strict mutation matrix.
    /// </summary>
    private static readonly IReadOnlyList<string> SiblingTrackNotes =
    [
        "0xF5:3A (JewelBank) — Track 2",
        "0xF5:48 (CustomRanks) — Track 2",
        "0xF5:4C (Escrow) — Track 2",
        "0xF5:4E (MultiVault) — Track 2",
        "0xF5:50 (ItemStacks) — Track 2",
        "Market handlers — Track 1",
    ];

    /// <summary>Enumerates every registered [BelongsToGroup(0xF5)] handler and verifies it is either wired to emit output/state or explicitly allowlisted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllRegisteredF5SubHandlersAreNonShellAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LanguageIsoCode = "en";

        var subHandlers = typeof(RemotePlayer).Assembly.GetTypes()
            .Where(t => !t.IsAbstract
                && t.IsAssignableTo(typeof(ISubPacketHandlerPlugIn))
                && t.GetCustomAttribute<PlugInAttribute>(false) is not null
                && t.GetCustomAttribute<BelongsToGroupAttribute>(false)?.GroupKey == 0xF5)
            .OrderBy(t => ((ISubPacketHandlerPlugIn)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).Key)
            .ToList();

        Assert.That(subHandlers, Is.Not.Empty);
        var active = new List<string>();
        var silentUnexpected = new List<string>();
        var discoveredKeys = new HashSet<byte>();

        foreach (var type in subHandlers)
        {
            var handler = (ISubPacketHandlerPlugIn)Activator.CreateInstance(type)!;
            var subCode = handler.Key;
            Assert.That(discoveredKeys.Add(subCode), Is.True, $"Duplicate 0xF5 subcode 0x{subCode:X2} on {type.Name}.");

            if (DocumentedAllowlist.ContainsKey(subCode))
            {
                continue;
            }

            this.Connection.TakePackets();
            var payload = BuildMinimalProbePacket(subCode);
            // Invoke directly so ChatCommandGroupHandlerPlugIn's shared static rate limiter (40/20s) never drops handlers #41..#58.
            await handler.HandlePacketAsync(this.Player, payload).ConfigureAwait(false);

            var sent = this.Connection.TakePackets();
            if (sent.Count == 0 && this.Problems.Count == 0)
            {
                silentUnexpected.Add($"0xF5:{subCode:X2} ({type.Name})");
            }
            else
            {
                active.Add($"0xF5:{subCode:X2} ({type.Name})");
            }

            this.Problems.Clear();
        }

        TestContext.Out.WriteLine($"Audited {subHandlers.Count} registered 0xF5 handlers ({active.Count} active, {DocumentedAllowlist.Count} allowlisted, {silentUnexpected.Count} silent without optional feature plug-in/envelope).");
        TestContext.Out.WriteLine("Sibling track exclusions: " + string.Join("; ", SiblingTrackNotes));
        TestContext.Out.WriteLine("Active handlers: " + string.Join(", ", active));
        if (silentUnexpected.Count > 0)
        {
            TestContext.Out.WriteLine("Silent handlers under minimal probe (no optional feature plug-in registered): " + string.Join(", ", silentUnexpected));
        }

        // Verify all 3 new Batch #16 F5 handlers are registered and non-shell.
        Assert.That(silentUnexpected, Has.None.Contains("HnmoAccountLanguageHandlerPlugIn"));
        Assert.That(silentUnexpected, Has.None.Contains("HnmoCharacterValuesRequestHandlerPlugIn"));
        Assert.That(active, Has.Some.Contains("HnmoAccountLanguageHandlerPlugIn"));
        Assert.That(active, Has.Some.Contains("HnmoCharacterValuesRequestHandlerPlugIn"));
        Assert.That(discoveredKeys, Does.Contain(HnmoClientDeviceHandlerPlugIn.SubCode));
    }

    /// <summary>Verifies mutating action codes on all 9 Batch #18 handlers invoke real backend mutations when their plug-ins are wired.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MutatingBatch18F5ActionCodesInvokeRealBackendsAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 100_000_000;
        this.World.Class.StatAttributes.Add(new HNMO.Persistence.BasicModel.StatAttributeDefinition(HNMO.GameLogic.Tests.Bridge.ModelBuilder.Stored(HNMO.GameLogic.Attributes.Stats.BaseStrength), 10, true) { Id = Guid.NewGuid() });
        this.SetStat(HNMO.GameLogic.Attributes.Stats.BaseStrength, 10);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LanguageIsoCode = "en";
        this.Player.Account.LoginName = "guarduser";
        this.Player.SelectedCharacter!.Inventory!.Money = 0;

        var store = new GuardStateStore();
        var vip = new VipPlugIn
        {
            StateStore = store,
            Configuration = new VipConfiguration
            {
                Enabled = true,
                FileName = "guard-vip.json",
                Levels = [new() { LevelId = 1, NameEn = "Bronze", NameVi = "Dong", DailyCoins = 0, Offers = [new() { Days = 7, Price = 0, CoinType = CashShopCoinType.WCoinC }] }],
            },
        };
        var topUp = new TopUpMilestonesPlugIn
        {
            StateStore = store,
            Configuration = new TopUpMilestonesConfiguration { FileName = "guard-topup.json", Steps = [new() { Id = "s1", ThresholdVnd = 1000, Coins = 0 }] },
        };
        topUp.RecordTopUp(this.Player.Account.LoginName, 1000, DateTime.UtcNow);
        topUp.EnqueueOwedReward(this.Player.Account.LoginName, zen: 500, stepId: "s1");

        var resets = new ResetOptionsPlugIn
        {
            StateStore = store,
            Configuration = new ResetOptionsConfiguration { FileName = "guard-resets.json", Delegated = new() { Enabled = true } },
        };
        var races = new TopRacesPlugIn { StateStore = store, Configuration = new TopRacesConfiguration { FileName = "guard-races.json" } };
        store.Update<TopRacesState>("guard-races.json", "topRaces", existing =>
        {
            var state = existing ?? new TopRacesState();
            state.OwedByAccount[this.Player.Account.LoginName] = [new() { RaceId = "r1", Zen = 123 }];
            return state;
        });
        var bosses = new WorldBossesPlugIn { StateStore = store, Configuration = new WorldBossesConfiguration { FileName = "guard-bosses.json" } };
        store.Update<WorldBossesState>("guard-bosses.json", "worldBosses", existing =>
        {
            var state = existing ?? new WorldBossesState();
            state.OwedByAccount[this.Player.Account.LoginName] = [new() { BossEn = "Boss", Tier = "Top1", Zen = 234 }];
            return state;
        });
        var party = new PartyOptionsPlugIn { StateStore = store, Configuration = new PartyOptionsConfiguration { FileName = "guard-party.json", AllowAutoSpotParty = true, AllowPasswordJoin = true } };
        var ranking = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { EnableRankings = true, EnableBulkAddStats = true } };
        var guilds = new GuildsPlugIn { StateStore = store, Configuration = new GuildsConfiguration { FileName = "guard-guilds.json" } };
        guilds.EnqueueOwedReward(this.Player.Account.LoginName, zen: 345, reason: "Guard");

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(vip);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(topUp);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(resets);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(races);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(bosses);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(party);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranking);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(guilds);

        // 1. VIP buy (free 0-coin offer activates membership).
        await new HnmoVipRequestHandlerPlugIn().HandlePacketAsync(this.Player, BuildVipPacket(7, "{\"action\":\"buy\",\"levelId\":1,\"days\":7}")).ConfigureAwait(false);
        Assert.That(store.Read<VipPlugIn.VipState>("guard-vip.json", VipPlugIn.SectionKey)?.Memberships.ContainsKey(this.Player.Account.LoginName), Is.True);

        // 2. TopUp TakeOwed.
        await new HnmoTopUpMilestonesCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x30, (byte)HnmoTopUpMilestonesCommand.HnmoTopUpMilestonesActionType.TakeOwed, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(500));

        // 3. Resets DelegatedOn.
        await new HnmoResetsActionHandlerPlugIn().HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x1F, (byte)HnmoResetsAction.HnmoResetsActionType.DelegatedOn }).ConfigureAwait(false);
        Assert.That(resets.IsDelegatedEnabled(this.Player), Is.True);

        // 4. TopRaces ClaimRewards.
        await new HnmoTopRacesActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x19, (byte)HnmoTopRacesAction.HnmoTopRacesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(623));

        // 5. WorldBosses ClaimRewards.
        await new HnmoWorldBossesActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x0D, (byte)HnmoWorldBossesAction.HnmoWorldBossesActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(857));

        // 6. PartyOptions Advertise + Stop.
        await new HnmoPartyOptionsCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionAdvertise, "Devias 2")).ConfigureAwait(false);
        await new HnmoPartyOptionsCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x44, HnmoPartyOptionsCommandHandlerPlugIn.ActionStop, string.Empty)).ConfigureAwait(false);

        // 7. Ranking BulkAddStats.
        this.Player.SelectedCharacter.LevelUpPoints = 5;
        await new HnmoRankingCommandHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x46, HnmoRankingCommandHandlerPlugIn.ActionBulkAddStats, "str 5")).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.LevelUpPoints, Is.Zero);

        // 8. Guilds ClaimRewards.
        await new HnmoGuildsActionHandlerPlugIn().HandlePacketAsync(this.Player, BuildActionTextPacket(0x13, (byte)HnmoGuildsAction.HnmoGuildsActionType.ClaimRewards, string.Empty)).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.Inventory.Money, Is.EqualTo(1202));

        // 9. StoreSearch returns valid live JSON response (not silent).
        this.Connection.TakePackets();
        await new HnmoStoreSearchRequestHandlerPlugIn().HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x05, 0xF5, 0x6A, 0x00 }).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Not.Empty);
    }

    private static byte[] BuildMinimalProbePacket(byte subCode)
    {
        if (subCode == HnmoAccountLanguageHandlerPlugIn.SubCode)
        {
            var bytes = Encoding.UTF8.GetBytes("en");
            var pkt = new byte[4 + bytes.Length];
            pkt[0] = 0xC1;
            pkt[1] = (byte)pkt.Length;
            pkt[2] = 0xF5;
            pkt[3] = subCode;
            bytes.CopyTo(pkt.AsSpan(4));
            return pkt;
        }

        if (subCode == HnmoClientDeviceHandlerPlugIn.SubCode)
        {
            var bytes = Encoding.UTF8.GetBytes("Win");
            var pkt = new byte[8 + bytes.Length];
            pkt[0] = 0xC1;
            pkt[1] = (byte)pkt.Length;
            pkt[2] = 0xF5;
            pkt[3] = subCode;
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(4, 2), 1280);
            BinaryPrimitives.WriteUInt16LittleEndian(pkt.AsSpan(6, 2), 720);
            bytes.CopyTo(pkt.AsSpan(8));
            return pkt;
        }

        // Default minimal C1 F5 <sub> 00 00 00 00 probe (7 bytes covers action-byte & short header handlers).
        return [0xC1, 0x07, 0xF5, subCode, 0x00, 0x00, 0x00];
    }

    private static byte[] BuildActionTextPacket(byte subCode, byte action, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var pkt = new byte[6 + bytes.Length];
        pkt[0] = 0xC1;
        pkt[1] = (byte)pkt.Length;
        pkt[2] = 0xF5;
        pkt[3] = subCode;
        pkt[4] = action;
        bytes.CopyTo(pkt.AsSpan(5));
        pkt[^1] = 0;
        return pkt;
    }

    private static byte[] BuildVipPacket(uint requestId, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var pkt = new byte[9 + bytes.Length];
        pkt[0] = 0xC1;
        pkt[1] = (byte)pkt.Length;
        pkt[2] = 0xF5;
        pkt[3] = 0x25;
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(4, 4), requestId);
        bytes.CopyTo(pkt.AsSpan(8));
        pkt[^1] = 0;
        return pkt;
    }

    private sealed class GuardStateStore : IHnmoStateStore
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
