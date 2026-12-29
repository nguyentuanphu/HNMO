// <copyright file="HnmoF5PartATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView.Originals;
using HNMO.GameServer.Tests.RemoteView;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Tests for the Part A custom F5 view plug-ins (18) and C2S sub-packet handlers (24).</summary>
[TestFixture]
internal sealed class HnmoF5PartATests : ViewTestBase
{
    private const byte F5GroupKey = 0xF5;
    private static readonly (Type HandlerType, byte SubCode, int ValidLength)[] AllHandlers =
    [
        (typeof(HnmoMissionsRequestHandlerPlugIn), 0x08, 4),
        (typeof(HnmoMissionsActionHandlerPlugIn), 0x0A, 5),
        (typeof(HnmoGuildsRequestHandlerPlugIn), 0x11, 4),
        (typeof(HnmoGuildsActionHandlerPlugIn), 0x13, 5),
        (typeof(HnmoCommunityRequestHandlerPlugIn), 0x14, 4),
        (typeof(HnmoCommunityActionHandlerPlugIn), 0x16, 5),
        (typeof(HnmoGiftCodesRequestHandlerPlugIn), 0x1A, 4),
        (typeof(HnmoGiftCodesActionHandlerPlugIn), 0x1C, 5),
        (typeof(HnmoAccountSafetyRequestHandlerPlugIn), 0x20, 4),
        (typeof(HnmoAccountSafetyActionHandlerPlugIn), 0x22, 10),
        (typeof(HnmoGiftCodeRedeemExtendedHandlerPlugIn), 0x23, 72),
        (typeof(HnmoGiftBoxRequestHandlerPlugIn), 0x27, 8),
        (typeof(HnmoLuckyNumberCommandHandlerPlugIn), 0x34, 9),
        (typeof(HnmoMarriageCommandHandlerPlugIn), 0x36, 53),
        (typeof(HnmoMarketCommandHandlerPlugIn), 0x38, 59),
        (typeof(HnmoJewelBankCommandHandlerPlugIn), 0x3A, 10),
        (typeof(HnmoCatchupCapRequestHandlerPlugIn), 0x3C, 4),
        (typeof(HnmoLeftoversCommandHandlerPlugIn), 0x40, 5),
        (typeof(HnmoMountChainCommandHandlerPlugIn), 0x42, 5),
        (typeof(HnmoCustomRanksCommandHandlerPlugIn), 0x48, 5),
        (typeof(HnmoEscrowCommandHandlerPlugIn), 0x4C, 5),
        (typeof(HnmoItemStackCommandHandlerPlugIn), 0x50, 8),
        (typeof(HnmoArenaTravelRequestHandlerPlugIn), 0x52, 6),
        (typeof(HnmoBugReportCommandHandlerPlugIn), 0x54, 6),
    ];

    /// <summary>Verifies all 18 Part A RemoteView plug-ins emit exact C2 F5:&lt;subcode&gt; frames.</summary>
    [Test]
    public async Task AllEighteenViewsSendExpectedF5SubCodeFramesAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        const string json = "{\"ok\":true}";

        var calls = new (byte SubCode, Func<ValueTask> Invoke, bool HasRequestId)[]
        {
            (0x09, () => new HnmoMissionsViewPlugIn(this.Player).ShowMissionsAsync(json, true), false),
            (0x12, () => new HnmoGuildsViewPlugIn(this.Player).ShowGuildsAsync(json, true), false),
            (0x15, () => new HnmoCommunityViewPlugIn(this.Player).ShowCommunityAsync(json, true), false),
            (0x1B, () => new HnmoGiftCodesViewPlugIn(this.Player).ShowGiftCodesAsync(json, true), false),
            (0x21, () => new HnmoAccountSafetyViewPlugIn(this.Player).ShowAccountSafetyAsync(json, true), false),
            (0x28, () => new HnmoGiftBoxViewPlugIn(this.Player).ShowGiftBoxAsync(0x01020304u, json), true),
            (0x35, () => new HnmoLuckyNumberViewPlugIn(this.Player).ShowLuckyNumberAsync(json, true), false),
            (0x37, () => new HnmoMarriageViewPlugIn(this.Player).ShowMarriageAsync(json, true), false),
            (0x39, () => new HnmoMarketViewPlugIn(this.Player).ShowMarketAsync(json, true), false),
            (0x3B, () => new HnmoJewelBankViewPlugIn(this.Player).ShowJewelBankAsync(json, true), false),
            (0x3D, () => new HnmoCatchupCapViewPlugIn(this.Player).ShowCatchupCapAsync(json, true), false),
            (0x41, () => new HnmoLeftoversViewPlugIn(this.Player).ShowLeftoversAsync(json, true), false),
            (0x43, () => new HnmoMountChainViewPlugIn(this.Player).ShowMountChainAsync(json, true), false),
            (0x49, () => new HnmoCustomRanksViewPlugIn(this.Player).ShowCustomRanksStateAsync(json, true), false),
            (0x4D, () => new HnmoEscrowViewPlugIn(this.Player).ShowEscrowAsync(json, true), false),
            (0x51, () => new HnmoItemStackViewPlugIn(this.Player).ShowItemStacksAsync(json), false),
            (0x53, () => new HnmoArenaTravelViewPlugIn(this.Player).ShowArenaTravelAsync(json), false),
            (0x55, () => new HnmoBugReportViewPlugIn(this.Player).ShowBugReportsAsync(json), false),
        };

        Assert.That(calls, Has.Length.EqualTo(18));
        foreach (var (subCode, invoke, hasRequestId) in calls)
        {
            _ = this.Connection.TakePackets();
            await invoke().ConfigureAwait(false);
            var packets = this.Connection.TakePackets();
            Assert.That(packets, Has.Count.EqualTo(1), $"Packet count for F5:{subCode:X2}");
            var sent = packets[0];
            Assert.That(sent[0], Is.EqualTo(0xC2), $"Frame for F5:{subCode:X2}");
            Assert.That(sent[3], Is.EqualTo(F5GroupKey), $"Group for F5:{subCode:X2}");
            Assert.That(sent[4], Is.EqualTo(subCode), $"Subcode for F5:{subCode:X2}");
            var payloadOffset = hasRequestId ? 9 : 5;
            if (hasRequestId)
            {
                Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(sent.AsSpan(5, 4)), Is.EqualTo(0x01020304u));
            }

            var decoded = Encoding.UTF8.GetString(sent, payloadOffset, sent.Length - payloadOffset).TrimEnd('\0');
            Assert.That(decoded, Is.EqualTo(json), $"Payload for F5:{subCode:X2}");
        }
    }

    /// <summary>Verifies all 24 C2S handlers belong to group F5, reject pre-world callers, reject truncated packets, and enforce rate limits.</summary>
    [Test]
    public async Task AllTwentyFourHandlersEnforceGroupStateLengthAndRateLimitAsync()
    {
        Assert.That(AllHandlers, Has.Length.EqualTo(24));

        // Before entering world: register AccountSafetyPlugIn and verify no response is sent.
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, AccountSafetyPlugIn>();
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        foreach (var (handlerType, subCode, validLength) in AllHandlers)
        {
            var group = handlerType.GetCustomAttribute<BelongsToGroupAttribute>(false);
            Assert.That(group?.GroupKey, Is.EqualTo(F5GroupKey), handlerType.Name);

            var handler = (ISubPacketHandlerPlugIn)Activator.CreateInstance(handlerType)!;
            Assert.That(handler.Key, Is.EqualTo(subCode), handlerType.Name);
            Assert.That(handler.IsEncryptionExpected, Is.False, handlerType.Name);

            // Pre-world caller rejected safely.
            var valid = BuildPacket(subCode, validLength);
            _ = this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, valid).ConfigureAwait(false);
            Assert.That(this.Connection.TakePackets(), Is.Empty, $"{handlerType.Name} pre-world");
        }

        // Now enter world and check truncated packet & rate limit enforcement.
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MissionsPlugIn>();
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var fakeTime = new ManualTimeProvider();
        foreach (var (handlerType, subCode, validLength) in AllHandlers)
        {
            var handler = (ISubPacketHandlerPlugIn)Activator.CreateInstance(handlerType)!;
            var limiter = new HnmoPacketRateLimiter(1, 0.0, fakeTime);
            handlerType.GetProperty("RateLimiter", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(handler, limiter);

            var tooShort = BuildPacket(subCode, validLength - 1);
            await handler.HandlePacketAsync(this.Player, tooShort).ConfigureAwait(false);

            // A short packet must not consume the single token; the first valid call consumes it.
            Assert.That(limiter.TryTake(this.Player), Is.True, $"{handlerType.Name} first token");
            Assert.That(limiter.TryTake(this.Player), Is.False, $"{handlerType.Name} rate limited");
        }

        // Verify a rate-limited request handler suppresses the second response.
        var missionsHandler = new HnmoMissionsRequestHandlerPlugIn();
        typeof(HnmoMissionsRequestHandlerPlugIn).GetProperty("RateLimiter", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(missionsHandler, new HnmoPacketRateLimiter(1, 0.0, fakeTime));
        _ = this.Connection.TakePackets();
        await missionsHandler.HandlePacketAsync(this.Player, BuildPacket(0x08, 4)).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Has.Count.EqualTo(1));
        await missionsHandler.HandlePacketAsync(this.Player, BuildPacket(0x08, 4)).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    /// <summary>Verifies C2S handlers dispatch to registered GameLogic plug-ins and emit matching F5 responses.</summary>
    [Test]
    public async Task RegisteredFeatureHandlersDispatchAndEmitStateAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MissionsPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GuildsPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GiftCodesPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, AccountSafetyPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, JewelBankPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MarketPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MarriagePlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CustomRanksPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, EscrowContractsPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ItemStacksPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerStateChangedPlugIn, LuckyNumberPlugIn>();

        await this.EnterAsync(Extended).ConfigureAwait(false);

        var dispatches = new (ISubPacketHandlerPlugIn Handler, byte[] Packet, byte ExpectedSubCode)[]
        {
            (new HnmoMissionsRequestHandlerPlugIn(), BuildPacket(0x08, 4), 0x09),
            (new HnmoGuildsRequestHandlerPlugIn(), BuildPacket(0x11, 4), 0x12),
            (new HnmoGiftCodesRequestHandlerPlugIn(), BuildPacket(0x1A, 4), 0x1B),
            (new HnmoAccountSafetyRequestHandlerPlugIn(), BuildPacket(0x20, 4), 0x21),
            (new HnmoLuckyNumberCommandHandlerPlugIn(), BuildPacket(0x34, 9), 0x35),
            (new HnmoMarriageCommandHandlerPlugIn(), BuildPacket(0x36, 53), 0x37),
            (new HnmoMarketCommandHandlerPlugIn(), BuildPacket(0x38, 59), 0x39),
            (new HnmoJewelBankCommandHandlerPlugIn(), BuildPacket(0x3A, 10), 0x3B),
            (new HnmoCustomRanksCommandHandlerPlugIn(), BuildPacket(0x48, 5), 0x49),
            (new HnmoEscrowCommandHandlerPlugIn(), BuildPacket(0x4C, 5), 0x4D),
            (new HnmoItemStackCommandHandlerPlugIn(), BuildPacket(0x50, 8), 0x51),
        };

        foreach (var (handler, packet, expectedSubCode) in dispatches)
        {
            _ = this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, packet).ConfigureAwait(false);
            var packets = this.Connection.TakePackets();
            Assert.That(packets, Has.Count.EqualTo(1), handler.GetType().Name);
            var sent = packets[0];
            Assert.That(sent[0], Is.EqualTo(0xC2), handler.GetType().Name);
            Assert.That(sent[3], Is.EqualTo(F5GroupKey), handler.GetType().Name);
            Assert.That(sent[4], Is.EqualTo(expectedSubCode), handler.GetType().Name);
        }

        // Verify AccountSafetyAction EnterPin rejects out-of-range PIN (> 9999) without emitting state.
        var badPin = new byte[HnmoAccountSafetyActionRef.Length];
        _ = new HnmoAccountSafetyActionRef(badPin, true)
        {
            Action = HnmoAccountSafetyAction.HnmoAccountSafetyActionType.EnterPin,
            Pin = 10000,
        };
        _ = this.Connection.TakePackets();
        await new HnmoAccountSafetyActionHandlerPlugIn().HandlePacketAsync(this.Player, badPin).ConfigureAwait(false);
        Assert.That(this.Connection.TakePackets(), Is.Empty);
    }

    private static byte[] BuildPacket(byte subCode, int length)
    {
        var data = new byte[length];
        if (subCode == 0x54)
        {
            data[0] = 0xC2;
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1, 2), (ushort)length);
            data[3] = 0xF5;
            data[4] = subCode;
        }
        else
        {
            data[0] = 0xC1;
            data[1] = (byte)length;
            if (length > 2)
            {
                data[2] = 0xF5;
            }

            if (length > 3)
            {
                data[3] = subCode;
            }
        }

        return data;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
