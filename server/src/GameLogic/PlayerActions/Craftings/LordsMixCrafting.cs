// <copyright file="LordsMixCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>
/// The Lord's Mix of the castle senior NPC: a crafting only for the guild master of the guild which owns the castle,
/// limited per day or per siege cycle by <see cref="CastleSiegeConfiguration.LordsMixLimit"/>.
/// </summary>
/// <remarks>
/// Its required items, price and results are configured in the <see cref="SimpleCraftingSettings"/>, like for other
/// simple craftings. A mix is counted before it's paid, and the count is taken back
/// when it doesn't succeed. The number of mixes is stored in <see cref="DataModel.Entities.CastleSiegeData.LordsMixCount"/>:
/// per day, a count of an earlier day doesn't count (in the server's time zone); per siege cycle, the castle siege resets it
/// when a siege ends, or at the next start of the server, if the last mix was before the end of the last siege.
/// </remarks>
public class LordsMixCrafting : SimpleItemCraftingHandler
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LordsMixCrafting"/> class.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public LordsMixCrafting(SimpleCraftingSettings settings)
        : base(settings)
    {
    }

    /// <summary>
    /// Checks whether the player may use the Lord's Mix: the host must not have switched it off, the player has to be the guild master of the guild which owns the
    /// castle, and the limit of the period must not be reached yet. Otherwise, the player gets a message.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="context">The castle siege context.</param>
    /// <param name="today">The current date, in the server's time zone.</param>
    /// <returns>The error, if the player can't use the Lord's Mix; otherwise, <c>null</c>.</returns>
    internal static async ValueTask<CraftingResult?> CheckPreconditionsAsync(Player player, CastleSiegeContext? context, DateTime today)
    {
        if (context is { Configuration.LordsMixEnabled: false })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LordsMixSwitchedOff)).ConfigureAwait(false);
            return CraftingResult.Failed;
        }

        if (context is not { Configuration.Enabled: true, SiegeData.IsOccupied: true }
            || await CastleSiegeTaxProvider.GetPersistentGuildMasterIdAsync(player).ConfigureAwait(false) is not { } guildId
            || guildId != context.SiegeData.OwnerGuildId)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LordsMixOnlyForCastleOwner)).ConfigureAwait(false);
            return CraftingResult.Failed;
        }

        if (await IsLimitReachedAsync(context, today).ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LordsMixLimitReached)).ConfigureAwait(false);
            return CraftingResult.Failed;
        }

        return null;
    }

    /// <summary>
    /// Counts a Lord's Mix in the database, if the limit of the period isn't reached yet. Several game servers and
    /// requests at the same time can't exceed the limit together.
    /// </summary>
    /// <param name="context">The castle siege context.</param>
    /// <param name="mixTime">
    /// The current date in the server's time zone for a limit per day, or the current UTC time for a limit per siege cycle.
    /// </param>
    /// <returns><c>true</c>, if the mix was counted; otherwise, <c>false</c>.</returns>
    internal static async ValueTask<bool> TryReserveMixAsync(CastleSiegeContext context, DateTime mixTime)
    {
        var limit = context.Configuration.LordsMixLimit;
        using var persistenceContext = context.CreatePlayerContext();
        return await persistenceContext.TryCountLordsMixAsync(
                context.SiegeData.Id,
                limit > 0 ? limit : int.MaxValue,
                context.Configuration.LordsMixLimitPeriod == LordsMixLimitPeriod.Day,
                ToStoredTime(mixTime))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Takes back a count of <see cref="TryReserveMixAsync"/>, because the mix didn't succeed.
    /// </summary>
    /// <param name="context">The castle siege context.</param>
    /// <param name="mixTime">The time with which the mix was counted.</param>
    internal static async ValueTask ReleaseMixAsync(CastleSiegeContext context, DateTime mixTime)
    {
        using var persistenceContext = context.CreatePlayerContext();
        await persistenceContext.ReleaseLordsMixAsync(context.SiegeData.Id, ToStoredTime(mixTime)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override ValueTask<CraftingResult?> CheckPreconditionsAsync(Player player)
    {
        return CheckPreconditionsAsync(player, CastleSiegeContextResolver.GetContext(player), GetToday(player));
    }

    /// <inheritdoc />
    protected override async ValueTask<(CraftingResult? Error, Func<ValueTask>? Release)> ReserveAsync(Player player)
    {
        if (CastleSiegeContextResolver.GetContext(player) is not { } context)
        {
            return (CraftingResult.Failed, null);
        }

        // Per siege cycle, the exact time is stored, so that a mix right after a siege isn't mistaken for one before its end.
        var mixTime = context.Configuration.LordsMixLimitPeriod == LordsMixLimitPeriod.Day
            ? GetToday(player)
            : context.TimeProvider.GetUtcNow().UtcDateTime;
        if (!await TryReserveMixAsync(context, mixTime).ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.LordsMixLimitReached)).ConfigureAwait(false);
            return (CraftingResult.Failed, null);
        }

        return (null, () => ReleaseMixAsync(context, mixTime));
    }

    private static DateTime GetToday(Player player) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, player.GameContext.ServerTimeZone).Date;

    /// <summary>
    /// Gets the time with the UTC kind, which the database requires, also for a calendar date of the server's time zone.
    /// </summary>
    private static DateTime ToStoredTime(DateTime mixTime) => DateTime.SpecifyKind(mixTime, DateTimeKind.Utc);

    private static async ValueTask<bool> IsLimitReachedAsync(CastleSiegeContext context, DateTime today)
    {
        var limit = context.Configuration.LordsMixLimit;
        if (limit <= 0)
        {
            return false;
        }

        await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // Another game server may have counted a mix since this one loaded the count.
            await context.LoadLordsMixCountAsync().ConfigureAwait(false);
            return GetCurrentCount(context, today) >= limit;
        }
        finally
        {
            context.ExecutionLock.Release();
        }
    }

    /// <summary>
    /// Gets the number of mixes of the current period: per day, a count of an earlier day is 0.
    /// </summary>
    private static int GetCurrentCount(CastleSiegeContext context, DateTime today)
    {
        return context.Configuration.LordsMixLimitPeriod == LordsMixLimitPeriod.Day
               && context.SiegeData.LordsMixCountDate?.Date != today.Date
            ? 0
            : context.SiegeData.LordsMixCount;
    }
}
