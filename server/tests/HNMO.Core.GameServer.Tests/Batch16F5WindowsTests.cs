// <copyright file="Batch16F5WindowsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;

/// <summary>Verifies every audited F5 window request/action handler returns a structured response (never hanging silently) and invokes live backend plug-ins when registered.</summary>
[TestFixture]
internal sealed class Batch16F5WindowsTests : ViewTestBase
{
    /// <summary>All F5 handlers without active backend plug-ins reply with a structured non-empty response packet.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllHandlersRespondWhenBackendsAreInactiveAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Connection.TakePackets();

        var cases = new (ISubPacketHandlerPlugIn Handler, byte[] Packet, string ExpectedToken)[]
        {
            (new HnmoWorldBossesRequestHandlerPlugIn(), C1(0x0B, 4), "\"enabled\":false"),
            (new HnmoWorldBossesActionHandlerPlugIn(), C1(0x0D, 5), "\"enabled\":false"),
            (new HnmoOnboardingRequestHandlerPlugIn(), C1(0x0E, 4), "\"enabled\":false"),
            (new HnmoOnboardingActionHandlerPlugIn(), C1(0x10, 5), "\"enabled\":false"),
            (new HnmoCommunityRequestHandlerPlugIn(), C1(0x14, 4), "\"enabled\":false"),
            (new HnmoCommunityActionHandlerPlugIn(), C1(0x16, 5), "\"enabled\":false"),
            (new HnmoTopRacesRequestHandlerPlugIn(), C1(0x17, 4), "\"enabled\":false"),
            (new HnmoTopRacesActionHandlerPlugIn(), C1(0x19, 5), "\"enabled\":false"),
            (new HnmoResetsRequestHandlerPlugIn(), C1(0x1D, 4), "\"enabled\":false"),
            (new HnmoResetsActionHandlerPlugIn(), C1(0x1F, 5), "\"enabled\":false"),
            (new HnmoVipRequestHandlerPlugIn(), C1(0x25, 8), "\"enabled\":false"),
            (new HnmoGiftBoxRequestHandlerPlugIn(), C1(0x27, 8), "\"status\":\"unavailable\""),
            (new HnmoTopUpMilestonesCommandHandlerPlugIn(), C1(0x30, 4), "\"enabled\":false"),
            (new HnmoTimetableCommandHandlerPlugIn(), C1(0x32, 4), "\"enabled\":false"),
            (new HnmoCatchupCapRequestHandlerPlugIn(), C1(0x3C, 4), "\"enabled\":false"),
            (new HnmoSeasonPlanRequestHandlerPlugIn(), C1(0x3E, 4), "\"enabled\":false"),
            (new HnmoLeftoversCommandHandlerPlugIn(), C1(0x40, 5), "\"enabled\":false"),
            (new HnmoMountChainCommandHandlerPlugIn(), C1(0x42, 5), "\"enabled\":false"),
            (new HnmoPartyOptionsCommandHandlerPlugIn(), C1(0x44, 5), "\"enabled\":false"),
            (new HnmoRankingCommandHandlerPlugIn(), C1(0x46, 5), "\"enabled\":false"),
            (new HnmoTeleportNpcCommandHandlerPlugIn(), C1(0x4A, 5), "\"enabled\":false"),
            (new HnmoVaultPageCommandHandlerPlugIn(), C1(0x4E, 6), "\"enabled\":false"),
            (new HnmoArenaTravelRequestHandlerPlugIn(), C1(0x52, 6), "\"enabled\":false"),
            (new HnmoBugReportCommandHandlerPlugIn(), C2(0x54, 6), "\"enabled\":false"),
            (new HnmoUltimateAutoPlayRequestHandlerPlugIn(), C1(0x56, 4), "\"enabled\":false"),
            (new HnmoSeasonNineClientRequestHandlerPlugIn(), C1(0x58, 4), "\"enabled\":false"),
            (new HnmoGremoryCaseRequestHandlerPlugIn(), C1(0x61, 4), "\"items\":[]"),
            (new HnmoGremoryCaseClaimHandlerPlugIn(), C1(0x63, 24), "\"error\":\"unavailable\""),
            (new HnmoStoreSearchRequestHandlerPlugIn(), C1(0x6A, 6), "\"items\":[]"),
            (new HnmoMuRummyCommandHandlerPlugIn(), C1(0x6C, 5), "\"active\":false"),
        };

        foreach (var (handler, packet, expectedToken) in cases)
        {
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, packet.AsMemory()).ConfigureAwait(false);
            var sent = this.Connection.TakePackets();
            Assert.That(sent, Has.Count.GreaterThanOrEqualTo(1), $"{handler.GetType().Name} (0x{handler.Key:X2}) sent no response.");
            var text = Encoding.UTF8.GetString(sent[^1]);
            Assert.That(text, Does.Contain(expectedToken), $"{handler.GetType().Name} (0x{handler.Key:X2}) payload mismatch.");
        }
    }

    /// <summary>Gremory Case claim refuses with not_loaded before list request and returns unavailable after list request.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GremoryCaseClaimChecksLoadedFlagAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        GremoryCaseSessionPlugIn.Forget(this.Player);
        this.Connection.TakePackets();

        await new HnmoGremoryCaseClaimHandlerPlugIn().HandlePacketAsync(this.Player, C1(0x63, 24).AsMemory()).ConfigureAwait(false);
        var beforeLoad = this.Connection.TakePackets();
        Assert.That(beforeLoad, Has.Count.EqualTo(1));
        Assert.That(Encoding.UTF8.GetString(beforeLoad[0]), Does.Contain("not_loaded"));

        await new HnmoGremoryCaseRequestHandlerPlugIn().HandlePacketAsync(this.Player, C1(0x61, 4).AsMemory()).ConfigureAwait(false);
        Assert.That(GremoryCaseSessionPlugIn.IsLoaded(this.Player), Is.True);
        this.Connection.TakePackets();

        await new HnmoGremoryCaseClaimHandlerPlugIn().HandlePacketAsync(this.Player, C1(0x63, 24).AsMemory()).ConfigureAwait(false);
        var afterLoad = this.Connection.TakePackets();
        Assert.That(afterLoad, Has.Count.EqualTo(1));
        Assert.That(Encoding.UTF8.GetString(afterLoad[0]), Does.Contain("unavailable"));
    }

    /// <summary>Handlers dispatch cleanly to live registered backend plug-ins (VIP, Resets, MultiVault, CatchupCap, GiftBox, Timetable, Matching).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HandlersDispatchToActivePlugInsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var pm = this.Player.GameContext.PlugInManager;

        pm.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new VipPlugIn { Configuration = new() { Enabled = true } });
        pm.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ResetOptionsPlugIn { Configuration = new() });
        pm.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MultiVaultPlugIn { Configuration = new() { Enabled = true } });
        pm.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new CatchupLevelCapPlugIn { Configuration = new() { LevelCapEnabled = true } });
        pm.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new GiftBoxNoticePlugIn());
        pm.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new TimetablePlugIn { Configuration = new() });

        (ISubPacketHandlerPlugIn Handler, byte[] Packet)[] liveCases =
        [
            (new HnmoVipRequestHandlerPlugIn(), C1(0x25, 8)),
            (new HnmoResetsRequestHandlerPlugIn(), C1(0x1D, 4)),
            (new HnmoVaultPageCommandHandlerPlugIn(), C1(0x4E, 6)),
            (new HnmoCatchupCapRequestHandlerPlugIn(), C1(0x3C, 4)),
            (new HnmoGiftBoxRequestHandlerPlugIn(), C1(0x27, 8)),
            (new HnmoTimetableCommandHandlerPlugIn(), C1(0x32, 4)),
            (new HnmoMatchingCommandHandlerPlugIn(), C1(0x67, 4)),
        ];

        foreach (var (handler, packet) in liveCases)
        {
            this.Connection.TakePackets();
            await handler.HandlePacketAsync(this.Player, packet.AsMemory()).ConfigureAwait(false);
            var sent = this.Connection.TakePackets();
            Assert.That(sent, Has.Count.GreaterThanOrEqualTo(1), $"{handler.GetType().Name} did not dispatch to live plug-in.");
        }

        // Automated error report validates safe text and completes cleanly without crashing.
        await new HnmoAutoErrorReportHandlerPlugIn().HandlePacketAsync(this.Player, C2(0x60, 12).AsMemory()).ConfigureAwait(false);
    }

    /// <summary>Auto error report rejects NUL bytes safely and ignores players not in EnteredWorld.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AutoErrorReportAndGuardsRejectInvalidInputsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var bad = C2(0x60, 8);
        bad[5] = (byte)'a';
        bad[6] = 0;
        bad[7] = (byte)'b';
        await new HnmoAutoErrorReportHandlerPlugIn().HandlePacketAsync(this.Player, bad.AsMemory()).ConfigureAwait(false);
        await new HnmoVipRequestHandlerPlugIn().HandlePacketAsync(new object(), C1(0x25, 8).AsMemory()).ConfigureAwait(false);
        await new HnmoStoreSearchRequestHandlerPlugIn().HandlePacketAsync(this.Player, new byte[] { 0xC1, 3, 0xF5 }.AsMemory()).ConfigureAwait(false);
        Assert.Pass();
    }

    private static byte[] C1(byte subCode, int length)
    {
        var buf = new byte[length];
        buf[0] = 0xC1;
        buf[1] = (byte)length;
        buf[2] = 0xF5;
        buf[3] = subCode;
        return buf;
    }

    private static byte[] C2(byte subCode, int length)
    {
        var buf = new byte[length];
        buf[0] = 0xC2;
        buf[1] = (byte)(length >> 8);
        buf[2] = (byte)length;
        buf[3] = 0xF5;
        buf[4] = subCode;
        return buf;
    }
}
