// <copyright file="HolidayGiftsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.Character;
using HNMO.PlugIns;

/// <summary>
/// Catalog entry for a holiday gift box or pouch.
/// </summary>
public sealed record HolidayGiftCatalogItem(
    string Key,
    byte Group,
    short Number,
    byte Level,
    string NameEn,
    string NameVi,
    bool InClassic,
    bool SeasonNineOnly = false);

/// <summary>
/// Drops configured holiday gift boxes from monsters during their active date window and map list.
/// </summary>
[PlugIn]
[Display(Name = "Holiday Gifts", Description = "Schedules seasonal holiday gift drops from monsters.")]
[Guid("B5D19C4A-8E12-4F6B-9A31-7D2E4C8B1100")]
public sealed class HolidayGiftsPlugIn : IAttackableGotKilledPlugIn, ISupportCustomConfiguration<HolidayGiftsConfiguration>, ISupportDefaultCustomConfiguration
{
    private static readonly TimeZoneInfo SydneyTimeZone = ResolveSydneyZone();

    /// <summary>All supported holiday gifts (no Evomon boxes; Classic shows only 0.97d items).</summary>
    public static IReadOnlyList<HolidayGiftCatalogItem> Catalog { get; } =
    [
        new("firecracker", 14, 63, 0, "Firecracker", "Pháo hoa", InClassic: true),
        new("olive_of_love", 14, 11, 4, "Olive of Love", "Nhành Ô-liu tình yêu", InClassic: true),
        new("box_of_luck", 14, 11, 0, "Box of Luck", "Hộp May Mắn", InClassic: true),
        new("star_of_sacred_birth", 14, 11, 1, "Star of Sacred Birth", "Ngôi sao Giáng sinh", InClassic: true),
        new("heart_of_love", 14, 11, 2, "Heart of Love", "Trái tim tình yêu", InClassic: true),
        new("christmas_star", 14, 51, 0, "Christmas Star", "Ngôi sao Noel", InClassic: false),
        new("christmas_firecracker", 14, 99, 0, "Christmas Firecracker", "Pháo hoa Giáng sinh", InClassic: false),
        new("lucky_pouch_blue", 14, 11, 14, "Lucky Pouch (Blue)", "Túi may mắn (Xanh)", InClassic: false),
        new("lucky_pouch_red", 14, 11, 15, "Lucky Pouch (Red)", "Túi may mắn (Đỏ)", InClassic: false),
        new("gm_gift", 14, 52, 0, "GM Gift", "Quà GM", InClassic: false),
        new("s9_henchmen", 14, 254, 0, "Gift of Henchmen", "Quà Thuộc Hạ", InClassic: false, SeasonNineOnly: true),
        new("s9_knights", 14, 256, 0, "Gift of Knights", "Quà Hiệp Sĩ", InClassic: false, SeasonNineOnly: true),
        new("s9_high_knights", 14, 257, 0, "Gift of High Knights", "Quà Đại Hiệp Sĩ", InClassic: false, SeasonNineOnly: true),
        new("s9_minor_devils", 14, 258, 0, "Minor Devil's Box", "Hộp Quỷ Nhỏ", InClassic: false, SeasonNineOnly: true),
        new("s9_devils", 14, 259, 0, "Devil's Box", "Hộp Ác Quỷ", InClassic: false, SeasonNineOnly: true),
        new("s9_high_devils", 14, 260, 0, "High Devil's Box", "Hộp Đại Ác Quỷ", InClassic: false, SeasonNineOnly: true),
        new("s9_guardsman", 14, 261, 0, "Guardsman's Box", "Hộp Lính Gác", InClassic: false, SeasonNineOnly: true),
        new("s9_guardman_captain", 14, 262, 0, "Guardman Captain's Box", "Hộp Đội Trưởng Lính Gác", InClassic: false, SeasonNineOnly: true),
    ];

    /// <inheritdoc />
    public HolidayGiftsConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HolidayGiftsConfiguration();

    /// <summary>Launches fireworks across all online players in the given game context.</summary>
    public static async ValueTask<int> LaunchFireworksAsync(IGameContext gameContext, bool christmas)
    {
        var effect = christmas ? ItemDropEffect.ChristmasFireworks : ItemDropEffect.Fireworks;
        var count = 0;
        await gameContext.ForEachPlayerAsync(async player =>
        {
            count++;
            await player.InvokeViewPlugInAsync<IShowItemDropEffectPlugIn>(p => p.ShowEffectAsync(effect, player.Position)).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return count;
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is not Monster monster || killer is not Player player || monster.CurrentMap is not { } map)
        {
            return;
        }

        var config = this.Configuration;
        if (config is null || config.Rules.Count == 0)
        {
            return;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, SydneyTimeZone));
        var mapNumber = map.Definition.Number;

        foreach (var rule in config.Rules)
        {
            if (!rule.Enabled || rule.DropRatePercent <= 0)
            {
                continue;
            }

            if (rule.MapNumbers.Count > 0 && !rule.MapNumbers.Contains(mapNumber))
            {
                continue;
            }

            if (!IsWithinDateRange(today, rule.FirstDay, rule.LastDay))
            {
                continue;
            }

            var catalogItem = Catalog.FirstOrDefault(c => string.Equals(c.Key, rule.Key, StringComparison.Ordinal));
            if (catalogItem is null)
            {
                continue;
            }

            var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == catalogItem.Group && i.Number == catalogItem.Number);
            if (def is null || !def.DropItems.Any(d => d.SourceItemLevel == catalogItem.Level))
            {
                continue;
            }

            if (!Rand.NextRandomBool(Math.Clamp(rule.DropRatePercent / 100.0, 0.0, 1.0)))
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = def;
            item.Level = catalogItem.Level;
            item.Durability = 1;
            var dropped = new DroppedItem(item, monster.Position, map, player, [player]);
            await map.AddAsync(dropped).ConfigureAwait(false);
            break;
        }
    }

    internal static bool IsWithinDateRange(DateOnly today, string? firstDay, string? lastDay)
    {
        if (DateOnly.TryParseExact(firstDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) && today < start)
        {
            return false;
        }

        if (DateOnly.TryParseExact(lastDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) && today > end)
        {
            return false;
        }

        return true;
    }

    private static TimeZoneInfo ResolveSydneyZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("AUS Eastern Standard Time");
        }
    }
}
