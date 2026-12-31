// <copyright file="UndoDependencyWarningEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;

/// <summary>
/// Deterministic evaluator that checks whether restoring a page's last save impacts coupled settings
/// (such as Seasons vs Ports/PG16 Pool budget, or Rates while an event is active) and emits EN/VI confirmation notes.
/// </summary>
public static class UndoDependencyWarningEvaluator
{
    private static readonly string[] SeasonMarkers = ["Season", "ArenaEnabled", "EnabledSeasons"];
    private static readonly string[] RateMarkers = ["Multiplier", "DropRate", "ExpRate", "ZenRate", "ChaosRate"];
    private static readonly string[] SharedHostMarkers = ["SharedHost", "Vip", "CashShop", "LoginLimits"];
    private static readonly string[] RestartMarkers = ["Port", "Database", "ItemDropDuration", "MaximumItemOptionLevelDrop"];

    /// <summary>Runtime context used to evaluate cross-setting dependencies before Undo/Restore.</summary>
    /// <param name="HasActiveEvents">Whether any timed game event is currently active.</param>
    /// <param name="PgPoolBudgetTight">Whether the PostgreSQL 16 connection pool budget is near capacity.</param>
    /// <param name="PortsAllocatedCount">Number of season server ports currently allocated.</param>
    /// <param name="SharedHostEnabled">Whether standalone shared-host mode is enabled across seasons.</param>
    public sealed record DependencyContext(
        bool HasActiveEvents = false,
        bool PgPoolBudgetTight = false,
        int PortsAllocatedCount = 0,
        bool SharedHostEnabled = false);

    /// <summary>A deterministic cross-setting dependency warning with EN and VI messages.</summary>
    /// <param name="RuleId">Stable rule identifier.</param>
    /// <param name="MessageEn">English confirmation note.</param>
    /// <param name="MessageVi">Vietnamese confirmation note.</param>
    public sealed record DependencyWarning(string RuleId, string MessageEn, string MessageVi)
    {
        /// <summary>Gets the localized warning for the current UI culture.</summary>
        public string LocalizedMessage => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? this.MessageVi : this.MessageEn;
    }

    /// <summary>Evaluates cross-setting dependency warnings for a pending Undo/Restore diff.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="diffEntries">The <see cref="PanelSaveDiffFormatter"/> diff entries.</param>
    /// <param name="context">The current runtime dependency context.</param>
    /// <returns>Deterministic ordered list of warnings; empty when rollback is independent.</returns>
    public static IReadOnlyList<DependencyWarning> Evaluate(
        string page,
        IReadOnlyList<PanelSaveDiffFormatter.DiffEntry> diffEntries,
        DependencyContext context)
    {
        if (diffEntries.Count == 0)
        {
            return [];
        }

        var warnings = new List<DependencyWarning>();
        var keys = diffEntries.Select(d => d.Key).ToList();

        var touchesSeasons = string.Equals(page, "seasons", StringComparison.OrdinalIgnoreCase)
            || keys.Any(k => MatchesAny(k, SeasonMarkers));
        if (touchesSeasons && (context.PortsAllocatedCount > 0 || context.PgPoolBudgetTight))
        {
            warnings.Add(new DependencyWarning(
                "SEASONS_PORTS_POOL",
                "Restoring season flags may affect allocated server ports and the PostgreSQL 16 connection pool budget. Review active seasons before confirming.",
                "Khôi phục trạng thái season có thể ảnh hưởng đến cổng server đã cấp phát và hạn mức kết nối PostgreSQL 16. Hãy kiểm tra các season đang bật trước khi xác nhận."));
        }

        var touchesRates = string.Equals(page, "rate-tuning", StringComparison.OrdinalIgnoreCase)
            || string.Equals(page, "rates", StringComparison.OrdinalIgnoreCase)
            || keys.Any(k => MatchesAny(k, RateMarkers));
        if (touchesRates && context.HasActiveEvents)
        {
            warnings.Add(new DependencyWarning(
                "RATES_ACTIVE_EVENT",
                "An in-game event is currently active: reverting rate multipliers now will immediately change live player rewards.",
                "Đang có sự kiện hoạt động trong game: hoàn tác hệ số tỉ lệ lúc này sẽ thay đổi ngay phần thưởng của người chơi."));
        }

        if (context.SharedHostEnabled && keys.Any(k => MatchesAny(k, SharedHostMarkers)))
        {
            warnings.Add(new DependencyWarning(
                "SHARED_HOST_MULTI_SEASON",
                "Shared Host mode is on: restoring these settings affects every active season in this folder.",
                "Chế độ Shared Host đang bật: khôi phục cài đặt này sẽ ảnh hưởng tới mọi season đang chạy trong thư mục."));
        }

        if (keys.Any(k => MatchesAny(k, RestartMarkers)))
        {
            warnings.Add(new DependencyWarning(
                "RESTART_REQUIRED_FLAG",
                "One or more restored settings (such as ports or drop timers) take effect after the next server restart.",
                "Một số cài đặt được khôi phục (như cổng kết nối hoặc thời gian rơi đồ) chỉ có hiệu lực sau lần khởi động lại server kế tiếp."));
        }

        return warnings;
    }

    private static bool MatchesAny(string key, string[] markers) =>
        markers.Any(marker => key.Contains(marker, StringComparison.OrdinalIgnoreCase));
}
