// <copyright file="UxUndo20Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-20 tests for <see cref="PanelOptimisticConcurrencyGuard"/>:
/// deterministic revision hashing, matching-revision pass, stale-tab reject on Save/Undo, and EN/VI parity.
/// </summary>
[TestFixture]
public class UxUndo20Tests
{
    [Test]
    public void MatchingRevision_SucceedsAndAdvancesRevision()
    {
        var guard = new PanelOptimisticConcurrencyGuard();
        var pluginId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var rev1 = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/rates",
            new Dictionary<Guid, PanelPlugInState> { [pluginId] = new(true, "{\"Exp\":1}") });
        var rev2 = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/rates",
            new Dictionary<Guid, PanelPlugInState> { [pluginId] = new(true, "{\"Exp\":2}") });

        guard.SetRevision("/rates", rev1);
        var result = guard.TryCommit("/rates", rev1, rev2, action: "save");

        Assert.That(result.Allowed, Is.True);
        Assert.That(result.CurrentRevision, Is.EqualTo(rev2));
        Assert.That(result.MessageEn, Is.Null);
        Assert.That(result.MessageVi, Is.Null);
        Assert.That(guard.GetCurrentRevision("/rates"), Is.EqualTo(rev2));
    }

    [Test]
    public void StaleTab_AttemptingSaveOrUndo_IsBlockedWithEnAndViPrompt()
    {
        var guard = new PanelOptimisticConcurrencyGuard();
        var pluginId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var rev1 = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/vip",
            new Dictionary<Guid, PanelPlugInState> { [pluginId] = new(true, "{\"Tier\":1}") });
        var rev2 = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/vip",
            new Dictionary<Guid, PanelPlugInState> { [pluginId] = new(true, "{\"Tier\":2}") });
        var staleTabNext = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/vip",
            new Dictionary<Guid, PanelPlugInState> { [pluginId] = new(true, "{\"Tier\":3}") });

        guard.SetRevision("/vip", rev1);

        // Tab A saves first.
        var tabAResult = guard.TryCommit("/vip", rev1, rev2, action: "save");
        Assert.That(tabAResult.Allowed, Is.True);

        // Stale Tab B attempts Save with old rev1 -> blocked.
        var tabBSave = guard.TryCommit("/vip", rev1, staleTabNext, action: "save");
        Assert.That(tabBSave.Allowed, Is.False);
        Assert.That(tabBSave.CurrentRevision, Is.EqualTo(rev2));
        Assert.That(tabBSave.MessageEn, Is.EqualTo("Settings changed in another tab — reload first"));
        Assert.That(tabBSave.MessageVi, Is.EqualTo("Cài đặt đã thay đổi ở tab khác — hãy tải lại trang trước"));

        // Stale Tab B attempts Undo with old rev1 -> blocked, rev2 remains intact.
        var tabBUndo = guard.TryCommit("/vip", rev1, rev1, action: "undo");
        Assert.That(tabBUndo.Allowed, Is.False);
        Assert.That(tabBUndo.Action, Is.EqualTo("undo"));
        Assert.That(tabBUndo.MessageEn, Is.EqualTo("Settings changed in another tab — reload first"));
        Assert.That(tabBUndo.MessageVi, Is.EqualTo("Cài đặt đã thay đổi ở tab khác — hãy tải lại trang trước"));
        Assert.That(guard.GetCurrentRevision("/vip"), Is.EqualTo(rev2));
    }

    [Test]
    public void ComputeRevisionHash_IsDeterministicAcrossDictionaryOrder()
    {
        var p1 = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var p2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var s1 = new PanelPlugInState(true, "{\"A\":1}");
        var s2 = new PanelPlugInState(false, "{\"B\":2}");

        var hashA = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/seasons",
            new Dictionary<Guid, PanelPlugInState> { [p1] = s1, [p2] = s2 });
        var hashB = PanelOptimisticConcurrencyGuard.ComputeRevisionHash(
            "/seasons",
            new Dictionary<Guid, PanelPlugInState> { [p2] = s2, [p1] = s1 });

        Assert.That(hashA, Is.EqualTo(hashB));
        Assert.That(hashA.Length, Is.EqualTo(64));
    }
}
