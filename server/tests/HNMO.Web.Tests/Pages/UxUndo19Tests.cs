// <copyright file="UxUndo19Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-19 tests for <see cref="FactoryDefaultResetGuard"/>:
/// pre-reset snapshot capture, explicit confirmation, 1-click Undo after reset, EN/VI text, and secret-free logging.
/// </summary>
[TestFixture]
public class UxUndo19Tests
{
    [Test]
    public void UnconfirmedReset_IsRefused_WithoutModifyingStateOrHistory()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var current = new PanelPlugInState(true, "{\"ExpMultiplier\":5.0}");
        var defaults = new PanelPlugInState(true, "{\"ExpMultiplier\":1.0}");
        var applyCalled = false;

        var result = FactoryDefaultResetGuard.ExecuteGuardedReset(
            history,
            "/rates",
            [new FactoryDefaultResetGuard.ResetPlugInTarget(pluginId, "Rates Configuration", current, defaults)],
            isConfirmed: false,
            applyDefault: target =>
            {
                applyCalled = true;
                return target.DefaultState;
            });

        Assert.That(result.Applied, Is.False);
        Assert.That(result.SnapshotCaptured, Is.False);
        Assert.That(result.CapturedSave, Is.Null);
        Assert.That(applyCalled, Is.False);
        Assert.That(history.LastOf("/rates"), Is.Null);
        Assert.That(result.RefusalReasonEn, Does.Contain("confirmation").IgnoreCase);
        Assert.That(result.RefusalReasonVi, Does.Contain("xác nhận").IgnoreCase);
    }

    [Test]
    public void ConfirmedReset_CapturesPreResetSnapshot_AndSupportsOneClickUndo()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var customState = new PanelPlugInState(true, "{\"ExpMultiplier\":7.5,\"DropRate\":2.0}");
        var defaultState = new PanelPlugInState(true, "{\"ExpMultiplier\":1.0,\"DropRate\":1.0}");
        var liveStore = new Dictionary<Guid, PanelPlugInState> { [pluginId] = customState };

        var result = FactoryDefaultResetGuard.ExecuteGuardedReset(
            history,
            "/rates",
            [new FactoryDefaultResetGuard.ResetPlugInTarget(pluginId, "Rates Configuration", customState, defaultState)],
            isConfirmed: true,
            applyDefault: target =>
            {
                liveStore[target.PluginId] = target.DefaultState;
                return target.DefaultState;
            });

        Assert.That(result.Applied, Is.True);
        Assert.That(result.SnapshotCaptured, Is.True);
        Assert.That(result.CapturedSave, Is.Not.Null);
        Assert.That(liveStore[pluginId], Is.EqualTo(defaultState));
        Assert.That(history.LastOf("/rates"), Is.Not.Null);

        var undone = FactoryDefaultResetGuard.UndoLastReset(
            history,
            "/rates",
            (id, prior) => liveStore[id] = prior);

        Assert.That(undone, Is.True);
        Assert.That(liveStore[pluginId], Is.EqualTo(customState));
        Assert.That(history.LastOf("/rates"), Is.Null);
    }

    [Test]
    public void ConfirmationPrompt_HasEnAndViParity_WithSortedSettingNames()
    {
        var p1 = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var p2 = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var prompt = FactoryDefaultResetGuard.BuildConfirmationPrompt(
            "/seasons",
            [
                new FactoryDefaultResetGuard.ResetPlugInTarget(p2, "Ports", new PanelPlugInState(true, "{}"), new PanelPlugInState(true, "{}")),
                new FactoryDefaultResetGuard.ResetPlugInTarget(p1, "Arena Season", new PanelPlugInState(true, "{}"), new PanelPlugInState(true, "{}")),
            ]);

        Assert.That(prompt.SettingNames, Is.EqualTo(new[] { "Arena Season", "Ports" }));
        Assert.That(prompt.MessageEn, Does.Contain("Arena Season, Ports"));
        Assert.That(prompt.MessageEn, Does.Contain("1 click"));
        Assert.That(prompt.MessageVi, Does.Contain("Arena Season, Ports"));
        Assert.That(prompt.MessageVi, Does.Contain("hoàn tác"));
    }

    [Test]
    public void GuardedReset_LogsOnlySettingNames_NeverSecrets()
    {
        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var current = new PanelPlugInState(true, "{\"ApiKey\":\"super-secret-key-999\",\"Password\":\"hunter2\",\"Token\":\"tok_abc\"}");
        var defaults = new PanelPlugInState(false, "{\"ApiKey\":\"\",\"Password\":\"\",\"Token\":\"\"}");

        var result = FactoryDefaultResetGuard.ExecuteGuardedReset(
            history,
            "/host-integrations",
            [new FactoryDefaultResetGuard.ResetPlugInTarget(pluginId, "Webhook Integration", current, defaults)],
            isConfirmed: true);

        Assert.That(result.Applied, Is.True);
        Assert.That(result.LoggedSettingNames, Is.EqualTo(new[] { "Webhook Integration" }));
        Assert.That(result.AuditLogLine, Does.Contain("Webhook Integration"));
        Assert.That(result.AuditLogLine, Does.Not.Contain("super-secret-key-999"));
        Assert.That(result.AuditLogLine, Does.Not.Contain("hunter2"));
        Assert.That(result.AuditLogLine, Does.Not.Contain("tok_abc"));
    }
}
