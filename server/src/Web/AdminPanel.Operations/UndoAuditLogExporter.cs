// <copyright file="UndoAuditLogExporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>
/// Deterministic exporter for <see cref="PanelSaveHistory"/> and restore audit events as safe JSON or CSV,
/// with strict secret/password redaction and CSV formula-injection neutralization (<c>= + - @</c>).
/// </summary>
public static class UndoAuditLogExporter
{
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Input audit event representing a page save or Undo/Restore action.</summary>
    /// <param name="TimestampUtc">UTC timestamp of the event.</param>
    /// <param name="Page">AdminPanel page route.</param>
    /// <param name="Action">Action kind (e.g. <c>save</c> or <c>restore</c>).</param>
    /// <param name="PluginId">Affected plug-in ID.</param>
    /// <param name="BeforeJson">Configuration JSON before the action.</param>
    /// <param name="AfterJson">Configuration JSON after the action.</param>
    /// <param name="Actor">Acting administrator identifier.</param>
    public sealed record UndoAuditEvent(
        DateTime TimestampUtc,
        string Page,
        string Action,
        Guid PluginId,
        string? BeforeJson,
        string? AfterJson,
        string Actor = "host");

    /// <summary>Sanitized audit record emitted in JSON/CSV exports.</summary>
    /// <param name="TimestampUtc">ISO-8601 UTC timestamp.</param>
    /// <param name="Page">AdminPanel page route.</param>
    /// <param name="Action">Action kind.</param>
    /// <param name="PluginId">Plug-in ID.</param>
    /// <param name="Actor">Sanitized actor.</param>
    /// <param name="BeforeSanitized">Redacted before JSON.</param>
    /// <param name="AfterSanitized">Redacted after JSON.</param>
    public sealed record SanitizedAuditRecord(
        string TimestampUtc,
        string Page,
        string Action,
        Guid PluginId,
        string Actor,
        string BeforeSanitized,
        string AfterSanitized);

    /// <summary>Builds deterministic sanitized records from <see cref="PanelSaveHistory"/> and optional restore events.</summary>
    /// <param name="history">The save history.</param>
    /// <param name="page">The page route.</param>
    /// <param name="actor">The actor label for history saves.</param>
    /// <param name="restoreEvents">Optional restore events to merge.</param>
    /// <returns>Deterministically ordered sanitized records.</returns>
    public static IReadOnlyList<SanitizedAuditRecord> BuildRecords(
        PanelSaveHistory history,
        string page,
        string actor = "host",
        IReadOnlyList<UndoAuditEvent>? restoreEvents = null)
    {
        var events = new List<UndoAuditEvent>();
        foreach (var save in history.HistoryOf(page))
        {
            foreach (var change in save.Changes)
            {
                events.Add(new UndoAuditEvent(
                    save.AtUtc,
                    save.Page,
                    "save",
                    change.PluginId,
                    change.Before.Settings,
                    change.After.Settings,
                    actor));
            }
        }

        if (restoreEvents is not null)
        {
            events.AddRange(restoreEvents);
        }

        return BuildRecords(events);
    }

    /// <summary>Builds deterministic sanitized records from a list of audit events.</summary>
    /// <param name="events">The audit events.</param>
    /// <returns>Deterministically ordered sanitized records.</returns>
    public static IReadOnlyList<SanitizedAuditRecord> BuildRecords(IEnumerable<UndoAuditEvent> events) =>
        events
            .OrderBy(e => e.TimestampUtc)
            .ThenBy(e => e.Page, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Action, StringComparer.Ordinal)
            .ThenBy(e => e.PluginId)
            .Select(e => new SanitizedAuditRecord(
                e.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                e.Page,
                e.Action,
                e.PluginId,
                string.IsNullOrWhiteSpace(e.Actor) ? "host" : e.Actor.Trim(),
                PanelSaveHistory.StripSecretsFromJson(e.BeforeJson),
                PanelSaveHistory.StripSecretsFromJson(e.AfterJson)))
            .ToList();

    /// <summary>Exports sanitized audit events as deterministic JSON.</summary>
    /// <param name="events">The audit events.</param>
    /// <returns>JSON array string.</returns>
    public static string ExportJson(IEnumerable<UndoAuditEvent> events) =>
        JsonSerializer.Serialize(BuildRecords(events));

    /// <summary>Exports sanitized audit events as safe CSV with formula-injection neutralization.</summary>
    /// <param name="events">The audit events.</param>
    /// <returns>CSV string with <c>\n</c> line endings.</returns>
    public static string ExportCsv(IEnumerable<UndoAuditEvent> events)
    {
        var sb = new StringBuilder();
        sb.Append("TimestampUtc,Page,Action,PluginId,Actor,BeforeSanitized,AfterSanitized\n");
        foreach (var record in BuildRecords(events))
        {
            sb.Append(EscapeCsvCell(record.TimestampUtc)).Append(',')
              .Append(EscapeCsvCell(record.Page)).Append(',')
              .Append(EscapeCsvCell(record.Action)).Append(',')
              .Append(EscapeCsvCell(record.PluginId.ToString("D"))).Append(',')
              .Append(EscapeCsvCell(record.Actor)).Append(',')
              .Append(EscapeCsvCell(record.BeforeSanitized)).Append(',')
              .Append(EscapeCsvCell(record.AfterSanitized)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Neutralizes CSV formula-injection prefixes (<c>= + - @</c>) and RFC-4180 quotes the cell.</summary>
    /// <param name="value">Raw cell value.</param>
    /// <returns>Safe CSV cell.</returns>
    public static string EscapeCsvCell(string? value)
    {
        var text = value ?? string.Empty;
        var trimmedStart = text.TrimStart();
        if (text.Length > 0 && (Array.IndexOf(FormulaTriggerChars, text[0]) >= 0
            || (trimmedStart.Length > 0 && Array.IndexOf(FormulaTriggerChars, trimmedStart[0]) >= 0)))
        {
            text = "'" + text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
