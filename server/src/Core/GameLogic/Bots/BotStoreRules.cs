// <copyright file="BotStoreRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Pure behavior rules for bots' personal-store eligibility, limits, timings, pricing, surplus zen, and naming.</summary>
public static class BotStoreRules
{
    /// <summary>Gets the maximum items a bot of <paramref name="role"/> may place in its personal store.</summary>
    /// <param name="role">The bot role.</param>
    /// <returns>2 for training, 3 for fighting, 4 otherwise.</returns>
    public static int GetItemCap(BotStoreRole role) => role switch
    {
        BotStoreRole.Training => 2,
        BotStoreRole.Fighting => 3,
        _ => 4,
    };

    /// <summary>Gets the default open duration and rest pause for <paramref name="role"/>.</summary>
    /// <param name="role">The bot role.</param>
    /// <returns>Open duration and rest pause.</returns>
    public static (TimeSpan OpenDuration, TimeSpan PauseDuration) GetTiming(BotStoreRole role) => role switch
    {
        BotStoreRole.Talking => (TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(90)),
        BotStoreRole.Fighting => (TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(150)),
        BotStoreRole.Training => (TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(180)),
        _ => (TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(120)),
    };

    /// <summary>Determines whether <paramref name="item"/> is a single Jewel of Bless, Soul, or Chaos.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> for single Bless/Soul/Chaos jewels.</returns>
    public static bool IsSingleStoreJewel(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Definition is { } def
            && ((def.Group == 14 && def.Number is 13 or 14) || (def.Group == 12 && def.Number == 15))
            && item.Durability <= 1;
    }

    /// <summary>Determines whether <paramref name="item"/> counts as a special ware (single Bless/Soul/Chaos or any excellent item).</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> when special-ware daily caps apply.</returns>
    public static bool IsSpecialWare(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return IsSingleStoreJewel(item)
            || (item.ItemOptions is { } opts && opts.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent));
    }

    /// <summary>Determines whether <paramref name="item"/> is eligible to be listed in a bot's personal store.</summary>
    /// <param name="item">The candidate item.</param>
    /// <param name="droppedByMonster">Whether the item was dropped by a monster.</param>
    /// <param name="isBound">Whether the item is account/character bound.</param>
    /// <param name="isGift">Whether the item came from a gift box or reward grant.</param>
    /// <param name="isFunOrClone">Whether the item is a temporary fun/clone copy.</param>
    /// <param name="isStoreSellable">Whether the item is allowed in personal stores.</param>
    /// <returns><c>true</c> if eligible.</returns>
    public static bool IsEligibleWare(
        Item item,
        bool droppedByMonster,
        bool isBound = false,
        bool isGift = false,
        bool isFunOrClone = false,
        bool isStoreSellable = true)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!droppedByMonster || isBound || isGift || isFunOrClone || !isStoreSellable || item.Definition is not { IsActive: true })
        {
            return false;
        }

        if (IsSingleStoreJewel(item))
        {
            return true;
        }

        // Reject jewels with durability > 1 or non-gear stacks.
        if (item.Definition is { Group: 14, Number: 13 or 14 } or { Group: 12, Number: 15 })
        {
            return false;
        }

        if (item.Level > 3 || item.SocketCount > 0 || (item.ItemSetGroups is { Count: > 0 }))
        {
            return false;
        }

        var excellentCount = 0;
        if (item.ItemOptions is { Count: > 0 } options)
        {
            foreach (var link in options)
            {
                var optType = link.ItemOption?.OptionType;
                if (optType == ItemOptionTypes.Excellent)
                {
                    excellentCount++;
                    if (excellentCount > 1)
                    {
                        return false;
                    }
                }
                else if (optType != ItemOptionTypes.Luck && optType != ItemOptionTypes.Option)
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Computes the store opening price clamped to valid 32-bit signed range, or <c>null</c> if invalid/overpriced.</summary>
    /// <param name="item">The item being priced.</param>
    /// <param name="merchantBuyPrice">What a merchant charges to buy the item.</param>
    /// <param name="merchantSellPrice">What a merchant pays when a player sells the item.</param>
    /// <param name="configuration">Host minimum-price settings for Bless/Soul/Chaos.</param>
    /// <returns>The computed zen price in <c>[1, int.MaxValue]</c>, or <c>null</c> if overpriced.</returns>
    public static int? ComputePrice(Item item, long merchantBuyPrice, long merchantSellPrice, BotStoreConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(configuration);

        var sellFloor = merchantSellPrice > 0
            ? (long)Math.Ceiling(merchantSellPrice * 1.10) + 1
            : 1;
        var jewelFloor = item.Definition switch
        {
            { Group: 14, Number: 13 } => configuration.MinBlessPrice,
            { Group: 14, Number: 14 } => configuration.MinSoulPrice,
            { Group: 12, Number: 15 } => configuration.MinChaosPrice,
            _ => 0,
        };

        var price = Math.Max(Math.Max(1L, merchantBuyPrice), Math.Max(sellFloor, jewelFloor));
        return price > int.MaxValue ? null : (int)price;
    }

    /// <summary>Computes surplus zen above the bot's travel reserve that leaves the economy.</summary>
    /// <param name="currentZen">The bot's zen balance.</param>
    /// <param name="travelReserveZen">The retained travel reserve.</param>
    /// <returns>Surplus zen to remove (never negative).</returns>
    public static long ComputeSurplusZenToRemove(long currentZen, long travelReserveZen)
        => currentZen > travelReserveZen ? currentZen - Math.Max(0, travelReserveZen) : 0;

    /// <summary>Picks an unused shop name from the bilingual pool when nearby bots already use names.</summary>
    /// <param name="pool">The bilingual name pool.</param>
    /// <param name="usedNearbyNames">Shop names already used by nearby bots.</param>
    /// <returns>The chosen shop name.</returns>
    public static string PickShopName(IReadOnlyList<string> pool, IEnumerable<string> usedNearbyNames)
    {
        var used = new HashSet<string>(usedNearbyNames.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in pool)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && !used.Contains(candidate))
            {
                return candidate;
            }
        }

        return pool.Count > 0 ? pool[0] : "Traveler Goods";
    }
}
