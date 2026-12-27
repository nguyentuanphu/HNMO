// <copyright file="HnmoRewardHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>Shared helpers for granting HNMO Zen, coin grants (unique-reference), and item rewards plus time zone resolution.</summary>
internal static class HnmoRewardHelper
{
    /// <summary>Resolves a configured time zone id safely, falling back to UTC.</summary>
    /// <param name="timeZoneId">Configured Windows or IANA time zone identifier.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    /// <summary>Converts a UTC instant to local date in <paramref name="timeZoneId"/>.</summary>
    /// <param name="utcNow">The UTC timestamp.</param>
    /// <param name="timeZoneId">The configured time zone identifier.</param>
    /// <returns>The local calendar date.</returns>
    public static DateOnly GetLocalDate(DateTime utcNow, string? timeZoneId)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), ResolveTimeZone(timeZoneId)));

    /// <summary>Writes a unique-reference <see cref="CashShopCoinGrant"/> and applies it via normal coin save.</summary>
    /// <param name="player">The player.</param>
    /// <param name="coinType">The currency type.</param>
    /// <param name="amount">The positive coin amount.</param>
    /// <param name="reference">Unique idempotent grant reference.</param>
    /// <param name="reason">Human-readable grant reason stored on the grant.</param>
    /// <returns><c>true</c> if coins were granted (or amount &lt;= 0); <c>false</c> if already paid or save failed.</returns>
    public static async ValueTask<bool> TryGrantCoinsAsync(
        Player player,
        CashShopCoinType coinType,
        int amount,
        string? reference = null,
        string? reason = null)
    {
        if (amount <= 0)
        {
            return true;
        }

        if (player.Account is not { } account || player.SavesDisabled)
        {
            return false;
        }

        var accountId = account.GetAccountId();
        var grantRef = string.IsNullOrWhiteSpace(reference) ? Guid.NewGuid().ToString("N") : reference.Trim();
        var granted = false;

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            var pending = await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(accountId).ConfigureAwait(false);
            var history = await player.PersistenceContext.GetCashShopCoinHistoryAsync(accountId, 0, 100).ConfigureAwait(false);
            if (pending.Any(g => string.Equals(g.Reference, grantRef, StringComparison.Ordinal))
                || history.Any(g => string.Equals(g.Reference, grantRef, StringComparison.Ordinal)))
            {
                return;
            }

            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            grant.AccountId = accountId;
            grant.CoinType = coinType;
            grant.Amount = amount;
            grant.Reason = reason ?? "Reward";
            grant.GrantedBy = "HNMO";
            grant.Reference = grantRef;
            grant.CreatedAt = player.GameContext.Clock.UtcNow;
            granted = true;
        }).ConfigureAwait(false);

        if (!granted)
        {
            return false;
        }

        await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Grants Zen, unique-reference coin grants, and items if the player's inventory can hold all items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="zen">Zen amount to add.</param>
    /// <param name="coins">Coin amount to add.</param>
    /// <param name="coinType">Currency type.</param>
    /// <param name="items">Configured item rewards.</param>
    /// <param name="coinReference">Optional unique reference for the coin grant.</param>
    /// <param name="coinReason">Optional reason stored on the coin grant.</param>
    /// <returns><c>true</c> when all items fit and rewards were granted; <c>false</c> when inventory lacks space or grant cannot apply.</returns>
    public static async ValueTask<bool> TryGrantRewardsAsync(
        Player player,
        int zen,
        int coins,
        CashShopCoinType coinType,
        IEnumerable<HnmoRewardItemConfig>? items,
        string? coinReference = null,
        string? coinReason = null)
    {
        var itemList = items?.Where(i => i.Group >= 0 && i.Number >= 0 && i.Count > 0).ToList() ?? [];
        var builtItems = new List<TemporaryItem>();
        foreach (var entry in itemList)
        {
            var spec = new ItemSpecification(
                entry.Group,
                entry.Number,
                entry.Level,
                entry.Skill,
                entry.Luck,
                entry.OptionLevel,
                (byte)Math.Clamp(entry.ExcellentOptions, 0, byte.MaxValue));
            if (GameMasterItemFactory.FindDefinition(player.GameContext, spec) is not { } definition)
            {
                continue;
            }

            var sample = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
            if (sample.IsStackable())
            {
                var maxStack = definition.Durability > 0 ? definition.Durability : byte.MaxValue;
                var remaining = entry.Count;
                while (remaining > 0)
                {
                    var stackItem = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
                    var chunk = (byte)Math.Min(remaining, maxStack);
                    stackItem.Durability = chunk;
                    builtItems.Add(stackItem);
                    remaining -= chunk;
                }
            }
            else
            {
                for (var i = 0; i < entry.Count; i++)
                {
                    var piece = GameMasterItemFactory.CreateNewItem(player.GameContext, definition, spec);
                    if (entry.Durability > 0)
                    {
                        piece.Durability = entry.Durability;
                    }

                    builtItems.Add(piece);
                }
            }
        }

        if (builtItems.Count > 0)
        {
            if (player.Inventory is not { } inventory)
            {
                return false;
            }

            foreach (var built in builtItems)
            {
                if (inventory.CheckInvSpace(built) is null)
                {
                    return false;
                }
            }

            foreach (var built in builtItems)
            {
                if (await GameMasterActions.TryKeepAsync(player, built).ConfigureAwait(false) is { } stored)
                {
                    player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(stored));
                }
                else
                {
                    return false;
                }
            }
        }

        if (zen > 0)
        {
            player.TryAddMoney(zen);
        }

        if (coins > 0)
        {
            await TryGrantCoinsAsync(player, coinType, coins, coinReference, coinReason).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Converts a <see cref="CashShopCoinType"/> to client protocol name.</summary>
    /// <param name="coinType">The coin type.</param>
    /// <returns>Protocol string.</returns>
    public static string ToCoinTypeName(CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => "WCoinC",
        CashShopCoinType.WCoinP => "WCoinP",
        _ => "GoblinPoints",
    };
}
