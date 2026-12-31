// <copyright file="UxUndo26Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-26 tests for <see cref="PanelSaveHistoryQueryService"/>:
/// search/filter by section, date range, actor, and text; pinned snapshot immunity from FIFO eviction; and max-5 pin-cap enforcement.
/// </summary>
[TestFixture]
public class UxUndo26Tests
{
    [Test]
    public void Query_FiltersBySectionDateRangeActorAndText()
    {
        var service = new PanelSaveHistoryQueryService();
        var t0 = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);

        var s1 = service.AddSnapshot("Rates", t0, "host-a", "ExpMultiplier 1 -> 5");
        var s2 = service.AddSnapshot("Rates", t0.AddHours(1), "host-b", "DropRate 1 -> 2");
        service.AddSnapshot("Shops", t0.AddHours(2), "host-a", "RepairCost 1 -> 0.5");

        service.PinSnapshot(s1.SnapshotId, "Before Launch Day Rates");

        Assert.That(service.Query(new(Section: "Rates")).Count, Is.EqualTo(2));
        Assert.That(service.Query(new(Actor: "host-a")).Count, Is.EqualTo(2));
        Assert.That(service.Query(new(FromUtc: t0.AddMinutes(30), ToUtc: t0.AddMinutes(90))).Select(s => s.SnapshotId), Is.EqualTo(new[] { s2.SnapshotId }));
        Assert.That(service.Query(new(SearchText: "Launch Day")).Select(s => s.SnapshotId), Is.EqualTo(new[] { s1.SnapshotId }));
        Assert.That(service.Query(new(PinnedOnly: true)).Select(s => s.SnapshotId), Is.EqualTo(new[] { s1.SnapshotId }));
    }

    [Test]
    public void PinnedSnapshot_IsImmuneFromFifoRetentionEviction()
    {
        var service = new PanelSaveHistoryQueryService(unpinnedRetentionCap: 3);
        var baseTime = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

        var pinned = service.AddSnapshot("Rates", baseTime, "host", "Initial Launch Rates");
        var pinResult = service.PinSnapshot(pinned.SnapshotId, "Before Launch Day Rates");
        Assert.That(pinResult.Succeeded, Is.True);

        // Add 5 more unpinned snapshots; only 3 unpinned should remain, while pinned stays intact.
        for (var i = 1; i <= 5; i++)
        {
            service.AddSnapshot("Rates", baseTime.AddMinutes(i), "host", $"Update #{i}");
        }

        var allRates = service.Query(new(Section: "Rates"));
        Assert.That(allRates.Count, Is.EqualTo(4));
        Assert.That(allRates.Any(s => s.SnapshotId == pinned.SnapshotId && s.IsPinned), Is.True);
        Assert.That(allRates.Where(s => !s.IsPinned).Select(s => s.Summary), Is.EqualTo(new[] { "Update #5", "Update #4", "Update #3" }));
    }

    [Test]
    public void PinCap_RejectsSixthPinPerSection_WithEnAndViMessages()
    {
        var service = new PanelSaveHistoryQueryService();
        var baseTime = new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc);

        var ids = new List<Guid>();
        for (var i = 1; i <= 6; i++)
        {
            ids.Add(service.AddSnapshot("Events", baseTime.AddMinutes(i), "host", $"Event #{i}").SnapshotId);
        }

        for (var i = 0; i < 5; i++)
        {
            var res = service.PinSnapshot(ids[i], $"Pin #{i + 1}");
            Assert.That(res.Succeeded, Is.True);
        }

        var sixth = service.PinSnapshot(ids[5], "Pin #6");
        Assert.That(sixth.Succeeded, Is.False);
        Assert.That(sixth.MessageEn, Does.Contain("5").And.Contain("unpin"));
        Assert.That(sixth.MessageVi, Does.Contain("5").And.Contain("bỏ ghim"));

        // Different section can still pin independently.
        var ratesSnap = service.AddSnapshot("Rates", baseTime, "host", "Rates #1");
        Assert.That(service.PinSnapshot(ratesSnap.SnapshotId, "Launch").Succeeded, Is.True);
    }
}
