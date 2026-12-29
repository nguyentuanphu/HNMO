// <copyright file="LordsMixCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;

/// <summary>Executes the castle owner's Lord's Mix, honoring realm enablement, Guild Master ownership, server-time day boundaries, and reserved per-period limits.</summary>
/// <param name="settings">The settings.</param>
public class LordsMixCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings), IItemCraftingHandler
{
    /// <summary>The default duration of a siege cycle period in days.</summary>
    public const int SiegeCycleDays = 7;

    /// <summary>Determines whether the current Lord's Mix period counter has expired.</summary>
    /// <param name="countDateUtc">The UTC timestamp when the current period started.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="period">The configured limit period.</param>
    /// <param name="serverTimeZone">Optional server time zone for <see cref="LordsMixLimitPeriod.Day"/> boundaries (defaults to <see cref="TimeZoneInfo.Utc"/>).</param>
    /// <returns><c>true</c> if the counter should reset for a new period.</returns>
    public static bool IsPeriodExpired(DateTime? countDateUtc, DateTime utcNow, LordsMixLimitPeriod period, TimeZoneInfo? serverTimeZone = null)
    {
        if (countDateUtc is not { } startedUtc)
        {
            return true;
        }

        var started = DateTime.SpecifyKind(startedUtc, DateTimeKind.Utc);
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var zone = serverTimeZone ?? TimeZoneInfo.Utc;

        return period switch
        {
            LordsMixLimitPeriod.Day => TimeZoneInfo.ConvertTimeFromUtc(started, zone).Date < TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date,
            LordsMixLimitPeriod.SiegeCycle => (now - started) >= TimeSpan.FromDays(SiegeCycleDays),
            _ => TimeZoneInfo.ConvertTimeFromUtc(started, zone).Date < TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date,
        };
    }

    /// <inheritdoc />
    async ValueTask<(CraftingResult Result, Item? Item)> IItemCraftingHandler.DoMixAsync(Player player, byte socketSlot)
        => await this.DoMixAsync(player, socketSlot).ConfigureAwait(false);

    /// <summary>Validates Lord's Mix eligibility, reserves the period counter before running the mix, and releases it on validation failure.</summary>
    /// <param name="player">The player.</param>
    /// <param name="socketSlot">The socket slot, unused for Lord's Mix.</param>
    /// <returns>The mix outcome and resulting item, if any.</returns>
    public new async ValueTask<(CraftingResult Result, Item? Item)> DoMixAsync(Player player, byte socketSlot)
    {
        var config = player.GameContext.Configuration.CastleSiegeConfiguration;
        if (config is not { LordsMixEnabled: true })
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        var utcNow = player.GameContext.Clock.UtcNow;
        var timeZone = (player.GameContext as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;
        var data = await LoadCastleSiegeDataAsync(player).ConfigureAwait(false);
        if (data is not { IsOccupied: true, OwnerGuildId: { } ownerGuildId })
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        if (!await IsOwnerGuildMasterAsync(player, ownerGuildId).ConfigureAwait(false))
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        var (reserved, prevCount, prevDate) = await TryReserveUsageAsync(player, utcNow, config.LordsMixLimit, config.LordsMixLimitPeriod, timeZone).ConfigureAwait(false);
        if (!reserved)
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        CraftingResult result;
        Item? item;
        try
        {
            (result, item) = await base.DoMixAsync(player, socketSlot).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseUsageAsync(player, prevCount, prevDate).ConfigureAwait(false);
            throw;
        }

        if (result is not (CraftingResult.Success or CraftingResult.Failed))
        {
            await ReleaseUsageAsync(player, prevCount, prevDate).ConfigureAwait(false);
        }

        return (result, item);
    }

    private static async ValueTask<CastleSiegeData?> LoadCastleSiegeDataAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, player.GameContext.Configuration);
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
    }

    private static async ValueTask<bool> IsOwnerGuildMasterAsync(Player player, Guid ownerGuildId)
    {
        if (player.GuildStatus is not { GuildId: var guildId, Position: GuildPosition.GuildMaster } || guildId == 0)
        {
            return false;
        }

        if (player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return false;
        }

        return await guilds.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false) == ownerGuildId;
    }

    private static async ValueTask<(bool Reserved, int PreviousCount, DateTime? PreviousDate)> TryReserveUsageAsync(
        Player player,
        DateTime utcNow,
        int limit,
        LordsMixLimitPeriod period,
        TimeZoneInfo serverTimeZone)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, player.GameContext.Configuration);
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
        if (data is null)
        {
            return (false, 0, null);
        }

        var prevCount = data.LordsMixCount;
        var prevDate = data.LordsMixCountDate;
        var expired = IsPeriodExpired(data.LordsMixCountDate, utcNow, period, serverTimeZone);
        var currentCount = expired ? 0 : data.LordsMixCount;
        if (limit > 0 && currentCount >= limit)
        {
            return (false, prevCount, prevDate);
        }

        if (expired)
        {
            data.LordsMixCount = 1;
            data.LordsMixCountDate = utcNow;
        }
        else
        {
            data.LordsMixCount++;
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        return (true, prevCount, prevDate);
    }

    private static async ValueTask ReleaseUsageAsync(Player player, int previousCount, DateTime? previousDate)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, player.GameContext.Configuration);
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
        if (data is null)
        {
            return;
        }

        data.LordsMixCount = previousCount;
        data.LordsMixCountDate = previousDate;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
