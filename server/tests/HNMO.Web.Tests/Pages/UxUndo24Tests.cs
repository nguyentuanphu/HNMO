// <copyright file="UxUndo24Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-24 tests for <see cref="PanelRestoreDryRunPlanner"/>:
/// hot-reloadable vs restart-required diffs, identical snapshot no-op, downstream safety warnings, and EN/VI formatting.
/// </summary>
[TestFixture]
public class UxUndo24Tests
{
    [Test]
    public void IdenticalSnapshot_ReturnsNoOpSummary_InEnAndVi()
    {
        var pluginId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var state = new PanelPlugInState(true, "{\"ExpMultiplier\":2.0,\"DropRate\":1.5}");

        var plan = PanelRestoreDryRunPlanner.Plan(
            "/rates",
            [new PanelRestoreDryRunPlanner.RestoreTargetItem(pluginId, "Rates", state, state)]);

        Assert.That(plan.IsNoOp, Is.True);
        Assert.That(plan.FieldsChangedCount, Is.EqualTo(0));
        Assert.That(plan.AffectedItemsCount, Is.EqualTo(0));
        Assert.That(plan.RequiresRealmRestart, Is.False);
        Assert.That(plan.SafetyWarnings, Is.Empty);
        Assert.That(plan.SummaryEn, Does.Contain("No changes").IgnoreCase);
        Assert.That(plan.SummaryVi, Does.Contain("Không có thay đổi").IgnoreCase);
    }

    [Test]
    public void HotReloadableDiff_CountsFields_AndMarksNoRestartRequired()
    {
        var pluginId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var current = new PanelPlugInState(true, "{\"ExpMultiplier\":5.0,\"DropRate\":2.0,\"BonusGold\":1.0}");
        var snapshot = new PanelPlugInState(true, "{\"ExpMultiplier\":2.0,\"DropRate\":1.0,\"BonusGold\":1.0}");

        var plan = PanelRestoreDryRunPlanner.Plan(
            "/rates",
            [new PanelRestoreDryRunPlanner.RestoreTargetItem(pluginId, "Rates", current, snapshot)]);

        Assert.That(plan.IsNoOp, Is.False);
        Assert.That(plan.FieldsChangedCount, Is.EqualTo(2));
        Assert.That(plan.AffectedItemsCount, Is.EqualTo(1));
        Assert.That(plan.RequiresRealmRestart, Is.False);
        Assert.That(plan.SafetyWarnings, Is.Empty);
        Assert.That(plan.SummaryEn, Does.Contain("2 field(s)").And.Contain("Hot-reloadable"));
        Assert.That(plan.SummaryVi, Does.Contain("2 trường").And.Contain("Áp dụng nóng"));
    }

    [Test]
    public void PortAndDbLimitDiff_RequiresRealmRestart_AndEmitsSafetyWarningsInEnAndVi()
    {
        var p1 = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var p2 = Guid.Parse("44444444-4444-4444-4444-444444444444");

        var plan = PanelRestoreDryRunPlanner.Plan(
            "/host-settings",
            [
                new PanelRestoreDryRunPlanner.RestoreTargetItem(
                    p1,
                    "Ports",
                    new PanelPlugInState(true, "{\"GamePort\":55901}"),
                    new PanelPlugInState(true, "{\"GamePort\":55900}")),
                new PanelRestoreDryRunPlanner.RestoreTargetItem(
                    p2,
                    "Database Pool",
                    new PanelPlugInState(true, "{\"MaxConnections\":60}"),
                    new PanelPlugInState(false, "{\"MaxConnections\":30}")),
            ]);

        Assert.That(plan.IsNoOp, Is.False);
        Assert.That(plan.FieldsChangedCount, Is.EqualTo(3)); // GamePort + IsActive + MaxConnections
        Assert.That(plan.AffectedItemsCount, Is.EqualTo(2));
        Assert.That(plan.RequiresRealmRestart, Is.True);
        Assert.That(plan.SafetyWarnings.Select(w => w.Code), Is.EquivalentTo(new[] { "PORT_CHANGE", "DB_LIMIT_CHANGE", "ACTIVE_STATE_TOGGLE" }));
        Assert.That(plan.SummaryEn, Does.Contain("3 field(s)").And.Contain("Realm restart required").And.Contain("Port").And.Contain("Database"));
        Assert.That(plan.SummaryVi, Does.Contain("3 trường").And.Contain("Cần khởi động lại").And.Contain("cổng").And.Contain("cơ sở dữ liệu"));
    }
}
