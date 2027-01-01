// <copyright file="HolidayGiftCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

/// <summary>Fixed catalog of 18 holiday gift definitions: 5 Classic, 5 general later-season, and 8 Season 9 entries.</summary>
public static class HolidayGiftCatalog
{
    private static readonly HolidayGiftCatalogEntry[] AllEntries =
    [
        new("star_of_sacred_birth", "Star of Sacred Birth", "Ngôi sao giáng sinh", 14, 11, 1, HolidayGiftTier.Classic),
        new("firecracker", "Firecracker", "Pháo hoa", 14, 11, 2, HolidayGiftTier.Classic),
        new("heart_of_love", "Heart of Love", "Trái tim tình yêu", 14, 11, 3, HolidayGiftTier.Classic),
        new("silver_medal", "Silver Medal", "Huy chương bạc", 14, 11, 5, HolidayGiftTier.Classic),
        new("gold_medal", "Gold Medal", "Huy chương vàng", 14, 11, 6, HolidayGiftTier.Classic),
        new("red_ribbon_box", "Red Ribbon Box", "Hộp ruy băng đỏ", 12, 32, 0, HolidayGiftTier.General),
        new("green_ribbon_box", "Green Ribbon Box", "Hộp ruy băng xanh lá", 12, 33, 0, HolidayGiftTier.General),
        new("blue_ribbon_box", "Blue Ribbon Box", "Hộp ruy băng xanh dương", 12, 34, 0, HolidayGiftTier.General),
        new("chocolate_pink", "Pink Chocolate Box", "Hộp sô-cô-la hồng", 14, 32, 0, HolidayGiftTier.General),
        new("cherry_blossom_box", "Cherry Blossom Play-Box", "Hộp hoa anh đào", 14, 84, 0, HolidayGiftTier.General),
        new("s9_candy_light_purple", "Light Purple Candy Box", "Hộp kẹo tím nhạt", 14, 35, 0, HolidayGiftTier.SeasonNine),
        new("s9_candy_vermilion", "Vermilion Candy Box", "Hộp kẹo đỏ son", 14, 36, 0, HolidayGiftTier.SeasonNine),
        new("s9_candy_deep_blue", "Deep Blue Candy Box", "Hộp kẹo xanh đậm", 14, 37, 0, HolidayGiftTier.SeasonNine),
        new("s9_mystery_red", "Red Chocolate Box", "Hộp sô-cô-la đỏ", 14, 38, 0, HolidayGiftTier.SeasonNine),
        new("s9_mystery_blue", "Blue Chocolate Box", "Hộp sô-cô-la xanh", 14, 39, 0, HolidayGiftTier.SeasonNine),
        new("s9_mystery_gold", "Golden Chocolate Box", "Hộp sô-cô-la vàng", 14, 40, 0, HolidayGiftTier.SeasonNine),
        new("s9_christmas_star", "Star of Christmas", "Ngôi sao Noel", 14, 51, 0, HolidayGiftTier.SeasonNine),
        new("s9_gm_gift_box", "GM Gift Box", "Hộp quà GM", 14, 52, 0, HolidayGiftTier.SeasonNine),
    ];

    private static readonly Dictionary<string, HolidayGiftCatalogEntry> ByKey =
        AllEntries.ToDictionary(e => e.Key, e => e, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets all 18 fixed catalog entries in evaluation order.</summary>
    public static IReadOnlyList<HolidayGiftCatalogEntry> Entries => AllEntries;

    /// <summary>Looks up a catalog entry by key (case-insensitive).</summary>
    /// <param name="key">The gift key.</param>
    /// <param name="entry">The matching catalog entry, if found.</param>
    /// <returns><c>true</c> if the key exists in the fixed catalog.</returns>
    public static bool TryGet(string? key, out HolidayGiftCatalogEntry? entry)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            entry = null;
            return false;
        }

        return ByKey.TryGetValue(key.Trim(), out entry);
    }

    /// <summary>Returns the catalog entries permitted for <paramref name="realm"/>.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <returns>All entries eligible for the specified realm.</returns>
    public static IReadOnlyList<HolidayGiftCatalogEntry> GetForRealm(RealmKind realm)
        => realm == RealmKind.Classic
            ? Entries.Where(e => e.IsClassicEligible).ToArray()
            : Entries;
}
