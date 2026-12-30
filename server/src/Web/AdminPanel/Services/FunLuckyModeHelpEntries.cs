// <copyright file="FunLuckyModeHelpEntries.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Generic;

/// <summary>
/// EN/VI &lt;InfoTip /&gt; hover help entries for Fun / Lucky x2 Mode &amp; <c>FunCloneTag</c> (<c>FLD-AL-01</c>).
/// </summary>
public static class FunLuckyModeHelpEntries
{
    /// <summary>InfoTip metadata for a Fun / Lucky x2 setting or Purge action.</summary>
    public sealed record FunModeInfoTip(
        string Key,
        string WhatItChangesEn,
        string WhatItChangesVi,
        string ImpactEn,
        string ImpactVi,
        bool RequiresRestart = false);

    /// <summary>All Fun / Lucky x2 InfoTip entries (Classic 0.97d, S6.3, S9; default OFF).</summary>
    public static IReadOnlyList<FunModeInfoTip> All { get; } =
    [
        new("enabled",
            "Per-season opt-in for Fun / Lucky x2 Mode (requires Hub fun_lucky_dupe_mode == true).",
            "Bật tùy chọn Chế độ Vui / Lucky x2 cho từng season riêng biệt (yêu cầu công tắc Hub fun_lucky_dupe_mode bật).",
            "Disabled by default; Classic 0.97d strictly enforces Classic item bounds.",
            "Tắt mặc định; Classic 0.97d luôn khóa đúng giới hạn vật phẩm cổ điển."),
        new("luckyDoubleChancePercent",
            "Sets 0..25% chance on Box open, Chaos Mix success, or Jewel drop to grant 1 bonus [Fun/Clone] copy with a fresh unique serial.",
            "Đặt tỉ lệ 0..25% khi mở Hộp, ép Máy Chaos thành công hoặc rơi Ngọc để nhận thêm 1 bản [Vui/Bản sao] với serial riêng.",
            "Never stacks past 1 bonus copy and never triggers real-dupe DB collisions.",
            "Không cộng dồn quá 1 bản sao và không bao giờ trùng mã serial trong CSDL."),
        new("gmCloneCommandEnabled",
            "Allows authorized GM/Admin accounts to use /dup up to maxDailyGmClones per day (Australia/Sydney).",
            "Cho phép tài khoản GM/Admin dùng lệnh /dup trong giới hạn maxDailyGmClones mỗi ngày (giờ Sydney).",
            "Normal players can never run /dup; every invocation is audit-logged.",
            "Người chơi thường không thể dùng /dup; mọi lượt dùng đều lưu nhật ký."),
        new("bindFunClonesToAccount",
            "When true (default), blocks trade, personal store, market, player drop, and PK Red drop on [Fun/Clone] items.",
            "Khi bật (mặc định), chặn giao dịch, cửa hàng cá nhân, chợ, vứt đồ và rơi khi PK Đỏ đối với đồ [Vui/Bản sao].",
            "Protects server economy and keeps [Fun/Clone] items out of Cross-Host Arena.",
            "Bảo vệ kinh tế và tách biệt đồ [Vui/Bản sao] khỏi Arena Liên Host."),
        new("nostalgicVaultChaosRitualEnabled",
            "How it happens: Player places an eligible item in Vault or Chaos Machine, closes/cancels within <= 2 seconds, and immediately re-opens or moves it to receive a DB-safe [Fun/Clone] copy (daily cap 1..20, default 3).",
            "Cách kích hoạt: Người chơi đặt đồ vào Rương hoặc Máy Chaos, đóng/hủy trong <= 2 giây rồi mở lại hoặc di chuyển ngay để nhận bản [Vui/Bản sao] an toàn (giới hạn 1..20/ngày, mặc định 3).",
            "Warning: Grants fresh unique serials with full audit logging, Classic 0.97d item bounds, BindFunClonesToAccount support, and 1-click Purge.",
            "Cảnh báo hậu quả: Cấp serial mới có lưu nhật ký quản trị, tuân thủ giới hạn Classic 0.97d, hỗ trợ khóa tài khoản và xóa bằng 1-click Purge."),
        new("purgeFunClones",
            "Administrator-only atomic purge that deletes strictly items carrying FunCloneTag across inventories, vaults, and active sessions.",
            "Thao tác dọn sạch chỉ dành cho Administrator, xóa đúng các vật phẩm mang FunCloneTag trong túi, rương và phiên đang chơi.",
            "Normal player items are untouched; records purged count and actor in Admin Audit.",
            "Đồ thường của người chơi giữ nguyên; ghi nhận số lượng đã xóa và người thực hiện vào Nhật ký quản trị."),
    ];
}
