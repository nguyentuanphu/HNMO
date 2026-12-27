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
            "Dashboard: the state of the host at a glance. It shows players online, the servers and the economy. Look here first when something seems wrong.",
            "Tổng quan: tình trạng server trong nháy mắt. Hiện người chơi online, các server và kinh tế. Xem ở đây trước khi có gì bất thường."),
        ["profile"] = (
            "Host Profile: your server's identity and mail, license plan, money/top-ups/VIP, host control and infrastructure, and team permissions.",
            "Hồ sơ Host & Kinh doanh: nhận diện và email server, giấy phép, tiền tệ/nạp/VIP, điều hành hạ tầng host và phân quyền đội ngũ."),
        ["shared"] = (
            "Shared (all seasons): player accounts, bans, news and the Discord bridge. They are kept once for every season, so a change here reaches all seasons at once.",
            "Dùng chung (mọi season): tài khoản người chơi, khóa, tin tức và cầu nối Discord. Chúng lưu một lần cho mọi season, nên thay đổi ở đây áp dụng cho tất cả các season cùng lúc."),
        ["players"] = (
            "Players (this season): characters, guilds, chat, cheating, AI bots and the tools to help or punish players. Changes affect only the season you have chosen at the top.",
            "Người chơi (season này): nhân vật, bang hội, chat, gian lận, bot AI và các công cụ hỗ trợ hoặc xử phạt người chơi. Thay đổi chỉ ảnh hưởng season đang chọn ở trên cùng."),
        ["shops"] = (
            "Shops & trading: the cash shop, the item market, escrow contracts, the jewel bank and offline trade. Prices and items here decide how players spend Zen and coins.",
            "Cửa hàng & giao dịch: cash shop, chợ vật phẩm, giao dịch trung gian, ngân hàng ngọc và bán hàng offline. Giá và vật phẩm ở đây quyết định người chơi tiêu Zen và coin thế nào."),
        ["events"] = (
            "Events & rewards: timed events, announcements, missions and the rewards players earn. Use the timetable to see when each event runs.",
            "Sự kiện & phần thưởng: sự kiện theo giờ, thông báo, nhiệm vụ và phần thưởng người chơi nhận. Dùng lịch sự kiện để xem khi nào mỗi sự kiện diễn ra."),
        ["rules"] = (
            "Game rules: experience and drop rates, resets, PvP and the other rules of play of this season. Change them carefully on a live server; players notice at once.",
            "Luật chơi: tỉ lệ kinh nghiệm và rớt đồ, reset, PvP và các luật chơi khác của season này. Thay đổi cẩn thận khi server đang chạy; người chơi thấy ngay."),
        ["items"] = (
            "Items & crafting: the items of the game, their options, drops and the Chaos Machine mixes. Edits change the game data of this season.",
            "Vật phẩm & chế tạo: vật phẩm trong game, dòng tùy chọn, rớt đồ và công thức Máy Chaos. Sửa ở đây thay đổi dữ liệu game của season này."),
        ["skills"] = (
            "Skills & classes: the character classes, their skills and master skill trees. Edits change how every character of this season fights.",
            "Kỹ năng & lớp: các lớp nhân vật, kỹ năng và cây kỹ năng master. Sửa ở đây thay đổi cách mọi nhân vật của season này chiến đấu."),
        ["world"] = (
            "World & NPCs: maps, monster spawns, NPC shops and helpers, and monster strength. Edits change the world of this season; most count after the map's monsters respawn.",
            "Bản đồ & NPC: bản đồ, điểm xuất hiện quái, cửa hàng và NPC hỗ trợ, và sức mạnh quái. Sửa ở đây thay đổi thế giới của season này; phần lớn có hiệu lực khi quái xuất hiện lại."),
        ["system"] = (
            "System: maintenance, archival, connection/login limits, test tools, import, plug-ins and the developer tools. Most need an Administrator.",
            "Hệ thống: bảo trì, lưu trữ, giới hạn kết nối/đăng nhập, công cụ thử nghiệm, nhập server, plug-in và công cụ nhà phát triển. Phần lớn cần Quản trị viên."),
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
