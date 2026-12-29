// <copyright file="HolidayGiftsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HolidayGifts;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Catalog entry for a holiday gift box or pouch (names come from <see cref="ItemDefinition.Name"/>).
/// </summary>
public sealed record HolidayGiftCatalogItem(
    string Key,
    byte Group,
    short Number,
    byte Level,
    bool InClassic,
    bool SeasonNineOnly = false);

/// <summary>
/// Drops configured holiday gift boxes from monsters during their active date window and map list.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HolidayGiftsPlugIn_Name), Description = nameof(PlugInResources.HolidayGiftsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B5D19C4A-8E12-4F6B-9A31-7D2E4C8B1100")]
public sealed class HolidayGiftsPlugIn : IAttackableGotKilledPlugIn, ISupportCustomConfiguration<HolidayGiftsConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>All supported holiday gifts (no Evomon boxes; Classic shows only 0.97d items).</summary>
    public static IReadOnlyList<HolidayGiftCatalogItem> Catalog { get; } =
    [
        new("firecracker", 14, 63, 0, InClassic: true),
        new("olive_of_love", 14, 11, 4, InClassic: true),
        new("box_of_luck", 14, 11, 0, InClassic: true),
        new("star_of_sacred_birth", 14, 11, 1, InClassic: true),
        new("heart_of_love", 14, 11, 2, InClassic: true),
        new("christmas_star", 14, 51, 0, InClassic: false),
        new("christmas_firecracker", 14, 99, 0, InClassic: false),
        new("lucky_pouch_blue", 14, 11, 14, InClassic: false),
        new("lucky_pouch_red", 14, 11, 15, InClassic: false),
        new("gm_gift", 14, 52, 0, InClassic: false),
        new("s9_henchmen", 14, 254, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_knights", 14, 256, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_high_knights", 14, 257, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_minor_devils", 14, 258, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_devils", 14, 259, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_high_devils", 14, 260, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_guardsman", 14, 261, 0, InClassic: false, SeasonNineOnly: true),
        new("s9_guardman_captain", 14, 262, 0, InClassic: false, SeasonNineOnly: true),
    ];

    /// <summary>Gets or sets the clock used for date-range checks (settable in tests).</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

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
            if (player is BotPlayer)
            {
                return;
            }

            count++;
            await player.InvokeViewPlugInAsync<IShowItemDropEffectPlugIn>(p => p.ShowEffectAsync(effect, player.Position)).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return count;
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is not Monster monster || monster.Definition.ObjectKind != NpcObjectKind.Monster || killer is not Player player || player is BotPlayer || monster.CurrentMap is not { } map)
        {
            return;
        }

        var config = this.Configuration;
        if (config is null || config.Rules.Count == 0)
        {
            return;
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(this.Clock.GetUtcNow().UtcDateTime, player.GameContext.ServerTimeZone));
        var mapNumber = map.Definition.Number;
        var owners = player.Party?.PartyList.AsEnumerable() ?? player.GetAsEnumerable();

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

            if (HnmoSeasonInstance.IsClassic && !catalogItem.InClassic)
            {
                continue;
            }

            var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == catalogItem.Group && i.Number == catalogItem.Number);
            if (def is not { IsActive: true } || !def.DropItems.Any(d => d.SourceItemLevel == catalogItem.Level))
            {
                continue;
            }

            if (!Rand.NextRandomBool(Math.Clamp(rule.DropRatePercent / 100.0, 0.0, 1.0)))
            {
                continue;
            }

            var item = new TemporaryItem
            {
                Definition = def,
                Level = catalogItem.Level,
                Durability = 1,
            };
            var dropped = new DroppedItem(item, monster.Position, map, null, owners);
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
}
