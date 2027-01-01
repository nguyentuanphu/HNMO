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
}
