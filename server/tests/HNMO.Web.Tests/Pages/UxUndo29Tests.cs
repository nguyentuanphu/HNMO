// <copyright file="UxUndo29Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.Web.AdminPanel.Operations;
using NUnit.Framework;

/// <summary>
/// UX-UNDO-29 tests for <see cref="PanelRestoreTimelineFormatter"/>:
/// chronological ordering, CSV formula-injection escaping, and EN + VI Markdown/CSV parity.
/// </summary>
[TestFixture]
public class UxUndo29Tests
{
    [Test]
    public void OrderChronologically_CombinesAllEventKindsInUtcOrder()
    {
        var t0 = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
        var events = new[]
        {
            new PanelRestoreTimelineFormatter.TimelineEvent(t0.AddMinutes(30), PanelRestoreTimelineFormatter.TimelineEventKind.ArchiveImport, "host", "/host", 4, false, true, "Imported archive", "Đã nhập gói"),
            new PanelRestoreTimelineFormatter.TimelineEvent(t0, PanelRestoreTimelineFormatter.TimelineEventKind.Save, "host", "/rates", 2, true, false, "Saved rates", "Đã lưu tỉ lệ"),
            new PanelRestoreTimelineFormatter.TimelineEvent(t0.AddMinutes(20), PanelRestoreTimelineFormatter.TimelineEventKind.FactoryReset, "host", "/shops", 3, false, false, "Reset shops", "Đặt lại cửa hàng"),
            new PanelRestoreTimelineFormatter.TimelineEvent(t0.AddMinutes(10), PanelRestoreTimelineFormatter.TimelineEventKind.Restore, "host", "/rates", 2, true, false, "Restored rates", "Khôi phục tỉ lệ"),
        };

        var ordered = PanelRestoreTimelineFormatter.OrderChronologically(events);

        Assert.That(ordered.Select(e => e.Kind), Is.EqualTo(new[]
        {
            PanelRestoreTimelineFormatter.TimelineEventKind.Save,
            PanelRestoreTimelineFormatter.TimelineEventKind.Restore,
            PanelRestoreTimelineFormatter.TimelineEventKind.FactoryReset,
            PanelRestoreTimelineFormatter.TimelineEventKind.ArchiveImport,
        }));
    }

    [Test]
    public void ExportCsv_NeutralizesFormulaInjectionTriggers()
    {
        var t0 = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var events = new[]
        {
            new PanelRestoreTimelineFormatter.TimelineEvent(t0, PanelRestoreTimelineFormatter.TimelineEventKind.Save, "=CMD()", "/rates", 1, false, false, "+SUM(A1)", "+SUM(A1)"),
            new PanelRestoreTimelineFormatter.TimelineEvent(t0.AddMinutes(1), PanelRestoreTimelineFormatter.TimelineEventKind.Restore, "-1+1", "@evil", 1, false, false, "@HYPERLINK()", "-evil"),
        };

        var csv = PanelRestoreTimelineFormatter.ExportCsv(events, "en");

        Assert.That(csv, Does.Contain("'=CMD()"));
        Assert.That(csv, Does.Contain("'+SUM(A1)"));
        Assert.That(csv, Does.Contain("'-1+1"));
        Assert.That(csv, Does.Contain("'@evil"));
        Assert.That(csv, Does.Contain("'@HYPERLINK()"));
    }

    [Test]
    public void ExportMarkdown_HasEnAndViParity_WithTagsAndPinnedFlag()
    {
        var t0 = new DateTime(2026, 12, 29, 14, 0, 0, DateTimeKind.Utc);
        var events = new[]
        {
            new PanelRestoreTimelineFormatter.TimelineEvent(t0, PanelRestoreTimelineFormatter.TimelineEventKind.Save, "host", "/rates", 2, true, false, "Updated EXP", "Cập nhật EXP"),
            new PanelRestoreTimelineFormatter.TimelineEvent(t0.AddMinutes(5), PanelRestoreTimelineFormatter.TimelineEventKind.FactoryReset, "host", "/ports", 1, false, true, "Reset ports", "Đặt lại cổng"),
        };

        var mdEn = PanelRestoreTimelineFormatter.ExportMarkdown(events, "en");
        var mdVi = PanelRestoreTimelineFormatter.ExportMarkdown(events, "vi");

        Assert.That(mdEn, Does.Contain("Hot-Reload").And.Contain("Restart Required").And.Contain("Yes").And.Contain("Factory Reset"));
        Assert.That(mdVi, Does.Contain("Áp dụng nóng").And.Contain("Cần khởi động lại").And.Contain("Có").And.Contain("Đặt lại gốc"));
    }
}
