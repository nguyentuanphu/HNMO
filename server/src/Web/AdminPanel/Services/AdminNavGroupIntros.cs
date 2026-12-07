// <copyright file="AdminNavGroupIntros.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>
/// The intro of each menu group (#506 Phase 2, i051): what the group is, what it affects and how to use it. It shows
/// at the end of every page's help section and as the hint of the group in the menu.
/// </summary>
public static class AdminNavGroupIntros
{
    private static readonly IReadOnlyDictionary<string, (string En, string Vi)> Intros = new Dictionary<string, (string En, string Vi)>(StringComparer.Ordinal)
    {
        ["dashboard"] = (
            "Dashboard: the state of the host at a glance. It shows players online, the servers and the economy, and lets you start, stop and back up. Look here first when something seems wrong.",
            "Tổng quan: tình trạng máy chủ trong nháy mắt. Hiện người chơi online, các máy chủ và kinh tế, và cho phép bật, tắt, sao lưu. Xem ở đây trước khi có gì bất thường."),
        ["profile"] = (
            "Admin profile & money: your server's name, website and logo, the money players pay, your server plan and who may use this panel. These settings count for every season.",
            "Hồ sơ quản trị & tiền: tên máy chủ, website và logo, tiền người chơi nạp, gói máy chủ và ai được dùng trang quản trị. Các cài đặt này áp dụng cho mọi mùa."),
        ["shared"] = (
            "Shared (all seasons): player accounts, bans, news, website email and the Discord bridge. They are kept once for every season, so a change here reaches all seasons at once.",
            "Dùng chung (mọi mùa): tài khoản người chơi, khóa, tin tức, email website và cầu nối Discord. Chúng lưu một lần cho mọi mùa, nên thay đổi ở đây áp dụng cho tất cả các mùa cùng lúc."),
        ["players"] = (
            "Players (this season): characters, guilds, chat, cheating and the tools to help or punish players. Changes affect only the season you have chosen at the top.",
            "Người chơi (mùa này): nhân vật, bang hội, chat, gian lận và các công cụ hỗ trợ hoặc xử phạt người chơi. Thay đổi chỉ ảnh hưởng mùa đang chọn ở trên cùng."),
        ["shops"] = (
            "Shops & trading: the cash shop, VIP, the item market, the jewel bank and trading between players. Prices and items here decide how players spend Zen and coins.",
            "Cửa hàng & giao dịch: cash shop, VIP, chợ vật phẩm, ngân hàng ngọc và giao dịch giữa người chơi. Giá và vật phẩm ở đây quyết định người chơi tiêu Zen và coin thế nào."),
        ["events"] = (
            "Events & rewards: timed events, announcements, missions and the rewards players earn. Use the timetable to see when each event runs.",
            "Sự kiện & phần thưởng: sự kiện theo giờ, thông báo, nhiệm vụ và phần thưởng người chơi nhận. Dùng lịch sự kiện để xem khi nào mỗi sự kiện diễn ra."),
        ["rules"] = (
            "Game rules: experience and drop rates, resets, PvP and the other rules of play of this season. Change them carefully on a live server; players notice at once.",
            "Luật chơi: tỉ lệ kinh nghiệm và rớt đồ, reset, PvP và các luật chơi khác của mùa này. Thay đổi cẩn thận khi máy chủ đang chạy; người chơi thấy ngay."),
        ["items"] = (
            "Items & crafting: the items of the game, their options, drops and the Chaos Machine mixes. Edits change the game data of this season.",
            "Vật phẩm & chế tạo: vật phẩm trong game, dòng tùy chọn, rớt đồ và công thức Máy Chaos. Sửa ở đây thay đổi dữ liệu game của mùa này."),
        ["skills"] = (
            "Skills & classes: the character classes, their skills and master skill trees. Edits change how every character of this season fights.",
            "Kỹ năng & lớp: các lớp nhân vật, kỹ năng và cây kỹ năng master. Sửa ở đây thay đổi cách mọi nhân vật của mùa này chiến đấu."),
        ["world"] = (
            "World & NPCs: maps, monster spawns, NPC shops and helpers, and monster strength. Edits change the world of this season; most count after the map's monsters respawn.",
            "Bản đồ & NPC: bản đồ, điểm xuất hiện quái, cửa hàng và NPC hỗ trợ, và sức mạnh quái. Sửa ở đây thay đổi thế giới của mùa này; phần lớn có hiệu lực khi quái xuất hiện lại."),
        ["system"] = (
            "System: seasons, host settings, updates, logs, backups and the developer tools. These keep the server running; most need an Administrator.",
            "Hệ thống: các mùa, cài đặt máy chủ, cập nhật, nhật ký, sao lưu và công cụ nhà phát triển. Các trang này giữ máy chủ hoạt động; phần lớn cần Quản trị viên."),
        ["help"] = (
            "Help: the admin guide with recipes for common tasks. Search it when you don't know where a setting is.",
            "Trợ giúp: cẩm nang quản trị với hướng dẫn cho các việc thường gặp. Tìm trong đó khi không biết cài đặt nằm ở đâu."),
    };

    /// <summary>Gets the ids of the groups which have an intro.</summary>
    public static IEnumerable<string> GroupIds => Intros.Keys;

    /// <summary>The intro of a group in the current UI language.</summary>
    /// <param name="groupId">The id of the group.</param>
    /// <returns>The intro, or <c>null</c> for an unknown group.</returns>
    public static string? For(string? groupId)
    {
        if (groupId is null || !Intros.TryGetValue(groupId, out var intro))
        {
            return null;
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? intro.Vi : intro.En;
    }
}
