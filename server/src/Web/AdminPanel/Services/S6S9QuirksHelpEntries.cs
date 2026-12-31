// <copyright file="S6S9QuirksHelpEntries.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Generic;

/// <summary>
/// EN/VI &lt;InfoTip /&gt; hover help entries for the 10 Season 6.3 / Season 9 Quirks &amp; Custom Rules (<c>S69-AL-01</c>).
/// </summary>
public static class S6S9QuirksHelpEntries
{
    /// <summary>InfoTip metadata for an S6.3 / S9 quirk or custom rule toggle.</summary>
    public sealed record RuleInfoTip(
        string Key,
        string Scope,
        string WhatItChangesEn,
        string WhatItChangesVi,
        string ImpactEn,
        string ImpactVi,
        bool RequiresRestart = false);

    /// <summary>All 10 S6.3 / S9 quirk &amp; rule InfoTips (5 Combat + 5 Item/PK, default OFF).</summary>
    public static IReadOnlyList<RuleInfoTip> All { get; } =
    [
        new("LegacyManaShieldAndSwellLifeUncapped", "s6,s9",
            "Removes modern caps on DW Mana Shield and DK Swell Life with finite sanity bounds (< 100% shield, <= int.MaxValue/2 HP).",
            "Gỡ trần hiện đại của MNS (DW) và Gồng máu (DK) với ngưỡng an toàn (< 100% khiên, <= int.MaxValue/2 máu).",
            "LiveApply (PvpAndSecurity): boosts Energy DW and Vitality DK scaling safely.",
            "Áp dụng nóng (PvpAndSecurity): tăng sức mạnh DW/DK theo lối chơi cổ điển mà không tràn số."),
        new("LegacyAgilityBreakpoints", "s6,s9",
            "How it happens: Classic S6/S9 agility-breakpoint quirks for Evil Spirit, Fire Scream, Triple Shot, and Power Slash; equipping Dinorant or Uniria bypasses the animation stall.",
            "Cách kích hoạt: Mốc Nhanh nhẹn cổ điển S6/S9 cho Quạ/Rồng, Hỏa Âm, Liên Hoàn Tiễn và Chém Xoáy; cưỡi Dinorant hoặc Uniria để vượt qua khựng animation.",
            "LiveApply (PvpAndSecurity): server-safe frame cadence with zero infinite loops.",
            "Áp dụng nóng (PvpAndSecurity): nhịp khung hình an toàn phía server, không treo."),
        new("LegacyReflectStunlock", "s6,s9",
            "Restores classic Reflect damage hit-recoil / animation interrupt behavior in PvP.",
            "Khôi phục hiệu ứng khựng đòn khi bị Phản damage (Reflect) trong PvP.",
            "LiveApply (PvpAndSecurity): bounded recoil interval prevents permanent soft-lock.",
            "Áp dụng nóng (PvpAndSecurity): có khoảng giới hạn khựng để tránh kẹt cứng nhân vật."),
        new("LegacyDwTeleportNoCooldown", "s6,s9",
            "Removes PvP and Castle Siege cooldown on DW Teleport while keeping mana cost and wall/safezone checks.",
            "Bỏ thời gian hồi chiêu Biến hình (Teleport) của DW trong PvP/Công Thành Chiến, vẫn kiểm tra tường và safezone.",
            "LiveApply (PvpAndSecurity): restores fast classic DW kiting in PvP/CS.",
            "Áp dụng nóng (PvpAndSecurity): khôi phục lối đánh cơ động cổ điển của DW."),
        new("LegacyRfAndSummonerPvpRules", "s6,s9",
            "Restores classic S6 RF Dark Side / Dragon Roar range and unreduced Summoner Sleep duration in PvP.",
            "Khôi phục tầm đánh Dark Side / Dragon Roar của RF và thời gian Ngủ đầy đủ của Summoner.",
            "LiveApply (PvpAndSecurity): reverts immediately when flipped OFF.",
            "Áp dụng nóng (PvpAndSecurity): hoàn tác ngay lập tức khi tắt."),
        new("AllowAncientPlusExcellent", "s6,s9",
            "Allows Ancient items to roll and hold Excellent options simultaneously.",
            "Cho phép trang bị Đồ Thần mang đồng thời các dòng Hoàn hảo (Exl).",
            "LiveApply (RatesAndDrops): existing items are never corrupted when turned OFF.",
            "Áp dụng nóng (RatesAndDrops): tắt đi không làm hỏng trang bị đã rơi trước đó."),
        new("AllowExcellentPlusSocket", "s6,s9",
            "Allows Socket items to roll and hold Excellent options simultaneously (max 5 sockets).",
            "Cho phép đồ Socket mang đồng thời dòng Hoàn hảo (tối đa 5 lỗ Socket).",
            "LiveApply (RatesAndDrops): existing items remain loadable when turned OFF.",
            "Áp dụng nóng (RatesAndDrops): đồ cũ vẫn tải bình thường khi tắt."),
        new("AllowHarmonyOnAncient", "s6,s9",
            "Allows Jewel of Harmony crafting/options on Ancient items.",
            "Cho phép gia cường Đá Tạo Hóa (Harmony) lên trang bị Đồ Thần.",
            "LiveApply (ChaosAndJewels): validates Harmony option index against allowed item group.",
            "Áp dụng nóng (ChaosAndJewels): kiểm tra đúng nhóm trang bị hợp lệ."),
        new("PentagramUnlimitedTrades", "s9",
            "Removes the Season 9 5-trade limit on Pentagrams (hard-blocked on S6, Classic, and Arena).",
            "Gỡ giới hạn 5 lần giao dịch Sách Ngũ Hành (Pentagram) trên Season 9 (khóa cứng ở S6, Classic, Arena).",
            "LiveApply (PvpAndSecurity): Season 9 only.",
            "Áp dụng nóng (PvpAndSecurity): chỉ áp dụng cho Season 9."),
        new("PkRedDropItemsOnDeath", "s6,s9",
            "Enables classic PK Red (Murderer) item drop chance on death (0..100% cap; excludes bound and [Fun/Clone] items).",
            "Bật tỉ lệ rơi đồ khi Quỷ Đỏ (PK Red) chết (0..100%; trừ đồ khóa và đồ [Vui/Bản sao]).",
            "LiveApply (PvpAndSecurity): shows explicit EN/VI warning to players/hosts.",
            "Áp dụng nóng (PvpAndSecurity): kèm cảnh báo rõ ràng bằng EN/VI."),
    ];
}
