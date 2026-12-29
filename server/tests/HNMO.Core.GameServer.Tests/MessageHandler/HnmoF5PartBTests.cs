// <copyright file="HnmoF5PartBTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;

/// <summary>Tests the 18 RemoteViews and 27 C2S sub-packet handlers of F5 Part B.</summary>
[TestFixture]
internal sealed class HnmoF5PartBTests : ViewTestBase
{
    private const string SampleJson = """{"ok":true}""";

    private static readonly (Type HandlerType, byte SubCode)[] ExpectedHandlers =
    [
        (typeof(HnmoWorldBossesRequestHandlerPlugIn), 0x0B),
        (typeof(HnmoWorldBossesActionHandlerPlugIn), 0x0D),
        (typeof(HnmoOnboardingRequestHandlerPlugIn), 0x0E),
        (typeof(HnmoOnboardingActionHandlerPlugIn), 0x10),
        (typeof(HnmoTopRacesRequestHandlerPlugIn), 0x17),
        (typeof(HnmoTopRacesActionHandlerPlugIn), 0x19),
        (typeof(HnmoResetsRequestHandlerPlugIn), 0x1D),
        (typeof(HnmoResetsActionHandlerPlugIn), 0x1F),
        (typeof(HnmoTicketLoginHandlerPlugIn), 0x24),
        (typeof(HnmoVipRequestHandlerPlugIn), 0x25),
        (typeof(HnmoMuunCommandHandlerPlugIn), 0x2B),
        (typeof(HnmoTopUpMilestonesCommandHandlerPlugIn), 0x30),
        (typeof(HnmoTimetableCommandHandlerPlugIn), 0x32),
        (typeof(HnmoSeasonPlanRequestHandlerPlugIn), 0x3E),
        (typeof(HnmoPartyOptionsCommandHandlerPlugIn), 0x44),
        (typeof(HnmoRankingCommandHandlerPlugIn), 0x46),
        (typeof(HnmoTeleportNpcCommandHandlerPlugIn), 0x4A),
        (typeof(HnmoVaultPageCommandHandlerPlugIn), 0x4E),
        (typeof(HnmoUltimateAutoPlayRequestHandlerPlugIn), 0x56),
        (typeof(HnmoSeasonNineClientRequestHandlerPlugIn), 0x58),
        (typeof(HnmoPentagramCommandHandlerPlugIn), 0x5B),
        (typeof(HnmoAutoErrorReportHandlerPlugIn), 0x60),
        (typeof(HnmoGremoryCaseRequestHandlerPlugIn), 0x61),
        (typeof(HnmoGremoryCaseClaimHandlerPlugIn), 0x63),
        (typeof(HnmoMatchingCommandHandlerPlugIn), 0x67),
        (typeof(HnmoStoreSearchRequestHandlerPlugIn), 0x6A),
        (typeof(HnmoMuRummyCommandHandlerPlugIn), 0x6C),
    ];

    /// <summary>Verifies all 18 F5 Part B RemoteViews emit exact F5 subcode framing bytes and UTF-8 JSON payloads.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllEighteenViewsEmitExpectedF5SubcodesAsync()
    {
        await this.AssertJsonFrameAsync<IHnmoMuunViewPlugIn>(x => x.ShowMuunAsync(SampleJson, true), 0x2C).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoNewsViewPlugIn>(x => x.ShowNewsNoticeAsync(SampleJson), 0x2A).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoOnboardingViewPlugIn>(x => x.ShowOnboardingAsync(SampleJson, true), 0x0F).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoPartyOptionsViewPlugIn>(x => x.ShowPartyOptionsAsync(SampleJson, true), 0x45).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoPentagramViewPlugIn>(x => x.ShowPentagramAsync(SampleJson), 0x5C).ConfigureAwait(false);

        var hit = await this.ShowOneAsync<IHnmoPentagramViewPlugIn>(x => x.ShowElementalHitAsync(0x1234, 777, 2)).ConfigureAwait(false);
        Assert.That((hit[0], hit[2], hit[3]), Is.EqualTo(((byte)0xC1, (byte)0xF5, (byte)0x5D)));

        await this.AssertJsonFrameAsync<IHnmoRankingViewPlugIn>(x => x.ShowRankingStateAsync(SampleJson), 0x47).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoResetsViewPlugIn>(x => x.ShowResetsAsync(SampleJson, true), 0x1E).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowGremoryCaseListAsync(SampleJson), 0x62).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowGremoryCaseClaimResultAsync(SampleJson), 0x64).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowGremoryCaseNoticeAsync(SampleJson), 0x66).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowMatchingStateAsync(SampleJson), 0x68).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowMatchingNoticeAsync(SampleJson), 0x69).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowStoreSearchResultAsync(SampleJson), 0x6B).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoS9ServerFeaturesViewPlugIn>(x => x.ShowMuRummyStateAsync(SampleJson), 0x6D).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoSeasonNineClientViewPlugIn>(x => x.ShowSeasonNineClientStateAsync(SampleJson), 0x59).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoSeasonPlanViewPlugIn>(x => x.ShowSeasonPlanAsync(SampleJson, true), 0x3F).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoTeleportNpcViewPlugIn>(x => x.ShowTeleportNpcStateAsync(SampleJson), 0x4B).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoTimetableViewPlugIn>(x => x.ShowTimetableAsync(SampleJson, true), 0x33).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoTopRacesViewPlugIn>(x => x.ShowTopRacesAsync(SampleJson, true), 0x18).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoTopUpMilestonesViewPlugIn>(x => x.ShowTopUpMilestonesAsync(SampleJson, true), 0x31).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoUltimateAutoPlayViewPlugIn>(x => x.ShowUltimateAutoPlayPolicyAsync(SampleJson), 0x57).ConfigureAwait(false);
        await this.AssertJsonFrameAsync<IHnmoVaultPageViewPlugIn>(x => x.ShowVaultPagesAsync(SampleJson), 0x4F).ConfigureAwait(false);

        var vip = await this.ShowOneAsync<IHnmoVipViewPlugIn>(x => x.ShowVipAsync(42, SampleJson)).ConfigureAwait(false);
        Assert.That((vip[3], vip[4]), Is.EqualTo(((byte)0xF5, (byte)0x26)));
        Assert.That(Encoding.UTF8.GetString(vip[9..]).TrimEnd('\0'), Is.EqualTo(SampleJson));

        await this.AssertJsonFrameAsync<IHnmoWorldBossesViewPlugIn>(x => x.ShowWorldBossesAsync(SampleJson, true), 0x0C).ConfigureAwait(false);
    }

    /// <summary>Verifies all 27 C2S handlers belong to F5, have unique GUIDs, and safely guard state/bounds/non-Player inputs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllTwentySevenHandlersValidateMetadataAndRejectInvalidInputsSafelyAsync()
    {
        Assert.That(ExpectedHandlers, Has.Length.EqualTo(27));
        var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (handlerType, subCode) in ExpectedHandlers)
        {
            var group = handlerType.GetCustomAttribute<BelongsToGroupAttribute>(false);
            Assert.That(group?.GroupKey, Is.EqualTo((byte)0xF5), handlerType.Name);

            var guid = handlerType.GetCustomAttribute<GuidAttribute>(false)?.Value;
            Assert.That(guid, Is.Not.Null.And.Not.Empty, handlerType.Name);
            Assert.That(guids.Add(guid!), Is.True, $"Duplicate GUID on {handlerType.Name}");

            var handler = (ISubPacketHandlerPlugIn)Activator.CreateInstance(handlerType)!;
            Assert.That(handler.Key, Is.EqualTo(subCode), handlerType.Name);

            // Non-player, truncated, and oversized packets must never throw.
            await handler.HandlePacketAsync(new object(), new byte[4]).ConfigureAwait(false);
            await handler.HandlePacketAsync(this.Player, new byte[2]).ConfigureAwait(false);
            await handler.HandlePacketAsync(this.Player, new byte[4097]).ConfigureAwait(false);

            // Valid-sized buffer in current non-EnteredWorld state must safely no-op.
            var valid = new byte[Math.Max(52, 8)];
            valid[0] = 0xC1;
            valid[1] = (byte)valid.Length;
            valid[2] = 0xF5;
            valid[3] = subCode;
            await handler.HandlePacketAsync(this.Player, valid).ConfigureAwait(false);
        }
    }

    private async Task AssertJsonFrameAsync<TView>(Func<TView, ValueTask> send, byte expectedSubCode)
        where TView : class, HNMO.GameLogic.Views.IViewPlugIn
    {
        var packet = await this.ShowOneAsync(send).ConfigureAwait(false);
        Assert.That(packet.Length, Is.GreaterThan(5), typeof(TView).Name);
        Assert.That(packet[0], Is.EqualTo(0xC2), typeof(TView).Name);
        Assert.That((packet[3], packet[4]), Is.EqualTo(((byte)0xF5, expectedSubCode)), typeof(TView).Name);
        Assert.That(Encoding.UTF8.GetString(packet[5..]).TrimEnd('\0'), Is.EqualTo(SampleJson), typeof(TView).Name);
    }
}
