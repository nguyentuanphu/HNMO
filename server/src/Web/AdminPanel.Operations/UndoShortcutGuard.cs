// <copyright file="UndoShortcutGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Evaluates AdminPanel keyboard shortcuts for the Restore History drawer so that
/// <c>Ctrl+Z</c> inside text inputs never hijacks native browser text undo, while
/// <c>Alt+Shift+Z</c> safely opens the Restore History drawer.
/// </summary>
public static class UndoShortcutGuard
{
    private static readonly HashSet<string> EditableTagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "INPUT",
        "TEXTAREA",
        "SELECT",
    };

    /// <summary>Represents a browser keyboard event normalized for Blazor/JS interop.</summary>
    /// <param name="Key">The pressed key (e.g. <c>z</c>).</param>
    /// <param name="CtrlKey">Whether Control was held.</param>
    /// <param name="MetaKey">Whether Meta/Command was held.</param>
    /// <param name="AltKey">Whether Alt/Option was held.</param>
    /// <param name="ShiftKey">Whether Shift was held.</param>
    /// <param name="ActiveElementTagName">Focused DOM element tag name (e.g. <c>INPUT</c>, <c>TEXTAREA</c>, <c>DIV</c>).</param>
    /// <param name="IsContentEditable">Whether the focused element is <c>contenteditable</c>.</param>
    public sealed record UndoKeyEvent(
        string Key,
        bool CtrlKey = false,
        bool MetaKey = false,
        bool AltKey = false,
        bool ShiftKey = false,
        string ActiveElementTagName = "BODY",
        bool IsContentEditable = false);

    /// <summary>Result of evaluating a keyboard shortcut against AdminPanel Undo rules.</summary>
    /// <param name="OpenHistoryDrawer">Whether the Restore History drawer should open.</param>
    /// <param name="PreventDefault">Whether browser default action should be prevented.</param>
    /// <param name="PreserveNativeTextUndo">Whether native browser text undo is preserved.</param>
    public sealed record ShortcutDecision(
        bool OpenHistoryDrawer,
        bool PreventDefault,
        bool PreserveNativeTextUndo);

    /// <summary>Localized EN/VI toast message emitted after an audit/restore action.</summary>
    /// <param name="MessageEn">English toast text.</param>
    /// <param name="MessageVi">Vietnamese toast text.</param>
    public sealed record RestoreToastMessage(string MessageEn, string MessageVi);

    /// <summary>Evaluates whether a keyboard event should open the Restore History drawer or preserve native text undo.</summary>
    /// <param name="keyEvent">The normalized keyboard event.</param>
    /// <returns>The shortcut evaluation decision.</returns>
    public static ShortcutDecision EvaluateShortcut(UndoKeyEvent keyEvent)
    {
        ArgumentNullException.ThrowIfNull(keyEvent);

        var isEditableTarget = EditableTagNames.Contains(keyEvent.ActiveElementTagName) || keyEvent.IsContentEditable;
        var isZ = string.Equals(keyEvent.Key, "z", StringComparison.OrdinalIgnoreCase);

        if ((keyEvent.CtrlKey || keyEvent.MetaKey) && isZ)
        {
            // Never hijack Ctrl+Z / Cmd+Z: native browser text undo must remain intact.
            return new ShortcutDecision(
                OpenHistoryDrawer: false,
                PreventDefault: false,
                PreserveNativeTextUndo: true);
        }

        if (keyEvent.AltKey && keyEvent.ShiftKey && !keyEvent.CtrlKey && !keyEvent.MetaKey && isZ)
        {
            return new ShortcutDecision(
                OpenHistoryDrawer: true,
                PreventDefault: true,
                PreserveNativeTextUndo: isEditableTarget);
        }

        return new ShortcutDecision(
            OpenHistoryDrawer: false,
            PreventDefault: false,
            PreserveNativeTextUndo: isEditableTarget);
    }

    /// <summary>Builds deterministic EN + VI toast messages for a page restore or audit action.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="succeeded">Whether the restore succeeded.</param>
    /// <returns>Localized EN/VI toast messages.</returns>
    public static RestoreToastMessage BuildRestoreToast(string page, bool succeeded) =>
        succeeded
            ? new RestoreToastMessage(
                $"Restored previous settings on {page} and recorded audit snapshot.",
                $"Đã khôi phục cài đặt trước đó trên {page} và ghi nhật ký ảnh chụp.")
            : new RestoreToastMessage(
                $"Could not restore {page}; current settings were left unchanged.",
                $"Không thể khôi phục {page}; cài đặt hiện tại vẫn giữ nguyên.");
}
