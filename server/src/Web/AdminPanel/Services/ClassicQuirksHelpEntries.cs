// <copyright file="ClassicQuirksHelpEntries.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Generic;

/// <summary>
/// EN/VI &lt;InfoTip /&gt; hover help entries for the 6 Classic 0.97d Nostalgia / Quirks toggles (<c>C97-AL-01</c>).
/// </summary>
public static class ClassicQuirksHelpEntries
{
    /// <summary>InfoTip metadata for a Classic 0.97d quirk toggle.</summary>
    public sealed record QuirkInfoTip(
        string Key,
        string TitleEn,
        string TitleVi,
        string WhatItChangesEn,
        string WhatItChangesVi,
        string ImpactEn,
        string ImpactVi,
        bool RequiresRestart = false);

    /// <summary>All 6 Classic 0.97d quirk InfoTips (default OFF, Hub + Host 2-layer fail-closed).</summary>
    public static IReadOnlyList<QuirkInfoTip> All { get; } =
    [
        new(
            "ClassicLegacyManaShield",
            "Legacy Uncapped Mana Shield",
            "Vòng tròn Năng lượng (MNS) Cổ điển",
            "Removes the modern 50% cap on DW Soul Barrier / Mana Shield using a bounded (< 100%) classic curve.",
            "Gỡ giới hạn 50% hiện đại cho MNS của DW theo công thức cổ điển có chặn trên (< 100%).",
            "LiveApply (PvpAndSecurity): makes high-Energy DW tankier without invulnerability or divide-by-zero.",
            "Áp dụng nóng (PvpAndSecurity): DW nhiều Năng lượng cứng hơn nhưng không bất tử.",
            false),
        new(
            "ClassicAgilityBugSimulation",
            "Classic 0.97d Agility Breakpoint Quirks",
            "Mốc Nhanh nhẹn Cổ điển 0.97d",
            "How it happens: Enables classic 0.97d agility-breakpoint bands for attack speed, Evil Spirit, and Twisting Slash; wearing Dinorant or Uniria bypasses the animation stall.",
            "Cách kích hoạt: Bật các mốc Nhanh nhẹn bản 0.97d cho tốc độ đánh, Quạ/Rồng và Xoáy Kiếm; cưỡi Dinorant hoặc Uniria sẽ vượt qua khựng animation.",
            "LiveApply (PvpAndSecurity): server-validated animation cadence with zero infinite tick loops.",
            "Áp dụng nóng (PvpAndSecurity): kiểm soát nhịp khung hình phía server, không treo hay vòng lặp.",
            false),
        new(
            "ClassicAllowPlus15Items",
            "Allow +15 Item Upgrades in Classic",
            "Cho phép Đập đồ lên +15 ở Classic",
            "Raises the Classic 0.97d item upgrade ceiling from +11 to +15 with +15 glow visuals.",
            "Nâng trần đập đồ Classic 0.97d từ +11 lên +15 kèm hiệu ứng phát sáng +15.",
            "LiveApply (ChaosAndJewels): turning OFF stops new +12..+15 upgrades without deleting existing items.",
            "Áp dụng nóng (ChaosAndJewels): tắt sẽ ngừng đập mới +12..+15 mà không xóa đồ đang có.",
            false),
        new(
            "ClassicAllowMuHelperAutoPlay",
            "Auto Play (moved to /autoplay)",
            "Tự động chơi (đã chuyển sang /autoplay)",
            "Auto Play is now controlled in one place for every season, including Classic 0.97d, on the Auto Play page (/autoplay).",
            "Tự động chơi nay chỉ được điều khiển tại một nơi cho mọi season, gồm cả Classic 0.97d, trên trang Tự động chơi (/autoplay).",
            "This page only links to /autoplay; turning Auto Play off there turns it off immediately on Classic too.",
            "Trang này chỉ liên kết sang /autoplay; tắt Tự động chơi tại đó sẽ tắt ngay trên Classic.",
            false),
        new(
            "ClassicAllowPost097dSkillsAndCombo",
            "Allow 0.97p+ Skills & DK Combo",
            "Mở kỹ năng 0.97p+ & Combo DK",
            "Allows 0.97p+ skills (Decay, Ice Storm, Nova) and DK Combo inside Classic 0.97d.",
            "Mở thêm kỹ năng bản 0.97p+ (Decay, Ice Storm, Nova) và Combo DK trong Classic 0.97d.",
            "LiveApply (PvpAndSecurity): does not unlock post-0.97d classes, Master Level, or maps > 16.",
            "Áp dụng nóng (PvpAndSecurity): không mở lớp nhân vật mới, Master Level hay bản đồ > 16.",
            false),
        new(
            "ClassicStrictChaosMachineRates",
            "Strict Classic Chaos Machine Rates",
            "Tỉ lệ Máy Chaos Nghiêm ngặt Cổ điển",
            "Disables modern Luck Charm and Chaos Assembly Protection Charm bonuses on Chaos Machine rolls.",
            "Tắt cộng thêm từ Bùa May Mắn và Bùa Bảo Vệ khi xoay Máy Chaos và đập ngọc.",
            "LiveApply (ChaosAndJewels): affects new mix/upgrade rolls only; existing items stay intact.",
            "Áp dụng nóng (ChaosAndJewels): chỉ ảnh hưởng lượt xoay/đập mới; đồ cũ giữ nguyên.",
            false),
    ];
}
