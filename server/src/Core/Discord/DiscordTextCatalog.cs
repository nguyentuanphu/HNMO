// <copyright file="DiscordTextCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Globalization;

/// <summary>EN + VI localized message catalog (§3.5, <c>OQ-5</c>, <c>OQ-6</c>).</summary>
public static class DiscordTextCatalog
{
    private static readonly Dictionary<string, (string En, string Vi)> Strings = new(StringComparer.Ordinal)
    {
        ["ServerFooter"] = ("Server: {0}", "Máy chủ: {0}"),
        ["Status_Title"] = ("Server status", "Trạng thái máy chủ"),
        ["Status_Online"] = ("🟢 **{0}**: {1} / {2} players", "🟢 **{0}**: {1} / {2} người chơi"),
        ["Status_Offline"] = ("🔴 **{0}**: offline", "🔴 **{0}**: ngoại tuyến"),
        ["Presence"] = ("{0} players online", "{0} người chơi đang trực tuyến"),
        ["Test_Title"] = ("Test message", "Tin nhắn kiểm tra"),
        ["Test_Description"] = ("This channel receives the notifications of the category {0}. This message was sent from the admin panel to test it.", "Kênh này nhận thông báo thuộc danh mục {0}. Tin nhắn được gửi từ bảng quản trị để kiểm tra."),
        ["Event_Location"] = ("in the game", "Trong trò chơi"),
        ["MiniGame_EntranceOpened_Title"] = ("{0} is open", "{0} đang mở cửa"),
        ["MiniGame_EntranceOpened_Description"] = ("Entrance closes {0}. Levels {1}–{2}.", "Cổng đóng {0}. Cấp độ {1}–{2}."),
        ["MiniGame_Ended_Title"] = ("{0} ended", "{0} đã kết thúc"),
        ["MiniGame_Ended_Description"] = ("Winner: **{0}**.", "Người thắng: **{0}**."),
        ["Invasion_Started_Description"] = ("Invading: {0}.", "Xâm lược tại: {0}."),
        ["Invasion_Ended_Description"] = ("The invasion has ended.", "Cuộc xâm lược đã kết thúc."),
        ["CastleSiege_Title"] = ("Castle Siege", "Công thành chiến"),
        ["CastleSiegeRegistration_Description"] = ("The guild registration for the castle siege is open until {0}.", "Thời gian đăng ký bang hội cho Công thành chiến mở đến {0}."),
        ["CastleSiegeReady_Description"] = ("The battle for the castle starts {0}.", "Công thành chiến sẽ bắt đầu {0}."),
        ["CastleSiegeStarted_Description"] = ("The battle for the castle started! It ends {0}.", "Công thành chiến đã bắt đầu! Kết thúc {0}."),
        ["CastleSiegeEndedWithOwner_Description"] = ("The battle is over. **{0}** owns the castle.", "Trận chiến kết thúc. **{0}** sở hữu lâu đài."),
        ["CastleSiegeEndedWithoutOwner_Description"] = ("The battle is over. No guild owns the castle.", "Trận chiến kết thúc. Không có bang hội nào sở hữu lâu đài."),
        ["ItemDropped_Title"] = ("Rare drop", "Vật phẩm hiếm"),
        ["ItemDropped_Description"] = ("**{0}** found **{1}** from {2} in {3}.", "**{0}** đã nhặt được **{1}** từ {2} tại {3}."),
        ["BossKilled_Title"] = ("Boss defeated", "Boss bị đánh bại"),
        ["BossKilled_Description"] = ("**{0}** defeated **{1}** in {2}!", "**{0}** đã đánh bại **{1}** trong {2}!"),
        ["LevelMilestone_Title"] = ("Level milestone", "Cột mốc cấp độ"),
        ["LevelMilestone_Description"] = ("**{0}** ({1}) reached level {2}!", "**{0}** ({1}) đã đạt cấp {2}!"),
        ["MasterLevelMilestone_Description"] = ("**{0}** ({1}) reached master level {2}!", "**{0}** ({1}) đã đạt cấp Master {2}!"),
        ["CommunityHighlight_Title"] = ("Highlight", "Nổi bật"),
        ["GlobalNotice_Title"] = ("Notice", "Thông báo"),
        ["StaffAlert_Title"] = ("Game master command", "Lệnh của GM"),
        ["StaffAlert_Text"] = ("{0} ({1}) used /{2} {3}", "{0} ({1}) đã sử dụng /{2} {3}"),
    };

    /// <summary>Returns <c>true</c> if <paramref name="language"/> selects Vietnamese (<c>"vi"</c>).</summary>
    /// <param name="language">The configured language code.</param>
    /// <returns><c>true</c> for Vietnamese.</returns>
    public static bool IsVietnamese(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return false;
        }

        try
        {
            var ci = CultureInfo.GetCultureInfo(language.Trim());
            return string.Equals(ci.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Gets a localized template string for <paramref name="key"/> (falling back to EN).</summary>
    /// <param name="key">The string key.</param>
    /// <param name="language">The configured language.</param>
    /// <returns>The localized string.</returns>
    public static string Get(string key, string? language)
    {
        if (!Strings.TryGetValue(key, out var pair))
        {
            return key;
        }

        return IsVietnamese(language) ? pair.Vi : pair.En;
    }

    /// <summary>Formats a localized template string with invariant arguments.</summary>
    /// <param name="key">The string key.</param>
    /// <param name="language">The configured language.</param>
    /// <param name="args">The format arguments.</param>
    /// <returns>The formatted string.</returns>
    public static string Format(string key, string? language, params object?[] args)
        => string.Format(CultureInfo.InvariantCulture, Get(key, language), args);
}
