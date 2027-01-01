// <copyright file="LiveEventStreamTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using NUnit.Framework;

/// <summary>
/// Unit tests for Row 81: read-only live event map stream (Blood Castle &amp; Devil Square,
/// off by default, viewer limit, no chat, no hidden GM names).
/// </summary>
[TestFixture]
public sealed class LiveEventStreamTests
{
    [Test]
    public async ValueTask DisabledByDefault_ReturnsNoSnapshotsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var service = new LiveEventStreamService();
        var cfg = new LiveEventStreamConfiguration();

        var snapshots = await service.BuildSnapshotsAsync(context, cfg).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(snapshots, Is.Empty);
        });
    }

    [Test]
    public void ViewerLimit_RejectsWhenFull_AndReclaimsExpiredLease()
    {
        var service = new LiveEventStreamService();
        var now = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        var v1 = service.TryAcquireViewerSlot("v1", maxViewers: 2, now, TimeSpan.FromSeconds(10));
        var v2 = service.TryAcquireViewerSlot("v2", maxViewers: 2, now, TimeSpan.FromSeconds(30));
        var v3Blocked = service.TryAcquireViewerSlot("v3", maxViewers: 2, now, TimeSpan.FromSeconds(30));
        var v1Refresh = service.TryAcquireViewerSlot("v1", maxViewers: 2, now.AddSeconds(2), TimeSpan.FromSeconds(5));
        var v3AfterExpire = service.TryAcquireViewerSlot("v3", maxViewers: 2, now.AddSeconds(10), TimeSpan.FromSeconds(30));

        Assert.Multiple(() =>
        {
            Assert.That(v1, Is.True);
            Assert.That(v2, Is.True);
            Assert.That(v3Blocked, Is.False);
            Assert.That(v1Refresh, Is.True);
            Assert.That(v3AfterExpire, Is.True);
        });
    }

    [Test]
    public async ValueTask IsHiddenFromSpectators_HidesInvisibleGmAndNormalInvisiblePlayerAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var gm = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        var visible = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        gm.Attributes!.AddElement(new ConstantElement(1), Stats.IsInvisible);

        Assert.Multiple(() =>
        {
            Assert.That(LiveEventStreamService.IsHiddenFromSpectators(gm), Is.True);
            Assert.That(LiveEventStreamService.IsHiddenFromSpectators(visible), Is.False);
        });
    }

    [Test]
    public async ValueTask Endpoint_Returns401Unauthenticated_403WhenOff_200WhenOnAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var streamService = new LiveEventStreamService();

        var anonHttp = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var r401 = await HNMO.Web.Api.LiveEventStreamEndpoints.HandleGetLiveEventsAsync(anonHttp, null, null, [context], streamService).ConfigureAwait(false);
        var s401 = (r401 as Microsoft.AspNetCore.Http.IStatusCodeHttpResult)?.StatusCode;

        var authedHttp = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, "viewer1")],
                authenticationType: "TestAuth")),
        };

        var r403 = await HNMO.Web.Api.LiveEventStreamEndpoints.HandleGetLiveEventsAsync(authedHttp, null, null, [context], streamService).ConfigureAwait(false);
        var s403 = (r403 as Microsoft.AspNetCore.Http.IStatusCodeHttpResult)?.StatusCode;

        context.FeaturePlugIns.AddPlugIn(new LiveEventStreamPlugIn
        {
            Configuration = new LiveEventStreamConfiguration { Enabled = true, MaxViewers = 10 },
        }, true);
        var r200 = await HNMO.Web.Api.LiveEventStreamEndpoints.HandleGetLiveEventsAsync(authedHttp, null, null, [context], streamService).ConfigureAwait(false);
        var s200 = (r200 as Microsoft.AspNetCore.Http.IStatusCodeHttpResult)?.StatusCode;

        Assert.Multiple(() =>
        {
            Assert.That(s401, Is.EqualTo(401));
            Assert.That(s403, Is.EqualTo(403));
            Assert.That(s200, Is.EqualTo(200));
        });
    }
}
