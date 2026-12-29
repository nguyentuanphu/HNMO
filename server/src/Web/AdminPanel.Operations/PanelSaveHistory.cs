// <copyright file="PanelSaveHistory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>
/// Remembers the plug-in settings from before the last save of each admin page, so that this save can be undone.
/// It is kept in memory only, because settings can hold secrets, and is forgotten when the server restarts.
/// Retains at most <see cref="MaxSnapshotsPerPage"/> saves per page.
/// </summary>
public sealed class PanelSaveHistory
{
    /// <summary>Maximum number of snapshots retained per AdminPanel page to prevent unbounded growth.</summary>
    public const int MaxSnapshotsPerPage = 10;

    private static readonly string[] SecretFieldMarkers =
    [
        "password",
        "secret",
        "token",
        "connectionstring",
        "apikey",
        "privatekey",
        "webhook",
    ];

    private readonly ConcurrentDictionary<string, List<PanelSave>> _history = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _historyLock = new();
    private readonly AsyncLocal<PanelSave?> _current = new();

    /// <summary>Raised when the last save of a page is another one.</summary>
    public event Action? Changed;

    /// <summary>Gets the last save of a page.</summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>The save; <c>null</c> when there is none which can be undone.</returns>
    public PanelSave? LastOf(string page)
    {
        lock (this._historyLock)
        {
            return this._history.TryGetValue(page, out var list) && list.Count > 0 ? list[^1] : null;
        }
    }

    /// <summary>Gets all retained saves of a page (oldest to newest, capped at <see cref="MaxSnapshotsPerPage"/>).</summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>The retained saves.</returns>
    public IReadOnlyList<PanelSave> HistoryOf(string page)
    {
        lock (this._historyLock)
        {
            return this._history.TryGetValue(page, out var list) ? [.. list] : [];
        }
    }

    /// <summary>Collects every change of plug-in settings until the result is disposed as one save of the page.</summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>Ends the save.</returns>
    public IDisposable Begin(string page)
    {
        var save = new PanelSave(page);
        this._current.Value = save;
        return new Scope(this, save);
    }

    /// <summary>Forgets a save, after it was undone.</summary>
    /// <param name="save">The save.</param>
    public void Forget(PanelSave save)
    {
        bool removed;
        lock (this._historyLock)
        {
            removed = this._history.TryGetValue(save.Page, out var list) && list.Remove(save);
            if (removed && list!.Count == 0)
            {
                this._history.TryRemove(save.Page, out _);
            }
        }

        if (removed)
        {
            this.Changed?.Invoke();
        }
    }

    /// <summary>
    /// Exports sanitized audit metadata for a page's retained snapshots (never includes raw passwords, tokens, or secrets).
    /// </summary>
    /// <param name="page">The route of the page.</param>
    /// <returns>Serialized JSON audit metadata.</returns>
    public string ExportAuditSummaryJson(string page)
    {
        var snapshots = this.HistoryOf(page).Select(save => new SnapshotAuditEntry(
            save.Page,
            save.AtUtc,
            save.Changes.Select(c => new SnapshotPluginAuditEntry(
                c.PluginId,
                c.Before.IsActive,
                c.After.IsActive,
                StripSecretsFromJson(c.Before.Settings),
                StripSecretsFromJson(c.After.Settings))).ToList())).ToList();
        return JsonSerializer.Serialize(snapshots);
    }

    /// <summary>
    /// Safely parses persisted snapshot audit JSON, recovering gracefully if truncated or corrupt.
    /// </summary>
    /// <param name="json">The raw JSON content.</param>
    /// <param name="entries">The parsed entries when valid; empty when corrupt.</param>
    /// <param name="warningEn">English warning message when corrupt.</param>
    /// <param name="warningVi">Vietnamese warning message when corrupt.</param>
    /// <returns><c>true</c> when valid; <c>false</c> when truncated or corrupt.</returns>
    public static bool TryParseAuditSummaryJson(
        string? json,
        out IReadOnlyList<SnapshotAuditEntry> entries,
        out string? warningEn,
        out string? warningVi)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            entries = [];
            warningEn = "Snapshot file is empty or truncated; current settings are unchanged.";
            warningVi = "Tệp ảnh chụp cài đặt bị trống hoặc cắt cụt; cài đặt hiện tại vẫn giữ nguyên.";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<SnapshotAuditEntry>>(json);
            if (parsed is null)
            {
                entries = [];
                warningEn = "Snapshot file is corrupt; current settings are unchanged.";
                warningVi = "Tệp ảnh chụp cài đặt bị hỏng; cài đặt hiện tại vẫn giữ nguyên.";
                return false;
            }

            entries = parsed;
            warningEn = null;
            warningVi = null;
            return true;
        }
        catch (JsonException)
        {
            entries = [];
            warningEn = "Snapshot file contains corrupt JSON and was skipped; current settings are unchanged.";
            warningVi = "Tệp ảnh chụp cài đặt chứa JSON bị hỏng nên đã bỏ qua; cài đặt hiện tại vẫn giữ nguyên.";
            return false;
        }
    }

    /// <summary>Strips raw secret/password/token fields from configuration JSON before persisting audit metadata.</summary>
    /// <param name="json">The configuration JSON.</param>
    /// <returns>Sanitized JSON with secret fields redacted.</returns>
    public static string StripSecretsFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "{}";
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
            {
                return "{}";
            }

            RedactSecrets(node);
            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    /// <summary>Adds a written change to the running save, if there is one.</summary>
    /// <param name="pluginId">The plug-in.</param>
    /// <param name="before">The state before.</param>
    /// <param name="after">The written state.</param>
    internal void Record(Guid pluginId, PanelPlugInState before, PanelPlugInState after) => this._current.Value?.Add(pluginId, before, after);

    private static void RedactSecrets(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var key in obj.Select(kvp => kvp.Key).ToList())
            {
                if (SecretFieldMarkers.Any(marker => key.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                {
                    obj[key] = "[REDACTED]";
                }
                else if (obj[key] is { } child)
                {
                    RedactSecrets(child);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is not null)
                {
                    RedactSecrets(item);
                }
            }
        }
    }

    private void RecordCompletedSave(PanelSave save)
    {
        lock (this._historyLock)
        {
            if (!this._history.TryGetValue(save.Page, out var list))
            {
                list = [];
                this._history[save.Page] = list;
            }

            list.Add(save);
            while (list.Count > MaxSnapshotsPerPage)
            {
                list.RemoveAt(0);
            }
        }

        this.Changed?.Invoke();
    }

    /// <summary>Sanitized audit summary for a single page save.</summary>
    /// <param name="Page">The page route.</param>
    /// <param name="AtUtc">Timestamp of the save.</param>
    /// <param name="Changes">Sanitized plug-in changes.</param>
    public sealed record SnapshotAuditEntry(string Page, DateTime AtUtc, IReadOnlyList<SnapshotPluginAuditEntry> Changes);

    /// <summary>Sanitized plug-in change metadata without raw secrets.</summary>
    /// <param name="PluginId">The plug-in ID.</param>
    /// <param name="WasActive">Active state before save.</param>
    /// <param name="IsActive">Active state after save.</param>
    /// <param name="BeforeSanitized">Sanitized JSON before save.</param>
    /// <param name="AfterSanitized">Sanitized JSON after save.</param>
    public sealed record SnapshotPluginAuditEntry(Guid PluginId, bool WasActive, bool IsActive, string BeforeSanitized, string AfterSanitized);

    private sealed class Scope(PanelSaveHistory history, PanelSave save) : IDisposable
    {
        public void Dispose()
        {
            history._current.Value = null;
            if (save.Changes.Count > 0)
            {
                history.RecordCompletedSave(save);
            }
        }
    }
}
