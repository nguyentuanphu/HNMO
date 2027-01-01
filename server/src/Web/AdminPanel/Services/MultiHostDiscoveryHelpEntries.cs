// <copyright file="MultiHostDiscoveryHelpEntries.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Generic;
using HNMO.Interfaces;

/// <summary>
/// EN/VI &lt;InfoTip /&gt; hover help entries for Multi-Host Directory and Local/LAN Auto-Discovery toggles (<c>LMD-AL-01</c>).
/// </summary>
public static class MultiHostDiscoveryHelpEntries
{
    /// <summary>InfoTip metadata for a discovery or directory toggle.</summary>
    public sealed record DiscoveryInfoTip(
        string Key,
        string TitleEn,
        string TitleVi,
        string WhatItChangesEn,
        string WhatItChangesVi,
        string ImpactEn,
        string ImpactVi,
        bool RequiresRestart = false);

    /// <summary>All EN/VI InfoTips for <c>LanDiscovery:Enabled</c>, <c>HubDirectory:PublicListing</c>, and takeover protection.</summary>
    public static IReadOnlyList<DiscoveryInfoTip> All { get; } =
    [
        new(
            "LanDiscovery:Enabled",
            "LAN Auto-Discovery (UDP 44409)",
            "Tự động dò tìm LAN (UDP 44409)",
            "Enables or disables the UDP 44409 LAN discovery responder so players on this PC or the same Wi-Fi/LAN see Local Server and LAN Server cards automatically.",
            "Bật hoặc tắt bộ phản hồi dò tìm LAN qua UDP 44409 để người chơi trên cùng máy hoặc cùng Wi-Fi/LAN tự thấy thẻ Local Server và LAN Server.",
            "Subnet-guarded (loopback and private RFC-1918 / link-local only) and rate-limited; drops public internet probes silently.",
            "Chỉ phản hồi mạng nội bộ/LAN riêng (loopback, RFC-1918, link-local) và giới hạn tần suất; bỏ qua mọi gói từ Internet công khai.",
            HostSettingsRestartRules.RequiresRestart(nameof(HostSettings.LanDiscoveryEnabled))),
        new(
            "HubDirectory:PublicListing",
            "Public Community Directory Listing",
            "Hiển thị trên Danh bạ Cộng đồng Công khai",
            "Opts this host into the Hub Community / Public Servers directory shown in Desktop Launcher and Mobile apps when online.",
            "Chủ động đưa server này lên danh bạ Server cộng đồng / công khai trên Launcher và ứng dụng Mobile khi server đang online.",
            "Fail-closed OFF by default: publishes only verified HTTPS website URL, public host, port, active seasons, and Direct Login / Web Login support.",
            "Mặc định TẮT an toàn: chỉ công bố URL HTTPS hợp lệ, host công khai, cổng, các season đang mở và chế độ Đăng nhập trực tiếp / Đăng nhập web.",
            HostSettingsRestartRules.RequiresRestart(nameof(HostSettings.HubDirectoryPublicListing))),
        new(
            "LauncherTakeoverProtection",
            "Launcher Takeover Protection",
            "Bảo vệ Chống Chiếm quyền Launcher",
            "Explains how hnmo://join deep links validate host, port, and HTTPS/LAN rules and prompt before adding an unknown public server.",
            "Giải thích cách liên kết hnmo://join kiểm tra host, cổng, quy tắc HTTPS/LAN và hỏi xác nhận trước khi thêm một server công khai mới.",
            "Prevents silent server-list hijacking, rejects dangerous URL schemes, and keeps one-time login tickets strictly in memory/env.",
            "Ngăn chiếm quyền danh sách server âm thầm, chặn URL nguy hiểm và không bao giờ lưu mã đăng nhập một lần xuống đĩa.",
            false),
    ];
}
