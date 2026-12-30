// <copyright file="PanelRestoreTimelineFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Text;

/// <summary>
/// Renders a clean chronological EN + VI timeline combining AdminPanel saves, restores,
/// factory-resets, and archive imports, with formula-injection-safe CSV and Markdown exporters.
/// </summary>
public static class PanelRestoreTimelineFormatter
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Kind of AdminPanel configuration lifecycle event.</summary>
    public enum TimelineEventKind
    {
        /// <summary>Standard AdminPanel page save.</summary>
        Save,

        /// <summary>1-click Undo or snapshot restore.</summary>
        Restore,

        /// <summary>Per-section or page factory-default reset.</summary>
        FactoryReset,

        /// <summary>Migration archive import.</summary>
        ArchiveImport,
    }

    /// <summary>One unified timeline event.</summary>
    /// <param name="TimestampUtc">UTC timestamp.</param>
    /// <param name="Kind">Event kind.</param>
    /// <param name="Actor">Administrator identifier.</param>
    /// <param name="Section">AdminPanel section or page route.</param>
    /// <param name="FieldCount">Number of fields affected.</param>
    /// <param name="IsPinned">Whether the snapshot is pinned.</param>
    /// <param name="RequiresRestart">Whether a realm restart is required (<c>false</c> = hot-reloadable).</param>
    /// <param name="SummaryEn">English event summary.</param>
    /// <param name="SummaryVi">Vietnamese event summary.</param>
    public sealed record TimelineEvent(
        DateTime TimestampUtc,
        TimelineEventKind Kind,
        string Actor,
        string Section,
        int FieldCount,
        bool IsPinned,
        bool RequiresRestart,
        string SummaryEn,
        string SummaryVi);

    /// <summary>Orders timeline events chronologically (oldest to newest) with deterministic tie-breaking.</summary>
    /// <param name="events">Events to order.</param>
    /// <returns>Deterministically ordered events.</returns>
    public static IReadOnlyList<TimelineEvent> OrderChronologically(IEnumerable<TimelineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        return events
            .OrderBy(e => e.TimestampUtc.ToUniversalTime())
            .ThenBy(e => e.Section, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Kind)
            .ThenBy(e => e.Actor, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Exports a chronological EN or VI Markdown timeline table.</summary>
    /// <param name="events">Events to render.</param>
    /// <param name="language"><c>en</c> or <c>vi</c>.</param>
    /// <returns>Markdown table string.</returns>
    public static string ExportMarkdown(IEnumerable<TimelineEvent> events, string language = "en")
    {
        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var ordered = OrderChronologically(events);

        var sb = new StringBuilder();
        sb.AppendLine(isVi
            ? "| Thời gian (UTC) | Loại | Người thực hiện | Mục | Số trường | Ghim | Áp dụng | Tóm tắt |"
            : "| Timestamp (UTC) | Kind | Actor | Section | Fields | Pinned | Apply Mode | Summary |");
        sb.AppendLine("| --- | --- | --- | --- | ---: | --- | --- | --- |");

        foreach (var e in ordered)
        {
            var ts = e.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            var kind = FormatKind(e.Kind, isVi);
            var pinned = e.IsPinned ? (isVi ? "Có" : "Yes") : "-";
            var apply = e.RequiresRestart
                ? (isVi ? "Cần khởi động lại" : "Restart Required")
                : (isVi ? "Áp dụng nóng" : "Hot-Reload");
            var summary = EscapeMarkdownCell(isVi ? e.SummaryVi : e.SummaryEn);

            sb.Append('|').Append(ts)
              .Append('|').Append(kind)
              .Append('|').Append(EscapeMarkdownCell(e.Actor))
              .Append('|').Append(EscapeMarkdownCell(e.Section))
              .Append('|').Append(e.FieldCount.ToString(CultureInfo.InvariantCulture))
              .Append('|').Append(pinned)
              .Append('|').Append(apply)
              .Append('|').Append(summary)
              .AppendLine("|");
        }

        return sb.ToString();
    }

    /// <summary>Exports a chronological EN or VI CSV with formula-injection neutralization (<c>= + - @</c>).</summary>
    /// <param name="events">Events to export.</param>
    /// <param name="language"><c>en</c> or <c>vi</c>.</param>
    /// <returns>Safe CSV string.</returns>
    public static string ExportCsv(IEnumerable<TimelineEvent> events, string language = "en")
    {
        var isVi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        var ordered = OrderChronologically(events);

        var sb = new StringBuilder();
        sb.AppendLine(isVi
            ? "TimestampUtc,Kind,Actor,Section,FieldCount,Pinned,ApplyMode,Summary"
            : "TimestampUtc,Kind,Actor,Section,FieldCount,Pinned,ApplyMode,Summary");

        foreach (var e in ordered)
        {
            var ts = e.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            var kind = FormatKind(e.Kind, isVi);
            var pinned = e.IsPinned ? (isVi ? "Yes" : "Yes") : "No";
            var apply = e.RequiresRestart
                ? (isVi ? "Cần khởi động lại" : "Restart Required")
                : (isVi ? "Áp dụng nóng" : "Hot-Reload");
            var summary = isVi ? e.SummaryVi : e.SummaryEn;

            sb.Append(EscapeCsvCell(ts)).Append(',')
              .Append(EscapeCsvCell(kind)).Append(',')
              .Append(EscapeCsvCell(e.Actor)).Append(',')
              .Append(EscapeCsvCell(e.Section)).Append(',')
              .Append(e.FieldCount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(EscapeCsvCell(pinned)).Append(',')
              .Append(EscapeCsvCell(apply)).Append(',')
              .AppendLine(EscapeCsvCell(summary));
        }

        return sb.ToString();
    }

    /// <summary>Neutralizes CSV formula-injection triggers (<c>= + - @ \t \r</c>) and quotes per RFC 4180.</summary>
    /// <param name="value">Raw cell value.</param>
    /// <returns>Escaped safe CSV cell.</returns>
    public static string EscapeCsvCell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && Array.IndexOf(FormulaTriggerChars, text[0]) >= 0)
        {
            text = "'" + text;
        }

        if (text.IndexOfAny([',', '"', '\n', '\r']) >= 0)
        {
            return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return text;
    }

    private static string EscapeMarkdownCell(string? value) =>
        (value ?? string.Empty).Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static string FormatKind(TimelineEventKind kind, bool isVi) => kind switch
    {
        TimelineEventKind.Save => isVi ? "Lưu" : "Save",
        TimelineEventKind.Restore => isVi ? "Khôi phục" : "Restore",
        TimelineEventKind.FactoryReset => isVi ? "Đặt lại gốc" : "Factory Reset",
        TimelineEventKind.ArchiveImport => isVi ? "Nhập gói" : "Archive Import",
        _ => kind.ToString(),
    };
}
