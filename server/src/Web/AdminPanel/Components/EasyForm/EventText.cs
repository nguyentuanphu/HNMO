// <copyright file="EventText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.Globalization;
using HNMO.DataModel.Configuration;

/// <summary>Words for the sentence which explains the result of an event's settings.</summary>
public static class EventText
{
    /// <summary>The short names of the days as the settings store them, Monday first.</summary>
    public static readonly DayOfWeek[] Week =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    private const int MostTimesInASentence = 5;

    private static bool IsVi => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";

    /// <summary>Gets the text in the language of the panel.</summary>
    /// <param name="en">English.</param>
    /// <param name="vi">Vietnamese.</param>
    /// <returns>The text.</returns>
    public static string L(string en, string vi) => IsVi ? vi : en;

    /// <summary>Reads a stored time the way the game does.</summary>
    /// <param name="text">The stored text.</param>
    /// <returns>The time; <see langword="null"/>, when the game can't use the text.</returns>
    public static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    /// <summary>"at 17:30, 19:00 and 20:30", or how often when there are many.</summary>
    /// <param name="times">The stored times.</param>
    /// <returns>The words; empty, when there is no valid time.</returns>
    public static string Times(IEnumerable<string>? times)
    {
        var valid = (times ?? []).Select(ParseTime).OfType<TimeOnly>().Distinct().Order().Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)).ToList();
        return valid.Count switch
        {
            0 => string.Empty,
            > MostTimesInASentence => string.Format(L("{0} times between {1} and {2}", "{0} lần, từ {1} đến {2}"), valid.Count, valid[0], valid[^1]),
            _ => string.Format(L("at {0}", "lúc {0}"), And(valid)),
        };
    }

    /// <summary>"Every day", "Every day except Wednesday" or "On Wednesday and Friday".</summary>
    /// <param name="isAllowed">Tells whether the event runs on a day.</param>
    /// <returns>The words; empty, when there is no day.</returns>
    public static string Days(Func<DayOfWeek, bool> isAllowed)
    {
        var allowed = Week.Where(isAllowed).ToList();
        return allowed.Count switch
        {
            0 => string.Empty,
            7 => L("Every day", "Mỗi ngày"),
            > 4 => string.Format(L("Every day except {0}", "Mỗi ngày trừ {0}"), And(Week.Except(allowed).Select(day => DayName(day)).ToList())),
            _ => string.Format(L("Every {0}", "Mỗi {0}"), And(allowed.Select(day => DayName(day)).ToList())),
        };
    }

    /// <summary>Gets the name of a day.</summary>
    /// <param name="day">The day.</param>
    /// <param name="isShort">Whether to use the short name.</param>
    /// <returns>The name.</returns>
    public static string DayName(DayOfWeek day, bool isShort = false)
    {
        if (!IsVi)
        {
            return isShort ? day.ToString()[..3] : day.ToString();
        }

        return day == DayOfWeek.Sunday
            ? isShort ? "CN" : "Chủ nhật"
            : (isShort ? "T" : "thứ ") + ((int)day + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>"100 WCoinC, 5 million Zen and 1 x Jewel of Soul".</summary>
    /// <param name="coins">The coins.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="zen">The Zen.</param>
    /// <param name="itemName">The item's name, if there is one.</param>
    /// <param name="itemCount">How many items.</param>
    /// <returns>The words; empty, when nothing is given.</returns>
    public static string Reward(int coins, CashShopCoinType coinType, long zen, string? itemName = null, int itemCount = 1)
    {
        var parts = new List<string>();
        if (coins > 0)
        {
            parts.Add($"{Amount(coins)} {CoinName(coinType)}");
        }

        if (zen > 0)
        {
            parts.Add($"{Amount(zen)} Zen");
        }

        if (!string.IsNullOrEmpty(itemName) && itemCount > 0)
        {
            parts.Add($"{itemCount} × {itemName}");
        }

        return And(parts);
    }

    /// <summary>"0 Goblin Points" or "50 Goblin Points".</summary>
    /// <param name="coins">The coins.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <returns>The words.</returns>
    public static string Coins(int coins, CashShopCoinType coinType) => $"{Amount(coins)} {CoinName(coinType)}";

    /// <summary>"5 million" or "12,500".</summary>
    /// <param name="amount">The amount.</param>
    /// <returns>The words.</returns>
    public static string Amount(long amount) => amount switch
    {
        >= 1_000_000_000 when amount % 100_000_000 == 0 => string.Format(CultureInfo.CurrentCulture, L("{0:0.#} billion", "{0:0.#} tỷ"), amount / 1_000_000_000m),
        >= 1_000_000 when amount % 100_000 == 0 => string.Format(CultureInfo.CurrentCulture, L("{0:0.#} million", "{0:0.#} triệu"), amount / 1_000_000m),
        _ => amount.ToString("N0", CultureInfo.CurrentCulture),
    };

    /// <summary>Gets the name of a coin as players see it.</summary>
    /// <param name="coinType">The type.</param>
    /// <returns>The name.</returns>
    public static string CoinName(CashShopCoinType coinType) => coinType == CashShopCoinType.GoblinPoints ? L("Goblin Points", "Điểm Goblin") : coinType.ToString();

    /// <summary>"Sydney time" for "Australia/Sydney".</summary>
    /// <param name="timeZone">The stored time zone.</param>
    /// <returns>The words.</returns>
    public static string Zone(string? timeZone)
    {
        var place = (string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone.Trim()).Split('/')[^1].Replace('_', ' ');
        return string.Format(L("{0} time", "giờ {0}"), place);
    }

    /// <summary>"a, b and c".</summary>
    /// <param name="parts">The parts.</param>
    /// <returns>The words.</returns>
    public static string And(IReadOnlyList<string> parts) => Join(parts, L(" and ", " và "));

    /// <summary>"a, b or c".</summary>
    /// <param name="parts">The parts.</param>
    /// <returns>The words.</returns>
    public static string Or(IReadOnlyList<string> parts) => Join(parts, L(" or ", " hoặc "));

    private static string Join(IReadOnlyList<string> parts, string last) => parts.Count switch
    {
        0 => string.Empty,
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + last + parts[^1],
    };
}
