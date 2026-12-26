// <copyright file="BotTestTexts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// The words for what a test run with bots found.
/// </summary>
internal static class BotTestTexts
{
    /// <summary>Gets a text in the language of the page.</summary>
    /// <param name="en">In English.</param>
    /// <param name="vi">In Vietnamese.</param>
    /// <returns>The text.</returns>
    public static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <summary>Gets a duration in minutes and seconds.</summary>
    /// <param name="time">The duration.</param>
    /// <returns>The text.</returns>
    public static string Format(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    /// <summary>Gets why a run ended.</summary>
    /// <param name="end">The reason.</param>
    /// <returns>The text; <c>null</c> while it goes on.</returns>
    public static string? GetEnd(BotTestEnd end) => end switch
    {
        BotTestEnd.TimeOver or BotTestEnd.Done => L("Finished", "Đã xong"),
        BotTestEnd.Stopped => L("Stopped early", "Đã dừng sớm"),
        BotTestEnd.ProcessorLimit => L("Stopped by itself: it needed too much of the processor", "Tự dừng: dùng quá nhiều CPU"),
        BotTestEnd.ServerSlow => L("Stopped by itself: the server became slow", "Tự dừng: máy chủ bị chậm"),
        BotTestEnd.Failed => L("Ended with an error", "Dừng vì lỗi"),
        _ => null,
    };

    /// <summary>Gets what a bot does.</summary>
    /// <param name="activity">The activity.</param>
    /// <returns>The text.</returns>
    public static string GetActivity(BotTestActivity activity) => activity switch
    {
        BotTestActivity.Walking => L("walks", "đang đi"),
        BotTestActivity.Fighting => L("fights", "đang đánh"),
        BotTestActivity.Dead => L("is dead", "đang chết"),
        _ => L("stands", "đang đứng"),
    };

    /// <summary>Gets the name of a part of the game.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The text.</returns>
    public static string GetPart(BotTestParts part) => part switch
    {
        BotTestParts.Hunt => L("Hunt and level up", "Đi săn, lên cấp"),
        BotTestParts.Gear => L("Put on better gear, use jewels", "Mặc đồ tốt hơn, dùng ngọc"),
        BotTestParts.Shop => L("Sell, repair and buy at a merchant", "Bán, sửa và mua đồ ở NPC"),
        BotTestParts.ChaosMachine => L("Mix at the chaos machine", "Ép đồ ở máy Chaos"),
        BotTestParts.Groups => L("Play in groups", "Chơi theo nhóm"),
        BotTestParts.Trade => L("Trade an item and zen", "Giao dịch đồ và zen"),
        BotTestParts.Quests => L("Start quests and hand them in", "Nhận và trả nhiệm vụ"),
        BotTestParts.Events => L("Devil Square, Blood Castle, Chaos Castle", "Devil Square, Blood Castle, Chaos Castle"),
        BotTestParts.Pairs => L("Fight in pairs", "Đấu từng cặp"),
        BotTestParts.EventRun => L("Play events to their end", "Chơi sự kiện đến hết"),
        BotTestParts.LevelRun => L("Level up to a goal", "Lên đến cấp đã chọn"),
        _ => part.ToString(),
    };

    /// <summary>Gets what a part does and where the test helps.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The text; <c>null</c> when its name says it all.</returns>
    public static string? GetPartHint(BotTestParts part) => part switch
    {
        BotTestParts.ChaosMachine => L("The test makes a worn piece +9 with luck and gives the jewels; the mix itself is the real one.", "Lượt thử biến một món đang mặc thành +9 có may mắn và cấp ngọc; việc ép là thật."),
        BotTestParts.Groups => L("Needs a Fairy Elf who helps the others.", "Cần có Fairy Elf hỗ trợ."),
        BotTestParts.Trade => L("Two bots meet in town. Afterwards the items and the zen of both are counted.", "Hai bot gặp nhau trong thành. Xong thì đếm lại đồ và zen của cả hai."),
        BotTestParts.Quests => L("The bot gets what the quest asks for from the test; talking, starting and the reward are tried.", "Bot được cấp sẵn thứ nhiệm vụ đòi; lượt thử xem việc nói chuyện, nhận và trả thưởng."),
        BotTestParts.Events => L("The bots get their tickets from the test. An event takes its normal time (10 to 25 minutes), whatever the speed is.", "Bot được cấp vé. Sự kiện chạy theo giờ thường (10 đến 25 phút), không theo tốc độ của lượt thử."),
        _ => null,
    };
}
