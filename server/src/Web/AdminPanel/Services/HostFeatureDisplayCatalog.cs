// <copyright file="HostFeatureDisplayCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using HNMO.Integrity;

/// <summary>Friendly menu display names (EN/VI) and routes for every entry in <see cref="HostFeatureRules.All"/>.</summary>
public static class HostFeatureDisplayCatalog
{
    /// <summary>Display metadata for a single host feature row on <c>/licence</c>.</summary>
    public sealed record DisplayEntry(string LabelEn, string LabelVi, string? Route);

    private static readonly Dictionary<string, DisplayEntry> Entries = new(StringComparer.Ordinal)
    {
        [HostFeatureKeys.CashShop] = new("Cash Shop", "Cửa hàng Coin", "cash-shop-catalog"),
        [HostFeatureKeys.CoinTopUp] = new("Coin Top-Up", "Nạp Coin", "stripe-settings"),
        [HostFeatureKeys.Bank] = new("Jewel Bank", "Ngân hàng Ngọc", "jewel-bank"),
        [HostFeatureKeys.Escrow] = new("Escrow Trades", "Giao dịch trung gian", "escrow-contracts"),
        [HostFeatureKeys.PublicWebAddress] = new("Public Web Address", "Địa chỉ web công khai", "domain-https"),
        [HostFeatureKeys.OwnDomain] = new("Custom Domain", "Tên miền riêng", "domain-https"),
        [HostFeatureKeys.OpenPorts] = new("Open Ports", "Mở cổng mạng", "ports"),
        [HostFeatureKeys.RemoteControl] = new("Remote Control", "Điều khiển từ xa", "server-control"),
        [HostFeatureKeys.RemoteAdminPanel] = new("Remote Admin Panel", "Trang quản trị từ xa", "host-profile"),
        [HostFeatureKeys.LiveView] = new("Live Player View", "Xem người chơi trực tuyến", "players"),
        [HostFeatureKeys.TestBots] = new("Test Bots", "Bot thử nghiệm", "bots-settings"),
        [HostFeatureKeys.ApiKeys] = new("API Keys", "Khóa API", "host-profile"),
        [HostFeatureKeys.Assistant] = new("Assistant", "Trợ lý", "help-hub"),
        [HostFeatureKeys.GameDataEditing] = new("Game Data Editing", "Sửa dữ liệu game", "world-editor"),
        [HostFeatureKeys.CommunityPages] = new("Community Pages", "Trang cộng đồng", "news-manager"),
        [HostFeatureKeys.ItemAuction] = new("Item Auction", "Đấu giá vật phẩm", "market"),
        [HostFeatureKeys.WebMarket] = new("Web Market", "Chợ web", "market"),
        [HostFeatureKeys.OwnBrand] = new("Custom Server Branding", "Thương hiệu server riêng", "custom-branding"),
        [HostFeatureKeys.ActivityHistory] = new("Activity History", "Lịch sử hoạt động", "audit-log"),
        [HostFeatureKeys.DuplicateItemsPage] = new("Duplicate Items Check", "Kiểm tra đồ trùng", "duplicate-items"),
        [HostFeatureKeys.Charts] = new("Statistics Charts", "Biểu đồ thống kê", "statistics"),
        [HostFeatureKeys.OfflineTraining] = new("Offline Training", "Treo máy offline", "auto-play"),
        [HostFeatureKeys.Vip] = new("VIP System", "Hệ thống VIP", "vip"),
        [HostFeatureKeys.DailyCheckIn] = new("Daily Check-In", "Điểm danh hàng ngày", "engagement-settings"),
        [HostFeatureKeys.CoinQuests] = new("Coin Quests", "Nhiệm vụ nhận Coin", "engagement-settings"),
        [HostFeatureKeys.AdvancedAntiCheat] = new("Advanced Anti-Cheat", "Chống hack nâng cao", "anti-cheat"),
        [HostFeatureKeys.SeveralSeasons] = new("Multiple Seasons", "Chạy nhiều Season", "seasons"),
        [HostFeatureKeys.Tailscale] = new("Private Network (Tailscale)", "Mạng riêng (Tailscale)", "host-profile"),
        [HostFeatureKeys.PhonePlay] = new("Play on Phone", "Chơi trên điện thoại", "host-profile"),
        [HostFeatureKeys.Rates] = new("EXP & Drop Rates", "Tỉ lệ EXP & rơi đồ", "rate-tuning"),
        [HostFeatureKeys.OwnEvents] = new("Server Events", "Sự kiện server", "timetable"),
        [HostFeatureKeys.Gifts] = new("Gift Box & Codes", "Hộp quà & Mã quà tặng", "gift-box"),
        [HostFeatureKeys.Bots] = new("Smart Bots", "Bot thông minh", "bots-settings"),
        [HostFeatureKeys.AdminTeam] = new("Admin Team", "Đội ngũ quản trị", "team-permissions"),
        [HostFeatureKeys.CastleSiege] = new("Castle Siege", "Công thành chiến", "castle-siege"),
        [HostFeatureKeys.GuildWar] = new("Guild War", "Chiến bang", "arena-settings"),
    };

    /// <summary>Gets the friendly display entry for a feature key.</summary>
    public static DisplayEntry Describe(string key)
        => Entries.TryGetValue(key, out var entry)
            ? entry
            : new DisplayEntry(key, key, null);

    /// <summary>Formats the source layer returned by <see cref="HostFeatureRules.Explain"/>.</summary>
    public static string SourceLabel(string source, bool vi) => source switch
    {
        "host" => vi ? "Server này" : "This host",
        "hub" => vi ? "HNMO Hub" : "HNMO Hub",
        "notice" => vi ? "Thời gian chuyển tiếp" : "Grace period",
        _ => vi ? "Mặc định" : "Default",
    };
}
