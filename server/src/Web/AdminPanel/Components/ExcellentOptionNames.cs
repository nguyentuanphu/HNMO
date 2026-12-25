// <copyright file="ExcellentOptionNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;

/// <summary>
/// The names of the six excellent options: weapons and pendants have other ones than armour, shields and rings.
/// </summary>
internal static class ExcellentOptionNames
{
    private static readonly (string English, string Vietnamese)[] Attack =
    [
        ("Mana after a kill", "Hồi mana khi hạ quái"),
        ("Life after a kill", "Hồi máu khi hạ quái"),
        ("Attack speed", "Tốc độ đánh"),
        ("Damage in percent", "Tăng sát thương theo phần trăm"),
        ("Damage by level", "Tăng sát thương theo cấp"),
        ("Excellent damage chance", "Tỉ lệ sát thương hoàn hảo"),
    ];

    private static readonly (string English, string Vietnamese)[] Defense =
    [
        ("More Zen from monsters", "Thêm Zen từ quái"),
        ("Defense rate", "Tỉ lệ né tránh"),
        ("Reflects damage", "Phản sát thương"),
        ("Less damage taken", "Giảm sát thương nhận vào"),
        ("More mana", "Tăng mana tối đa"),
        ("More life", "Tăng máu tối đa"),
    ];

    /// <summary>Gets the name of an option in the language of the page.</summary>
    /// <param name="number">The number of the option, 1 to 6.</param>
    /// <param name="itemGroup">The item group of the rule; -1 for all.</param>
    /// <returns>The name; both names when the rule can be about both kinds.</returns>
    public static string Of(int number, int itemGroup)
    {
        var isVietnamese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var attack = isVietnamese ? Attack[number - 1].Vietnamese : Attack[number - 1].English;
        var defense = isVietnamese ? Defense[number - 1].Vietnamese : Defense[number - 1].English;
        return itemGroup switch
        {
            >= 0 and <= 5 => attack,
            >= 6 and <= 11 => defense,
            _ => isVietnamese ? $"{attack} (vũ khí) / {defense} (giáp)" : $"{attack} (weapons) / {defense} (armour)",
        };
    }

    /// <summary>Gets the names of all options of a rule.</summary>
    /// <param name="bits">The number of the rule, one bit for each option.</param>
    /// <param name="itemGroup">The item group of the rule; -1 for all.</param>
    /// <returns>The names.</returns>
    public static IEnumerable<string> OfAll(int bits, int itemGroup) =>
        Enumerable.Range(1, 6).Where(number => (bits & (1 << (number - 1))) != 0).Select(number => Of(number, itemGroup));
}
