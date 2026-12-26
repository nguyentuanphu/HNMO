// <copyright file="LiveAlertTexts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveView;

using HNMO.GameLogic.Offline;
using HNMO.Interfaces;

/// <summary>
/// The texts of the live view's alerts, in English and Vietnamese.
/// </summary>
internal static class LiveAlertTexts
{
    /// <summary>
    /// Creates an alert.
    /// </summary>
    /// <param name="type">The kind of the alert.</param>
    /// <param name="character">The name of the character.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="detail">What the alert is about, in English and Vietnamese.</param>
    /// <returns>The alert, without its number.</returns>
    public static LiveAlertEntry Create(LiveAlertEventType type, string character, DateTimeOffset nowUtc, (string En, string Vi) detail = default)
    {
        var (titleEn, titleVi, bodyEn, bodyVi) = type switch
        {
            LiveAlertEventType.Died => ("Your character died", "Nhân vật đã chết", $"{character} was killed by {detail.En}.", $"{character} bị {detail.Vi} giết."),
            LiveAlertEventType.PkKilled => ("Killed by a player", "Bị người chơi khác giết", $"{character} was killed by the player {detail.En}.", $"{character} bị người chơi {detail.Vi} giết."),
            LiveAlertEventType.BagFull => ("The bag is almost full", "Túi đồ sắp đầy", $"{character} has hardly any room left for new items.", $"{character} gần như hết chỗ nhặt đồ mới."),
            LiveAlertEventType.PotionsLow => ("Few healing potions left", "Sắp hết bình máu", $"{character} has {detail.En} healing potions left.", $"{character} còn {detail.Vi} bình máu."),
            LiveAlertEventType.RareDrop => ("A rare item", "Nhặt được đồ hiếm", $"{character} picked up {detail.En}.", $"{character} nhặt được {detail.Vi}."),
            LiveAlertEventType.LevelUp => ("Level up", "Lên cấp", $"{character} reached level {detail.En}.", $"{character} đã đạt cấp {detail.Vi}."),
            LiveAlertEventType.OfflineTimeEnding => ("The offline time ends soon", "Sắp hết giờ treo máy", $"{character} can stay offline for about {detail.En} more minutes.", $"{character} còn treo được khoảng {detail.Vi} phút."),
            LiveAlertEventType.VipEnding => ("Your VIP ends soon", "VIP sắp hết hạn", $"The VIP of your account ends at {detail.En} (Sydney time).", $"VIP của tài khoản hết hạn lúc {detail.Vi} (giờ Sydney)."),
            LiveAlertEventType.Stopped => ("The offline session ended", "Đã dừng treo máy", $"{character} is not in the game anymore: {detail.En}.", $"{character} đã rời game: {detail.Vi}."),
            _ => ("Your character left the game", "Nhân vật đã rời game", $"The connection of {character} was lost.", $"{character} đã bị mất kết nối."),
        };
        return new LiveAlertEntry(0, nowUtc, type.ToString(), titleEn, titleVi, bodyEn, bodyVi);
    }

    /// <summary>
    /// Gets the text for the end of an offline session.
    /// </summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The text in English and Vietnamese.</returns>
    public static (string En, string Vi) DescribeStop(LiveStopReason reason) => reason switch
    {
        LiveStopReason.NoZen => ("there is not enough zen for the fee", "không đủ zen trả phí"),
        LiveStopReason.Died => ("the character died", "nhân vật đã chết"),
        LiveStopReason.TimeUp => ("the allowed time is over", "đã hết thời gian cho phép"),
        LiveStopReason.SoldOut => ("everything in the store is sold", "đã bán hết đồ trong cửa hàng"),
        _ => ("the offline mode is switched off on this server", "máy chủ đã tắt chế độ treo máy"),
    };
}
