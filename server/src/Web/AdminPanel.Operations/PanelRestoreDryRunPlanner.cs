// <copyright file="PanelRestoreDryRunPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>
/// Pure C# dry-run planner that computes an exact, human-readable EN + VI impact summary
/// before a host confirms restoring a multi-field or multi-plug-in snapshot.
/// </summary>
public static class PanelRestoreDryRunPlanner
{
    private static readonly string[] PortMarkers = ["port", "bind"];
    private static readonly string[] DbLimitMarkers = ["pool", "maxconnections", "connectionlimit", "connectionstring", "database", "pg16"];
    private static readonly string[] RestartMarkers = ["port", "bind", "pool", "maxconnections", "connectionlimit", "connectionstring", "database", "pg16", "season", "restart"];

    /// <summary>Input item representing one plug-in/file state pair for a restore dry-run.</summary>
    /// <param name="PluginId">The plug-in identifier.</param>
    /// <param name="DisplayName">Human-readable setting or file name.</param>
    /// <param name="CurrentState">Current live state before restore.</param>
    /// <param name="TargetSnapshotState">Snapshot state that will be restored.</param>
    public sealed record RestoreTargetItem(
        Guid PluginId,
        string DisplayName,
        PanelPlugInState CurrentState,
        PanelPlugInState TargetSnapshotState);

    /// <summary>Localized downstream safety warning for a planned restore.</summary>
    /// <param name="Code">Machine-readable warning code.</param>
    /// <param name="MessageEn">English warning text.</param>
    /// <param name="MessageVi">Vietnamese warning text.</param>
    public sealed record DryRunSafetyWarning(string Code, string MessageEn, string MessageVi);

    /// <summary>Computed dry-run preview for a batch restore.</summary>
    /// <param name="Page">AdminPanel page route.</param>
    /// <param name="IsNoOp">Whether current settings already match the snapshot.</param>
    /// <param name="FieldsChangedCount">Exact number of fields/switches that will change.</param>
    /// <param name="AffectedItemsCount">Number of plug-ins/files with at least one change.</param>
    /// <param name="RequiresRealmRestart">Whether a realm restart is required (vs hot-reloadable).</param>
    /// <param name="SafetyWarnings">Any downstream safety warnings (e.g. port or DB limit changes).</param>
    /// <param name="SummaryEn">Human-readable English impact summary.</param>
    /// <param name="SummaryVi">Human-readable Vietnamese impact summary.</param>
    public sealed record RestoreDryRunPlan(
        string Page,
        bool IsNoOp,
        int FieldsChangedCount,
        int AffectedItemsCount,
        bool RequiresRealmRestart,
        IReadOnlyList<DryRunSafetyWarning> SafetyWarnings,
        string SummaryEn,
        string SummaryVi);

    /// <summary>Computes a deterministic EN + VI dry-run impact summary for restoring <paramref name="items"/>.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="items">The items to compare (current vs target snapshot).</param>
    /// <returns>The dry-run plan.</returns>
    public static RestoreDryRunPlan Plan(string page, IReadOnlyList<RestoreTargetItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var totalFieldsChanged = 0;
        var affectedItems = 0;
        var changedFieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasActiveToggle = false;

        foreach (var item in items.OrderBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.PluginId))
        {
            var itemChanges = 0;
            if (item.CurrentState.IsActive != item.TargetSnapshotState.IsActive)
            {
                itemChanges++;
                hasActiveToggle = true;
                changedFieldNames.Add("IsActive");
            }

            var currentProps = FlattenJsonProperties(item.CurrentState.Settings);
            var targetProps = FlattenJsonProperties(item.TargetSnapshotState.Settings);
            var allKeys = currentProps.Keys
                .Union(targetProps.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

            foreach (var key in allKeys)
            {
                currentProps.TryGetValue(key, out var curVal);
                targetProps.TryGetValue(key, out var tgtVal);
                if (!string.Equals(curVal, tgtVal, StringComparison.Ordinal))
                {
                    itemChanges++;
                    changedFieldNames.Add(key);
                }
            }

            if (itemChanges > 0)
            {
                affectedItems++;
                totalFieldsChanged += itemChanges;
            }
        }

        if (totalFieldsChanged == 0)
        {
            return new RestoreDryRunPlan(
                Page: page,
                IsNoOp: true,
                FieldsChangedCount: 0,
                AffectedItemsCount: 0,
                RequiresRealmRestart: false,
                SafetyWarnings: [],
                SummaryEn: $"No changes to restore on {page}: current settings already match the snapshot.",
                SummaryVi: $"Không có thay đổi nào để khôi phục trên {page}: cài đặt hiện tại đã khớp với ảnh chụp.");
        }

        var requiresRestart = changedFieldNames.Any(f => RestartMarkers.Any(m => f.Contains(m, StringComparison.OrdinalIgnoreCase)));
        var warnings = new List<DryRunSafetyWarning>();

        if (changedFieldNames.Any(f => PortMarkers.Any(m => f.Contains(m, StringComparison.OrdinalIgnoreCase))))
        {
            warnings.Add(new DryRunSafetyWarning(
                "PORT_CHANGE",
                "Port or bind settings will change; active clients and launcher endpoints may need to reconnect.",
                "Cài đặt cổng hoặc địa chỉ lắng nghe sẽ thay đổi; người chơi và launcher có thể cần kết nối lại."));
        }

        if (changedFieldNames.Any(f => DbLimitMarkers.Any(m => f.Contains(m, StringComparison.OrdinalIgnoreCase))))
        {
            warnings.Add(new DryRunSafetyWarning(
                "DB_LIMIT_CHANGE",
                "Database connection limit or pool budget will change; verify PostgreSQL capacity.",
                "Giới hạn kết nối cơ sở dữ liệu hoặc pool sẽ thay đổi; hãy kiểm tra lại sức chứa PostgreSQL."));
        }

        if (hasActiveToggle)
        {
            warnings.Add(new DryRunSafetyWarning(
                "ACTIVE_STATE_TOGGLE",
                "One or more plug-ins will be enabled or disabled.",
                "Một hoặc nhiều tính năng sẽ được bật hoặc tắt."));
        }

        var applyModeEn = requiresRestart ? "Realm restart required" : "Hot-reloadable (no restart required)";
        var applyModeVi = requiresRestart ? "Cần khởi động lại máy chủ" : "Áp dụng nóng (không cần khởi động lại)";

        var sbEn = new StringBuilder();
        sbEn.Append(CultureInfo.InvariantCulture, $"Restore preview for {page}: {totalFieldsChanged} field(s) across {affectedItems} section(s). {applyModeEn}.");
        foreach (var w in warnings)
        {
            sbEn.Append(' ').Append(w.MessageEn);
        }

        var sbVi = new StringBuilder();
        sbVi.Append(CultureInfo.InvariantCulture, $"Xem trước khôi phục cho {page}: {totalFieldsChanged} trường trên {affectedItems} mục. {applyModeVi}.");
        foreach (var w in warnings)
        {
            sbVi.Append(' ').Append(w.MessageVi);
        }

        return new RestoreDryRunPlan(
            Page: page,
            IsNoOp: false,
            FieldsChangedCount: totalFieldsChanged,
            AffectedItemsCount: affectedItems,
            RequiresRealmRestart: requiresRestart,
            SafetyWarnings: warnings,
            SummaryEn: sbEn.ToString(),
            SummaryVi: sbVi.ToString());
    }

    private static Dictionary<string, string> FlattenJsonProperties(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON during preview diffing.
        }

        return result;
    }
}
