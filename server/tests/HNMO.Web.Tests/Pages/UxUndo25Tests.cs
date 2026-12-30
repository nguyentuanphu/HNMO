// <copyright file="UxUndo25Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-25 tests for <see cref="PanelSectionFactoryResetService"/>:
/// pre-reset snapshot capture, 1-click rollback of a factory reset, EN/VI confirmation diff, and unknown section rejection.
/// </summary>
[TestFixture]
public class UxUndo25Tests
{
    [Test]
    public void ResetSectionToDefault_CapturesPreResetSnapshot_AndRollsBackInOneClick()
    {
        var service = new PanelSectionFactoryResetService();
        var history = new PanelSaveHistory();
        var ratesId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var customRates = new PanelPlugInState(true, "{\"ExpMultiplier\":8.0,\"DropRate\":2.5}");
        var liveStore = new Dictionary<Guid, PanelPlugInState> { [ratesId] = customRates };

        // Unconfirmed reset returns EN/VI diff preview without mutating liveStore or history.
        var previewOnly = service.ResetSectionToDefault(history, "Rates", customRates, isConfirmed: false, (id, s) => liveStore[id] = s);
        Assert.That(previewOnly.Succeeded, Is.False);
        Assert.That(previewOnly.SnapshotCaptured, Is.False);
        Assert.That(previewOnly.DiffPreview, Is.Not.Null);
        Assert.That(previewOnly.DiffPreview!.FieldsChangedCount, Is.EqualTo(2));
        Assert.That(liveStore[ratesId], Is.EqualTo(customRates));
        Assert.That(history.LastOf("/rates"), Is.Null);

        // Confirmed reset captures snapshot and applies factory defaults.
        var resetResult = service.ResetSectionToDefault(history, "Rates", customRates, isConfirmed: true, (id, s) => liveStore[id] = s);
        Assert.That(resetResult.Succeeded, Is.True);
        Assert.That(resetResult.SnapshotCaptured, Is.True);
        Assert.That(resetResult.CapturedSave, Is.Not.Null);
        Assert.That(resetResult.MessageEn, Does.Contain("1-click undo").IgnoreCase);
        Assert.That(resetResult.MessageVi, Does.Contain("hoàn tác").IgnoreCase);
        Assert.That(liveStore[ratesId].Settings, Is.EqualTo("{\"ExpMultiplier\":1.0,\"DropRate\":1.0}"));

        // 1-click Undo restores customRates cleanly.
        var rolledBack = service.UndoSectionReset(history, "Rates", (id, s) => liveStore[id] = s);
        Assert.That(rolledBack, Is.True);
        Assert.That(liveStore[ratesId], Is.EqualTo(customRates));
        Assert.That(history.LastOf("/rates"), Is.Null);
    }

    [Test]
    public void UnknownSection_IsRejectedCleanly_WithEnAndViMessages()
    {
        var service = new PanelSectionFactoryResetService();
        var history = new PanelSaveHistory();
        var state = new PanelPlugInState(true, "{}");

        var preview = service.PreviewSectionReset("NonExistentSection", state);
        Assert.That(preview.Succeeded, Is.False);
        Assert.That(preview.MessageEn, Does.Contain("Unknown").IgnoreCase);
        Assert.That(preview.MessageVi, Does.Contain("Không tìm thấy").IgnoreCase);

        var reset = service.ResetSectionToDefault(history, "NonExistentSection", state, isConfirmed: true);
        Assert.That(reset.Succeeded, Is.False);
        Assert.That(reset.SnapshotCaptured, Is.False);

        var undo = service.UndoSectionReset(history, "NonExistentSection", (_, _) => { });
        Assert.That(undo, Is.False);
    }

    [Test]
    public void BuiltInCatalog_IncludesRatesShopsEventsAndAutoPlay()
    {
        var service = new PanelSectionFactoryResetService();
        Assert.That(service.RegisteredSections, Is.SupersetOf(new[] { "Rates", "Shops", "Events", "AutoPlay" }));
    }
}
