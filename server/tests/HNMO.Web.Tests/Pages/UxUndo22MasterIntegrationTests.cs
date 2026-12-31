// <copyright file="UxUndo22MasterIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.IO;
using System.Text.RegularExpressions;
using Bunit;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-22 Master Integration Guard &amp; Ctrl+Z / History Drawer contract verification:
/// verifies Undo-enabled page registration, atomic-write + quota caps (UX-UNDO-21),
/// EN/VI restore toasts, and safe keyboard shortcuts.
/// </summary>
[TestFixture]
public sealed class UxUndo22MasterIntegrationTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-undo-22-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    [Test]
    public void AllUndoEnabledPages_AreWired_AndIntegrateWithHistoryQuotaAndToasts()
    {
        var pagesDir = FindAdminPanelPagesDirectory();
        var razorFiles = Directory.GetFiles(pagesDir, "*.razor", SearchOption.TopDirectoryOnly);
        var undoEnabledPages = razorFiles.Where(file =>
        {
            var text = File.ReadAllText(file);
            return Regex.IsMatch(text, @"<SaveBar[^>]*DefaultsOf\s*=|<SettingsTools\b");
        }).ToList();

        Assert.That(undoEnabledPages.Count, Is.GreaterThanOrEqualTo(45));

        var history = new PanelSaveHistory();
        var pluginId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var page = "/rates";

        var beforeState = new PanelPlugInState(true, "{\"Exp\":1.0}");
        var afterState = new PanelPlugInState(true, "{\"Exp\":3.0}");

        // Fresh tab records snapshot in PanelSaveHistory and persists atomically within quota (UX-UNDO-21).
        var resetResult = FactoryDefaultResetGuard.ExecuteGuardedReset(
            history,
            page,
            [new FactoryDefaultResetGuard.ResetPlugInTarget(pluginId, "Rates Configuration", afterState, beforeState)],
            isConfirmed: true);
        Assert.That(resetResult.Applied, Is.True);
        Assert.That(resetResult.SnapshotCaptured, Is.True);

        var persisted = history.TryPersistAuditSummary(this._tempDir, page, out var persistResult, maxDirectoryBytes: 65_536);
        Assert.That(persisted, Is.True);
        Assert.That(persistResult.Succeeded, Is.True);

        // EN + VI restore toast parity.
        var okToast = UndoShortcutGuard.BuildRestoreToast(page, succeeded: true);
        var failToast = UndoShortcutGuard.BuildRestoreToast(page, succeeded: false);
        Assert.That(okToast.MessageEn, Does.Contain(page).And.Contain("Restored"));
        Assert.That(okToast.MessageVi, Does.Contain(page).And.Contain("khôi phục"));
        Assert.That(failToast.MessageEn, Does.Contain("unchanged"));
        Assert.That(failToast.MessageVi, Does.Contain("giữ nguyên"));
    }

    [Test]
    public void CtrlZ_InsideTextInput_PreservesNativeUndo_WhileAltShiftZ_OpensHistoryDrawer()
    {
        var ctrlZInInput = UndoShortcutGuard.EvaluateShortcut(
            new UndoShortcutGuard.UndoKeyEvent("z", CtrlKey: true, ActiveElementTagName: "INPUT"));
        Assert.That(ctrlZInInput.OpenHistoryDrawer, Is.False);
        Assert.That(ctrlZInInput.PreventDefault, Is.False);
        Assert.That(ctrlZInInput.PreserveNativeTextUndo, Is.True);

        var ctrlZInTextArea = UndoShortcutGuard.EvaluateShortcut(
            new UndoShortcutGuard.UndoKeyEvent("Z", CtrlKey: true, ActiveElementTagName: "TEXTAREA"));
        Assert.That(ctrlZInTextArea.OpenHistoryDrawer, Is.False);
        Assert.That(ctrlZInTextArea.PreventDefault, Is.False);
        Assert.That(ctrlZInTextArea.PreserveNativeTextUndo, Is.True);

        var altShiftZ = UndoShortcutGuard.EvaluateShortcut(
            new UndoShortcutGuard.UndoKeyEvent("z", AltKey: true, ShiftKey: true, ActiveElementTagName: "BODY"));
        Assert.That(altShiftZ.OpenHistoryDrawer, Is.True);
        Assert.That(altShiftZ.PreventDefault, Is.True);
    }

    [Test]
    public void UndoHistoryShortcutComponent_TriggersDrawerOnAltShiftZ_Only()
    {
        using var ctx = new Bunit.TestContext();
        var openedCount = 0;
        var cut = ctx.Render<UndoHistoryShortcut>(parameters => parameters
            .Add(p => p.OnOpenHistoryDrawer, EventCallback.Factory.Create(this, () => openedCount++))
            .AddChildContent("<input id=\"test-input\" />"));

        var scope = cut.Find(".hnmo-undo-shortcut-scope");
        scope.KeyDown(new KeyboardEventArgs { Key = "z", CtrlKey = true });
        Assert.That(openedCount, Is.EqualTo(0));

        scope.KeyDown(new KeyboardEventArgs { Key = "Z", AltKey = true, ShiftKey = true });
        Assert.That(openedCount, Is.EqualTo(1));
    }

    private static string FindAdminPanelPagesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "server", "src", "Web", "AdminPanel", "Pages");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate server/src/Web/AdminPanel/Pages.");
    }
}
