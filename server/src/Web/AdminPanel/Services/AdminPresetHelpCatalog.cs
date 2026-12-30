// <copyright file="AdminPresetHelpCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>
/// Bilingual EN/VI <c>(i)</c> InfoTip metadata for all 1-Click Server Presets in AdminPanel.
/// </summary>
public sealed record AdminPresetHelpEntry(
    string Id,
    string NameEn,
    string NameVi,
    string InfoTipEn,
    string InfoTipVi,
    string TargetRoute);

/// <summary>
/// Central catalog of EN + VI <c>(i)</c> InfoTip explanations for 1-Click Server Presets.
/// </summary>
public static class AdminPresetHelpCatalog
{
    /// <summary>
    /// All documented 1-Click Server Presets with EN + VI <c>(i)</c> InfoTip hover explanations.
    /// </summary>
    public static IReadOnlyList<AdminPresetHelpEntry> All { get; } =
    [
        new(
            "preset-easy-medium-hard",
            "Easy / Medium / Hard Server Presets",
            "Cấu hình nhanh Easy / Medium / Hard",
            "Applies balanced EXP, drop rates, reset thresholds, and starter progression across Season 6.3, Season 9, Arena, and Classic 0.97d in one click.",
            "Áp dụng bộ tỷ lệ EXP, rớt đồ, mốc reset và nhịp tăng tiến cân bằng cho cả Season 6.3, Season 9, Arena và Classic 0.97d chỉ với một lần bấm.",
            "servers"),
        new(
            "preset-shop-original-plus0",
            "Shop Original +0",
            "Shop Nguyên bản +0",
            "Resets NPC merchant stock to classic +0 non-excellent base items so early progression relies on hunting and crafting rather than NPC gear.",
            "Đưa cửa hàng NPC về trang bị +0 nguyên bản không dòng hoàn hảo để người chơi săn quái và ép đồ tự nhiên ở giai đoạn đầu.",
            "merchants"),
        new(
            "preset-bot-gear-tier",
            "Bot Gear Tier",
            "Cấp trang bị Bot",
            "Selects the visual equipment tier for test and ambient bots without affecting real player drop tables or PvP balance.",
            "Chọn bậc trang bị hiển thị cho bot thử nghiệm và bot nền mà không làm thay đổi tỷ lệ rớt đồ hay cân bằng PvP của người chơi thật.",
            "bots-settings"),
        new(
            "preset-autoplay-host-policy",
            "AutoPlay Host Policy",
            "Chính sách AutoPlay của Host",
            "Controls whether built-in AutoPlay / MU Helper is allowed for Season 6.3, Season 9, and Arena (Classic 0.97d keeps AutoPlay locked off).",
            "Quy định quyền bật/tắt AutoPlay / MU Helper cho Season 6.3, Season 9 và Arena (riêng Classic 0.97d luôn khóa tắt AutoPlay).",
            "autoplay"),
        new(
            "preset-engagement-suite",
            "Engagement Suite",
            "Bộ tính năng Giữ chân (Engagement)",
            "Configures Daily Quests Pass, Off-Store offline vending, and Weekly Rankings using safe opt-in defaults for active communities.",
            "Thiết lập Nhiệm vụ hằng ngày, Treo bán Off-Store và Bảng xếp hạng tuần với cấu hình mặc định an toàn cho cộng đồng.",
            "missions-rewards"),
        new(
            "preset-cross-host-equalized-fair-play",
            "Cross-Host Equalized Fair-Play",
            "Chế độ Công bằng Chuẩn hóa (Equalized Fair-Play)",
            "Normalizes Arena/event entry gear and stat caps for tournament-style fair play so skill and teamwork decide matches.",
            "Chuẩn hóa trang bị và ngưỡng chỉ số khi vào Arena/sự kiện để thi đấu công bằng bằng kỹ năng và phối hợp đồng đội.",
            "arena-settings"),
    ];

    /// <summary>
    /// Finds a preset InfoTip entry by <paramref name="id"/>.
    /// </summary>
    public static AdminPresetHelpEntry? FindById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
