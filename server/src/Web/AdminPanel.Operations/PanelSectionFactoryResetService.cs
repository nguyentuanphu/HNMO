// <copyright file="PanelSectionFactoryResetService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Per-section factory-default reset service for AdminPanel sections (e.g., <c>Rates</c>, <c>Shops</c>,
/// <c>Events</c>, <c>AutoPlay</c>). Always computes an EN/VI confirmation diff preview and captures a
/// <see cref="PanelSaveHistory"/> snapshot before applying defaults so the reset is 1-click undoable.
/// </summary>
public sealed class PanelSectionFactoryResetService
{
    private readonly Dictionary<string, SectionDefinition> _sections;

    /// <summary>Initializes a new instance of <see cref="PanelSectionFactoryResetService"/> with built-in sections.</summary>
    /// <param name="additionalSections">Optional extra section definitions.</param>
    public PanelSectionFactoryResetService(IEnumerable<SectionDefinition>? additionalSections = null)
    {
        this._sections = new Dictionary<string, SectionDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in CreateDefaultCatalog())
        {
            this._sections[builtIn.SectionKey] = builtIn;
        }

        if (additionalSections is not null)
        {
            foreach (var extra in additionalSections)
            {
                this._sections[extra.SectionKey] = extra;
            }
        }
    }

    /// <summary>Defines one resettable AdminPanel section and its clean factory defaults.</summary>
    /// <param name="SectionKey">Canonical section key (e.g., <c>Rates</c>).</param>
    /// <param name="Page">AdminPanel route (e.g., <c>/rates</c>).</param>
    /// <param name="PluginId">Plug-in identifier for history tracking.</param>
    /// <param name="LabelEn">English section label.</param>
    /// <param name="LabelVi">Vietnamese section label.</param>
    /// <param name="DefaultState">Clean factory-default state.</param>
    public sealed record SectionDefinition(
        string SectionKey,
        string Page,
        Guid PluginId,
        string LabelEn,
        string LabelVi,
        PanelPlugInState DefaultState);

    /// <summary>Result of previewing, executing, or undoing a per-section factory reset.</summary>
    /// <param name="Succeeded">Whether the operation succeeded.</param>
    /// <param name="SnapshotCaptured">Whether a pre-reset snapshot was captured in <see cref="PanelSaveHistory"/>.</param>
    /// <param name="SectionKey">Requested section key.</param>
    /// <param name="Page">Resolved AdminPanel page route, if known.</param>
    /// <param name="DiffPreview">EN/VI confirmation diff preview.</param>
    /// <param name="CapturedSave">The captured <see cref="PanelSave"/> when a reset ran.</param>
    /// <param name="MessageEn">English status or error message.</param>
    /// <param name="MessageVi">Vietnamese status or error message.</param>
    public sealed record SectionResetResult(
        bool Succeeded,
        bool SnapshotCaptured,
        string SectionKey,
        string? Page,
        PanelRestoreDryRunPlanner.RestoreDryRunPlan? DiffPreview,
        PanelSave? CapturedSave,
        string MessageEn,
        string MessageVi);

    /// <summary>Gets all registered section keys.</summary>
    public IReadOnlyCollection<string> RegisteredSections => this._sections.Keys;

    /// <summary>Builds an EN/VI confirmation diff preview for resetting a single section.</summary>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="currentState">The current live state of the section.</param>
    /// <returns>The preview result (rejecting unknown sections).</returns>
    public SectionResetResult PreviewSectionReset(string sectionKey, PanelPlugInState currentState)
    {
        if (!this.TryGetSection(sectionKey, out var section))
        {
            return UnknownSectionResult(sectionKey);
        }

        var plan = PanelRestoreDryRunPlanner.Plan(
            section.Page,
            [new PanelRestoreDryRunPlanner.RestoreTargetItem(section.PluginId, section.LabelEn, currentState, section.DefaultState)]);

        return new SectionResetResult(
            Succeeded: true,
            SnapshotCaptured: false,
            SectionKey: section.SectionKey,
            Page: section.Page,
            DiffPreview: plan,
            CapturedSave: null,
            MessageEn: plan.SummaryEn,
            MessageVi: plan.SummaryVi);
    }

    /// <summary>
    /// Resets a single AdminPanel section to factory defaults only after explicit confirmation
    /// and mandatory pre-reset snapshot capture in <paramref name="history"/>.
    /// </summary>
    /// <param name="history">The save history.</param>
    /// <param name="sectionKey">The section key (e.g. <c>Rates</c>).</param>
    /// <param name="currentState">The live state before resetting.</param>
    /// <param name="isConfirmed">Whether the host confirmed the EN/VI diff preview.</param>
    /// <param name="applyState">Optional callback to write the factory-default state to the live store.</param>
    /// <returns>The reset result including captured snapshot and EN/VI confirmation diff.</returns>
    public SectionResetResult ResetSectionToDefault(
        PanelSaveHistory history,
        string sectionKey,
        PanelPlugInState currentState,
        bool isConfirmed,
        Action<Guid, PanelPlugInState>? applyState = null)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (!this.TryGetSection(sectionKey, out var section))
        {
            return UnknownSectionResult(sectionKey);
        }

        var plan = PanelRestoreDryRunPlanner.Plan(
            section.Page,
            [new PanelRestoreDryRunPlanner.RestoreTargetItem(section.PluginId, section.LabelEn, currentState, section.DefaultState)]);

        var guardResult = FactoryDefaultResetGuard.ExecuteGuardedReset(
            history,
            section.Page,
            [new FactoryDefaultResetGuard.ResetPlugInTarget(section.PluginId, $"{section.LabelEn} ({section.SectionKey})", currentState, section.DefaultState)],
            isConfirmed,
            target =>
            {
                applyState?.Invoke(target.PluginId, target.DefaultState);
                return target.DefaultState;
            });

        if (!guardResult.Applied)
        {
            return new SectionResetResult(
                Succeeded: false,
                SnapshotCaptured: false,
                SectionKey: section.SectionKey,
                Page: section.Page,
                DiffPreview: plan,
                CapturedSave: null,
                MessageEn: guardResult.RefusalReasonEn ?? plan.SummaryEn,
                MessageVi: guardResult.RefusalReasonVi ?? plan.SummaryVi);
        }

        return new SectionResetResult(
            Succeeded: true,
            SnapshotCaptured: guardResult.SnapshotCaptured,
            SectionKey: section.SectionKey,
            Page: section.Page,
            DiffPreview: plan,
            CapturedSave: guardResult.CapturedSave,
            MessageEn: $"Reset {section.LabelEn} to factory defaults (pre-reset snapshot saved for 1-click undo).",
            MessageVi: $"Đã đặt lại {section.LabelVi} về mặc định gốc (đã lưu ảnh chụp để hoàn tác 1 lần bấm).");
    }

    /// <summary>Rolls back the last factory reset for a section in 1 click using <see cref="PanelSaveHistory"/>.</summary>
    /// <param name="history">The save history.</param>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="restoreState">Callback to restore the pre-reset state.</param>
    /// <returns><c>true</c> if the section was found and restored; otherwise <c>false</c>.</returns>
    public bool UndoSectionReset(
        PanelSaveHistory history,
        string sectionKey,
        Action<Guid, PanelPlugInState> restoreState)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(restoreState);

        if (!this.TryGetSection(sectionKey, out var section))
        {
            return false;
        }

        return FactoryDefaultResetGuard.UndoLastReset(history, section.Page, restoreState);
    }

    private bool TryGetSection(string sectionKey, out SectionDefinition section)
    {
        if (string.IsNullOrWhiteSpace(sectionKey))
        {
            section = null!;
            return false;
        }

        return this._sections.TryGetValue(sectionKey.Trim(), out section!);
    }

    private static SectionResetResult UnknownSectionResult(string sectionKey) =>
        new(
            Succeeded: false,
            SnapshotCaptured: false,
            SectionKey: sectionKey,
            Page: null,
            DiffPreview: null,
            CapturedSave: null,
            MessageEn: $"Unknown AdminPanel section '{sectionKey}'.",
            MessageVi: $"Không tìm thấy mục quản trị '{sectionKey}'.");

    private static IReadOnlyList<SectionDefinition> CreateDefaultCatalog() =>
    [
        new(
            "Rates",
            "/rates",
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            "Rates",
            "Tỉ lệ EXP & Drop",
            new PanelPlugInState(true, "{\"ExpMultiplier\":1.0,\"DropRate\":1.0}")),
        new(
            "Shops",
            "/shops",
            Guid.Parse("10000000-0000-0000-0000-000000000002"),
            "Shops",
            "Cửa hàng NPC",
            new PanelPlugInState(true, "{\"RepairCostMultiplier\":1.0,\"SellPriceRatio\":0.3}")),
        new(
            "Events",
            "/s6-events",
            Guid.Parse("10000000-0000-0000-0000-000000000003"),
            "Events",
            "Sự kiện",
            new PanelPlugInState(true, "{\"BloodCastleEnabled\":true,\"DevilSquareEnabled\":true}")),
        new(
            "AutoPlay",
            "/autoplay",
            Guid.Parse("10000000-0000-0000-0000-000000000004"),
            "AutoPlay",
            "Tự động đánh",
            new PanelPlugInState(true, "{\"Enabled\":true,\"OfflineMaxHours\":12}")),
    ];
}
