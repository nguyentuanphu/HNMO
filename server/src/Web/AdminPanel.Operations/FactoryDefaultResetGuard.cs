// <copyright file="FactoryDefaultResetGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Guards AdminPanel Reset-to-Default actions by requiring explicit confirmation,
/// automatically capturing a <see cref="PanelSaveHistory"/> snapshot beforehand for 1-click Undo,
/// and logging only setting names (never secret values or raw configuration JSON).
/// </summary>
public static class FactoryDefaultResetGuard
{
    /// <summary>Represents one plug-in setting target to be reset to factory defaults.</summary>
    /// <param name="PluginId">The plug-in identifier.</param>
    /// <param name="SettingName">The human-readable setting name (no secret values).</param>
    /// <param name="CurrentState">The state captured before the reset.</param>
    /// <param name="DefaultState">The factory default state to apply.</param>
    public sealed record ResetPlugInTarget(
        Guid PluginId,
        string SettingName,
        PanelPlugInState CurrentState,
        PanelPlugInState DefaultState);

    /// <summary>Localized EN/VI confirmation prompt shown before resetting to factory defaults.</summary>
    /// <param name="Page">The AdminPanel page route.</param>
    /// <param name="SettingNames">Deterministically sorted setting names affected.</param>
    /// <param name="MessageEn">English confirmation prompt.</param>
    /// <param name="MessageVi">Vietnamese confirmation prompt.</param>
    public sealed record ResetConfirmationPrompt(
        string Page,
        IReadOnlyList<string> SettingNames,
        string MessageEn,
        string MessageVi);

    /// <summary>Result of a guarded factory-default reset attempt.</summary>
    /// <param name="Applied">Whether the reset was executed.</param>
    /// <param name="SnapshotCaptured">Whether a pre-reset <see cref="PanelSave"/> snapshot was stored in history.</param>
    /// <param name="CapturedSave">The captured <see cref="PanelSave"/> when <see cref="SnapshotCaptured"/> is <c>true</c>.</param>
    /// <param name="LoggedSettingNames">Setting names recorded for audit logging (never secrets).</param>
    /// <param name="AuditLogLine">Safe audit log line containing only page, setting names, and snapshot status.</param>
    /// <param name="RefusalReasonEn">English refusal reason when <see cref="Applied"/> is <c>false</c>.</param>
    /// <param name="RefusalReasonVi">Vietnamese refusal reason when <see cref="Applied"/> is <c>false</c>.</param>
    public sealed record ResetExecutionResult(
        bool Applied,
        bool SnapshotCaptured,
        PanelSave? CapturedSave,
        IReadOnlyList<string> LoggedSettingNames,
        string? AuditLogLine,
        string? RefusalReasonEn,
        string? RefusalReasonVi);

    /// <summary>Builds a deterministic EN/VI confirmation prompt listing only setting names.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="targets">The targets to reset.</param>
    /// <returns>The localized confirmation prompt.</returns>
    public static ResetConfirmationPrompt BuildConfirmationPrompt(
        string page,
        IReadOnlyList<ResetPlugInTarget> targets)
    {
        var names = ExtractSortedSettingNames(targets);
        var joined = names.Count > 0 ? string.Join(", ", names) : page;
        var messageEn = $"Reset {joined} on {page} to factory defaults? A snapshot will be saved automatically so you can undo in 1 click.";
        var messageVi = $"Đặt lại {joined} trên {page} về mặc định gốc? Hệ thống sẽ tự động lưu ảnh chụp trước khi đặt lại để bạn có thể hoàn tác chỉ với 1 lần bấm.";
        return new ResetConfirmationPrompt(page, names, messageEn, messageVi);
    }

    /// <summary>
    /// Executes a factory-default reset only after explicit confirmation, capturing a pre-reset
    /// <see cref="PanelSaveHistory"/> snapshot and emitting a secret-free audit log line.
    /// </summary>
    /// <param name="history">The save history.</param>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="targets">The targets to reset.</param>
    /// <param name="isConfirmed">Whether the administrator explicitly confirmed the reset.</param>
    /// <param name="applyDefault">Optional callback to apply each reset and return the resulting state.</param>
    /// <returns>The guarded execution result.</returns>
    public static ResetExecutionResult ExecuteGuardedReset(
        PanelSaveHistory history,
        string page,
        IReadOnlyList<ResetPlugInTarget> targets,
        bool isConfirmed,
        Func<ResetPlugInTarget, PanelPlugInState>? applyDefault = null)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (string.IsNullOrWhiteSpace(page) || targets is null || targets.Count == 0)
        {
            return new ResetExecutionResult(
                Applied: false,
                SnapshotCaptured: false,
                CapturedSave: null,
                LoggedSettingNames: [],
                AuditLogLine: null,
                RefusalReasonEn: "No settings were selected to reset.",
                RefusalReasonVi: "Không có cài đặt nào được chọn để đặt lại.");
        }

        if (!isConfirmed)
        {
            return new ResetExecutionResult(
                Applied: false,
                SnapshotCaptured: false,
                CapturedSave: null,
                LoggedSettingNames: [],
                AuditLogLine: null,
                RefusalReasonEn: "Explicit confirmation is required before resetting settings to factory defaults.",
                RefusalReasonVi: "Cần xác nhận rõ ràng trước khi đặt lại cài đặt về mặc định gốc.");
        }

        var orderedTargets = targets
            .OrderBy(t => t.SettingName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.SettingName, StringComparer.Ordinal)
            .ThenBy(t => t.PluginId)
            .ToList();

        using (history.Begin(page))
        {
            foreach (var target in orderedTargets)
            {
                var afterState = applyDefault is not null
                    ? applyDefault(target)
                    : target.DefaultState;
                history.Record(target.PluginId, target.CurrentState, afterState);
            }
        }

        var capturedSave = history.LastOf(page);
        var loggedNames = ExtractSortedSettingNames(orderedTargets);
        var snapshotCaptured = capturedSave is not null;
        var auditLogLine = $"Factory reset on {page}: [{string.Join(", ", loggedNames)}] (snapshotCaptured={snapshotCaptured})";

        return new ResetExecutionResult(
            Applied: true,
            SnapshotCaptured: snapshotCaptured,
            CapturedSave: capturedSave,
            LoggedSettingNames: loggedNames,
            AuditLogLine: auditLogLine,
            RefusalReasonEn: null,
            RefusalReasonVi: null);
    }

    /// <summary>Restores the pre-reset snapshot in 1 click and forgets it from history.</summary>
    /// <param name="history">The save history.</param>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="restoreAction">Callback that restores each plug-in's prior state.</param>
    /// <returns><c>true</c> if a snapshot existed and was restored; otherwise <c>false</c>.</returns>
    public static bool UndoLastReset(
        PanelSaveHistory history,
        string page,
        Action<Guid, PanelPlugInState> restoreAction)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(restoreAction);

        var save = history.LastOf(page);
        if (save is null)
        {
            return false;
        }

        foreach (var change in save.Changes)
        {
            restoreAction(change.PluginId, change.Before);
        }

        history.Forget(save);
        return true;
    }

    private static IReadOnlyList<string> ExtractSortedSettingNames(IReadOnlyList<ResetPlugInTarget> targets) =>
        targets
            .Select(t => t.SettingName?.Trim() ?? string.Empty)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToList();
}
